# Apprendre .NET avec CliniRdv

Ce document reprend les notions .NET utilisées dans l'API, lot par lot. Pour chacune : ce que c'est, l'équivalent Django quand il existe, puis l'endroit du code où la voir. Les numéros de ligne sont ceux du lot 2. Ils peuvent glisser de quelques lignes ensuite : cherchez alors le nom cité.

Notions introduites par lot :

- **lot 1** : §§ 1 à 4, 6 et 7, 8.1, 9, 10.1 et 10.2, 11 et 12 ;
- **lot 2** : § 5, § 8.2, § 10.3, et les compléments signalés « (lot 2) ».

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

- **Dans le code** : [Program.cs:12](../src/CliniRdv.Api/Program.cs#L12) (builder), [:23-25](../src/CliniRdv.Api/Program.cs#L23-L25) (services), [:27](../src/CliniRdv.Api/Program.cs#L27) (`Build`), [:35-43](../src/CliniRdv.Api/Program.cs#L35-L43) (pipeline), [:45-48](../src/CliniRdv.Api/Program.cs#L45-L48) (routes).
- **Commandes** : `migrer` et `sante` sont lues dans `args` ([Program.cs:10](../src/CliniRdv.Api/Program.cs#L10), [:30](../src/CliniRdv.Api/Program.cs#L30)) avec un *list pattern* C# (`args is ["migrer", ..]`). C'est l'équivalent de `manage.py migrate`, sans framework de commandes : [Demarrage/Commandes.cs:22](../src/CliniRdv.Api/Demarrage/Commandes.cs#L22).
- **`public partial class Program`** ([Program.cs:54](../src/CliniRdv.Api/Program.cs#L54)) rend la classe générée visible par les tests (§ 12).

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
  - [InjectionDependances.cs:18](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L18) (`OptionsBaseDeDonnees`) et [:32-34](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L32-L34) (`Bind` et validation) ;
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
  - enregistrements dans [InjectionDependances.cs:40-58](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L40-L58) ;
  - `TryAdd…` (lignes [44](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L44) et [56](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L56)) : n'enregistre que si rien n'a été enregistré avant. Une autre couche peut ainsi fournir sa propre implémentation sans doublon. Les tests, eux, retirent l'horloge système puis enregistrent la leur (`RemoveAll` + `AddSingleton`, voir § 15) ;
  - **constructeurs primaires** (C# 12) : `public sealed class SeedDemo(CliniRdvDbContext db, HacheurMotDePasse hacheur, …)` ([Demo/SeedDemo.cs:28](../src/CliniRdv.Infrastructure/Demo/SeedDemo.cs#L28)). Les paramètres sont les dépendances ;
  - **paramètres d'endpoint** : un service enregistré peut apparaître directement dans la signature d'un handler. Exemple : `ServiceMedecins service, TimeProvider horloge` dans [Medecins/EndpointsMedecins.cs:72](../src/CliniRdv.Api/Medecins/EndpointsMedecins.cs#L72).
- **Interface comme point d'extension (lot 2)** : [Medecins/ISourceRendezVousMedecin.cs:21](../src/CliniRdv.Infrastructure/Medecins/ISourceRendezVousMedecin.cs#L21). On enregistre aujourd'hui `AucunRendezVous`. Au lot Rendez-vous, on changera **une ligne** d'enregistrement, sans toucher au service des médecins.

## 5. Services d'arrière-plan (`BackgroundService`)

Une classe qui hérite de `BackgroundService` tourne pendant toute la vie de l'application. Ici, le nettoyage horaire des sessions expirées en est un : `PeriodicTimer` réglé sur l'horloge injectée, puis `ExecuteDeleteAsync`, qui exécute un `DELETE … WHERE` sans charger les lignes.

- **Django** : une tâche Celery *beat* ou un *cron* qui lance une commande `manage.py`. Ici, pas de processus séparé.
- **Dans le code** : [Maintenance/NettoyageSessions.cs:22](../src/CliniRdv.Infrastructure/Maintenance/NettoyageSessions.cs#L22), [:31](../src/CliniRdv.Infrastructure/Maintenance/NettoyageSessions.cs#L31), [:58](../src/CliniRdv.Infrastructure/Maintenance/NettoyageSessions.cs#L58) ; enregistrement par `AddHostedService` dans [InjectionDependances.cs:58](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L58).

## 6. Middlewares : le pipeline HTTP

Chaque requête traverse les middlewares **dans l'ordre où ils sont déclarés**, et la réponse repart en sens inverse. Un middleware peut répondre lui-même et court-circuiter la suite : `ProtectionBff` répond 401 sans clé, et la requête n'atteint jamais le routage.

- **Django** : exactement la liste `MIDDLEWARE` de `settings.py`, dans le même esprit : l'ordre compte.
- **Dans le code** : [Program.cs:35-43](../src/CliniRdv.Api/Program.cs#L35-L43). Chaque ligne y est commentée.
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

On ne lit jamais `DateTime.UtcNow` : on demande `TimeProvider` et on appelle `horloge.GetUtcNow()` ([Medecins/ServiceMedecins.cs:62](../src/CliniRdv.Infrastructure/Medecins/ServiceMedecins.cs#L62)). En production, c'est `TimeProvider.System` ([InjectionDependances.cs:44](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L44)). En test, `FakeTimeProvider` permet d'avancer le temps à la demande ([tests/…/FabriqueApi.cs:21](../tests/CliniRdv.Tests/Integration/FabriqueApi.cs#L21), `Horloge.Advance(...)` dans [SessionTests.cs:53](../tests/CliniRdv.Tests/Integration/SessionTests.cs#L53)).

- **Django** : `freezegun` ou `time-machine`, qui remplacent l'horloge globale. Ici, rien n'est modifié en douce : l'horloge est une dépendance comme une autre.

## 10. EF Core et PostgreSQL

### 10.1 DbContext, Fluent API et conventions (lot 1)

- **`DbContext`** : l'unité de travail. Il suit les entités chargées, puis `SaveChangesAsync` écrit tous les changements dans une transaction ([Persistance/CliniRdvDbContext.cs:14](../src/CliniRdv.Infrastructure/Persistance/CliniRdvDbContext.cs#L14)). Il est *scoped* : un par requête.
- **Fluent API** : le mapping est décrit à part, dans des `IEntityTypeConfiguration<T>` ([Persistance/Configurations.cs:47](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L47)). Les classes du Domaine restent des objets C# ordinaires, sans attributs. **Django** : c'est l'inverse, le modèle *est* la table (`models.Model`, `Meta`).
- **Conventions** : snake_case par `UseSnakeCaseNamingConvention` ([InjectionDependances.cs:67](../src/CliniRdv.Infrastructure/InjectionDependances.cs#L67)), énumérations stockées en texte (`ConfigureConventions`, [CliniRdvDbContext.cs:27](../src/CliniRdv.Infrastructure/Persistance/CliniRdvDbContext.cs#L27)). Les `DateTimeOffset` deviennent des `timestamptz` par défaut avec Npgsql, qui exige qu'ils soient en UTC.
- **Requêtes LINQ** : `db.Medecins.AsNoTracking().Where(filtre).Select(...)` ([ServiceMedecins.cs:24](../src/CliniRdv.Infrastructure/Medecins/ServiceMedecins.cs#L24)) est traduit en SQL. `AsNoTracking` ressemble à un `.values()` de Django : lecture seule, sans suivi.
  - Piège rencontré au lot 2 : un `Where` placé **après** une projection vers un objet C# ne se traduit plus en SQL. Le filtre est donc passé avant le `Select`.

### 10.2 Migrations (lot 1)

`dotnet ef migrations add <Nom>` compare le modèle au *snapshot* et génère une classe C# avec `Up` et `Down` ([Migrations/20261221202851_Lot2MedecinsComptes.cs:12](../src/CliniRdv.Infrastructure/Persistance/Migrations/20261221202851_Lot2MedecinsComptes.cs#L12)). L'outil a besoin de construire le contexte hors application : c'est le rôle de [Persistance/FabriqueDesignTime.cs:11](../src/CliniRdv.Infrastructure/Persistance/FabriqueDesignTime.cs#L11).

- **Django** : `makemigrations` et `migrate`, presque à l'identique. Le snapshot joue le rôle de l'état reconstruit à partir des migrations Django.
- **Différence importante** : ici, on ne migre **jamais** implicitement au démarrage. On passe par la commande `migrer` ([Commandes.cs:22](../src/CliniRdv.Api/Demarrage/Commandes.cs#L22)).

### 10.3 Nouveautés du lot 2

- **Collection complexe en jsonb** : `b.ComplexCollection(m => m.Horaires, c => c.ToJson())` ([Configurations.cs:59](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L59)). Les plages horaires (`PlageHoraire`, un `record`, [Domaine/Medecins/PlageHoraire.cs:8](../src/CliniRdv.Domaine/Medecins/PlageHoraire.cs#L8)) sont rangées dans une colonne `jsonb` de la ligne du médecin, sans table séparée. **Django** : un `JSONField`, mais typé.
  - Le journal d'audit utilise l'ancienne forme, `OwnsMany(...).ToJson()` ([Configurations.cs:122](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L122)).
- **Type possédé rangé dans sa propre table** : `b.OwnsOne(u => u.Connexion, c => c.ToTable("connexions_comptes"))`, avec `b.Navigation(u => u.Connexion).IsRequired()` ([Configurations.cs:35](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L35)). `ConnexionCompte` ([Domaine/Comptes/ConnexionCompte.cs](../src/CliniRdv.Domaine/Comptes/ConnexionCompte.cs)) n'a pas d'identité propre : EF le charge **automatiquement** avec l'utilisateur (jointure, sans `Include`) et crée sa ligne en même temps que le compte. Modifier `DerniereConnexion` ne produit qu'un `UPDATE connexions_comptes` : la ligne `utilisateurs`, et donc sa version, ne bouge pas.
  - `Utilisateur.DerniereConnexion` reste un raccourci (`get => Connexion.DerniereLe`), ignoré par EF (`b.Ignore`) : le reste du code n'a pas changé.
  - Écarté : l'*entity splitting* (`SplitToTable`), qui répartit les colonnes d'**une** entité sur deux tables. Avec la convention snake_case, EF y redirigeait la clé étrangère des sessions vers la nouvelle table et réutilisait le nom `pk_utilisateurs`.
  - La migration [20261223015714_ConnexionsComptesSeparees](../src/CliniRdv.Infrastructure/Persistance/Migrations/20261223015714_ConnexionsComptesSeparees.cs) a été retouchée à la main (`migrationBuilder.Sql`) pour recopier les dates avant de supprimer l'ancienne colonne : l'outil, lui, aurait perdu les données (il le signale par « may result in the loss of data »).
  - **Django** : un `OneToOneField` vers un modèle `ConnexionCompte`, avec `select_related` à chaque lecture. EF fait la jointure tout seul.
- **Clé étrangère sans propriété de navigation** : `HasOne<Medecin>().WithMany().HasForeignKey(u => u.MedecinId).OnDelete(Restrict)` ([Configurations.cs:27](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L27)), complétée par un index unique : une fiche a au plus un compte. **Django** : `OneToOneField(null=True, on_delete=PROTECT)`.
- **Violations d'unicité** : deux requêtes simultanées peuvent passer la vérification « e-mail libre ? ». C'est l'index unique qui tranche. On attrape l'erreur PostgreSQL 23505, on regarde le nom de l'index, et on la traduit en 409 ([Persistance/ErreursPostgres.cs:16](../src/CliniRdv.Infrastructure/Persistance/ErreursPostgres.cs#L16) ; utilisation dans [Comptes/ServiceComptes.cs:75](../src/CliniRdv.Infrastructure/Comptes/ServiceComptes.cs#L75) avec un filtre d'exception `catch … when (…)`). **Django** : `except IntegrityError`.
- **Transaction explicite et verrou consultatif** : pour garantir « toujours au moins un Admin actif », même si deux Admins se désactivent l'un l'autre au même instant ([ServiceComptes.cs:96-97](../src/CliniRdv.Infrastructure/Comptes/ServiceComptes.cs#L96-L97)) :
  - `BeginTransactionAsync` ouvre une transaction ;
  - `SELECT pg_advisory_xact_lock(clé)` y prend un verrou PostgreSQL nommé, libéré au `COMMIT` ;
  - les modifications de comptes passent donc une par une.
  - `ExecuteSqlAsync($"…{clé}")` paramètre automatiquement la valeur interpolée : pas d'injection SQL possible. **Django** : `transaction.atomic()` et `cursor.execute("SELECT pg_advisory_xact_lock(%s)", [clé])`.

## 11. Concurrence optimiste : `xmin`, ETag et If-Match (lot 2)

Le problème : deux personnes ouvrent la même fiche, et la seconde à enregistrer écrase la première sans le savoir.

1. **`xmin`** : PostgreSQL tient pour chaque ligne une colonne système qui change à chaque écriture. En EF, `uint Version` avec `IsRowVersion()` ([Configurations.cs:30](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L30), [:60](../src/CliniRdv.Infrastructure/Persistance/Configurations.cs#L60)) en fait un **jeton de concurrence**. Tout `UPDATE` porte alors `WHERE xmin = <valeur lue>`.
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
  - `UseSetting` injecte la configuration de test ([FabriqueApi.cs:29-31](../tests/CliniRdv.Tests/Integration/FabriqueApi.cs#L29-L31)) ;
  - `ConfigureTestServices` remplace des services après `Program.cs`, ici l'horloge ([:37](../tests/CliniRdv.Tests/Integration/FabriqueApi.cs#L37)).
- **Fixtures**, l'équivalent des fixtures pytest avec leur *scope* :
  - **d'assembly** : une base PostgreSQL créée et migrée une seule fois pour toute la suite ([BaseDeDonneesTests.cs:11](../tests/CliniRdv.Tests/Integration/BaseDeDonneesTests.cs#L11), `IAsyncLifetime` à la ligne [23](../tests/CliniRdv.Tests/Integration/BaseDeDonneesTests.cs#L23), migration à la ligne [68](../tests/CliniRdv.Tests/Integration/BaseDeDonneesTests.cs#L68)). C'est `scope="session"` ;
  - **de classe** : une application par classe de tests (`IClassFixture<FabriqueMedecins>`, [MedecinsTests.cs:10](../tests/CliniRdv.Tests/Integration/MedecinsTests.cs#L10), et la fabrique dédiée à la ligne [282](../tests/CliniRdv.Tests/Integration/MedecinsTests.cs#L282)). C'est `scope="class"`.
- **Isolation sans transaction annulée** : la base est partagée et les classes tournent en parallèle. Chaque test crée donc ses propres comptes, IP et noms uniques (`ComptesDeTest`, `MedecinsDeTest`). Django fait l'inverse, avec une transaction annulée à la fin de chaque `TestCase`.
