# Branchement du front (BFF Next.js) sur l’API

Ce que le front `clinirdv-web` devra changer pour appeler cette API. Fichiers concernés : `lib/server/relais-api.ts` et `lib/server/session.ts`, plus les route handlers `/api/auth/*`.

À compléter à chaque lot, avec une section par lot. Au branchement, on reprend les sections dans l’ordre et on coche chaque point.

## Règles communes (tous les lots)

- [ ] **Variables d’environnement du BFF** (serveur uniquement, jamais `NEXT_PUBLIC_`) :
  - `API_URL`, déjà prévue dans `relais-api.ts` ;
  - la clé partagée, par exemple `API_CLE_BFF`, égale à `Bff__Cle` côté API. Pendant une rotation, l’API accepte aussi `Bff__ClePrecedente`.
- [ ] **En-têtes envoyés à chaque appel**, connexion comprise :
  - `X-Cle-Bff: <clé>` : sans elle, toute route sauf `/sante*` répond 401 « Client non autorisé », avant même le routage ;
  - `X-Ip-Client: <IP du navigateur>` : l’API s’en sert pour le blocage de la connexion, la limite par IP et le journal d’audit. Une valeur qui n’est pas une IP est ignorée (l’API prend alors l’IP du BFF).
  - `Authorization: Bearer <jetonAcces>` sur les routes authentifiées ;
  - `Content-Type: application/json` sur les requêtes avec corps.
- [ ] **En-têtes de l’API à recopier** vers le navigateur : seulement `Content-Type`, `ETag`, `Retry-After` et `Location`, comme le prévoit déjà `relais-api.ts`.
- [ ] **Erreurs** : toujours en ProblemDetails (`application/problem+json; charset=utf-8`) avec `type`, `title`, `status`, `detail` et `traceId`, plus `raison` ou `errors.{champ}` selon le cas. Elles se relaient telles quelles.
- [ ] **Formats** : instants en ISO 8601 UTC à la seconde (`2026-12-21T16:26:08Z`), énumérations en chaînes (`"Secretaire"`, `"Medecin"`, `"Admin"`), identifiants en GUID.
- [ ] **Route inconnue** : 401 sans jeton (la politique par défaut s’applique avant le routage), 404 avec un jeton valide.

## Lot 1 : authentification

### Forme de la réponse de session

**Connexion, rafraîchissement et changement de mot de passe renvoient exactement la même forme** (200, `application/json; charset=utf-8`) :

```json
{
  "utilisateur": {
    "id": "01a2995e-716b-7223-bcf7-8f634c9c3eba",
    "nomComplet": "Kouadio Serge",
    "role": "Admin"
  },
  "jetons": {
    "jetonAcces": "eyJhbGciOiJIUzI1NiIs…",
    "jetonAccesExpireLe": "2026-12-21T16:26:08Z",
    "jetonRafraichissement": "7KYjrfkr…",
    "jetonRafraichissementExpireLe": "2026-12-21T16:41:08Z"
  },
  "doitChangerMotDePasse": false
}
```

- `utilisateur` correspond à `SessionUtilisateur` du front (`Pick<Session, "id" | "nomComplet" | "role">`).
- `jetonAcces` : JWT, valable 15 min. Le BFF le garde dans son cookie de session chiffré et ne le montre jamais au navigateur.
- `jetonRafraichissement` : chaîne opaque de 43 caractères (base64url), **à usage unique**. Chaque rafraîchissement en renvoie une nouvelle, qui remplace l’ancienne dans le cookie.
- `jetonRafraichissementExpireLe` : 30 min après le dernier usage (inactivité), **plafonné à 8 h après la connexion** : il ne dépasse jamais ce plafond.
- `doitChangerMotDePasse` : vrai après une connexion avec un mot de passe temporaire.

### Routes

#### `POST /auth/connexion`

Corps : `{ "email": "…", "motDePasse": "…" }`. L’e-mail est normalisé par l’API (espaces, casse).

| Statut | Cas |
|---|---|
| 200 | Forme de session ci-dessus. |
| 400 | Champ manquant ou trop long, JSON invalide. Titre « Requête invalide ». |
| 401 | Toujours le même corps : titre « Connexion impossible », detail « Adresse e-mail ou mot de passe incorrect. ». Couvre le compte inconnu, le mauvais mot de passe, le compte désactivé et le temporaire expiré. |
| 429 | Couple (IP, e-mail) bloqué (5 échecs en 15 min, blocage de 15 min) ou limite par IP (30 requêtes / 5 min par défaut). **En-tête `Retry-After`** en secondes. |

#### `POST /auth/rafraichissement`

Corps : `{ "jetonRafraichissement": "…" }`. Pas d’`Authorization`.

| Statut | Cas |
|---|---|
| 200 | Forme de session, avec une **nouvelle paire** de jetons. |
| 401 | « Session expirée » : jeton inconnu, déjà utilisé, expiré (inactivité ou 8 h), session révoquée, compte désactivé ou génération périmée. |

- **Deux rafraîchissements parallèles avec le même jeton** : le premier reçoit 200, le second 401, **sans révoquer la session** (marge de 30 s). Le BFF doit garder la paire du premier : sérialiser les rafraîchissements d’une même session, ou ignorer le 401 du second si une nouvelle paire vient d’être enregistrée.
- Le même jeton présenté **après** la marge de 30 s révoque toute la session (vol présumé).
- `doitChangerMotDePasse` y est relu en base : c’est par là que le BFF apprend l’état à jour du compte.

#### `POST /auth/deconnexion`

Corps : `{ "jetonRafraichissement": "…" }`. Pas d’`Authorization`.

- **204 toujours**, même pour un jeton inconnu ou expiré. La session est révoquée : le jeton d’accès en cours devient inutilisable aussitôt (401).
- Le BFF supprime son cookie quel que soit le résultat.

#### `GET /auth/compte`

`Authorization: Bearer <jetonAcces>`.

- 200 : `{ "id": "…", "nomComplet": "Kouadio Serge", "email": "s.kouadio@lespalmiers.ci", "role": "Admin" }`, soit `MonCompte` du front.
- 401 « Session expirée » ; 403 `urn:clinirdv:probleme:mot-de-passe-a-changer` tant que le mot de passe temporaire n’est pas changé.
- `GET /api/auth/session` côté BFF **ne doit pas** appeler cette route : il lit le nom et le rôle dans son cookie, rempli à partir de la réponse de session. Le cahier des charges (`regles-auth.md` § 4) exempte cette lecture, pas `/auth/compte`.

#### `POST /auth/mot-de-passe`

`Authorization: Bearer <jetonAcces>`. Corps : `{ "actuel": "…", "nouveau": "…" }`. `actuel` est facultatif lors de la première connexion (mot de passe temporaire), obligatoire ensuite.

| Statut | Cas |
|---|---|
| **200** | **Forme de session, avec de nouveaux jetons** (et non 204). |
| 400 | Titre « Mot de passe refusé » avec `errors.nouveau` (règles, identique à l’actuel ou au temporaire) ou `errors.actuel` (absent, incorrect). Ordre de `regles-auth.md` § 5. |
| 401 | Session expirée. |
| 429 | Trop d’échecs sur le mot de passe actuel. `Retry-After`. |

- Le changement incrémente la génération du compte : **toutes les autres sessions sont coupées**, et les jetons de la session courante sont remplacés.
- Le BFF doit donc **réécrire son cookie avec les jetons de la réponse**, puis répondre **204** au navigateur, comme l’attend le front aujourd’hui.

### Points à brancher

- [ ] `session.ts` : le cookie garde `jetonAcces`, `jetonAccesExpireLe`, `jetonRafraichissement`, `jetonRafraichissementExpireLe`, `utilisateur` et `doitChangerMotDePasse`.
- [ ] Durée du cookie : la session ne peut pas dépasser 8 h, ce que fait déjà `DUREE_SECONDES`. L’API refuse de toute façon tout rafraîchissement au-delà, et après 30 min sans appel.
- [ ] Rafraîchir quand `jetonAccesExpireLe` approche (ou sur un 401 de l’API, une seule fois), puis rejouer la requête. Si le rafraîchissement échoue, supprimer le cookie et répondre 401 au navigateur.
- [ ] Sérialiser les rafraîchissements d’une même session (voir plus haut).
- [ ] Connexion : relayer 400, 401 et 429 tels quels, **avec `Retry-After`**.
- [ ] Mot de passe : réécrire le cookie avec les jetons du 200 et mettre `doitChangerMotDePasse` à faux, puis répondre 204.
- [ ] Déconnexion : envoyer `{ jetonRafraichissement }`, ignorer la réponse, supprimer le cookie.
- [ ] 403 `mot-de-passe-a-changer` : déjà géré par `proxy.ts` et `api()` (redirection vers `/nouveau-mot-de-passe`).
- [ ] Mode démo : `AUTH_MODE=demo` côté front reste indépendant. Les comptes de démonstration de l’API (`Demo__Activer=true`) ont les mêmes e-mails et le même mot de passe (`Palmiers2026!`, temporaire `Baobab-4827` pour `m.kone@lespalmiers.ci`).

## Lot 2 : médecins et comptes

Routes relayées telles quelles par `relayerVersApi` (`app/api/medecins/**`, `app/api/comptes/**`). Les contrôles de forme du BFF (rôle, corps, `If-Match`) restent utiles, mais l’API les refait tous, dans l’ordre du cahier des charges.

### Convention de version (If-Match / ETag)

- Chaque fiche et chaque compte porte `version` (chaîne) et la réponse unitaire porte `ETag: "<version>"`.
- Toute mutation exige `If-Match: "<version>"` : absent, faible (`W/"…"`), `*` ou multiple → 400 ; version qui ne correspond plus → 409 `urn:clinirdv:probleme:version-perimee`.
- La version est la colonne système `xmin` de PostgreSQL : un nombre en chaîne (`"8042"`), opaque, à recopier tel quel.

### Formes JSON

`Medecin` (liste, fiche, création, modification) :

```json
{
  "id": "0193f7a0-0000-7000-8000-000000000006",
  "nom": "Ehui",
  "prenoms": "Clarisse",
  "specialite": "Médecine générale",
  "actif": false,
  "motifInactivite": "En congé",
  "dateRetour": "2026-12-14",
  "dureeCreneau": 30,
  "horaires": [{ "jour": 1, "debut": "08:00", "fin": "12:00" }],
  "utilisateurId": "01a2995e-7229-745b-96a9-8d781cc90387",
  "version": "8030"
}
```

`Compte` (liste, lecture, modification) :

```json
{
  "id": "01a29a52-988b-7fc6-9a74-7cc423d3add0",
  "nomComplet": "Dr Traoré Aminata",
  "email": "a.traore@lespalmiers.ci",
  "role": "Medecin",
  "actif": true,
  "derniereConnexion": "2026-12-21T20:37:14Z",
  "desactiveLe": null,
  "medecinId": "01a29a52-45e2-7429-bdaa-efb5392ce0d8",
  "doitChangerMotDePasse": true,
  "version": "8047"
}
```

Création et réinitialisation : `{ "compte": Compte, "motDePasseTemporaire": "Acajou-3190" }`. **Le mot de passe temporaire n’apparaît que dans cette réponse** : le BFF le transmet au navigateur sans le journaliser ni le mettre en cache.

`RdvAReprogrammer` (route `a-reprogrammer` et extension `rendezVous` du 409) : `{ id, debut, fin, motif, patient: { id, nom, prenoms, telephone }, medecin: { id } }`, triés par début.

### Routes

| Route | Rôles | Réponses |
|---|---|---|
| `GET /medecins` | tous | 200 `Medecin[]` (actifs et inactifs, triés par nom puis prénoms). Médecin : `[sa fiche]` ; compte Médecin sans fiche → 403. |
| `GET /medecins/{id}` | tous | 200 + `ETag` · 400 id · 403 (Médecin : fiche d’un confrère) · 404. |
| `POST /medecins` | Admin | 201 + `ETag` + `Location` · 400 « Saisie invalide » avec `errors.{champ}`. |
| `PATCH /medecins/{id}` | Admin | 200 + `ETag` · 400 (id, `If-Match`, corps, `rdvConfirmes`, `errors`) → 404 → 409 `version-perimee` → 409 `rdv-a-reprogrammer` (extension `rendezVous`). Fiche inchangée : 200, même `ETag`, rien de journalisé. |
| `GET /medecins/{id}/a-reprogrammer` | Secrétaire, Admin | 200 `RdvAReprogrammer[]` · 400 · 403 · 404. |
| `GET /comptes`, `GET /comptes/{id}` | Admin | 200 (+ `ETag` pour un compte) · 400 · 404. Tri : actifs, puis Admin, Secrétaires, Médecins, puis nom sans « Dr ». |
| `POST /comptes` | Admin | 201 `{ compte, motDePasseTemporaire }` + `ETag` + `Location` · 400 `errors` · 409 `email-pris` (`errors.email`) · 409 `etat-incompatible` (`errors.medecinId`). |
| `PATCH /comptes/{id}` | Admin | `{ role, medecinId? }` ou `{ actif }`. 200 + `ETag` · 400 → 404 → 409 `version-perimee` → 409 `compte-protege` (`raison`) → 409 `etat-incompatible`. |
| `POST /comptes/{id}/reinitialisation` | Admin | Sans corps, `If-Match`. 200 `{ compte, motDePasseTemporaire }` + `ETag` · 400 → 404 → 409 `version-perimee` → 409 `compte-protege` (`soi-meme-reinitialisation`). |

Titres et phrases : ceux de `lib/server/medecins.ts`, `lib/server/comptes.ts` et `lib/comptes.ts` (`MESSAGES_PROTECTION`), caractère pour caractère.

### Écarts avec le magasin de démo du front

- **Identifiants en GUID** (`0193f7a0-…`) au lieu de `m-np` ou `u-ks`. Ils passent `RE_ID` du BFF. Les fiches de démonstration ont des GUID fixes (`…-000000000001` N’Guessan à `…-000000000006` Ehui) ; les comptes, des GUID tirés au seed.
- **`Location`** vaut `/medecins/{id}` ou `/comptes/{id}` (chemin de l’API). `relais-api.ts` doit le préfixer de `/api` avant de le recopier.
- **Version** : un nombre en chaîne (`"8042"`) au lieu d’une base64. Le front la traite déjà comme opaque.
- **Rattacher une fiche** (`PATCH /comptes/{id}`) change la version du *compte*, pas celle de la fiche : la liaison est portée par le compte. La démo change les deux.
- **Médecin qui demande une fiche inconnue** : 403, et non 404, car le périmètre passe avant l’existence (ordre 403 → 404 du cahier des charges). La démo répond 404.
- **`utilisateurId`** est présent pour tous les rôles, y compris la Secrétaire (le cahier des charges permet de l’omettre).
- **RDV à reprogrammer** : levé au lot 4. `GET /medecins/{id}/a-reprogrammer` et le 409 `rdv-a-reprogrammer` lisent les vrais RDV.
- **Déblocage d’un compte par l’Admin** (`regles-auth.md` § 3) : non livré, faute de route et d’écran côté front. Voir `docs/finitions.md`.

### Points à brancher

- [ ] `relais-api.ts` : préfixer `Location` de `/api`.
- [ ] Création et réinitialisation : relayer `motDePasseTemporaire` sans le journaliser (déjà le cas côté écran : état local seulement).
- [ ] Mutations : envoyer `If-Match` avec la `version` reçue (déjà fait par `enTeteVersion` dans `lib/api.ts`), et sur 409 `version-perimee`, relire la ressource.
- [ ] Mode démo : les six fiches et leurs rattachements existent aussi côté API avec `Demo__Activer=true` (Dr Koné Mariam reste au mot de passe temporaire `Baobab-4827`).

## Lot 3 : patients

Routes relayées telles quelles par `relayerVersApi` (`app/api/patients/**`). Les contrôles du BFF (`protegerRoute`, `q`, `page`, `taille`, id, `If-Match`, `validerPatient`, `validerModification`, `doublonsConfirmes`) restent en place. L’API les refait tous, dans le même ordre et avec les mêmes messages.

### Formes JSON

`Patient` (fiche, création, modification) :

```json
{
  "id": "0193f7a0-0001-7000-8000-000000000412",
  "numeroDossier": "P-00412",
  "nom": "Kouassi",
  "prenoms": "Aya",
  "sexe": "Femme",
  "dateNaissance": "1981-03-14",
  "telephone": "+2250708123456",
  "adresse": "Cocody Angré, 8ᵉ tranche, Abidjan",
  "creeLe": "2023-02-10T10:12:00Z",
  "creePar": "Yapi Adjoua",
  "version": "10082"
}
```

`PagePatients` (liste) :

```json
{
  "items": [ { /* Patient */ "dernierRdv": { "rendezVousId": "…", "debut": "2026-12-07T08:00:00Z", "statut": "Honore" }, "prochainRdv": null } ],
  "total": 4, "page": 1, "taillePage": 20, "totalDossiers": 35, "nouveauxCeMois": 7
}
```

- **409 `doublon-possible`** : extension `doublons`, chaque élément vaut `{ id, numeroDossier, nom, prenoms, sexe, dateNaissance, telephone, motifs: ["telephone", "identite"] }`, sans adresse ni version. Les doublons qui ont les deux motifs viennent en premier. Le `detail` vaut « Un patient existant ressemble à ce dossier. Vérifiez avant d’enregistrer. » ou « N patients existants ressemblent… ».
- **`HistoriquePatient`** : `{ patient: { id, nom, prenoms, telephone, sexe, dateNaissance }, derniereVisite: { rendezVousId, debut, medecin: { id, nom, prenoms, specialite } } | null, rendezVous: RendezVous[] }`. `RendezVous` suit l’ordre des champs de `lib/types.ts` (`id, patient, medecin, debut, fin, motif, precisions, statut, motifAnnulation, commentaireAnnulation, rappelSms, creePar, creeLe, arriveLe, version`), avec des `null` explicites.

### Routes

| Route | Rôles | Réponses |
|---|---|---|
| `GET /patients?q=&page=1&taille=20` | tous | 200 `PagePatients` · 400 `q` de plus de 100 caractères (après les espaces du bord), `page` hors 1–100 000, `taille` hors 1–50 · 403 compte Médecin sans fiche. Une page au-delà du total : 200, `items: []`. |
| `GET /patients/{id}` | tous | 200 + `ETag` · 400 id · 404 · 403 (Médecin : patient sans RDV avec lui). 404 passe avant 403, comme dans le BFF. |
| `GET /patients/{id}/historique?taille=20` | tous | 200 `HistoriquePatient` · 400 (id, `taille` hors 1–50) → 404 → 403. |
| `POST /patients` | Secrétaire, Admin | 201 + `ETag` + `Location` · 400 (corps, `doublonsConfirmes`, « Saisie invalide » avec `errors.{champ}`) → 409 `doublon-possible`. Médecin : 403 avant tout 400. |
| `PATCH /patients/{id}` | Secrétaire, Admin | 200 + `ETag` · 400 (id, `If-Match`, corps, `doublonsConfirmes`, `errors`, « Aucun champ à modifier… ») → 404 → 409 `version-perimee` (« Ce dossier vient d’être modifié sur un autre poste. ») → 409 `doublon-possible`. Rien ne change réellement : 200, même `ETag`, rien de journalisé. |

Journal : « Création de patient » et « Modification de patient », suivies de « malgré un doublon possible » si un doublon a été confirmé, avec la ligne « Doublon possible confirmé ». Mêmes valeurs affichées que le magasin de démo (téléphone « +225 07 08 … », date « 14/03/1981 »). Les lectures et les 403 ne sont pas journalisés.

### Écarts avec le magasin de démo du front

- **Identifiants en GUID**. Les 35 dossiers de démonstration ont des GUID fixes et lisibles : `p-412` → `0193f7a0-0001-7000-8000-000000000412`. Ils passent `RE_ID` du BFF.
- **`Location`** vaut `/patients/{id}` (même point à brancher qu’au lot 2).
- **Version** : un nombre en chaîne, comme au lot 2.
- **Levé au lot 4.** Tant que le lot Rendez-vous n’était pas livré (point d’extension `ISourceRendezVousPatient`) :
  - `dernierRdv` et `prochainRdv` valent `null` ;
  - l’historique est vide et `derniereVisite` vaut `null` ;
  - un Médecin ne voit **aucun** patient : liste vide, et 403 sur toute fiche et tout historique.

  Les règles sont prêtes et testées avec une source de RDV en mémoire.
- **« Maintenant »** est l’horloge réelle du serveur, pas le 7 décembre 2026 de la démo. `nouveauxCeMois` compte le mois civil en cours : les 7 dossiers de démonstration créés en décembre 2026 ne comptent que ce mois-là.
- **Numéro de dossier** : avec `Demo__Activer=true`, le premier dossier créé reçoit P-00713, comme dans la démo. Sans démo, la numérotation commence à P-00001. Le départage du tri utilise le numéro entier, ce qui revient au même tant que les numéros ont 5 chiffres.
- **`doublonsConfirmes`** : comparés comme des GUID (sans tenir compte de la casse). Un identifiant qui n’est pas un GUID est accepté s’il passe `[A-Za-z0-9_-]{1,64}`, mais il ne confirme rien.
- **Recopie dans les RDV** (`regles-patients.md` § 5) : traitée au lot 4, par jointure (voir ses écarts).

### Points à brancher

- [ ] Aucun changement de forme : les routes BFF relaient déjà `GET`, `POST` et `PATCH`, ainsi que `taille` pour l’historique.
- [ ] `relais-api.ts` : préfixer `Location` de `/api` (déjà listé au lot 2).
- [ ] Mode démo : avec `Demo__Activer=true`, les 35 dossiers existent aussi côté API, mais sans RDV (voir les écarts).

## Lot 4 : rendez-vous

Routes relayées telles quelles par `relayerVersApi` (`app/api/rendez-vous/**`), déjà écrites pour le mode réel. Les contrôles du BFF (`protegerRoute`, `ROLES_PRISE_RDV`, `ROLES_STATUT`, id, `If-Match`, `lireDemandeRdv`, `lireDemandeReprogrammation`, plage de dates) restent en place. L’API les refait tous, dans le même ordre et avec les mêmes messages, puis applique les règles de `lib/regles-rdv.ts` et `lib/regles-creneau.ts`.

### Formes JSON

`RendezVous` (liste, fiche, et réponse de toutes les mutations), dans l’ordre des champs de `lib/types.ts`, avec des `null` explicites :

```json
{
  "id": "01a2bf22-98b4-7c4e-af64-584be6809d64",
  "patient": { "id": "0193f7a0-0001-7000-8000-000000000412", "nom": "Kouassi", "prenoms": "Aya", "telephone": "+2250708123456", "sexe": "Femme", "dateNaissance": "1981-03-14" },
  "medecin": { "id": "0193f7a0-0000-7000-8000-000000000001", "nom": "N’Guessan", "prenoms": "Paul", "specialite": "Médecine générale" },
  "debut": "2026-12-30T08:30:00Z",
  "fin": "2026-12-30T09:00:00Z",
  "motif": "Contrôle tension",
  "precisions": null,
  "statut": "Planifie",
  "motifAnnulation": null,
  "commentaireAnnulation": null,
  "rappelSms": true,
  "creePar": "Yapi Adjoua",
  "creeLe": "2026-12-29T00:10:45Z",
  "arriveLe": null,
  "version": "16383"
}
```

- `Creneau` : `{ "debut": "…Z", "fin": "…Z", "disponible": true }`.
- **409 `creneau-pris`** : extension `creneauxProposes`, les 3 prochains créneaux libres du même médecin (`Creneau[]`, au plus 3, jamais passés ni au-delà de 90 jours).
- **409 `etat-incompatible`** et **422 `creneau-invalide`** : extension `raison`, une valeur de `RAISONS_REFUS`, et le `detail` de `MESSAGES_REFUS`.
- **400 de la prise et de la reprogrammation** : titre « Requête invalide », `errors.{champ}` (patientId, medecinId, debut, motif, precisions, rappelSms, dans cet ordre), et un `detail` qui met les messages bout à bout, comme `demandeInvalide`.

### Routes

| Route | Rôles | Réponses |
|---|---|---|
| `GET /rendez-vous?du=&au=[&medecinId=]` | tous | 200 `RendezVous[]` (début dans la plage, tous statuts, tri par début puis id) · 400 (dates, du > au, plus de 31 jours, medecinId) · 403 Médecin : `medecinId` d’un confrère, ou compte sans fiche. Sans `medecinId`, un Médecin reçoit les siens. |
| `GET /rendez-vous/{id}` | tous | 200 + `ETag` · 400 id → 404 → 403 (RDV d’un confrère). |
| `POST /rendez-vous` | Secrétaire, Admin | 201 + `ETag` + `Location` · 400 (`errors`, puis « Ce patient n’existe pas. », « Ce médecin n’existe pas. ») → 422 `creneau-invalide` → 409 `creneau-pris` (journalisé « Conflit de créneau ») → 409 `patient-indisponible`. Médecin : 403 avant tout 400. |
| `PATCH /rendez-vous/{id}/creneau` | Secrétaire, Admin | `{ debut }`, `If-Match` · 200 + `ETag` · 400 (id, If-Match, debut) → 404 → 409 `version-perimee` → 409 `etat-incompatible` (`statut-non-planifie`, `rdv-commence`, `patient-arrive`) → 422 (`creneau-identique`, puis les règles de la prise) → 409 `creneau-pris` / `patient-indisponible`. |
| `POST` / `DELETE /rendez-vous/{id}/arrivee` | Secrétaire, Admin | sans corps, `If-Match` · 200 + `ETag` · 400 → 404 → 409 version → 409 (`statut-non-planifie`, `pas-aujourdhui`, `deja-arrive`, `non-arrive`). |
| `POST /rendez-vous/{id}/statut` | tous (Médecin : les siens) | `{ statut: "Honore" \| "Absent" }`, `If-Match` · 200 + `ETag` · 400 → 404 → 403 → 409 version → 409 (`statut-non-planifie`, `pas-commence`, `patient-arrive`). |
| `POST /rendez-vous/{id}/annulation` | tous (Médecin : les siens) | `{ motif, commentaire?, prevenirPatient? }`, `If-Match` · 200 + `ETag` · mêmes codes ; 409 (`statut-non-planifie`, `rdv-termine`, `patient-arrive`). |
| `POST /rendez-vous/{id}/restauration` | tous (Médecin : les siens) | sans corps, `If-Match` = version rendue par le changement de statut · 200 + `ETag` · 409 (`aucun-changement`, `restauration-autre-auteur`, `restauration-expiree`, `creneau-repris`), ou 409 `patient-indisponible` si le patient a repris ce moment ailleurs. |
| `GET /medecins/{id}/creneaux?date=AAAA-MM-JJ` | tous (Médecin : sa fiche) | 200 `Creneau[]` (la grille du jour, libres ou pris, passés compris ; `[]` le dimanche) · 400 (id, date) → 403 → 404 → 422 `creneau-invalide` raison `medecin-inactif`. |

Journal, au caractère près comme le magasin de démo :
- actions « Création de RDV », « Reprogrammation de RDV », « Arrivée du patient », « Arrivée annulée », « Statut → Honoré », « Statut → Absent », « Annulation du RDV » (type `Annulation`), « Changement de statut annulé » ;
- « Conflit de créneau » (type `Conflit`, libellé « mar. 8 déc. 10h00 déjà pris · Dr N’Guessan Paul », sans donnée patient) ;
- libellé d’entité « Kouassi Aya · mer. 30 déc. 08h30 ».

Les lectures et les refus (400, 403, 409, 422) ne sont pas journalisés, sauf le conflit de créneau.

### Écarts avec le magasin de démo du front

- **Route des créneaux sans client BFF** : `lib/types.ts` annonce `GET /api/medecins/{id}/creneaux?date=…`, mais aucune route BFF ne la sert aujourd’hui. L’API la fournit ; la brancher est facultatif.
- **Identifiants en GUID**. Les 381 RDV de démo ont des GUID fixes et lisibles : `r-g063` → `0193f7a0-0002-7000-8000-000067303633` (le suffixe en hexadécimal ASCII). Ils passent `RE_ID`. Un `patientId` ou `medecinId` qui n’est pas un GUID (`p-087`) est « manquant ou invalide » (400).
- **Instants à la seconde**, sans millièmes (`2026-12-30T08:30:00Z`). L’API accepte en entrée les millièmes et la forme sans secondes, comme `estInstantIso`.
- **Identité du patient et du médecin** (`regles-patients.md` § 5, `regles-medecins.md` § 6) : pas de recopie dans la ligne du RDV. Les lectures joignent le dossier et la fiche : un changement de nom ou de téléphone est visible aussitôt dans tous les RDV, **sans changer leur version** (aucun formulaire de RDV ouvert n’est périmé). C’est ce que fait la démo, où le RDV pointe le patient.
- **Dates aux limites du calendrier** : un `du`, un `au` ou un `date` de l’année 0001 ou 9999 → 400, comme une date invalide (créneaux, liste des RDV, statistiques, journal). La démo les accepte.
- **SMS** : `rappelSms` et `prevenirPatient` sont enregistrés et journalisés, mais aucun SMS n’est envoyé (`docs/finitions.md`). `prevenirPatient` n’est pas dans la forme `RendezVous`, comme dans `lib/types.ts`.
- **« Maintenant »** est l’horloge réelle. Avec `Demo__Activer=true`, les RDV de démo sont recalés sur la semaine courante (même jour de la semaine, même heure qu’autour du lundi 7 décembre 2026), et leurs statuts sont remis en accord avec l’heure réelle. Voir `docs/hebergement.md` (« Démo hébergée »).
- **Restauration** : le changement mémorisé vit dans une table à part (`changements_statut_rdv`), avec la version du RDV juste après le changement. Il est oublié à la restauration, ou remplacé par le changement suivant, ou supprimé par le recalage de la démo.

### Points à brancher

- [ ] Aucun changement de forme : les routes BFF relaient déjà toutes ces routes en mode réel.
- [ ] `relais-api.ts` : préfixer `Location` de `/api` (déjà listé au lot 2).
- [ ] Facultatif : une route BFF `GET /api/medecins/[id]/creneaux` qui relaie `GET /medecins/{id}/creneaux?date=`.
- [ ] Mode démo : avec `Demo__Activer=true`, les 381 RDV existent aussi côté API, calés sur la semaine courante.

## Lot 5 : statistiques et journal d’audit

Trois routes en lecture, **Admin uniquement**, relayées telles quelles par `relayerVersApi` (`app/api/statistiques/activite`, `app/api/audit`, `app/api/audit/[id]`). L’API refait tous les contrôles du BFF, avec les mêmes messages.

La Secrétaire et le Médecin n’ont pas de route de statistiques : leurs tableaux de bord lisent `GET /rendez-vous?du=&au=` et `GET /medecins`, déjà limités à leur périmètre.

### Formes JSON

`StatistiquesActivite` :

```json
{
  "du": "2026-12-28",
  "au": "2027-01-02",
  "total": 69,
  "parStatut": { "Planifie": 23, "Honore": 31, "Annule": 9, "Absent": 6 },
  "aRenseigner": 0,
  "periodePrecedente": { "du": "2026-12-21", "au": "2026-12-26", "total": 61 },
  "parJour": [{ "jour": "2026-12-28", "total": 19 }],
  "parHeure": null,
  "parMedecin": [{ "medecin": { "id": "0193f7a0-0000-7000-8000-000000000001", "nom": "N’Guessan", "prenoms": "Paul", "specialite": "Médecine générale" }, "total": 26, "annules": 3 }],
  "medecins": { "actifs": 5, "total": 6, "inactifs": [{ "medecin": { "id": "…", "nom": "Ehui", "prenoms": "Clarisse", "specialite": "Médecine générale" }, "motif": "En congé jusqu’au lundi 14 décembre" }] },
  "nouveauxPatients": 0
}
```

- `parStatut` : les quatre clés, toujours. `parJour` : tous les jours sauf le dimanche, zéros compris.
- `parHeure` : `null` au-delà d’un jour ; sinon `[{ "heure": "08:00", "total": 3 }, …]`, de 08h à 16h, élargi si un RDV commence en dehors.

`PageResult<AuditEntry>` (liste) ; `GET /audit/{id}` renvoie un seul élément, de la même forme :

```json
{
  "items": [{
    "id": "01a2c9f1-…",
    "reference": "AUD-20261230-0037",
    "date": "2026-12-30T17:30:50Z",
    "utilisateur": { "id": "01a2995e-…", "nomComplet": "Kouadio Serge", "role": "Admin" },
    "type": "Connexion",
    "action": "Connexion",
    "entite": { "type": "Session", "id": "01a2c9f1-…", "libelle": "Session ouverte" },
    "poste": null,
    "adresseIp": "10.0.0.31"
  }],
  "total": 1, "page": 1, "taillePage": 20
}
```

- `changements` et `champsInchanges` sont **absents** quand il n’y en a pas (et non vides), comme dans `lib/types.ts`.
- `utilisateur.id` et `role` valent `null` pour une tentative de connexion d’une adresse inconnue.

### Routes

| Route | Réponses |
|---|---|
| `GET /statistiques/activite?periode=jour\|semaine\|mois&date=` ou `?du=&au=` | 200 · 401 → 403 → 400 (formes mêlées, `periode`, `date`, plage inversée ou de plus de 31 jours). |
| `GET /audit?page=&taille=&utilisateur=&type=&du=&au=` | 200, du plus récent au plus ancien · 401 → 403 → 400 (page et taille, utilisateur, type, période, dans cet ordre). `taille` : 20 par défaut, 50 au plus ; période de 366 jours au plus. Une page au-delà de la dernière : 200, `items: []`, `total` exact. |
| `GET /audit/{id}` | 200 · 401 → 403 → 400 id → 404. |
| `POST`, `PUT`, `PATCH`, `DELETE` sur `/audit` | 405 : le journal est en ajout seul. |

Les lectures du journal et des statistiques ne sont pas journalisées.

### Écarts avec le magasin de démo du front

Constatés en lançant les six scripts `scripts/verif/`, sans les modifier, contre l’API (horloge calée au 7 décembre 2026, 09h20) : 322 contrôles réussis, 22 en échec, pour cinq raisons.

| Raison | Contrôles | Que faire |
|---|---|---|
| Statuts de démo remis en accord avec l’heure (lot 4) : deux RDV de 09h00, encore en cours à 09h20, sont `Planifie` et non `Absent`. Semaine : 57 planifiés, 0 absent, `aRenseigner` 2, au lieu de 55, 2 et 0. | 4 (stats) | Rien : les totaux sont identiques. |
| Identifiant qui n’est pas un GUID (`a-999`, `p-999`) : 400 au lieu de 404. Un GUID inconnu donne bien 404. | 7 (patients, rdv, admin, audit) | Adapter les scripts. |
| Instants à la seconde, sans `.000`. | 3 (rdv) | Adapter les scripts. |
| Redirections de pages (`proxy.ts`), servies par le front. | 4 (admin) | À rejouer sur le front branché. |
| Connexions réussies inscrites au journal (`regles-auth.md` § 9), ce que la démo ne fait pas : la ligne la plus récente est « Connexion ». | 4 (admin, compte) | Voir le point ci-dessous. |

Autres écarts :

- **Filtre `utilisateur`** : un GUID. Un ancien lien `?utilisateur=u-ya` donne 400 ; un GUID inconnu donne une liste vide.
- **Journal vide au premier démarrage** : les 26 entrées d’historique de la démo ne sont pas semées. Les `reference` suivent le numéro de l’API.
- **`poste`** vaut toujours `null` : l’API ne connaît que l’adresse IP.
- **« Nouveaux patients »** vaut 0 hors de décembre 2026, et le Dr Ehui reste « En congé jusqu’au lundi 14 décembre » : ces dates de démo ne sont pas recalées (`docs/finitions.md`, « mode vitrine »).
- **Décembre 2026 compte 158 RDV**, comme `tests-stats.sh` ; le cahier des charges écrit 154 (`docs/finitions.md`).

### Points à brancher

- [ ] Aucun changement de forme : les trois routes BFF relaient déjà en mode réel.
- [ ] **Écran du journal : vérifier l’affichage des connexions réussies**, que l’API inscrit à chaque connexion. À la lecture du code du front, `type: "Connexion"` est connu (`TYPES_AUDIT`, et `TYPE_AUDIT_META` : libellé « Connexion », icône `login`). Reste à contrôler à l’écran :
  - la ligne affiche « Connexion », « Session ouverte » (la démo écrit « Poste Accueil 1 ») et l’auteur avec son rôle ;
  - le détail n’affiche ni tableau avant / après ni lien (`lienEntiteAudit` renvoie `null` pour une `Session`, même avec un `entite.id`), et « Poste » montre l’adresse IP seule ;
  - le filtre « Connexion » les retrouve ;
  - les entrées « Connexion bloquée » et « Session révoquée » portent le type `ConnexionRefusee`, donc la pastille « Échec » ;
  - elles sont nombreuses : décider si l’écran doit les masquer par défaut.

## Récapitulatif : passer de la démo à l’API

Tout ce que le BFF doit changer, dans l’ordre conseillé. Les détails sont dans les sections de chaque lot.

### 1. Configuration

- [ ] `API_URL` : adresse de l’API, lue côté serveur uniquement.
- [ ] Clé du BFF (par exemple `API_CLE_BFF`), égale à `Bff__Cle`. L’ajouter à `.env.example`, sans valeur.
- [ ] `AUTH_MODE` : autre chose que `demo`. `DEMO_MAINTENANT` est alors ignorée et `horlogeFigee()` renvoie `null` : le front passe à l’heure réelle, comme l’API.
- [ ] `SESSION_SECRET` : gardé. Il ne sert aujourd’hui qu’à **signer** le cookie ; il faut maintenant le **chiffrer** (point 3).

### 2. `lib/server/relais-api.ts`

`relayerVersApi` répond 501 aujourd’hui. À écrire, une seule fois pour toutes les routes :

- [ ] URL = `API_URL` + chemin construit par le route handler, jamais recopié de l’URL entrante ; `redirect: "error"`, `cache: "no-store"` et un délai maximal.
- [ ] En-têtes envoyés : `X-Cle-Bff`, `X-Ip-Client`, `Authorization: Bearer`, `Accept`, `Content-Type`, `If-Match`. Jamais le `Cookie` ni l’`Authorization` du navigateur.
- [ ] `X-Ip-Client` : l’IP donnée par le proxy de confiance (`X-Forwarded-For`). Sans elle, tous les utilisateurs partagent l’IP du BFF, donc la limite de 30 connexions par 5 minutes.
- [ ] Méthode, corps et paramètres d’URL utiles relayés ; `POST` et `DELETE` sans corps acceptés (arrivée, restauration, réinitialisation).
- [ ] Réponse : statut et corps tels quels, y compris un 204 sans corps. En-têtes recopiés : `Content-Type`, `ETag`, `Retry-After` et `Location`, ce dernier **préfixé de `/api`**.
- [ ] API injoignable ou délai dépassé : 502 ou 503 en ProblemDetails, sans détail technique.
- [ ] 401 de l’API : un seul rafraîchissement, puis la requête rejouée une fois ; sinon cookie supprimé et 401. **Ne pas le faire si `title` vaut « Client non autorisé »** : c’est la clé du BFF qui est fausse, pas la session.
- [ ] Ne jamais journaliser les corps : ils portent des données patient, des jetons ou un mot de passe temporaire.

### 3. `lib/server/session.ts` et le cookie

- [ ] Cookie httpOnly **chiffré** (et non seulement signé), avec les jetons, leurs échéances, `utilisateur` et `doitChangerMotDePasse`. Vérifier qu’il tient dans les 4 Ko d’un cookie.
- [ ] `ouvrirSession` renvoie `null` hors démo : elle doit appeler `POST /auth/connexion`, et pouvoir rendre un 400, un 401 ou un 429 avec `Retry-After`, et pas seulement `null`.
- [ ] `lireEtatSession` se fie au seul cookie hors démo : c’est l’API qui fait foi à chaque appel. Une révocation est donc vue au premier appel de données, et l’état du compte est relu à chaque rafraîchissement.
- [ ] Un Server Component ne peut pas écrire de cookie : le rafraîchissement se fait dans `proxy.ts` ou dans un route handler, jamais dans une page.
- [ ] Rafraîchissements **sérialisés** par session : le jeton est à usage unique, et le second appel parallèle reçoit 401. Avec plusieurs instances du BFF, un verrou en mémoire ne suffit pas.
- [ ] Durées : 15 min pour l’accès, 30 min d’inactivité, 8 h au plus. La démo ne connaît que les 8 h : l’expiration après 30 min est nouvelle pour l’utilisateur.
- [ ] `gen` (génération) disparaît du cookie : elle est dans le jeton d’accès, et l’API la contrôle.

### 4. Routes `/api/auth/*`

- [ ] **Connexion** : relayer 400, 401 et 429 (avec `Retry-After`) ; sur 200, poser le cookie et répondre `{ id, nomComplet, role, doitChangerMotDePasse }`, **sans les jetons**.
- [ ] **Déconnexion** : envoyer `{ jetonRafraichissement }`, ignorer la réponse, supprimer le cookie, répondre 204.
- [ ] **Mot de passe** : l’API répond **200 avec de nouveaux jetons** ; réécrire le cookie, puis répondre **204**. Relayer le corps du 200 enverrait les jetons au navigateur.
- [ ] **Session** : lue dans le cookie, sans appel à l’API. **Compte** : `GET /auth/compte`, simple relais.

### 5. Données et liens

- [ ] Identifiants en GUID partout : les liens et favoris de la démo (`?patient=p-412`, `?utilisateur=u-ya`) ne marchent plus.
- [ ] Versions (`ETag`) opaques, instants à la seconde : déjà acceptés par le front.
- [ ] Facultatif : une route BFF `GET /api/medecins/[id]/creneaux`.
- [ ] Écran du journal : vérifier les connexions réussies (lot 5).

### 6. Contrôles gardés par le BFF

- [ ] Origine (`Origin`), cookie, CSP et en-têtes destinés au navigateur : l’API ne les connaît pas.
- [ ] `protegerRoute` et les contrôles de forme restent utiles (réponse plus rapide), mais ne protègent plus seuls : l’API refait tout.

### 7. Vérification

- [ ] Lancer l’API avec `Demo__Activer=true` sur une base jetable, puis les scripts `scripts/verif/` contre le front branché.
- [ ] Adapter les scripts : GUID au lieu de `p-412`, dates de la semaine courante au lieu du 7 décembre, instants sans `.000`, connexions dans le journal.
- [ ] Essayer à la main : expiration après 30 min, deux onglets qui rafraîchissent ensemble, compte désactivé pendant une session, mot de passe temporaire, API arrêtée.
- [ ] Une fois l’API branchée, garder ou retirer le magasin de démo (`lib/server/demo/`) : décision du front.
