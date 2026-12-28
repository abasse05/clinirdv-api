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
- **RDV à reprogrammer** : tant que le lot Rendez-vous n’est pas livré, `GET /medecins/{id}/a-reprogrammer` renvoie `[]` et `PATCH /medecins/{id}` ne répond jamais 409 `rdv-a-reprogrammer`. Le 409, `rdvConfirmes` et le journal « · N RDV à reprogrammer (confirmé) » sont prêts. Le branchement passe par `ISourceRendezVousMedecin` (Infrastructure).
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
- **Tant que le lot Rendez-vous n’est pas livré** (point d’extension `ISourceRendezVousPatient`) :
  - `dernierRdv` et `prochainRdv` valent `null` ;
  - l’historique est vide et `derniereVisite` vaut `null` ;
  - un Médecin ne voit **aucun** patient : liste vide, et 403 sur toute fiche et tout historique.

  Les règles sont prêtes et testées avec une source de RDV en mémoire.
- **« Maintenant »** est l’horloge réelle du serveur, pas le 7 décembre 2026 de la démo. `nouveauxCeMois` compte le mois civil en cours : les 7 dossiers de démonstration créés en décembre 2026 ne comptent que ce mois-là.
- **Numéro de dossier** : avec `Demo__Activer=true`, le premier dossier créé reçoit P-00713, comme dans la démo. Sans démo, la numérotation commence à P-00001. Le départage du tri utilise le numéro entier, ce qui revient au même tant que les numéros ont 5 chiffres.
- **`doublonsConfirmes`** : comparés comme des GUID (sans tenir compte de la casse). Un identifiant qui n’est pas un GUID est accepté s’il passe `[A-Za-z0-9_-]{1,64}`, mais il ne confirme rien.
- **Recopie dans les RDV** (`regles-patients.md` § 5) : sans objet tant que les RDV n’existent pas. Le point est noté dans `ISourceRendezVousPatient`.

### Points à brancher

- [ ] Aucun changement de forme : les routes BFF relaient déjà `GET`, `POST` et `PATCH`, ainsi que `taille` pour l’historique.
- [ ] `relais-api.ts` : préfixer `Location` de `/api` (déjà listé au lot 2).
- [ ] Mode démo : avec `Demo__Activer=true`, les 35 dossiers existent aussi côté API, mais sans RDV (voir les écarts).
