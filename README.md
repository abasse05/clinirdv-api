# CliniRdv — API .NET

API de l’application de prise de rendez-vous de la **Clinique Les Palmiers – Cocody** : .NET 10, ASP.NET Core (Minimal API), EF Core 10 et PostgreSQL 16.

Seul le serveur Next.js du front (BFF, dépôt `clinirdv-web`) appelle cette API, jamais un navigateur. Le cahier des charges de l’API est dans le dépôt du front : [`docs/api/`](../../NextJS/clinirdv-web/docs/api/).

| Rôle | Ce qu’il fait |
|---|---|
| **Secrétaire** | Patients et rendez-vous de tous les médecins |
| **Médecin** | Son agenda et ses patients uniquement |
| **Admin** | Tout, plus les comptes, les médecins et le journal d’audit |

État : **lot 1** livré (socle et authentification).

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

## Routes (lot 1)

Toutes les routes, sauf `/sante*`, exigent l’en-tête `X-Cle-Bff` (clé partagée avec le BFF). Le BFF transmet aussi l’IP du navigateur dans `X-Ip-Client`.

| Route | Rôle |
|---|---|
| `GET /sante` | Le processus répond (sans base, sans clé). |
| `GET /sante/bd` | PostgreSQL répond. |
| `POST /auth/connexion` | `{ email, motDePasse }` → utilisateur, jetons, `doitChangerMotDePasse`. |
| `POST /auth/rafraichissement` | `{ jetonRafraichissement }` → nouvelle paire de jetons (rotation). |
| `POST /auth/deconnexion` | `{ jetonRafraichissement }` → 204, la session est révoquée. |
| `GET /auth/compte` | Compte connecté (`Authorization: Bearer`). |
| `POST /auth/mot-de-passe` | `{ actuel?, nouveau }` → nouvelle paire de jetons ; les autres sessions sont révoquées. |

Les erreurs sont toujours au format ProblemDetails (RFC 9457), avec les types et les messages attendus par le front.

## Vérifier

```bash
dotnet build      # zéro avertissement (avertissements traités comme erreurs)
dotnet test       # tests unitaires + tests d’intégration sur un vrai PostgreSQL
```

Les tests d’intégration créent une base jetable `clinirdv_tests_*` avec le rôle `devapi` (user-secret `Tests:Postgres`, ou variable `CLINIRDV_TESTS_PG`) et la suppriment à la fin. Sans configuration, ils démarrent PostgreSQL dans Docker avec Testcontainers.

## Structure

```
src/CliniRdv.Domaine/         entités et règles métier pures
src/CliniRdv.Infrastructure/  EF Core + PostgreSQL, migrations, hachage, jetons, services, seed
src/CliniRdv.Api/             hôte ASP.NET Core : conventions HTTP, endpoints, commandes migrer et sante
tests/CliniRdv.Tests/         tests unitaires et d’intégration (xUnit v3)
scripts/                      préparation de l’environnement local
docs/hebergement.md           déploiement : VPS (docker compose), Render + Neon
docs/branchement-front.md     contrat avec le BFF : ce que le front devra changer au branchement
```

Conventions détaillées, règles de sécurité et contrat avec le BFF : [`CLAUDE.md`](CLAUDE.md).
