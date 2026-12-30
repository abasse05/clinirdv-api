# Hébergement de l’API CliniRdv

L’API est conçue pour deux hébergements :
- **un VPS** avec `docker compose` : PostgreSQL, migrations et API sur la même machine ;
- **Render**, avec une base PostgreSQL chez **Neon**.

Dans les deux cas, c’est la même image Docker, configurée uniquement par des variables d’environnement.

## Principes

- **Image** (`Dockerfile`), en deux étapes :
  - le SDK .NET construit l’API ;
  - l’image finale est `aspnet:10.0.16-noble-chiseled-extra` : un Ubuntu réduit, sans shell ni gestionnaire de paquets, avec ICU et les fuseaux horaires (`Africa/Abidjan`).
  - Elle tourne avec l’utilisateur non root `app` (UID 1654) et écoute sur le port **8080**.
- **Configuration** : aucune valeur sensible dans l’image ni dans `appsettings.json`.
  - Si un secret manque ou est trop faible, l’API refuse de démarrer, avec un message qui nomme la variable.
- **Santé** : sans clé ni jeton.
  - `GET /sante` dit seulement que le processus répond, sans toucher la base : une sonde fréquente ne réveille pas une base Neon en veille.
  - `GET /sante/bd` vérifie aussi PostgreSQL.
  - Le healthcheck de l’image appelle `dotnet CliniRdv.Api.dll sante` (l’image n’a pas `curl`).
- **Migrations contrôlées** : jamais appliquées implicitement au démarrage (voir plus bas).
- **Clé du BFF** : toute route sauf `/sante*` exige `X-Cle-Bff`. L’API peut donc être exposée sur Internet si l’hébergement l’impose, mais elle n’est faite que pour le serveur Next.js.

## Variables d’environnement

| Variable | Obligatoire | Rôle |
|---|---|---|
| `ConnectionStrings__CliniRdv` | oui | Chaîne Npgsql, au format `Host=…;Port=5432;Database=…;Username=…;Password=…` (pas une URL `postgres://`). |
| `Jwt__CleSignature` | oui | Clé HMAC-SHA256 en base64, 32 octets au moins. |
| `Bff__Cle` | oui | Clé partagée avec le BFF (32 caractères au moins), identique à celle configurée côté Next.js. |
| `Bff__ClePrecedente` | non | Ancienne clé du BFF, acceptée pendant une rotation. |
| `ASPNETCORE_ENVIRONMENT` | non | `Production` par défaut. `Demo` pour une démo hébergée. |
| `Demo__Activer` | non | `true` : crée les données de démonstration au démarrage et recale les RDV de démo sur la semaine courante (voir « Démo hébergée »). **Refusé au démarrage en `Production`.** |
| `Migrations__AuDemarrage` | non | `true` : applique les migrations au démarrage (secours, voir plus bas). |
| `Jwt__Emetteur`, `Jwt__Audience` | non | `clinirdv-api` / `clinirdv-bff` par défaut. |
| `LimiteIp__Requetes`, `LimiteIp__FenetreSecondes` | non | Limite de la connexion par IP : 30 requêtes par 300 s par défaut. |
| `Maintenance__Activer` | non | Nettoyage horaire des sessions expirées et des compteurs d’échecs (`true` par défaut). |
| `ASPNETCORE_HTTP_PORTS` | non | Port d’écoute, 8080 dans l’image. |

Générer les secrets :

```bash
openssl rand -base64 48   # Jwt__CleSignature, Bff__Cle
openssl rand -hex 24      # mot de passe PostgreSQL (sans « ; » ni guillemet, qui gêneraient la chaîne de connexion)
```

## Migrations

La commande `migrer` applique les migrations en attente puis s’arrête, sans démarrer le serveur web :

```bash
dotnet CliniRdv.Api.dll migrer                     # dans l’image (ENTRYPOINT : docker run … clinirdv-api migrer)
dotnet run --project src/CliniRdv.Api -- migrer    # en développement
```

- EF Core (9 et plus) pose un verrou pendant la migration : deux instances lancées en même temps ne migrent pas deux fois.
- `Migrations__AuDemarrage=true` fait la même chose au démarrage de l’API. C’est un secours, pour un hébergement sans étape de pré-déploiement. La règle reste une migration lancée explicitement, avant la nouvelle version.
- Une migration est écrite pour être compatible avec la version précédente de l’API quand c’est possible (ajouter avant de retirer), car l’ancienne version tourne encore pendant le déploiement.

> **Deux lignes « fail » à la première migration : c’est normal.** Sur une base **neuve**, EF Core lit la table d’historique `__ef_migrations` avant de l’avoir créée. Il journalise alors deux fois :
>
> ```
> fail: Microsoft.EntityFrameworkCore.Database.Command[20102]
>       Failed executing DbCommand … SELECT migration_id, product_version FROM __ef_migrations …
> ```
>
> puis crée la table et applique les migrations. La dernière ligne utile est `Migrations appliquées : N (…)`, et le code de sortie est 0. Ces deux lignes n’apparaissent plus aux migrations suivantes. Un vrai échec se reconnaît à un code de sortie non nul et à une exception non gérée.

## Démo hébergée

La démo du portfolio tourne avec `ASPNETCORE_ENVIRONMENT=Demo` et `Demo__Activer=true`.

- **Garde-fou** : `Demo__Activer=true` en environnement `Production` est refusé au démarrage, car les mots de passe de démonstration sont publics. Une démo hébergée doit donc déclarer l’environnement `Demo`, qui se comporte comme `Production` pour tout le reste (HSTS, mêmes en-têtes, pas de user-secrets).
- **Au démarrage**, si `Demo__Activer=true` :
  1. seed des comptes, des six fiches médecins et des 35 dossiers patients du front (idempotent : rien n’est recréé s’ils existent) ;
  2. recalage des 381 RDV de démo, s’ils ne sont pas déjà sur la semaine courante.
  Un échec du recalage est journalisé (« Recalage des RDV de démo impossible ») et n’empêche pas l’API de démarrer.
- **Recalage** : la démo du front est écrite autour du lundi 7 décembre 2026. L’API garde l’heure réelle et décale les RDV de démo d’un nombre entier de semaines : même jour de la semaine, même heure. Les statuts sont ensuite remis en accord avec l’heure réelle :
  - un RDV annulé reste annulé ;
  - un RDV fini, encore planifié dans la démo, devient Honoré, ou Absent pour environ un sur dix, toujours les mêmes ;
  - un RDV pas encore fini redevient Planifié.
- **Ce que le recalage ne touche pas** :
  - les RDV pris par les visiteurs, jamais modifiés. Si l’un d’eux occupe le créneau d’un RDV de démo (même médecin ou même patient), ce RDV de démo est sauté ;
  - le journal d’audit, en ajout seul : ses entrées gardent le libellé de leur époque ;
  - les comptes, fiches et dossiers (voir « Mode vitrine » dans `docs/finitions.md`).

  Les changements de statut mémorisés des RDV de démo sont supprimés : on ne peut plus les « annuler » après un recalage.
- **Chaque semaine** : sans redémarrage, la démo reste calée sur la semaine de son démarrage. Pour qu’elle suive le calendrier, lancer chaque nuit (ou au moins chaque lundi matin) la commande `reinitialiser-demo` :

  ```bash
  dotnet CliniRdv.Api.dll reinitialiser-demo            # dans l’image
  dotnet CliniRdv.Api.dll reinitialiser-demo --forcer   # recrée même si la démo est déjà calée
  # VPS, par cron (par exemple à 03h00) :
  # 0 3 * * * cd /opt/clinirdv && docker compose run --rm --no-deps api reinitialiser-demo
  ```

  - Elle ne recrée que les RDV de démo, et seulement s’ils ne sont pas calés sur la semaine courante (sauf avec `--forcer`).
  - **Critère unique : `Demo__Activer=true`**, quel que soit l’environnement. Sinon, refus clair et code de sortie 1, base intacte. Code 1 aussi si les fiches ou les dossiers de démo manquent : l’API doit avoir démarré une fois avec la démo.
  - Sur Render : un *Cron Job* avec la même image et la même commande, ou un redémarrage planifié du service (le recalage se fait au démarrage).
  - Non vérifié dans Docker (pas d’accès au démon sur la machine de développement) : la commande a été vérifiée par les tests d’intégration et par `dotnet run`.
- **Après une modification des RDV de démo du front** (`RDV_DEMO`, `lib/demo.ts`) : réexporter `src/CliniRdv.Infrastructure/Demo/rendez-vous-demo.json`, une ligne JSON par RDV : `id`, `patient`, `medecin`, `debut`, `fin`, `motif`, `precisions`, `statut`, `motifAnnulation`, `commentaireAnnulation`, `rappelSms`, `creePar`, `creeLe`, dates de la semaine du 7 décembre 2026. Par exemple, un test vitest jetable qui importe `RDV_DEMO` et écrit le fichier. Le fichier est embarqué dans la DLL : recompiler, puis lancer `reinitialiser-demo --forcer`.

## VPS avec docker compose

`docker-compose.yml` décrit trois services :

| Service | Rôle |
|---|---|
| `postgres` | PostgreSQL 16, données dans le volume `donnees-postgres`. |
| `migrations` | Même image que l’API, commande `migrer`. Il s’arrête une fois fini. |
| `api` | Démarre seulement si `migrations` a réussi. Écoute sur `127.0.0.1:8080` uniquement. |

L’API est durcie : système de fichiers en lecture seule (`/tmp` en mémoire), aucune capacité Linux, `no-new-privileges`.

```bash
cp .env.example .env        # puis compléter : POSTGRES_PASSWORD, JWT_CLE_SIGNATURE, BFF_CLE
docker compose up -d --build
docker compose logs migrations     # « Migrations appliquées : … »
curl -s http://127.0.0.1:8080/sante
```

- **Le BFF sur la même machine** (cas recommandé) : `API_URL=http://127.0.0.1:8080` côté Next.js. Rien n’est exposé.
- **Exposer l’API sur Internet** : seulement derrière un reverse proxy TLS. Exemple avec Caddy, qui obtient le certificat tout seul :

  ```
  api.lespalmiers.ci {
      reverse_proxy 127.0.0.1:8080
  }
  ```

  La clé du BFF protège alors l’API, en plus du JWT. Le proxy termine le TLS, donc l’API voit des requêtes HTTP et n’ajoute pas `Strict-Transport-Security` (`UseHsts` ne s’applique qu’aux requêtes HTTPS). Ajouter cet en-tête dans le proxy si on le souhaite, même si aucun navigateur n’appelle l’API.
- **Mise à jour** : `git pull && docker compose up -d --build`. Le service `migrations` repasse avant la nouvelle API.
- **Sauvegardes** : `docker compose exec postgres pg_dump -U clinirdv clinirdv > sauvegarde-$(date +%F).sql`, à planifier (cron) et à copier hors de la machine.
- **Démo hébergée** : `ASPNETCORE_ENVIRONMENT=Demo` et `DEMO_ACTIVER=true` dans `.env`, puis le cron de `reinitialiser-demo` (voir « Démo hébergée »).

## Render + Neon

### Base Neon

1. Créer un projet Neon en PostgreSQL 16 et une base `clinirdv`.
2. Récupérer la chaîne de connexion **directe** (l’hôte sans `-pooler`) et la convertir au format Npgsql :

   ```
   Host=ep-xxxx.eu-central-1.aws.neon.tech;Port=5432;Database=clinirdv;Username=…;Password=…;SSL Mode=Require
   ```

   - `SSL Mode=Require` est indispensable : Neon refuse les connexions en clair.
   - Préférer l’hôte direct, au moins pour les migrations. Le pooler de Neon (PgBouncer, mode transaction) ne convient pas aux verrous de migration. À l’échelle d’une clinique, le pool de connexions de Npgsql suffit.
3. Neon met la base en veille après une période d’inactivité. La première requête qui suit prend alors une ou deux secondes de plus. La sonde `/sante` ne touche pas la base et ne l’empêche donc pas de s’endormir.

### Service Render

1. Nouveau **Web Service**, à partir de ce dépôt, runtime **Docker** (Render construit le `Dockerfile`).
2. **Health Check Path** : `/sante`.
3. Variables d’environnement : `ConnectionStrings__CliniRdv` (Neon), `Jwt__CleSignature`, `Bff__Cle`, et `ASPNETCORE_ENVIRONMENT` si ce n’est pas `Production`.
4. **Port** : l’image écoute sur 8080. Render détecte le port ouvert ; sinon, définir `PORT=8080`.
5. **Migrations** :
   - si l’offre Render propose une **Pre-Deploy Command** : `dotnet CliniRdv.Api.dll migrer` ;
   - sinon : `Migrations__AuDemarrage=true`. Le verrou d’EF Core protège contre deux instances simultanées.
6. Render termine le TLS (HTTPS public, `https://<service>.onrender.com`). Côté Next.js : `API_URL=https://<service>.onrender.com`, et la même `Bff__Cle`.
7. Le front peut être hébergé ailleurs (Vercel, Render…) : seul son serveur appelle l’API, jamais le navigateur, donc aucun réglage CORS n’est nécessaire.

## Front sur plusieurs instances (Vercel)

**Compatible avec l’API actuelle, avec une réserve.** Vérifié le 30 décembre 2026 avec deux processus Next.js face à cette API ; aucun déploiement sur Vercel n’a été fait.

Le BFF garde les jetons dans un cookie chiffré et sérialise les rafraîchissements dans chaque processus. Sur Vercel, plusieurs instances répondent en même temps sans mémoire commune : deux d’entre elles peuvent présenter le même jeton de rafraîchissement, qui ne sert qu’une fois.

Ce que fait l’API (`ServiceAuthentification.RafraichirAsync`, `ReglesSession.MargeReutilisation`) quand un jeton déjà utilisé revient :
- **dans les 30 s** : 401 « Session expirée », sans nouveaux jetons et sans révoquer la session ;
- **après 30 s** : toute la session est révoquée (vol présumé).

Résultat des essais :
- **Rafraîchissements simultanés : la session survit** (8 essais sur 8). L’instance perdante ne touche pas au cookie et fait réessayer le navigateur une fois, avec le cookie de la gagnante.
- **Ancien jeton rejoué après 30 s sur une autre instance : session révoquée**, l’utilisateur se reconnecte. Cela arrive si la réponse qui portait le nouveau cookie s’est perdue.

Avec **une seule instance** du front (VPS, Render), aucun de ces cas ne se pose : c’est le choix le plus simple.

### Changements possibles côté API

Non faits. À décider au lot déploiement selon l’hébergement : utiles seulement si le BFF tourne sur plusieurs instances.

1. **Pendant la marge de 30 s, renvoyer une paire de jetons valide au lieu d’un 401.** Supprime le réessai du navigateur. En contrepartie, un jeton volé reste utilisable pendant ces 30 s.
2. **Après la marge, ne pas révoquer si le jeton de remplacement n’a jamais servi.** Couvre la réponse perdue. Sans changer l’API, un registre partagé entre les instances du front (Redis) donne le même résultat.

Côté front, `PROXYS_DE_CONFIANCE` règle la lecture de l’IP du navigateur (`X-Ip-Client`), utilisée ici pour le blocage de connexion et le journal. La valeur par défaut, 1, devrait convenir à Vercel ; à vérifier au déploiement.

## Rotation des secrets

- **Clé du BFF**, sans coupure :
  1. Côté API : `Bff__ClePrecedente` = clé actuelle, `Bff__Cle` = nouvelle clé. Redéployer l’API.
  2. Côté Next.js : la nouvelle clé. Redéployer le BFF.
  3. Côté API : vider `Bff__ClePrecedente`. Redéployer l’API.
- **Clé JWT** :
  - en changer invalide les jetons d’accès en cours, qui durent 15 min au plus. Le BFF rafraîchit alors la session, et les jetons de rafraîchissement, opaques et stockés en base, restent valables. L’utilisateur ne voit rien ;
  - pour couper aussi toutes les sessions, révoquer en base : `UPDATE utilisateurs SET generation_session = generation_session + 1;`.
- **Mot de passe PostgreSQL** : changer le mot de passe du rôle, puis `ConnectionStrings__CliniRdv`, puis redémarrer.

## Ce qui n’a pas encore été vérifié

Le `docker build` n’a pas pu être lancé sur la machine de développement du lot 1 : le compte n’avait pas accès au démon Docker. La publication en Release (`dotnet publish -c Release`), le refus de démarrer sans secret, la commande `sante` et la syntaxe du compose (`docker compose config`) ont été vérifiés. Premier déploiement : lancer `docker compose up --build` et lire les logs de `migrations`, puis de `api`.
