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
