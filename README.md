# CliniRdv — API .NET

API de l’application de prise de rendez-vous de la **Clinique Les Palmiers – Cocody** : .NET 10, ASP.NET Core (Minimal API), EF Core 10 et PostgreSQL 16.

Seul le serveur Next.js du front (BFF, dépôt `clinirdv-web`) appelle cette API, jamais un navigateur. Le cahier des charges de l’API est dans le dépôt du front : [`docs/api/`](../../NextJS/clinirdv-web/docs/api/).

| Rôle | Ce qu’il fait |
|---|---|
| **Secrétaire** | Patients et rendez-vous de tous les médecins |
| **Médecin** | Son agenda et ses patients uniquement |
| **Admin** | Tout, plus les comptes, les médecins et le journal d’audit |

## État

Les cinq lots prévus sont livrés. Le front n’est pas encore branché : il tourne sur ses données de démonstration.

| Lot | Contenu |
|---|---|
| **1** | Socle et authentification : jetons à rotation, blocage après 5 échecs, mot de passe temporaire |
| **2** | Médecins (fiches, horaires) et comptes |
| **3** | Patients : recherche, dossier, historique, doublons possibles |
| **4** | Rendez-vous : prise, reprogrammation, arrivée, statut, annulation ; deux RDV ne peuvent pas se chevaucher, la base le garantit |
| **5** | Statistiques d’activité et lecture du journal d’audit |

Suite : [`docs/branchement-front.md`](docs/branchement-front.md) (ce que le front doit changer) et [`docs/finitions.md`](docs/finitions.md) (fonctions reportées, mode vitrine, SMS).

**Pour comprendre le code** : [`docs/apprendre.md`](docs/apprendre.md) explique les notions .NET du projet, situées dans le code et comparées à Django.

## Installation (développement)

Prérequis :
- SDK .NET 10 (version fixée par `global.json`) ;
- PostgreSQL 16 sur `localhost:5432`, avec un rôle `devapi` qui a le droit `CREATEDB`, et son mot de passe dans `~/.pgpass`. Pour créer le rôle sur une nouvelle machine, voir l’en-tête de [`scripts/postgres-local.sh`](scripts/postgres-local.sh).

```bash
scripts/postgres-local.sh                                # base « clinirdv » + user-secrets (chaîne, clé JWT, clé BFF)
dotnet tool restore                                      # dotnet-ef, version épinglée
dotnet run --project src/CliniRdv.Api -- migrer          # applique les migrations
Demo__Activer=true dotnet run --project src/CliniRdv.Api # http://localhost:5080, avec les comptes de démonstration
```

Aucun secret n’est versionné. En développement, ils sont dans les user-secrets (`dotnet user-secrets list --project src/CliniRdv.Api`) ; ailleurs, dans des variables d’environnement ([`docs/hebergement.md`](docs/hebergement.md)).

### Comptes de démonstration (`Demo__Activer=true`, jamais en Production)

Ce sont les mêmes comptes que ceux du front.

| Rôle | Nom | E-mail | Mot de passe |
|---|---|---|---|
| Secrétaire | Yapi Adjoua | `secretariat@lespalmiers.ci` | `Palmiers2026!` |
| Médecin | Dr N’Guessan Paul | `n.paul@lespalmiers.ci` | `Palmiers2026!` |
| Admin | Kouadio Serge | `s.kouadio@lespalmiers.ci` | `Palmiers2026!` |
| Médecin, mot de passe temporaire à changer | Dr Koné Mariam | `m.kone@lespalmiers.ci` | `Baobab-4827` (valable 24 h après le seed) |

Six autres comptes complètent la liste du front, dont deux désactivés. Le seed ne modifie jamais un compte existant.

## Commandes

| Commande | Effet |
|---|---|
| `dotnet run --project src/CliniRdv.Api` | Démarre l’API sur `http://localhost:5080`. |
| `dotnet run --project src/CliniRdv.Api -- migrer` | Applique les migrations en attente, puis s’arrête. Elles ne s’appliquent jamais toutes seules : à relancer après chaque mise à jour du code. |
| `Demo__Activer=true dotnet run --project src/CliniRdv.Api -- reinitialiser-demo` | Recale les 381 RDV de démonstration sur la semaine courante, s’ils n’y sont pas déjà, puis s’arrête. Ne touche pas aux RDV créés à la main. |
| `Demo__Activer=true dotnet run --project src/CliniRdv.Api -- reinitialiser-demo --forcer` | Pareil, même s’ils sont déjà sur la bonne semaine : les RDV de démo reviennent à leur état de départ. |

Le démarrage avec `Demo__Activer=true` fait déjà ce recalage. La commande sert à une démo qui reste allumée plusieurs semaines ; elle demande que l’API ait démarré une fois avec la démo.

## Routes

Toutes les routes, sauf `/sante*`, exigent l’en-tête `X-Cle-Bff` (clé partagée avec le BFF). Le BFF transmet aussi l’IP du navigateur dans `X-Ip-Client`. Un Médecin ne voit que sa fiche, ses RDV et ses patients.

| Domaine | Routes | Rôles |
|---|---|---|
| Santé | `GET /sante`, `GET /sante/bd` | sans clé ni jeton |
| Authentification | `POST /auth/connexion`, `/auth/rafraichissement`, `/auth/deconnexion` | sans jeton d’accès |
| | `GET /auth/compte`, `POST /auth/mot-de-passe` | tous |
| Médecins | `GET /medecins`, `/medecins/{id}`, `/medecins/{id}/creneaux` | tous |
| | `GET /medecins/{id}/a-reprogrammer` | Secrétaire, Admin |
| | `POST /medecins`, `PATCH /medecins/{id}` | Admin |
| Comptes | `GET /comptes`, `/comptes/{id}` ; `POST /comptes` ; `PATCH /comptes/{id}` ; `POST /comptes/{id}/reinitialisation` | Admin |
| Patients | `GET /patients`, `/patients/{id}`, `/patients/{id}/historique` | tous |
| | `POST /patients`, `PATCH /patients/{id}` | Secrétaire, Admin |
| Rendez-vous | `GET /rendez-vous`, `/rendez-vous/{id}` ; `POST /rendez-vous/{id}/statut`, `/annulation`, `/restauration` | tous |
| | `POST /rendez-vous` ; `PATCH /rendez-vous/{id}/creneau` ; `POST` et `DELETE /rendez-vous/{id}/arrivee` | Secrétaire, Admin |
| Statistiques | `GET /statistiques/activite` | Admin |
| Journal d’audit | `GET /audit`, `/audit/{id}` (lecture seule) | Admin |

Formes JSON et codes d’erreur de chaque route : [`docs/branchement-front.md`](docs/branchement-front.md).

Les erreurs sont toujours au format ProblemDetails (RFC 9457), avec les types et les messages attendus par le front.

## Vérifier

```bash
dotnet build      # zéro avertissement (avertissements traités comme erreurs)
dotnet test       # tests unitaires + tests d’intégration sur un vrai PostgreSQL
```

Les tests d’intégration créent une base jetable `clinirdv_tests_*` avec le rôle `devapi` (user-secret `Tests:Postgres`, ou variable `CLINIRDV_TESTS_PG`) et la suppriment à la fin. Sans configuration, ils démarrent PostgreSQL dans Docker avec Testcontainers.

## Architecture

```
navigateur ──> serveur Next.js (BFF) ──> API .NET ──> PostgreSQL
               cookie de session         jetons, règles, journal
```

La solution compte trois projets, plus les tests. Chacun ne connaît que ceux qu’il cite, et le compilateur y veille :

```
src/CliniRdv.Domaine/         entités et règles métier pures ; ne dépend de rien
src/CliniRdv.Infrastructure/  dépend du Domaine : EF Core et PostgreSQL, migrations, sécurité, un service par domaine, démo
src/CliniRdv.Api/             dépend des deux : endpoints HTTP, erreurs, contrôle d’accès, commandes
tests/CliniRdv.Tests/         règles testées sans base, routes testées sur un vrai PostgreSQL (xUnit v3)
scripts/                      préparation de l’environnement local
docs/                         apprendre.md, branchement-front.md, finitions.md, hebergement.md
```

Une requête suit toujours le même chemin : l’endpoint lit et vérifie la forme, le service applique les règles du Domaine et enregistre, puis l’endpoint traduit le résultat en réponse HTTP.

Déploiement (VPS avec docker compose, ou Render et Neon) : [`docs/hebergement.md`](docs/hebergement.md).

Conventions détaillées, règles de sécurité et contrat avec le BFF : [`CLAUDE.md`](CLAUDE.md).
