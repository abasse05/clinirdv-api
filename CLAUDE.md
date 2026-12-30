# CliniRdv API — consignes pour Claude

## Langue

Toujours répondre en français : plans, comptes rendus, questions, messages de commit et commentaires de code. Les identifiants, noms de fichiers et commandes restent tels quels.

Le propriétaire du dépôt monte en compétence sur .NET (il vient de React et de Django). Chaque compte rendu explique en quelques lignes les concepts .NET mis en œuvre : injection de dépendances, middleware, EF Core, migrations, options, etc.

## Projet

API .NET 10 de **CliniRdv**, l'application de rendez-vous de la **Clinique Les Palmiers – Cocody**. Rôles : Secrétaire, Médecin, Admin.

- Le front Next.js est dans `~/Documents/MyProjets/NextJS/clinirdv-web`. Son dossier **`docs/api/`** est le **cahier des charges de cette API**, et la source de vérité : règles par domaine, codes d'erreur, ProblemDetails, If-Match, journal d'audit, sécurité HTTP. On le lit avant toute fonctionnalité ; on ne le recopie pas ici.
  - Accès depuis ce dépôt : `../../NextJS/clinirdv-web/docs/api/regles-*.md`.
  - Pages : `regles-auth.md`, `regles-comptes.md`, `regles-rendez-vous.md` (dont le § 6 sur la convention If-Match / ETag), `regles-patients.md`, `regles-medecins.md`, `regles-audit.md`, `regles-statistiques.md`, `regles-securite-http.md`.
  - Types partagés : `lib/types.ts` du front (`TYPES_PROBLEME`, `RAISONS_REFUS`, formes JSON).
- **Modèle BFF** : l'API n'est appelée que par le serveur Next.js, jamais par un navigateur.
  - Pas de CORS, pas de cookie.
  - Les jetons voyagent dans le corps des réponses de connexion et de rafraîchissement.
- Lots livrés :
  - **lot 1** : socle et authentification ;
  - **lot 2** : médecins et comptes (Admin) ;
  - **lot 3** : patients (liste avec recherche et pagination, fiche, historique, création et modification avec doublons possibles) ;
  - **lot 4** : rendez-vous (liste, fiche, créneaux d'un médecin, prise, reprogrammation, arrivée, statut, annulation, restauration), anti double réservation par contraintes d'exclusion, RDV de démo recalés sur la semaine courante ;
  - **lot 5** : statistiques d'activité et lecture du journal d'audit (Admin). C'est le dernier lot : ce qui reste est dans `docs/finitions.md`, et le branchement du front dans `docs/branchement-front.md` (récapitulatif final).
- **Points d'extension des lots 2 et 3, branchés au lot 4** : `ISourceRendezVousMedecin` → `SourceRendezVousMedecinEf` (`Infrastructure/Medecins/`), `ISourceRendezVousPatient` → `SourceRendezVousPatientEf` (`Infrastructure/Patients/`), enregistrés dans `InjectionDependances`. Les tests des patients substituent encore une source en mémoire (`FabriquePatients`).
- **Identité du patient et du médecin dans un RDV** : jamais recopiée. Le RDV garde `patient_id` et `medecin_id`, et les lectures joignent le dossier et la fiche (`ServiceRendezVous.Lus`) : un changement de nom ou de téléphone suit sans changer la version du RDV.

## Architecture

```
CliniRdv.slnx
src/CliniRdv.Domaine/          entités et règles pures (aucune dépendance) : Comptes/, Medecins/, Patients/, RendezVous/,
                               Sessions/, Audit/, Regles/
src/CliniRdv.Infrastructure/   EF Core + Npgsql (Persistance/, Migrations/), Securite/ (hachage, JWT, jetons opaques),
                               Auth/, Medecins/, Comptes/, Patients/, RendezVous/, Statistiques/, Audit/ (services),
                               Demo/ (seed, RDV de démo embarqués et leur recalage), Maintenance/ (nettoyage horaire)
src/CliniRdv.Api/              hôte ASP.NET Core en Minimal API : Http/ (conventions communes, IfMatch), Auth/, Medecins/,
                               Comptes/, Patients/, RendezVous/, Statistiques/, Audit/, Sante/, Demarrage/ (commandes
                               migrer, reinitialiser-demo et sante), Program.cs (pipeline)
tests/CliniRdv.Tests/          xUnit v3 : Unitaires/ (règles), Integration/ (WebApplicationFactory + vrai PostgreSQL)
scripts/postgres-local.sh      base locale et user-secrets
docs/hebergement.md            VPS (docker compose), Render + Neon
docs/branchement-front.md      ce que le BFF devra changer au branchement (complété à chaque lot)
docs/finitions.md              fonctions du cahier des charges reportées (avec ce qu'il faut pour les livrer)
docs/apprendre.md              les notions .NET du projet, expliquées et situées dans le code (tenu à jour à chaque lot)
```

- **Domaine** : règles métier pures, testées unitairement, sans EF ni ASP.NET.
  - Portages des modules purs du front, avec **les mêmes messages et le même ordre** (`ReglesMotDePasse` ↔ `lib/mot-de-passe.ts`).
  - Une règle écrite dans un service ou un endpoint passe d'abord dans `Domaine/Regles/` pour y être testée.
- **Infrastructure** : cas d'usage dans des services (« scoped »), qui renvoient des **résultats typés** (records scellés). Aucune notion HTTP.
- **Api** : endpoints minces. Ils lisent la requête, en vérifient la forme, appellent le service, puis traduisent le résultat en réponse HTTP (`switch` sur le résultat).
- Mapping EF en **Fluent API** (`Persistance/Configurations.cs`) ; le Domaine ne porte aucun attribut EF.
  - Tables et colonnes en snake_case.
  - Énumérations stockées en texte.
  - Horodatages en `timestamptz`, en UTC.
  - Concurrence par `xmin` : propriété `uint Version` avec `IsRowVersion()`.
  - Un champ écrit hors de toute édition (la dernière connexion) vit hors de la ligne versionnée, sinon il périme les formulaires ouverts : `Utilisateur.Connexion`, type possédé dans `connexions_comptes`. Les repères de RDV d'un patient sont calculés à la lecture, jamais stockés.
  - Recherche des patients : colonnes normalisées en C# (`Patient.Recherche`, `CleIdentite`), écrites avec l'édition, et index GIN `pg_trgm`. Tri : collation ICU non déterministe `fr_base` sur `nom` et `prenoms`.
  - Numéro de dossier : identité `BY DEFAULT`, tiré par `nextval` avant l'insertion ; le seed fait `setval` après ses numéros fixes. Les tests redémarrent l'identité à 100 000.
  - RDV : deux contraintes d'exclusion (`btree_gist`, `tstzrange(debut, fin, '[)')`, par médecin et par patient, RDV non annulés), écrites en SQL dans la migration `Lot4RendezVous`. Avant d'écrire un créneau : transaction, `FOR SHARE` sur la fiche médecin (la modification de fiche prend `FOR UPDATE`), puis verrous consultatifs `pg_advisory_xact_lock` sur le médecin et le patient, dans l'ordre des clés (sinon interblocages 40P01). 23P01 et 40P01 → nouvelle tentative, qui relit et répond le 409 habituel.
  - Statistiques : agrégats en SQL (`GROUP BY`), dans une transaction *Repeatable Read* (un seul instantané, donc des sommes égales au total) ; seuls les jours et heures à zéro sont ajoutés en C# (`ReglesStatistiques`).
  - Journal : lu par `ServiceAudit`, sans aucune méthode d'écriture. Tri total `(date, numero)` décroissant, servi par deux index composés ; mesurer par `EXPLAIN` avant d'en ajouter un (`docs/apprendre.md` § 18.5).
  - Plage de jours : bornes `[JourClinique.Minuit(du), JourClinique.Minuit(au + 1 jour)[` sur la colonne brute. Un jour reçu de l'URL se lit par `JourClinique.EssayerLireJourCalculable` (années 1 et 9999 refusées, sinon débordement et 500).
  - Changement de statut à restaurer : table `changements_statut_rdv` (avec `version_apres`), jamais dans la ligne versionnée du RDV.

## Conventions

- **Nommage** : domaine en français (`Utilisateur`, `SessionConnexion`, `ReglesBlocage`), valeurs d'énumération sans accent (`Secretaire`, `Medecin`). Fichiers et classes en PascalCase, un concept par fichier.
- **Minimal API** :
  - routes groupées par domaine (`MapGroup("/auth")`), une classe `Endpoints<Domaine>` avec une méthode `Mapper<Domaine>()` ;
  - réponses avec `TypedResults` ;
  - erreurs uniquement par `Problemes` (`Api/Http/Problemes.cs`).
- **JSON** :
  - camelCase et énumérations en chaînes ;
  - instants en ISO 8601 UTC à la seconde (`2026-12-07T09:30:00Z`, `InstantUtcJsonConverter`) ;
  - jours en `AAAA-MM-JJ`.
- **Erreurs** : toujours en ProblemDetails, `application/problem+json; charset=utf-8`.
  - `type` vaut `about:blank` ou un `urn:clinirdv:probleme:*` de `TypesProbleme` (repris de `TYPES_PROBLEME`).
  - Extension `raison` pour les refus métier ; `errors.{champ}` pour la validation.
  - Le `detail` est une phrase française prête à afficher, **sans donnée patient**.
- **Ordre des contrôles** : celui du cahier des charges, à la lettre (par exemple 401/403 → 400 → 404 → 409 version → 409 état).
- **Ressources versionnées** : `If-Match: "<version>"` obligatoire sur les mutations, `ETag` sur les réponses. Version périmée → 409 `version-perimee` (convention : `regles-rendez-vous.md` § 6).
- **Horloge** : toujours `TimeProvider` injecté, jamais `DateTime.UtcNow` ni `DateTimeOffset.UtcNow` (les tests utilisent `FakeTimeProvider`).
- **Journalisation** : délégués `[LoggerMessage]` (source generator), imposés par les analyseurs.
- **Options** : une classe `Options<Nom>` par section, liée par `Bind`, validée au démarrage (`ValidateDataAnnotations` / `IValidateOptions` + `ValidateOnStart`).
- **Paquets** : versions épinglées **uniquement** dans `Directory.Packages.props` (gestion centrale, épinglage transitif). Aucune version dans un `.csproj`.
- Avertissements traités comme erreurs (`Directory.Build.props`, analyseurs `latest-recommended`). Ne pas les faire taire sans raison écrite dans `.editorconfig`.

## Commandes

```bash
scripts/postgres-local.sh                              # une fois : base locale + user-secrets (devapi, ~/.pgpass)
dotnet tool restore                                    # dotnet-ef 10.0.16 (manifeste .config/dotnet-tools.json)
dotnet build                                           # zéro avertissement attendu
dotnet test                                            # unitaires + intégration (Microsoft.Testing.Platform)
dotnet run --project src/CliniRdv.Api -- migrer        # applique les migrations puis s'arrête
dotnet run --project src/CliniRdv.Api                  # http://localhost:5080
Demo__Activer=true dotnet run --project src/CliniRdv.Api   # avec les données de démonstration (RDV recalés au démarrage)
Demo__Activer=true dotnet run --project src/CliniRdv.Api -- reinitialiser-demo [--forcer]   # recale les RDV de démo
dotnet tool run dotnet-ef migrations add <Nom> \
  --project src/CliniRdv.Infrastructure --startup-project src/CliniRdv.Api --output-dir Persistance/Migrations
docker compose up -d --build                           # VPS (voir docs/hebergement.md)
```

- Les migrations ne s'appliquent **jamais** implicitement : commande `migrer` (service `migrations` du compose, pré-déploiement sur Render), ou `Migrations__AuDemarrage=true` en secours.
- Ne jamais modifier une migration déjà appliquée ailleurs qu'en local : en créer une nouvelle.

## Configuration (100 % par variables d'environnement hors développement)

| Variable | Rôle |
|---|---|
| `ConnectionStrings__CliniRdv` | Chaîne Npgsql. En local, sans mot de passe : `~/.pgpass`. |
| `Jwt__CleSignature` | Clé HMAC en base64, 32 octets au moins (`openssl rand -base64 48`). |
| `Jwt__Emetteur`, `Jwt__Audience` | `clinirdv-api` / `clinirdv-bff` par défaut. |
| `Bff__Cle`, `Bff__ClePrecedente` | Clé partagée avec le BFF (en-tête `X-Cle-Bff`) ; la précédente, pendant une rotation. |
| `LimiteIp__Requetes`, `LimiteIp__FenetreSecondes` | Limite de la connexion par IP (30 / 300 s par défaut). |
| `Demo__Activer` | `true` : crée les données de démonstration et recale les RDV de démo sur la semaine courante. **Refusé au démarrage en Production** (démo hébergée : `ASPNETCORE_ENVIRONMENT=Demo`). Seul critère de `reinitialiser-demo`. |
| `Migrations__AuDemarrage` | `true` : migre au démarrage (secours). |
| `Maintenance__Activer` | Nettoyage horaire des sessions et compteurs (vrai par défaut). |

En développement, les secrets vivent dans les **user-secrets** (`dotnet user-secrets list --project src/CliniRdv.Api`). Jamais dans `appsettings*.json`, jamais dans un fichier versionné.

## Sécurité (non négociable)

- **Aucun secret versionné** : ni chaîne avec mot de passe, ni clé, ni `.env`.
- **Jamais de mot de passe, d'empreinte ni de jeton** dans une réponse de lecture, un log, une URL ou le journal d'audit. Aucune donnée patient dans les logs ni dans un `detail` d'erreur : les identifiants techniques (GUID) suffisent.
- **Clé du BFF** sur toute route sauf `/sante*`, vérifiée avant le routage, en temps constant (`ProtectionBff`).
  - L'IP du navigateur arrive dans `X-Ip-Client`, crue seulement après la clé (`IpClient`).
- **En-têtes** sur toutes les réponses (`EnTetesSecurite`) : `nosniff`, `no-store`, CSP `default-src 'none'; frame-ancestors 'none'`, `Referrer-Policy: no-referrer`, HSTS hors développement.
  - Pas de `Server` (Kestrel).
  - **Jamais de `UseCors`**, jamais de `Set-Cookie`, jamais de page HTML ni de Swagger en production.
- **Authentification** (`regles-auth.md`) :
  - mots de passe hachés par `PasswordHasher` (PBKDF2-HMAC-SHA512, 210 000 itérations) ;
  - 401 de connexion unique et générique, hachage calculé même pour un compte inconnu ;
  - blocage par couple (IP, e-mail) : 5 échecs en 15 min bloquent 15 min, 429 + `Retry-After` ;
  - limite par IP (RateLimiter).
- **Session** :
  - jeton d'accès de 15 min ;
  - jeton de rafraîchissement opaque, stocké en empreinte SHA-256, à usage unique (rotation), qui expire après 30 min d'inactivité ;
  - plafond de 8 h après la connexion ;
  - une réutilisation après 30 s de marge révoque la session.
- **Révocation immédiate** : chaque requête authentifiée relit en base la session (ouverte, non expirée), la génération du compte (`GenerationSession`) et l'état du compte (actif).
  - Toute action qui doit couper les sessions (désactivation, réinitialisation, changement de rôle, changement de son propre mot de passe) appelle `Utilisateur.RevoquerSessions()`.
- **Mot de passe temporaire** : tant qu'il n'est pas changé, toute route répond 403 `mot-de-passe-a-changer` (politique d'autorisation par défaut), sauf celles qui déclarent `Politiques.MotDePasseAChangerPermis`.
- **Journal d'audit** en ajout seul : aucune route ni aucun code qui modifie ou supprime une `EntreeAudit`.
- **Comptes jamais supprimés**, seulement désactivés.

## Contrat avec le BFF (à brancher côté front, `lib/server/relais-api.ts` et `lib/server/session.ts`)

Détail complet des formes et des points à brancher, complété à chaque lot : [`docs/branchement-front.md`](docs/branchement-front.md).

- Le BFF envoie toujours `X-Cle-Bff` et `X-Ip-Client` (IP du navigateur).
- Connexion, rafraîchissement et changement de mot de passe renvoient `{ utilisateur: { id, nomComplet, role }, jetons: { jetonAcces, jetonAccesExpireLe, jetonRafraichissement, jetonRafraichissementExpireLe }, doitChangerMotDePasse }`.
  - **`POST /auth/mot-de-passe` répond 200 avec de nouveaux jetons**, et non 204 : la session courante change de génération. Le BFF répond ensuite 204 au navigateur.
- `POST /auth/deconnexion { jetonRafraichissement }` : 204 toujours.
- `GET /auth/compte` : 403 tant que le mot de passe est à changer. Le BFF relit l'état par le rafraîchissement.
- Deux rafraîchissements parallèles avec le même jeton : le second reçoit 401 (sans révoquer la session). Le BFF doit garder la paire du premier.

## Méthode de travail

- **Toujours proposer un plan avant de coder.**
- N'arrêter que les processus que tu as lancés toi-même, par leur PID (jamais `pkill -f`, `killall` ou équivalent).
- Toute règle métier arrive avec ses tests unitaires (bornes exactes, priorité entre deux refus), et toute route avec ses tests d'intégration (`WebApplicationFactory` + vrai PostgreSQL, comptes et IP uniques par test).
- Avant de déclarer une tâche terminée : `dotnet build` (zéro avertissement), `dotnet test`, puis lancement local et `curl` des routes touchées (en-têtes compris : `curl -i`).
- Les commits se font directement sur main, un commit par lot (ou par correctif séparé), et seulement après accord sur le lot. **Ne jamais pousser** : c'est le propriétaire du dépôt qui fait le `git push`.
