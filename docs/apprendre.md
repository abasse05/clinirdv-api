# Apprendre .NET avec CliniRdv

Ce document reprend les notions .NET utilisées dans l'API, lot par lot. Pour chacune : ce que c'est, l'équivalent Django quand il existe, puis l'endroit du code où la voir. Les numéros de ligne ont été relus au lot 5. Ils peuvent glisser de quelques lignes ensuite : cherchez alors le nom cité.

Notions introduites par lot :

- **lot 1** : §§ 1 à 4, 6 et 7, 8.1, 9, 10.1 et 10.2, 11 et 12 ;
- **lot 2** : § 5, § 8.2, § 10.3, et les compléments signalés « (lot 2) » ;
- **lot 3** : § 16 (recherche, pagination, index, séquence, point d'extension) ;
- **lot 4** : § 17 (contrainte d'exclusion et types range, transactions et verrous, machine à états, remplacement d'une implémentation, démo vivante) ;
- **lot 5** : § 18 (agrégats et `GROUP BY`, projections, instantané d'une transaction, OFFSET ou curseur, `EXPLAIN`, horloge de test réglable).

---

## 1. La solution et ses projets

Une **solution** (`CliniRdv.slnx`) regroupe plusieurs **projets** (`.csproj`). Chaque projet produit une DLL, et ses références sont déclarées explicitement. Le compilateur garantit donc que le Domaine ne voit ni EF Core ni ASP.NET : il ne les référence pas.

- **Django** : un projet et plusieurs *apps* qui peuvent toutes s'importer entre elles. Ici, la séparation est contrôlée par le compilateur, et pas seulement par convention.
- **Dans le code** :
  - `src/CliniRdv.Domaine/` : aucune dépendance ;
  - `src/CliniRdv.Infrastructure/` : référence le Domaine ;
  - `src/CliniRdv.Api/` : référence les deux.
- **Gestion centrale des paquets** : les versions sont écrites une seule fois, dans [Directory.Packages.props:7](../Directory.Packages.props#L7) (`ManagePackageVersionsCentrally`). Les `.csproj` ne citent que le nom du paquet. C'est un `requirements.txt` épinglé, partagé par tous les projets.
- **Avertissements bloquants** : [Directory.Build.props:8](../Directory.Build.props#L8) (`TreatWarningsAsErrors`). Les analyseurs Roslyn (CA1859, CA1861…) font échouer le build. Ils jouent le rôle de `ruff` ou `flake8`, mais intégrés au compilateur.

## 2. L'hôte et `Program.cs`

`Program.cs` est le point d'entrée. Il fait trois choses dans l'ordre :

1. créer un *builder* ;
2. enregistrer les services (DI) ;
3. construire l'application, puis décrire le pipeline de middlewares et les routes.

C'est l'équivalent de `settings.py`, `urls.py` et `wsgi.py` réunis, mais écrits en code.

- **Dans le code** : [Program.cs:16](../src/CliniRdv.Api/Program.cs#L16) (builder), [:27-29](../src/CliniRdv.Api/Program.cs#L27-L29) (services), [:31](../src/CliniRdv.Api/Program.cs#L31) (`Build`), [:42-50](../src/CliniRdv.Api/Program.cs#L42-L50) (pipeline), [:52-59](../src/CliniRdv.Api/Program.cs#L52-L59) (routes).
- **Commandes** : `migrer` et `sante` sont lues dans `args` ([Program.cs:14](../src/CliniRdv.Api/Program.cs#L14), [:34](../src/CliniRdv.Api/Program.cs#L34)) avec un *list pattern* C# (`args is ["migrer", ..]`). C'est l'équivalent de `manage.py migrate`, sans framework de commandes : [Demarrage/Commandes.cs:22](../src/CliniRdv.Api/Demarrage/Commandes.cs#L22).
- **`public partial class Program`** ([Program.cs:65](../src/CliniRdv.Api/Program.cs#L65)) rend la classe générée visible par les tests (§ 12).

## 3. Configuration et Options

ASP.NET lit la configuration depuis plusieurs sources empilées, et la dernière l'emporte :

1. `appsettings.json` ;
2. `appsettings.{Environnement}.json` ;
3. les *user-secrets*, en développement ;
4. les variables d'environnement.

Le double tiret bas sert de séparateur : `Jwt__CleSignature` correspond à la clé `Jwt:CleSignature`.

- **Django** : `settings.py` plus `os.environ` ou `django-environ`. Les *user-secrets* jouent le rôle d'un `.env` rangé hors du dépôt (`~/.microsoft/usersecrets/<UserSecretsId>/`, identifiant dans [CliniRdv.Api.csproj:4](../src/CliniRdv.Api/CliniRdv.Api.csproj#L4)).
- **Pattern Options** : une classe typée par section, liée par `Bind`, puis validée.
  - `ValidateDataAnnotations()` : attributs `[Required]`, `[Range]`…
  - `IValidateOptions<T>` : validation en code, par exemple pour vérifier qu'une clé base64 fait au moins 32 octets.
  - `ValidateOnStart()` : l'application **refuse de démarrer** si la configuration est fausse, au lieu d'échouer à la première requête.
- **Dans le code** :
  - [InjectionDependances.cs:22](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L22) (`OptionsBaseDeDonnees`) et [:36-38](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L36-L38) (`Bind` et validation) ;
  - [Securite/OptionsJwt.cs:9](../src/CliniRdv.Infrastructure/Securite/OptionsJwt.cs#L9) et le validateur [:24](../src/CliniRdv.Infrastructure/Securite/OptionsJwt.cs#L24) ;
  - utilisation : on injecte `IOptions<OptionsJwt>`, comme dans [Securite/EmetteurJetons.cs:25](../src/CliniRdv.Infrastructure/Securite/EmetteurJetons.cs#L25).

## 4. Injection de dépendances (DI) et durées de vie

Une classe déclare ce dont elle a besoin dans son constructeur. Le conteneur fournit les instances. Personne n'écrit `new ServiceMedecins(...)` : on *enregistre* le type, puis on le *reçoit* en paramètre.

| Durée de vie | Une instance par… | Exemples dans le projet |
|---|---|---|
| `Singleton` | application | `TimeProvider`, `HacheurMotDePasse` (coûteux à créer, sans état par requête) |
| `Scoped` | requête HTTP | `CliniRdvDbContext`, `ServiceMedecins`, `ServiceComptes` |
| `Transient` | demande | (non utilisé) |

- **Django** : pas de conteneur ; on importe un module ou une fonction. Le plus proche d'un *scoped* est l'objet `request`, ou une connexion de base par requête.
- **Règle à retenir** : un singleton ne doit jamais garder une référence à un service *scoped*, car il garderait le `DbContext` d'une requête terminée. Un service d'arrière-plan crée donc son propre *scope* ([Maintenance/NettoyageSessions.cs:23](../src/CliniRdv.Infrastructure/Maintenance/NettoyageSessions.cs#L23), `IServiceScopeFactory`).
- **Dans le code** :
  - enregistrements dans [InjectionDependances.cs:48-69](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L48-L69) ;
  - `TryAdd…` (ligne [48](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L48)) : n'enregistre que si rien n'a été enregistré avant. Une autre couche peut ainsi fournir sa propre implémentation sans doublon. Les tests, eux, retirent l'horloge système puis enregistrent la leur (`RemoveAll` + `AddSingleton`, voir § 15) ;
  - **constructeurs primaires** (C# 12) : `public sealed class SeedDemo(CliniRdvDbContext db, HacheurMotDePasse hacheur, …)` ([Demo/SeedDemo.cs:28](../src/CliniRdv.Infrastructure/Demo/SeedDemo.cs#L28)). Les paramètres sont les dépendances ;
  - **paramètres d'endpoint** : un service enregistré peut apparaître directement dans la signature d'un handler. Exemple : `ServiceMedecins service, TimeProvider horloge` dans [Medecins/EndpointsMedecins.cs:72](../src/CliniRdv.Api/Medecins/EndpointsMedecins.cs#L72).
- **Interface comme point d'extension (lot 2)** : [Medecins/ISourceRendezVousMedecin.cs:21](../src/CliniRdv.Infrastructure/Medecins/ISourceRendezVousMedecin.cs#L21). On enregistre aujourd'hui `AucunRendezVous`. Au lot Rendez-vous, on changera **une ligne** d'enregistrement, sans toucher au service des médecins.

## 5. Services d'arrière-plan (`BackgroundService`)

Une classe qui hérite de `BackgroundService` tourne pendant toute la vie de l'application. Ici, le nettoyage horaire des sessions expirées en est un : `PeriodicTimer` réglé sur l'horloge injectée, puis `ExecuteDeleteAsync`, qui exécute un `DELETE … WHERE` sans charger les lignes.

- **Django** : une tâche Celery *beat* ou un *cron* qui lance une commande `manage.py`. Ici, pas de processus séparé.
- **Dans le code** : [Maintenance/NettoyageSessions.cs:22](../src/CliniRdv.Infrastructure/Maintenance/NettoyageSessions.cs#L22), [:31](../src/CliniRdv.Infrastructure/Maintenance/NettoyageSessions.cs#L31), [:58](../src/CliniRdv.Infrastructure/Maintenance/NettoyageSessions.cs#L58) ; enregistrement par `AddHostedService` dans [InjectionDependances.cs:69](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L69).

## 6. Middlewares : le pipeline HTTP

Chaque requête traverse les middlewares **dans l'ordre où ils sont déclarés**, et la réponse repart en sens inverse. Un middleware peut répondre lui-même et court-circuiter la suite : `ProtectionBff` répond 401 sans clé, et la requête n'atteint jamais le routage.

- **Django** : exactement la liste `MIDDLEWARE` de `settings.py`, dans le même esprit : l'ordre compte.
- **Dans le code** : [Program.cs:42-50](../src/CliniRdv.Api/Program.cs#L42-L50). Chaque ligne y est commentée.
- **Écrire un middleware** : une classe qui reçoit `RequestDelegate suivant` et expose `InvokeAsync(HttpContext)`. Exemples :
  - [Http/EnTetesSecurite.cs:8](../src/CliniRdv.Api/Http/EnTetesSecurite.cs#L8) : en-têtes posés sur toutes les réponses ;
  - [Http/ProtectionBff.cs:48](../src/CliniRdv.Api/Http/ProtectionBff.cs#L48) : clé partagée comparée en temps constant (`CryptographicOperations.FixedTimeEquals`, [:66](../src/CliniRdv.Api/Http/ProtectionBff.cs#L66)).
- **Gestion des exceptions** : `UseExceptionHandler`, plus un `IExceptionHandler` qui transforme toute exception en ProblemDetails 500, sans pile d'appels dans la réponse ([Http/GestionnaireExceptions.cs:9](../src/CliniRdv.Api/Http/GestionnaireExceptions.cs#L9)).
- **Limitation de débit** (`RateLimiter`) : une politique nommée, partitionnée par IP, posée sur la seule route de connexion ([Http/ConventionsHttp.cs:81-98](../src/CliniRdv.Api/Http/ConventionsHttp.cs#L81-L98) et [Auth/EndpointsAuth.cs:19](../src/CliniRdv.Api/Auth/EndpointsAuth.cs#L19), `RequireRateLimiting`). Côté Django, c'est `django-ratelimit`.

## 7. Minimal API, `TypedResults` et ProblemDetails

Pas de contrôleurs : chaque route est une méthode (statique ici), branchée par `MapGet`, `MapPost` ou `MapPatch`. `MapGroup("/medecins")` donne un préfixe commun et des règles communes, par exemple l'autorisation.

- **Django** : `urls.py` et une vue fonction (`def liste(request)`). `MapGroup` ressemble à un `include()` qui porterait aussi des décorateurs communs.
- **Dans le code** :
  - [Medecins/EndpointsMedecins.cs:21](../src/CliniRdv.Api/Medecins/EndpointsMedecins.cs#L21) (groupe) ;
  - [Comptes/EndpointsComptes.cs:21](../src/CliniRdv.Api/Comptes/EndpointsComptes.cs#L21) (groupe entier réservé à l'Admin).
- **`TypedResults`** : `TypedResults.Ok(...)`, `TypedResults.Created(url, corps)` ([EndpointsMedecins.cs:65](../src/CliniRdv.Api/Medecins/EndpointsMedecins.cs#L65)). Le type de retour (`Ok<T>`, `Created<T>`) est connu à la compilation. L'analyseur CA1859 réclame d'ailleurs ce type précis plutôt que `IResult` dans les helpers privés.
- **ProblemDetails** : le format standard d'erreur HTTP (RFC 9457). Toutes les erreurs passent par `Problemes` ([Http/Problemes.cs:80](../src/CliniRdv.Api/Http/Problemes.cs#L80) pour la saisie invalide, avec `errors.{champ}`). La personnalisation globale se trouve dans [Http/ConventionsHttp.cs:58](../src/CliniRdv.Api/Http/ConventionsHttp.cs#L58).
- **JSON** : camelCase et énumérations en chaînes, réglés une seule fois ([Http/ConventionsHttp.cs:51](../src/CliniRdv.Api/Http/ConventionsHttp.cs#L51)). Les instants passent par un convertisseur maison ([Http/InstantUtcJsonConverter.cs:11](../src/CliniRdv.Api/Http/InstantUtcJsonConverter.cs#L11)). C'est l'équivalent des `Serializer` de DRF, en plus centralisé.
- **Lecture manuelle du corps (lot 2)** : le cahier des charges exige des messages précis par champ. Le corps est donc lu comme `JsonElement` ([Http/CorpsJson.cs:21](../src/CliniRdv.Api/Http/CorpsJson.cs#L21)) plutôt que désérialisé automatiquement, puis validé par les règles du Domaine.

## 8. Authentification et autorisation

### 8.1 JWT et révocation (lot 1)

- `AddAuthentication().AddJwtBearer()` ([Auth/AuthentificationJwt.cs:49](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L49)) vérifie la signature, l'émetteur, l'audience et l'expiration du jeton (`TokenValidationParameters`, [:58](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L58)).
- Un JWT valide ne suffit pas : l'événement `OnTokenValidated` ([:79](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L79), [:109](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L109)) relit en base la session, la génération et l'état du compte ([Auth/ServiceAuthentification.cs:156](../src/CliniRdv.Infrastructure/Auth/ServiceAuthentification.cs#L156)). Incrémenter `GenerationSession` ([Domaine/Comptes/Utilisateur.cs:68](../src/CliniRdv.Domaine/Comptes/Utilisateur.cs#L68)) coupe donc toutes les sessions du compte **immédiatement**.
- Mots de passe : `PasswordHasher` d'ASP.NET Identity, utilisé seul, en PBKDF2-SHA512 avec 210 000 itérations ([Securite/HacheurMotDePasse.cs:25](../src/CliniRdv.Infrastructure/Securite/HacheurMotDePasse.cs#L25)). C'est le même principe que `django.contrib.auth.hashers`.
- Jeton de rafraîchissement : chaîne aléatoire stockée en empreinte SHA-256 ([Securite/JetonOpaque.cs:27](../src/CliniRdv.Infrastructure/Securite/JetonOpaque.cs#L27)).
- **Django** : DRF + `simplejwt`, avec une *blacklist*. La relecture en base à chaque requête remplace ici la liste noire.

### 8.2 Politiques et handlers (lots 1 et 2)

Une **politique** est un ensemble d'exigences nommé. On l'attache à une route par `RequireAuthorization("nom")`.

- **Politique par défaut stricte** ([AuthentificationJwt.cs:84](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L84), [:93](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L93)) : authentifié **et** mot de passe changé. Cette seconde exigence est un `AuthorizationHandler` maison ([:32](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L32)).
- **Lot 2** : `Politiques.Admin` et `SecretaireOuAdmin` partent de la politique stricte, puis ajoutent `RequireRole` ([:90](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L90)). Un `RequireRole` seul ferait perdre l'exigence « mot de passe changé ».
- **Forme des 401 et 403** : `IAuthorizationMiddlewareResultHandler` ([:147](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L147)) écrit les ProblemDetails exacts du cahier des charges (`mot-de-passe-a-changer`, etc.).
- **L'acteur courant (lot 2)** : `ActeurHttp.EssayerLire` ([:129](../src/CliniRdv.Api/Auth/AuthentificationJwt.cs#L129)) extrait l'id, le rôle et l'IP des *claims*. Les services reçoivent un `Acteur` et ignorent tout de HTTP.
- **Django** : `permission_classes` de DRF (`IsAdminUser`, une permission personnalisée). Le handler est une classe `BasePermission`, et le *result handler* revient à personnaliser `permission_denied`.

## 9. L'horloge injectée (`TimeProvider`)

On ne lit jamais `DateTime.UtcNow` : on demande `TimeProvider` et on appelle `horloge.GetUtcNow()` ([Medecins/ServiceMedecins.cs:62](../src/CliniRdv.Infrastructure/Medecins/ServiceMedecins.cs#L62)). En production, c'est `TimeProvider.System` ([InjectionDependances.cs:48](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L48)). En test, `FakeTimeProvider` permet d'avancer le temps à la demande ([tests/…/FabriqueApi.cs:21](../tests/CliniRdv.Tests/Integration/FabriqueApi.cs#L21), `Horloge.Advance(...)` dans [SessionTests.cs:53](../tests/CliniRdv.Tests/Integration/SessionTests.cs#L53)).

- **Django** : `freezegun` ou `time-machine`, qui remplacent l'horloge globale. Ici, rien n'est modifié en douce : l'horloge est une dépendance comme une autre.

## 10. EF Core et PostgreSQL

### 10.1 DbContext, Fluent API et conventions (lot 1)

- **`DbContext`** : l'unité de travail. Il suit les entités chargées, puis `SaveChangesAsync` écrit tous les changements dans une transaction ([Persistance/CliniRdvDbContext.cs:14](../src/CliniRdv.Infrastructure/Persistance/CliniRdvDbContext.cs#L14)). Il est *scoped* : un par requête.
- **Fluent API** : le mapping est décrit à part, dans des `IEntityTypeConfiguration<T>` ([Persistance/Configurations.cs:49](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L49)). Les classes du Domaine restent des objets C# ordinaires, sans attributs. **Django** : c'est l'inverse, le modèle *est* la table (`models.Model`, `Meta`).
- **Conventions** : snake_case par `UseSnakeCaseNamingConvention` ([InjectionDependances.cs:78](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L78)), énumérations stockées en texte (`ConfigureConventions`, [CliniRdvDbContext.cs:27](../src/CliniRdv.Infrastructure/Persistance/CliniRdvDbContext.cs#L27)). Les `DateTimeOffset` deviennent des `timestamptz` par défaut avec Npgsql, qui exige qu'ils soient en UTC.
- **Requêtes LINQ** : `db.Medecins.AsNoTracking().Where(filtre).Select(...)` ([ServiceMedecins.cs:24](../src/CliniRdv.Infrastructure/Medecins/ServiceMedecins.cs#L24)) est traduit en SQL. `AsNoTracking` ressemble à un `.values()` de Django : lecture seule, sans suivi.
  - Piège rencontré au lot 2 : un `Where` placé **après** une projection vers un objet C# ne se traduit plus en SQL. Le filtre est donc passé avant le `Select`.

### 10.2 Migrations (lot 1)

`dotnet ef migrations add <Nom>` compare le modèle au *snapshot* et génère une classe C# avec `Up` et `Down` ([Migrations/20261221202851_Lot2MedecinsComptes.cs:12](../src/CliniRdv.Infrastructure/Persistance/Migrations/20261221202851_Lot2MedecinsComptes.cs#L12)). L'outil a besoin de construire le contexte hors application : c'est le rôle de [Persistance/FabriqueDesignTime.cs:11](../src/CliniRdv.Infrastructure/Persistance/FabriqueDesignTime.cs#L11).

- **Django** : `makemigrations` et `migrate`, presque à l'identique. Le snapshot joue le rôle de l'état reconstruit à partir des migrations Django.
- **Différence importante** : ici, on ne migre **jamais** implicitement au démarrage. On passe par la commande `migrer` ([Commandes.cs:22](../src/CliniRdv.Api/Demarrage/Commandes.cs#L22)).

### 10.3 Nouveautés du lot 2

- **Collection complexe en jsonb** : `b.ComplexCollection(m => m.Horaires, c => c.ToJson())` ([Configurations.cs:61](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L61)). Les plages horaires (`PlageHoraire`, un `record`, [Domaine/Medecins/PlageHoraire.cs:8](../src/CliniRdv.Domaine/Medecins/PlageHoraire.cs#L8)) sont rangées dans une colonne `jsonb` de la ligne du médecin, sans table séparée. **Django** : un `JSONField`, mais typé.
  - Le journal d'audit utilise l'ancienne forme, `OwnsMany(...).ToJson()` ([Configurations.cs:172](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L172)).
- **Type possédé rangé dans sa propre table** : `b.OwnsOne(u => u.Connexion, c => c.ToTable("connexions_comptes"))`, avec `b.Navigation(u => u.Connexion).IsRequired()` ([Configurations.cs:37](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L37)). `ConnexionCompte` ([Domaine/Comptes/ConnexionCompte.cs](../src/CliniRdv.Domaine/Comptes/ConnexionCompte.cs)) n'a pas d'identité propre : EF le charge **automatiquement** avec l'utilisateur (jointure, sans `Include`) et crée sa ligne en même temps que le compte. Modifier `DerniereConnexion` ne produit qu'un `UPDATE connexions_comptes` : la ligne `utilisateurs`, et donc sa version, ne bouge pas.
  - `Utilisateur.DerniereConnexion` reste un raccourci (`get => Connexion.DerniereLe`), ignoré par EF (`b.Ignore`) : le reste du code n'a pas changé.
  - Écarté : l'*entity splitting* (`SplitToTable`), qui répartit les colonnes d'**une** entité sur deux tables. Avec la convention snake_case, EF y redirigeait la clé étrangère des sessions vers la nouvelle table et réutilisait le nom `pk_utilisateurs`.
  - La migration [20261223015714_ConnexionsComptesSeparees](../src/CliniRdv.Infrastructure/Persistance/Migrations/20261223015714_ConnexionsComptesSeparees.cs) a été retouchée à la main (`migrationBuilder.Sql`) pour recopier les dates avant de supprimer l'ancienne colonne : l'outil, lui, aurait perdu les données (il le signale par « may result in the loss of data »).
  - **Django** : un `OneToOneField` vers un modèle `ConnexionCompte`, avec `select_related` à chaque lecture. EF fait la jointure tout seul.
- **Clé étrangère sans propriété de navigation** : `HasOne<Medecin>().WithMany().HasForeignKey(u => u.MedecinId).OnDelete(Restrict)` ([Configurations.cs:29](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L29)), complétée par un index unique : une fiche a au plus un compte. **Django** : `OneToOneField(null=True, on_delete=PROTECT)`.
- **Violations d'unicité** : deux requêtes simultanées peuvent passer la vérification « e-mail libre ? ». C'est l'index unique qui tranche. On attrape l'erreur PostgreSQL 23505, on regarde le nom de l'index, et on la traduit en 409 ([Persistance/ErreursPostgres.cs:16](../src/CliniRdv.Infrastructure/Persistance/ErreursPostgres.cs#L16) ; utilisation dans [Comptes/ServiceComptes.cs:75](../src/CliniRdv.Infrastructure/Comptes/ServiceComptes.cs#L75) avec un filtre d'exception `catch … when (…)`). **Django** : `except IntegrityError`.
- **Transaction explicite et verrou consultatif** : pour garantir « toujours au moins un Admin actif », même si deux Admins se désactivent l'un l'autre au même instant ([ServiceComptes.cs:96-97](../src/CliniRdv.Infrastructure/Comptes/ServiceComptes.cs#L96-L97)) :
  - `BeginTransactionAsync` ouvre une transaction ;
  - `SELECT pg_advisory_xact_lock(clé)` y prend un verrou PostgreSQL nommé, libéré au `COMMIT` ;
  - les modifications de comptes passent donc une par une.
  - `ExecuteSqlAsync($"…{clé}")` paramètre automatiquement la valeur interpolée : pas d'injection SQL possible. **Django** : `transaction.atomic()` et `cursor.execute("SELECT pg_advisory_xact_lock(%s)", [clé])`.

## 11. Concurrence optimiste : `xmin`, ETag et If-Match (lot 2)

Le problème : deux personnes ouvrent la même fiche, et la seconde à enregistrer écrase la première sans le savoir.

1. **`xmin`** : PostgreSQL tient pour chaque ligne une colonne système qui change à chaque écriture. En EF, `uint Version` avec `IsRowVersion()` ([Configurations.cs:32](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L32), [:62](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L62)) en fait un **jeton de concurrence**. Tout `UPDATE` porte alors `WHERE xmin = <valeur lue>`.
2. **ETag** : la lecture renvoie cette version dans l'en-tête `ETag: "1234"` ([Http/IfMatch.cs](../src/CliniRdv.Api/Http/IfMatch.cs), `PoserEtag`, appelé dans [EndpointsMedecins.cs:64](../src/CliniRdv.Api/Medecins/EndpointsMedecins.cs#L64)).
3. **If-Match** : la modification doit renvoyer `If-Match: "1234"` ([IfMatch.cs:20](../src/CliniRdv.Api/Http/IfMatch.cs#L20) ; lecture dans [EndpointsMedecins.cs:76](../src/CliniRdv.Api/Medecins/EndpointsMedecins.cs#L76)).
4. Le service compare la version reçue à celle lue ([ServiceMedecins.cs:83](../src/CliniRdv.Infrastructure/Medecins/ServiceMedecins.cs#L83)). Si une écriture se glisse entre la lecture et l'enregistrement, PostgreSQL ne met aucune ligne à jour et EF lève `DbUpdateConcurrencyException` ([:104](../src/CliniRdv.Infrastructure/Medecins/ServiceMedecins.cs#L104)). Dans les deux cas : 409 `version-perimee`.

- **Django** : rien d'intégré. On utilise `django-concurrency`, ou un champ `version` avec `filter(version=v).update(...)` et le test du nombre de lignes modifiées.
- **Effet de bord à connaître** : *toute* écriture dans la ligne change `xmin`, même celle d'un champ que personne n'édite. C'est pourquoi la date de dernière connexion vit dans une autre table (§ 10.3, type possédé) : sinon, chaque connexion périmerait le formulaire qu'un Admin a ouvert sur ce compte. Le test `Une_connexion_ne_change_pas_la_version_du_compte` ([Integration/ComptesTests.cs](../tests/CliniRdv.Tests/Integration/ComptesTests.cs)) le prouve.

## 12. Résultats typés : records scellés et `switch`

Les services ne renvoient ni exception ni code HTTP. Ils renvoient un **résultat typé** : un `abstract record` avec un `sealed record` par cas possible ([Medecins/Resultats.cs:30](../src/CliniRdv.Infrastructure/Medecins/Resultats.cs#L30) ; au lot 1 : [Auth/Resultats.cs:18](../src/CliniRdv.Infrastructure/Auth/Resultats.cs#L18)). L'endpoint traduit chaque cas par un `switch` d'expression ([EndpointsMedecins.cs:84](../src/CliniRdv.Api/Medecins/EndpointsMedecins.cs#L84)) :

```csharp
return await service.ModifierAsync(...) switch
{
    ResultatModificationMedecin.Enregistree e => ...200 + ETag,
    ResultatModificationMedecin.Introuvable => Problemes.Introuvable(...),
    ResultatModificationMedecin.VersionPerimee => Problemes.VersionPerimee(),
    ...
};
```

- **Pourquoi** : tous les cas sont visibles dans la signature, et le service se teste sans HTTP. C'est une *union discriminée*, comme en TypeScript (`type R = { kind: "ok" } | { kind: "introuvable" }`).
- **Django** : on lèverait `Http404` ou `ValidationError` depuis la vue, ou on renverrait un tuple.
- **`record`** : une classe dont l'égalité porte sur les valeurs, immuable par défaut. C'est un `@dataclass(frozen=True)`.

## 13. Le Domaine : des règles pures

Les règles métier (`Domaine/Regles/`) sont des fonctions statiques sans base, sans HTTP et sans horloge : « aujourd'hui » est un paramètre. Elles sont portées depuis le front avec les mêmes messages et dans le même ordre.

- **Exemples** :
  - validation des horaires : [Regles/ReglesHoraires.cs:45](../src/CliniRdv.Domaine/Regles/ReglesHoraires.cs#L45) ;
  - protections des comptes (soi-même, dernier Admin) : [Regles/ReglesComptes.cs:127](../src/CliniRdv.Domaine/Regles/ReglesComptes.cs#L127).
- **`[GeneratedRegex]`** : l'expression régulière est compilée en C# au build par un *source generator*, ce qui exige une classe `partial` ([Regles/Noms.cs:8](../src/CliniRdv.Domaine/Regles/Noms.cs#L8), [:34](../src/CliniRdv.Domaine/Regles/Noms.cs#L34) ; aussi [Http/IfMatch.cs:40](../src/CliniRdv.Api/Http/IfMatch.cs#L40)). C'est un `re.compile` fait à la compilation.
- **Tri à la française** : `StringComparer.Create(fr-FR)` ([Noms.cs:11](../src/CliniRdv.Domaine/Regles/Noms.cs#L11)) range « Ébrié » avec les E. C'est l'équivalent de `localeCompare("fr")` côté front.

## 14. Journalisation : `[LoggerMessage]`

Au lieu de `logger.LogWarning($"…{x}")`, on déclare une méthode `partial` avec l'attribut `[LoggerMessage]`, et un *source generator* écrit le code ([Demo/SeedDemo.cs:154](../src/CliniRdv.Infrastructure/Demo/SeedDemo.cs#L154)). Ce code ne formate pas le message si le niveau est désactivé, et les valeurs restent des champs structurés (`{Crees}`) au lieu d'être noyées dans le texte. Les analyseurs l'imposent.

- **Django** : `logging.getLogger(__name__).warning("… %s", x)`, sans génération de code.

## 15. Tests : xUnit v3 et `WebApplicationFactory`

- **Unitaires** : `[Fact]` pour un cas, `[Theory]` + `[InlineData]` pour un même test sur plusieurs entrées ([Unitaires/ReglesHorairesTests.cs:27](../tests/CliniRdv.Tests/Unitaires/ReglesHorairesTests.cs#L27)). C'est `pytest.mark.parametrize`.
- **Intégration** : `WebApplicationFactory<Program>` démarre la vraie application **en mémoire**, sans port réseau, et fournit un `HttpClient` ([Integration/FabriqueApi.cs:16](../tests/CliniRdv.Tests/Integration/FabriqueApi.cs#L16)). C'est le `django.test.Client`, mais avec tout le pipeline (middlewares, authentification, sérialisation).
  - `UseSetting` injecte la configuration de test ([FabriqueApi.cs:34-36](../tests/CliniRdv.Tests/Integration/FabriqueApi.cs#L34-L36)) ;
  - `ConfigureTestServices` remplace des services après `Program.cs`, ici l'horloge ([:42](../tests/CliniRdv.Tests/Integration/FabriqueApi.cs#L42)).
- **Fixtures**, l'équivalent des fixtures pytest avec leur *scope* :
  - **d'assembly** : une base PostgreSQL créée et migrée une seule fois pour toute la suite ([BaseDeDonneesTests.cs:11](../tests/CliniRdv.Tests/Integration/BaseDeDonneesTests.cs#L11), `IAsyncLifetime` à la ligne [23](../tests/CliniRdv.Tests/Integration/BaseDeDonneesTests.cs#L23), migration à la ligne [68](../tests/CliniRdv.Tests/Integration/BaseDeDonneesTests.cs#L68)). C'est `scope="session"` ;
  - **de classe** : une application par classe de tests (`IClassFixture<FabriqueMedecins>`, [MedecinsTests.cs:10](../tests/CliniRdv.Tests/Integration/MedecinsTests.cs#L10), et la fabrique dédiée à la ligne [282](../tests/CliniRdv.Tests/Integration/MedecinsTests.cs#L282)). C'est `scope="class"`.
- **Isolation sans transaction annulée** : la base est partagée et les classes tournent en parallèle. Chaque test crée donc ses propres comptes, IP et noms uniques (`ComptesDeTest`, `MedecinsDeTest`). Django fait l'inverse, avec une transaction annulée à la fin de chaque `TestCase`.

## 16. Lot 3 : recherche, pagination et index (patients)

### 16.1 Recherche insensible aux accents : une colonne normalisée

La règle du front est « chaque mot tapé doit **commencer** un mot du nom ou des prénoms, sans accent, majuscule ni apostrophe ». PostgreSQL ne sait pas retirer les accents comme `normalize("NFD")` en JavaScript : l'extension `unaccent` existe, mais elle ne traite ni les apostrophes ni les traits d'union comme le front.

On calcule donc la forme normalisée **en C#**, avec la fonction déjà portée du front, et on la stocke :

- `Patient.Appliquer` remplit `Recherche` (« kouassi aya », précédé d'une espace) et `CleIdentite` à chaque édition ([Domaine/Patients/Patient.cs:56-66](../src/CliniRdv.Domaine/Patients/Patient.cs#L56-L66), [ReglesPatients.cs:219-223](../src/CliniRdv.Domaine/Regles/ReglesPatients.cs#L219-L223)). Ces deux colonnes sont écrites **dans la même requête** que l'édition : elles ne périment aucun formulaire, contrairement à la dernière connexion du § 11.
- La recherche tapée est analysée par une règle pure : vide, chiffres, ou mots ([ReglesPatients.cs:238](../src/CliniRdv.Domaine/Regles/ReglesPatients.cs#L238)).
- Chaque mot devient un `LIKE '% kou%'`, et l'espace de tête fait de « début de chaîne » un « début de mot » ([Patients/ServicePatients.cs:83-96](../src/CliniRdv.Infrastructure/Patients/ServicePatients.cs#L83-L96)). `EF.Functions.Like` produit exactement ce `LIKE` en SQL.
- **Échappement** : un « % » ou un « _ » tapés sont des jokers en SQL. `EchapperLike` les précède d'un `\` ([:104](../src/CliniRdv.Infrastructure/Patients/ServicePatients.cs#L104)), sinon « k_u » trouverait « kou ».
- La valeur tapée part en **paramètre** (`@p0`), jamais collée dans le SQL : pas d'injection possible.
- **Django** : `Patient.objects.filter(recherche__contains=" kou")` produit le même `LIKE`. `unaccent` existe aussi en lookup (`nom__unaccent__icontains`), avec la même limite sur les apostrophes.
- **À retenir** : si la règle de normalisation change un jour, il faudra recalculer les colonnes existantes par une migration de données.

### 16.2 Index : B-tree, GIN trigramme

- **pg_trgm** découpe un texte en trigrammes (« kou », « oua »…). Un index **GIN** sur ces trigrammes accélère `LIKE '%…%'`, qu'un index B-tree ne sait pas servir. Il est déclaré par `HasPostgresExtension("pg_trgm")` ([CliniRdvDbContext.cs:29](../src/CliniRdv.Infrastructure/Persistance/CliniRdvDbContext.cs#L29)), puis `HasMethod("gin").HasOperators("gin_trgm_ops")` sur `recherche` et sur `telephone` ([Configurations.cs:99-102](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L99-L102)).
  - La recherche par chiffres devient `telephone LIKE '+225%0708%'` : la suite doit se trouver après l'indicatif, et l'index trigramme sert aussi ([ServicePatients.cs:91](../src/CliniRdv.Infrastructure/Patients/ServicePatients.cs#L91)).
  - **Django** : `GinIndex(fields=["recherche"], opclasses=["gin_trgm_ops"], name=…)` dans `Meta.indexes`, et `TrigramExtension()` dans une migration.
- **B-tree** pour les égalités et le tri :
  - `telephone` et `cle_identite` pour les doublons possibles (`WHERE telephone = … OR cle_identite = …`) ;
  - `(nom, prenoms, numero)` pour la page triée ([Configurations.cs:95](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L95)) ;
  - `cree_le` pour « nouveaux ce mois-ci ».
- **Piège rencontré** : deux index sur la même colonne (`telephone`, en GIN et en B-tree) exigent chacun un **nom dans le modèle** (`HasIndex(p => p.Telephone, "nom")`). Il faut aussi `HasDatabaseName`, sinon la convention snake_case recalcule le nom en base et les deux index se confondent ([Configurations.cs:97-104](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L97-L104)).
- **Vérifier qu'un index sert** : `EXPLAIN SELECT …`. Sur une petite table, PostgreSQL préfère un parcours complet ; `SET enable_seqscan = off` montre qu'il *sait* utiliser l'index (`Bitmap Index Scan on ix_patients_recherche_trgm`).

### 16.3 Ordre français : collation ICU non déterministe

Le front trie avec `Intl.Collator("fr", { sensitivity: "base" })` : « eba » < « Ébène » < « Ezan », et « AKA » = « Aka » (on départage alors par prénoms, puis par numéro).

- Côté PostgreSQL, la même règle passe par une **collation ICU** « niveau 1 » (`fr-u-ks-level1`), déclarée par `HasCollation(…, deterministic: false)` ([CliniRdvDbContext.cs:31](../src/CliniRdv.Infrastructure/Persistance/CliniRdvDbContext.cs#L31)) et posée sur les colonnes par `UseCollation("fr_base")` ([Configurations.cs:82-83](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L82-L83)).
- *Non déterministe* veut dire que deux chaînes différentes peuvent être **égales** : `'Aka' = 'AKA'` est vrai sur ces colonnes. C'est voulu pour le tri. En contrepartie, `LIKE` y est interdit avant PostgreSQL 18 : la recherche passe donc par la colonne `recherche`, qui a la collation par défaut.
- En C#, le comparateur équivalent est `Noms.FrancaisBase` (`CompareOptions.IgnoreCase | IgnoreNonSpace`, [Noms.cs:17](../src/CliniRdv.Domaine/Regles/Noms.cs#L17)). Il sert à trier les doublons en mémoire.
- **Django** : `models.CharField(db_collation="fr_base")`, et la collation se crée par `CreateCollation("fr_base", provider="icu", locale="fr-u-ks-level1", deterministic=False)` dans une migration.

### 16.4 Pagination : `Skip` / `Take` et `CountAsync`

- La page est lue par `OrderBy(...).ThenBy(...).Skip((page - 1) * taille).Take(taille)`, ce qui donne `ORDER BY … OFFSET … LIMIT …` ([ServicePatients.cs:59-62](../src/CliniRdv.Infrastructure/Patients/ServicePatients.cs#L59-L62)). Seule la page est chargée en mémoire.
- Les totaux sont des `COUNT(*)` séparés (`CountAsync`, [:54-58](../src/CliniRdv.Infrastructure/Patients/ServicePatients.cs#L54-L58)) : `totalDossiers` sur tout le périmètre, `total` sur la recherche.
- Le même `IQueryable` se **compose** par étapes : on ajoute des `Where` tant que rien n'est exécuté. La requête ne part qu'au `ToListAsync` ou au `CountAsync`, comme un QuerySet Django paresseux.
- `ids.Contains(p.Id)` sur une liste C# devient `id = ANY(@ids)` ([:47](../src/CliniRdv.Infrastructure/Patients/ServicePatients.cs#L47)), l'équivalent de `id__in=ids`.
- **Django** : `Paginator(qs, 20).page(n)` fait la même chose (`count()`, puis `qs[début:fin]`).
- Paramètres de l'URL : lus à la main et validés par une expression régulière, pour reproduire les messages du BFF ([EndpointsPatients.cs:46](../src/CliniRdv.Api/Patients/EndpointsPatients.cs#L46), [:165](../src/CliniRdv.Api/Patients/EndpointsPatients.cs#L165)).

### 16.5 Numéros de dossier : identité PostgreSQL et `setval`

- `UseIdentityByDefaultColumn()` ([Configurations.cs:80](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L80)) crée `numero integer GENERATED BY DEFAULT AS IDENTITY`. Contrairement à `ALWAYS`, une valeur explicite est acceptée : le seed garde ainsi les numéros du front (P-00412).
- **Numéro tiré avant l'insertion** : le libellé du journal (« · n° P-00713 ») est écrit dans la même transaction que le dossier. Le service lit donc `nextval(...)` d'abord, par `SqlQuery<int>` ([ServicePatients.cs:224-227](../src/CliniRdv.Infrastructure/Patients/ServicePatients.cs#L224-L227)). La colonne doit s'appeler `Value`, convention d'EF pour les requêtes scalaires.
- **`setval`** : après des insertions explicites, la séquence ne bouge pas. Sans correction, la prochaine création tirerait 1, 2, 3… jusqu'à heurter P-00087. Le seed la replace sur le plus grand numéro ([Demo/SeedDemo.cs:230-232](../src/CliniRdv.Infrastructure/Demo/SeedDemo.cs#L230-L232)). `ExecuteSqlAsync($"…")` paramètre les valeurs interpolées.
- Dans les tests, la base partagée redémarre l'identité à 100 000 ([BaseDeDonneesTests.cs:72](../tests/CliniRdv.Tests/Integration/BaseDeDonneesTests.cs#L72)), pour qu'un dossier de test ne prenne jamais un numéro du seed.
- **Django** : `AutoField` utilise aussi une séquence. Après un `loaddata`, on lance `manage.py sqlsequencereset`, qui fait le même `setval`.

### 16.6 Point d'extension et faux en test

- `ISourceRendezVousPatient` ([Patients/ISourceRendezVousPatient.cs:36](../src/CliniRdv.Infrastructure/Patients/ISourceRendezVousPatient.cs#L36)) isole ce qui dépend des RDV : le périmètre du médecin, les repères et l'historique.
  - Au lot 3, `AucunRendezVousPatient` renvoyait des listes vides ; il était enregistré par `TryAddScoped`.
  - Au lot 4, une implémentation EF Core a pris sa place, sans toucher au service ni aux règles (§ 17.4).
- Les tests remplacent la source par `SourceRendezVousDeTest`, une liste en mémoire ([Integration/PatientsDeTest.cs:19](../tests/CliniRdv.Tests/Integration/PatientsDeTest.cs#L19)) : `RemoveAll` puis `AddSingleton` dans `ConfigureTestServices` ([:50](../tests/CliniRdv.Tests/Integration/PatientsDeTest.cs#L50)). Le périmètre du médecin et les repères sont ainsi déjà testés de bout en bout.
- **Django** : on ferait la même chose avec `mock.patch` sur une fonction de service, ou en injectant une classe par les settings.

### 16.7 Lire un corps JSON champ par champ

- Un `PATCH` ne contient que les champs modifiés, et `{ "adresse": null }` (effacer l'adresse) n'est pas `{}` (ne rien changer). La liaison automatique vers un type C# ne fait pas cette différence.
- L'endpoint lit donc le corps comme un `JsonElement` et note, pour chaque champ présent, s'il vaut une chaîne, `null` ou un autre type ([EndpointsPatients.cs:174](../src/CliniRdv.Api/Patients/EndpointsPatients.cs#L174)). Le résultat est un `ValeurSaisie`, un `readonly record struct` (une petite valeur copiée, sans allocation, [ReglesPatients.cs:12](../src/CliniRdv.Domaine/Regles/ReglesPatients.cs#L12)).
- La règle pure reproduit ensuite `"nom" in corps` du front.
- **Django REST Framework** : `serializer.initial_data` et `partial=True`.
- Énumération au format du front : les motifs de doublon s'écrivent « telephone » en minuscules. Le convertisseur global écrirait « Telephone » : la projection JSON écrit donc la chaîne elle-même ([Patients/Contrats.cs:85](../src/CliniRdv.Api/Patients/Contrats.cs#L85)).

## 17. Lot 4 : rendez-vous

### 17.1 Anti double réservation : contrainte d'exclusion et types range

Le contrôle « ce créneau est-il libre ? » est fait en C# avant l'écriture ([ServiceRendezVous.cs](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs), `ControlerCreneauAsync`). Mais deux requêtes simultanées peuvent le passer toutes les deux, puis écrire chacune leur RDV. Seule la base peut le garantir.

- **Type range** : `tstzrange(debut, fin, '[)')` est un intervalle d'instants, borne de début incluse, borne de fin exclue. Avec `[)`, un RDV 10h00-10h30 et un RDV 10h30-11h00 ne se chevauchent pas : c'est la règle « bout à bout » du front. L'opérateur `&&` teste le chevauchement de deux intervalles.
- **Contrainte d'exclusion** : la généralisation d'une contrainte d'unicité. `UNIQUE` interdit deux lignes dont les valeurs sont **égales** ; `EXCLUDE` interdit deux lignes pour lesquelles **tous** les opérateurs donnés sont vrais ([Migrations/20261228234355_Lot4RendezVous.cs:115](../src/CliniRdv.Infrastructure/Persistance/Migrations/20261228234355_Lot4RendezVous.cs#L115)) :

  ```sql
  EXCLUDE USING gist (medecin_id WITH =, tstzrange(debut, fin, '[)') WITH &&) WHERE (statut <> 'Annule')
  ```

  Autrement dit : pas deux RDV du même médecin dont les créneaux se chevauchent, parmi les RDV non annulés. La même existe pour le patient ([:120](../src/CliniRdv.Infrastructure/Persistance/Migrations/20261228234355_Lot4RendezVous.cs#L120)).
- **GiST et `btree_gist`** : la contrainte s'appuie sur un index GiST, qui sait indexer des intervalles mais pas l'égalité d'un `uuid`. L'extension `btree_gist` lui apprend l'égalité sur les types ordinaires. Elle est déclarée dans le modèle ([CliniRdvDbContext.cs:35](../src/CliniRdv.Infrastructure/Persistance/CliniRdvDbContext.cs#L35)), donc créée par la migration.
- **SQL à la main** : EF Core ne sait pas modéliser une contrainte d'exclusion. La migration générée a été complétée par `migrationBuilder.Sql(...)`, et son `Down` la supprime. Les noms sont des constantes ([Configurations.cs:184](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L184)).
- **Violation** : PostgreSQL répond SQLSTATE `23P01` avec le nom de la contrainte. `ErreursPostgres` la reconnaît ([ErreursPostgres.cs:20](../src/CliniRdv.Infrastructure/Persistance/ErreursPostgres.cs#L20)), et le service recommence sur une transaction neuve ; le contrôle voit alors l'autre RDV et répond le 409 habituel.
- **Preuves** : `La_contrainte_d_exclusion_refuse_un_chevauchement_ecrit_directement` ([RendezVousTests.cs:333](../tests/CliniRdv.Tests/Integration/RendezVousTests.cs#L333)) et `Deux_transactions_simultanees_sans_controle_ni_verrou_la_base_n_en_garde_qu_une` ([:352](../tests/CliniRdv.Tests/Integration/RendezVousTests.cs#L352)) : la seconde insertion **attend** que la première soit validée, puis échoue.
- **Django** : c'est natif, dans `django.contrib.postgres` : `ExclusionConstraint(expressions=[("medecin", RangeOperators.EQUAL), (TsTzRange("debut", "fin", RangeBoundary()), RangeOperators.OVERLAPS)], condition=~Q(statut="Annule"))`, plus `BtreeGistExtension()` dans une migration.

### 17.2 Transactions, niveau d'isolation et verrous

- **Transaction explicite** : `await using var transaction = await db.Database.BeginTransactionAsync(ct)` ([ServiceRendezVous.cs:114](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs#L114)). Tout ce qui suit (lectures, `SaveChangesAsync`, journal) part dans la même transaction, validée par `CommitAsync`. Si la méthode sort sans `CommitAsync` (refus, exception), le `await using` appelle `DisposeAsync`, qui **annule**. Sans transaction explicite, chaque `SaveChangesAsync` est déjà atomique à lui seul.
  - **Django** : `with transaction.atomic():`, qui valide à la sortie normale et annule sur exception.
- **Niveau d'isolation** : on reste au niveau par défaut de PostgreSQL, *Read Committed*. Chaque requête voit ce qui était validé à son début : c'est pour cela qu'une nouvelle tentative, sur une transaction neuve, voit le RDV que l'autre requête vient de valider. *Serializable* aurait détecté plus de conflits, mais au prix d'erreurs `40001` à rejouer partout ; des verrous ciblés suffisent ici.
- **Verrous de ligne** :
  - la prise et la reprogrammation font `SELECT 1 FROM medecins WHERE id = … FOR SHARE` ([ServiceRendezVous.cs:255](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs#L255)) ;
  - la modification d'une fiche fait `FOR UPDATE` ([ServiceMedecins.cs:86](../src/CliniRdv.Infrastructure/Medecins/ServiceMedecins.cs#L86)).

  Plusieurs prises peuvent tenir le verrou partagé ensemble ; une modification de la fiche attend qu'elles aient fini, et inversement. Ainsi un RDV pris pendant un changement d'horaires n'échappe pas au contrôle « RDV à reprogrammer ».
  - Un verrou de ligne **n'écrit pas** la ligne : la version (`xmin`) de la fiche ne change pas, et aucun formulaire de fiche ouvert n'est périmé. Test : `Prise_et_reprogrammation_ne_changent_pas_la_version_de_la_fiche_medecin` ([RendezVousTests.cs:382](../tests/CliniRdv.Tests/Integration/RendezVousTests.cs#L382)).
  - **Django** : `select_for_update()` (pour `FOR UPDATE`, et `no_key=True` pour `FOR NO KEY UPDATE`). `FOR SHARE` n'a pas d'équivalent dans l'ORM : il faut du SQL brut, comme ici.
- **Verrous consultatifs** (*advisory locks*) : `pg_advisory_xact_lock(clé)` prend un verrou sur un **nombre** choisi par l'application, relâché à la fin de la transaction ([ServiceRendezVous.cs:263](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs#L263)). On en prend un par médecin et un par patient, toujours dans l'ordre croissant des clés.
  - **Pourquoi** : découvert par le test de six prises simultanées pour le même patient. Pendant le contrôle d'une contrainte d'exclusion, deux insertions qui se chevauchent attendent chacune la ligne, pas encore validée, de l'autre. PostgreSQL détecte ce cycle (*deadlock*, SQLSTATE `40P01`) au bout d'une seconde et abandonne l'une des deux, parfois en boucle quand elles sont nombreuses. Un index unique évite ce cycle (seule la seconde insertion attend la première) ; une contrainte d’exclusion contrôle les deux lignes déjà insérées, d’où cette limite connue.
  - Avec les verrous consultatifs, deux écritures sur le même médecin ou le même patient passent l'une après l'autre : la seconde voit le RDV validé de la première et répond un 409 propre. L'ordre fixe des clés empêche tout cycle entre ces verrous.
  - La contrainte reste la **garantie finale** (écritures directes, restauration d'une annulation, recalage de la démo), et `40P01` est traité comme `23P01` : une nouvelle tentative ([ErreursPostgres.cs:31](../src/CliniRdv.Infrastructure/Persistance/ErreursPostgres.cs#L31)).
  - **Django** : rien dans l'ORM ; du SQL brut (`cursor.execute("SELECT pg_advisory_xact_lock(%s)", [cle])`) ou le paquet `django-pglocks`.
- **Boucle de tentatives** : `for (var tentative = 1; ; tentative++)` avec `catch … when (…)` ([ServiceRendezVous.cs:111](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs#L111), [:149](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs#L149)). Le filtre `when` choisit les exceptions à rattraper **sans** dérouler la pile pour les autres. `ChangeTracker.Clear()` oublie les entités de la tentative ratée, pour repartir propre.

### 17.3 Machine à états du RDV

Un RDV naît `Planifie`. Il en sort par `Honore`, `Absent` ou `Annule`, et n'y revient que par la restauration, dans les 5 minutes, par l'auteur du changement.

- **Qui décide** : les règles pures de [Regles/ReglesRdv.cs](../src/CliniRdv.Domaine/Regles/ReglesRdv.cs) (schéma en tête de fichier). Chaque transition a sa fonction de garde, qui renvoie la première règle qui refuse, ou `null` : `RefusStatut` ([:31](../src/CliniRdv.Domaine/Regles/ReglesRdv.cs#L31)), `RefusAnnulation` ([:43](../src/CliniRdv.Domaine/Regles/ReglesRdv.cs#L43)), `RefusArrivee` ([:56](../src/CliniRdv.Domaine/Regles/ReglesRdv.cs#L56)), `RefusRestauration` ([:71](../src/CliniRdv.Domaine/Regles/ReglesRdv.cs#L71)).
- **Qui applique** : les méthodes de l'entité, une fois la transition permise : `Terminer` ([Domaine/RendezVous/Rdv.cs:72](../src/CliniRdv.Domaine/RendezVous/Rdv.cs#L72)), qui refuse tout autre statut que Honoré et Absent, `Annuler` ([:79](../src/CliniRdv.Domaine/RendezVous/Rdv.cs#L79)) et `Restaurer` ([:88](../src/CliniRdv.Domaine/RendezVous/Rdv.cs#L88)). Le service enchaîne : charger → 404 → 403 → version → garde → appliquer → journaliser → enregistrer.
- **Mémoire de la restauration** : l'état d'avant vit dans `changements_statut_rdv` ([Domaine/RendezVous/ChangementStatutRdv.cs](../src/CliniRdv.Domaine/RendezVous/ChangementStatutRdv.cs)), avec `VersionApres`, la version du RDV juste après le changement ([:26](../src/CliniRdv.Domaine/RendezVous/ChangementStatutRdv.cs#L26)). Si le RDV a changé depuis, les versions diffèrent et la restauration est refusée (`aucun-changement`).
  - Pourquoi une autre table : `VersionApres` est le `xmin` obtenu par l'`UPDATE`. L'écrire dans la même ligne déclencherait un second `UPDATE`, donc un nouveau `xmin` : la valeur serait fausse aussitôt écrite. C'est la convention « rien d'écrit hors édition dans la ligne versionnée » (§ 11).
  - `EnregistrerAsync` ([ServiceRendezVous.cs:409](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs#L409)) fait donc deux `SaveChangesAsync` dans **une** transaction : le premier met à jour le RDV, et EF relit le nouveau `xmin` (`RETURNING xmin`) ; le second écrit le changement avec cette valeur ([:423](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs#L423)). L'ancien est supprimé par `ExecuteDeleteAsync` ([:424](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs#L424)), un `DELETE … WHERE` envoyé tel quel, sans charger les lignes (le `QuerySet.delete()` de Django).
- **Identité suivie sans recopie** : le RDV ne garde que `patient_id` et `medecin_id`, et les lectures joignent le dossier et la fiche (`Lus`, [ServiceRendezVous.cs:454](../src/CliniRdv.Infrastructure/RendezVous/ServiceRendezVous.cs#L454)). Une projection LINQ avec `join` devient un `INNER JOIN` ; l'entité `Rdv` projetée reste suivie par EF, donc modifiable. Test : `L_identite_du_patient_suit_le_dossier_sans_changer_la_version_du_rdv` ([RendezVousTests.cs:875](../tests/CliniRdv.Tests/Integration/RendezVousTests.cs#L875)).
- **Django** : `django-fsm`, avec `@transition(field=statut, source="Planifie", target="Honore", conditions=[a_commence])`. Ici, gardes et transitions sont séparées pour que les gardes, pures, se testent sans base.

### 17.4 Remplacer une implémentation par l'injection de dépendances

Aux lots 2 et 3, `ServiceMedecins` et `ServicePatients` demandaient une **interface** (`ISourceRendezVousMedecin`, `ISourceRendezVousPatient`), branchée sur des implémentations vides. Au lot 4, seule la ligne d'enregistrement change ([InjectionDependances.cs:66-67](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L66-L67)) :

```csharp
services.AddScoped<ISourceRendezVousMedecin, SourceRendezVousMedecinEf>();
services.AddScoped<ISourceRendezVousPatient, SourceRendezVousPatientEf>();
```

- Les services, leurs règles et leurs tests n'ont pas changé : le conteneur leur donne désormais [SourceRendezVousMedecinEf](../src/CliniRdv.Infrastructure/Medecins/ISourceRendezVousMedecin.cs#L27) et [SourceRendezVousPatientEf](../src/CliniRdv.Infrastructure/Patients/ISourceRendezVousPatient.cs#L39), qui lisent la table `rendez_vous`.
- **`AddScoped`** : une instance par requête HTTP, comme le `DbContext` dont elles dépendent. Avant, c'était `TryAddScoped` : « enregistre, sauf si quelqu'un l'a déjà fait ». Les implémentations vides ont été supprimées.
- **Le dernier enregistrement gagne** : pour une interface résolue seule, le conteneur prend le dernier `Add`. Les tests des patients font encore `RemoveAll` puis `AddSingleton` d'une source en mémoire ([Integration/PatientsDeTest.cs:50](../tests/CliniRdv.Tests/Integration/PatientsDeTest.cs#L50)) : `ConfigureTestServices` passe après `Program.cs`, donc leur faux remplace la vraie source. C'est pourquoi les tests du lot 3 passent sans changement, et que d'autres tests (lot 4) exercent la vraie source.
- **Django** : l'équivalent est un backend choisi par les settings (`EMAIL_BACKEND = "…"`, chargé par `import_string`) ; on passe de `locmem` à `smtp` sans toucher au code qui envoie.

### 17.5 La démo vivante : commande, ressource embarquée, horloge de test

- **Commande** : `dotnet run --project src/CliniRdv.Api -- reinitialiser-demo [--forcer]`. `Program.cs` filtre les arguments par un *list pattern* C# : `args is ["reinitialiser-demo", .. var options]` ([Program.cs:37](../src/CliniRdv.Api/Program.cs#L37)), avant de démarrer le serveur. C'est une *management command* de Django (`manage.py reinitialiser_demo`). Au démarrage, le même recalage s'exécute si `Demo__Activer=true` ([Demarrage/Commandes.cs:51](../src/CliniRdv.Api/Demarrage/Commandes.cs#L51)) ; une erreur y est journalisée sans empêcher le démarrage.
- **Ressource embarquée** : les 381 RDV du front sont exportés dans `Demo/rendez-vous-demo.json`, compilé **dans** la DLL (`EmbeddedResource`, [CliniRdv.Infrastructure.csproj:17](../src/CliniRdv.Infrastructure/CliniRdv.Infrastructure.csproj#L17)) et relu par `GetManifestResourceStream` ([ReinitialisationDemo.cs:191](../src/CliniRdv.Infrastructure/Demo/ReinitialisationDemo.cs#L191)). Aucun fichier à copier à côté de l'exécutable, dans l'image Docker comme ailleurs. Django : une *fixture* JSON, mais lue sur disque.
- **Décalage par semaines entières** : une règle pure ([Regles/ReglesDemo.cs:29](../src/CliniRdv.Domaine/Regles/ReglesDemo.cs#L29)) calcule le décalage entre le lundi de la semaine courante et le lundi 7 décembre 2026 ; une autre remet les statuts en accord avec l'heure ([:33](../src/CliniRdv.Domaine/Regles/ReglesDemo.cs#L33)). Seuls les RDV aux identifiants de démo sont supprimés puis recréés ([ReinitialisationDemo.cs:114-115](../src/CliniRdv.Infrastructure/Demo/ReinitialisationDemo.cs#L114-L115)), et un RDV de démo est sauté si un RDV d'utilisateur tient son créneau ([:128](../src/CliniRdv.Infrastructure/Demo/ReinitialisationDemo.cs#L128)).
- **Tester le temps qui passe** : `FakeTimeProvider.Advance(TimeSpan.FromDays(7))` ([ReinitialisationDemoTests.cs:108](../tests/CliniRdv.Tests/Integration/ReinitialisationDemoTests.cs#L108)) fait passer une semaine en une ligne. L'horloge de test n'avance que vers l'avant : tout le parcours (calée, idempotente, semaine suivante) tient donc dans un seul test. C'est `freezegun` en Python.
- **Une base à part pour une fixture** : `FabriqueDemo` ([:156](../tests/CliniRdv.Tests/Integration/ReinitialisationDemoTests.cs#L156)) crée sa propre base PostgreSQL dans `InitializeAsync` (`IAsyncLifetime` sur une fixture de classe) et la supprime dans `DisposeAsync`. La démo y sème ses comptes et ses RDV sans gêner les autres classes, qui partagent la base commune.

## 18. Lot 5 : statistiques et journal d'audit

### 18.1 Agrégats LINQ traduits en SQL, `GROUP BY`

Compter les RDV d'un mois ne demande pas de charger les RDV : on demande les totaux à PostgreSQL. EF Core traduit la requête LINQ en SQL, et seules quelques lignes de résultat reviennent.

- **Deux compteurs en une requête** ([ServiceStatistiques.cs:28-31](../src/CliniRdv.Infrastructure/Statistiques/ServiceStatistiques.cs#L28-L31)) :

  ```csharp
  .GroupBy(r => r.Statut)
  .Select(g => new { Statut = g.Key, Total = g.Count(), Commences = g.Count(r => r.Debut < maintenant) })
  ```

  devient, à peu de chose près :

  ```sql
  SELECT statut, count(*), count(*) FILTER (WHERE debut < @maintenant)
  FROM rendez_vous WHERE debut >= @debut AND debut < @fin GROUP BY statut
  ```

  `g.Key` est la valeur du groupe, `g.Count()` le nombre de lignes, et `g.Count(condition)` devient un `FILTER`.
- **Le `Select` qui suit le `GroupBy` est indispensable** : il réduit chaque groupe à des agrégats. Sans lui, EF rapporterait les lignes pour les grouper en mémoire.
- **Grouper par une expression** : le jour ([:33-36](../src/CliniRdv.Infrastructure/Statistiques/ServiceStatistiques.cs#L33-L36)) par `DateOnly.FromDateTime(r.Debut.UtcDateTime)`, soit `CAST(debut AT TIME ZONE 'UTC' AS date)` ; l'heure ([:37-40](../src/CliniRdv.Infrastructure/Statistiques/ServiceStatistiques.cs#L37-L40)) par `r.Debut.UtcDateTime.Hour`, soit `date_part('hour', …)`.
  - **Piège rencontré** : `r.Debut.UtcDateTime.Date` se traduit bien, mais échoue à la lecture du résultat (conversion impossible entre `DateTimeOffset` et `DateTime`). Une requête qui compile n'est donc pas une requête qui marche : il faut un test sur un vrai PostgreSQL.
- **Ce que SQL ne renvoie pas** : un jour sans RDV n'a pas de ligne, donc pas de groupe. Les zéros sont ajoutés en C#, par des règles pures ([ReglesStatistiques.cs:88](../src/CliniRdv.Domaine/Regles/ReglesStatistiques.cs#L88), [:98](../src/CliniRdv.Domaine/Regles/ReglesStatistiques.cs#L98)).
- **Django** : `Rdv.objects.filter(debut__gte=…, debut__lt=…).values("statut").annotate(total=Count("id"), commences=Count("id", filter=Q(debut__lt=maintenant)))`. `values()` avant `annotate()` joue le rôle du `GroupBy`. Pour le jour : `annotate(jour=TruncDate("debut"))`, et pour l'heure : `ExtractHour("debut")`.

### 18.2 Projections

- `Select(m => new { m.Id, m.Nom, … })` ne lit que les colonnes citées ([ServiceStatistiques.cs:51-53](../src/CliniRdv.Infrastructure/Statistiques/ServiceStatistiques.cs#L51-L53)) : ni les horaires en `jsonb`, ni la version. Le résultat est un **type anonyme**, une petite classe sans nom créée par le compilateur. EF ne le suit pas : il n'y a rien à modifier.
- Le journal, lui, renvoie des entités complètes, car l'écran en montre tous les champs. `AsNoTracking()` ([ServiceAudit.cs:25](../src/CliniRdv.Infrastructure/Audit/ServiceAudit.cs#L25)) évite alors le coût du suivi des modifications, inutile en lecture seule.
- **Django** : `values("id", "nom")` (dictionnaires) ou `only("id", "nom")` (objets partiels).

### 18.3 Un seul instantané pour plusieurs requêtes

- La page des statistiques fait plusieurs requêtes. En *Read Committed* (§ 17.2), un RDV pris entre deux d'entre elles donnerait une somme par jour différente du total.
- La transaction est donc ouverte en **Repeatable Read** ([ServiceStatistiques.cs:25](../src/CliniRdv.Infrastructure/Statistiques/ServiceStatistiques.cs#L25)) : toutes les requêtes voient la base telle qu'elle était à la première. Comme on ne fait que lire, aucune erreur `40001` n'est possible, et personne n'est bloqué.
- **Django** : pas d'argument dans `transaction.atomic()` ; on exécute `SET TRANSACTION ISOLATION LEVEL REPEATABLE READ` au début du bloc, ou on règle `isolation_level` pour toute la connexion.

### 18.4 Paginer : numéro de page (OFFSET) ou curseur

| | `OFFSET … LIMIT …` | Curseur |
|---|---|---|
| Requête | saute les N premières lignes | `WHERE (date, numero) < (@date, @numero)` |
| Aller à la page 7 | oui | non, seulement suivante (ou précédente) |
| Page lointaine | lente : les lignes sautées sont lues | aussi rapide que la première |
| Une entrée arrive pendant la lecture | tout se décale, une ligne peut réapparaître | rien ne bouge |

- **Choix du journal** : OFFSET ([ServiceAudit.cs:34-38](../src/CliniRdv.Infrastructure/Audit/ServiceAudit.cs#L34-L38)), parce que l'écran du front l'impose : `?page=N` est dans l'adresse, il affiche « 21 – 40 sur N » et a donc besoin du total.
- **Un ordre total est obligatoire dans les deux cas** : `date`, puis `numero`, unique. Avec la date seule, deux entrées de la même seconde pourraient changer de place d'une page à l'autre ([:36](../src/CliniRdv.Infrastructure/Audit/ServiceAudit.cs#L36)). Test : `Tri_date_puis_numero_pages_sans_recouvrement_et_page_vide_au_dela` ([AuditTests.cs:101](../tests/CliniRdv.Tests/Integration/AuditTests.cs#L101)).
- **Passer au curseur plus tard** : l'ordre et l'index conviennent déjà. En LINQ, la comparaison de couples s'écrit `EF.Functions.LessThan(ValueTuple.Create(e.Date, e.Numero), ValueTuple.Create(date, numero))` avec Npgsql. Ce qu'il faudrait changer : [finitions.md](finitions.md).
- **Django** : `Paginator` fait de l'OFFSET ; Django REST Framework propose `PageNumberPagination` et `CursorPagination(ordering=("-date", "-numero"))`.

### 18.5 `EXPLAIN` : mesurer avant d'ajouter un index

`EXPLAIN (ANALYZE, BUFFERS) SELECT …` exécute la requête et montre le plan choisi : *Seq Scan* (toute la table), *Index Scan* (l'index, puis la table), *Index Only Scan* (l'index suffit), *Sort* (tri en mémoire). Sur une petite table, le plan ne dit rien : les mesures ont été faites sur une base jetable de 300 000 entrées de journal et 200 000 RDV.

| Requête du journal | Avant | Après |
|---|---|---|
| Première page, sans filtre | 0,033 ms, avec tri | 0,030 ms, sans tri |
| Un auteur sur 7 jours, première page | 0,083 ms | 0,023 ms |
| Un auteur sur 366 jours, comptage | 19,3 ms | 2,8 ms |
| Page 9 999, sans filtre | 55 ms | 31 ms |

- **Index composés** : `(date, numero)` et `(utilisateur_id, date, numero)`, décroissants, remplacent les index simples ([Configurations.cs:162-163](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L162-L163), migration `Lot5JournalAudit`). L'égalité (`utilisateur_id`) vient d'abord, la plage et le tri ensuite : c'est l'ordre des colonnes qui rend l'index utile.
- **Index refusés** :
  - sur `type` : il ferait passer un comptage sans période de 17 ms à 0,4 ms, mais l'écran envoie toujours une période (0,5 ms déjà). Or chaque index ralentit chaque écriture du journal ;
  - sur les RDV et les patients : `ix_rendez_vous_debut` sert déjà (2,3 ms pour un mois sur 200 000 RDV), et `ix_patients_cree_le` peut servir.
- **Ne pas appliquer de fonction à la colonne filtrée** : `WHERE debut >= @du AND debut < @lendemain` utilise l'index ; `WHERE CAST(debut AS date) = @jour` ne le peut pas. D'où les bornes semi-ouvertes de `RdvEntre` ([ServiceStatistiques.cs:84](../src/CliniRdv.Infrastructure/Statistiques/ServiceStatistiques.cs#L84)).
- **Limite** : la page 9 999 lit quand même 199 980 lignes pour les sauter. C'est le coût de l'OFFSET, pas un défaut d'index.
- **Django** : `print(qs.explain(analyze=True, buffers=True))` ; en .NET, on affiche le SQL avec `query.ToQueryString()`, puis on lance `EXPLAIN` dans `psql`. Les index se déclarent par `models.Index(fields=["utilisateur", "-date", "-numero"])`.

### 18.6 Une horloge de départ réglable dans les tests

- Pour comparer l'API aux chiffres du front, il faut se placer au même instant, le lundi 7 décembre 2026 à 09h20. `FabriqueApi.Depart` est une propriété `virtual` ([FabriqueApi.cs:25](../tests/CliniRdv.Tests/Integration/FabriqueApi.cs#L25)) : `FabriqueDemoSemaine50` la redéfinit par `override` ([StatistiquesTests.cs:242](../tests/CliniRdv.Tests/Integration/StatistiquesTests.cs#L242)).
- L'horloge est créée au premier accès (`_horloge ??= …`, [FabriqueApi.cs:21](../tests/CliniRdv.Tests/Integration/FabriqueApi.cs#L21)), et non dans le constructeur : appeler un membre virtuel depuis un constructeur s'exécuterait avant celui de la classe dérivée.
- Le test vérifie les chiffres du front, avance d'une semaine, recale la démo, puis retrouve les mêmes chiffres ([StatistiquesTests.cs:217](../tests/CliniRdv.Tests/Integration/StatistiquesTests.cs#L217)).
- **Django** : `freeze_time("2026-12-07 09:20")`, puis `frozen.tick(timedelta(days=7))`.
