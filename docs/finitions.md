# Finitions de l’API

Fonctions prévues par le cahier des charges (`../../NextJS/clinirdv-web/docs/api/`) mais pas encore livrées, avec ce qu’il faut pour les faire. Une entrée sort de cette liste quand elle est livrée et testée.

## Déblocage d’un compte par l’Admin

**À livrer avec un écran côté front.**

- **Règle** (`regles-auth.md` § 3) : « L’Admin peut débloquer un compte (remise à zéro des compteurs de ce compte). L’action est inscrite au journal d’audit. »
- **Pourquoi elle attend** : aucune route BFF ni aucun écran ne l’appelle aujourd’hui (`app/api/comptes/**`, `/admin/comptes`). La livrer seule ferait une route sans client, donc non vérifiable de bout en bout.
- **Ce qui existe déjà** : les compteurs sont dans `tentatives_connexion`, avec une clé (IP, e-mail) et un index sur `email` prévu pour ce déblocage (`Persistance/Configurations.cs`, `ConfigurationTentativesConnexion`).
- **À faire** :
  - route proposée : `POST /comptes/{id}/deblocage`, Admin, sans corps et sans `If-Match` (elle ne modifie pas le compte lui-même) ;
  - réponses : 204, 400 id, 404 ;
  - dans `ServiceComptes`, supprimer toutes les lignes `tentatives_connexion` de l’e-mail du compte, toutes IP confondues ;
  - journal : type `Compte`, entité `Utilisateur` (libellé = e-mail), action « Compte débloqué » ;
  - tests : 5 échecs → 429, déblocage → connexion possible depuis la même IP, entrée au journal, 403 pour Secrétaire et Médecin ;
  - côté front : un bouton « Débloquer » sur la fiche du compte (`/admin/comptes?compte=`), visible pour tous les comptes (l’API ne dit pas si un compte est bloqué, pour ne rien révéler), et la route BFF correspondante.

## Journaliser les consultations de dossiers patients

**À livrer avec un écran côté front.**

- **Besoin** : savoir qui a ouvert quel dossier, et quand.
- **Pourquoi elle attend** : `regles-patients.md` § 8 ne journalise pas les lectures (liste, fiche, historique), et aucun écran ne montre ces consultations aujourd’hui. Les inscrire dans `journal_audit` gonflerait le journal de l’Admin sans écran pour les filtrer.
- **Ce qui existe déjà** : `ServicePatients.LireAsync` et `HistoriqueAsync` (`Infrastructure/Patients/`) connaissent l’acteur (compte, rôle, IP) et le dossier. Il suffit d’y ajouter l’inscription.
- **À faire** :
  - décider du contenu avec le front : un nouveau type d’audit (`Consultation`), ou une table à part ;
  - aucune donnée patient au-delà du libellé (nom et numéro de dossier) ;
  - décider s’il faut regrouper les consultations répétées (même compte, même dossier, quelques minutes) ;
  - prévoir le filtre côté écran Journal et les tests (fiche lue → une entrée ; liste → aucune).

## Lot déploiement : PostgreSQL de l’hébergeur

**À vérifier avant la mise en ligne.**

- **Besoin** : la migration `Lot3Patients` crée :
  - la collation ICU `fr_base` (`fr-u-ks-level1`, non déterministe), pour le tri des patients ;
  - l’extension `pg_trgm`, pour les index de recherche ;
  - et la migration `Lot4RendezVous`, l’extension `btree_gist`, pour les contraintes d’exclusion des RDV.
- **Ce qui est vérifié** :
  - PostgreSQL 16 local (Ubuntu) : migration appliquée par le rôle `devapi`, propriétaire de la base ;
  - tests d’intégration : réussis, sur une base locale jetable.
- **À faire** sur l’hébergeur retenu (`docs/hebergement.md` : `postgres:16-alpine` sur VPS, ou Neon) :
  - vérifier que le serveur est compilé avec ICU : `SELECT count(*) FROM pg_collation WHERE collprovider = 'i';` doit être non nul ;
  - vérifier que `pg_trgm` et `btree_gist` sont disponibles : `SELECT name FROM pg_available_extensions WHERE name IN ('pg_trgm', 'btree_gist');` ;
  - vérifier que le rôle de l’API peut créer les extensions (propriétaire de la base, ou extension créée d’avance par un administrateur) ;
  - lancer la commande `migrer` sur une base de préproduction avant la vraie.

## Lot déploiement : mode vitrine de la démo

**À décider avant la mise en ligne de la démo du portfolio.**

- **Besoin** : réinitialisation complète et nocturne de la démo (comptes et mots de passe de démo, médecins, patients, RDV), et purge des données créées par les visiteurs, pour qu’un visiteur ne puisse pas casser la démo pour le suivant. Le journal d’audit reste en ajout seul (ou est purgé entièrement en mode vitrine, à décider).
- **Ce qui existe déjà** (lot 4, `docs/hebergement.md`, « Démo hébergée ») :
  - `reinitialiser-demo` recale les seuls RDV de démo sur la semaine courante, et ne touche jamais aux RDV des visiteurs ;
  - le seed (`SeedDemo`) recrée les comptes, fiches et dossiers absents, mais ne remet pas d’aplomb ceux qu’un visiteur a modifiés (mot de passe changé, compte désactivé, fiche ou dossier édités).
- **À faire** :
  - une commande distincte (par exemple `vitrine-demo`), refusée hors environnement `Demo`, qui remet les comptes, fiches et dossiers de démo dans leur état d’origine (mots de passe compris, sessions révoquées) ;
  - supprimer les RDV, dossiers, fiches et comptes créés par les visiteurs (tout ce qui n’a pas un identifiant de démo). Ce serait la seule exception à « comptes jamais supprimés », réservée à ce mode, et à écrire noir sur blanc ;
  - trancher pour le journal d’audit : le garder en ajout seul (il grossit, et ses entrées pointent des éléments disparus), ou le vider entièrement en mode vitrine. Dans ce cas, la règle « aucun code qui supprime une `EntreeAudit` » de CLAUDE.md doit recevoir une exception explicite ;
  - recaler aussi, par rapport au jour courant, deux dates que `reinitialiser-demo` laisse en décembre 2026 :
    - la **date de création des patients de démo** (`cree_le`) : sinon « Nouveaux patients » vaut 0 dès janvier 2027 dans les statistiques, et `nouveauxCeMois` aussi dans la liste des patients ;
    - la **date de retour du Dr Ehui** (`date_retour`, 14 décembre 2026) : sinon la vue d’ensemble affiche « En congé jusqu’au lundi 14 décembre » alors que cette date est passée ;
  - **décider du journal de démo au démarrage** : il est vide aujourd’hui (seules les connexions et les actions réelles s’y inscrivent). Soit il le reste, soit la réinitialisation le remplit avec les actions qu’elle rejoue (créations, annulations…), datées de façon cohérente avec les RDV recalés. À trancher avec le point précédent sur le journal ;
  - planification nocturne (cron sur le VPS, *Cron Job* sur Render), dans une seule transaction ;
  - tests : un visiteur change le mot de passe d’un compte de démo, crée un patient et un RDV ; après la commande, tout est revenu à l’état d’origine.

## Envoi des SMS (rappel de RDV, patient prévenu d’une annulation)

**À livrer avec un fournisseur de SMS.**

- **Règle** (`regles-rendez-vous.md`) : « Rappel SMS demandé » à la prise (rappel la veille) et « Prévenir le patient par SMS » à l’annulation.
- **Ce qui existe déjà** : `Rdv.RappelSms` et `Rdv.PrevenirPatient` sont enregistrés et journalisés (lot 4). Aucun SMS n’est envoyé.
- **À faire** :
  - choisir un fournisseur (Orange SMS API pour la Côte d’Ivoire, Twilio…) ; secrets en variables d’environnement ;
  - un service hébergé (`BackgroundService`, comme `NettoyageSessions`) qui envoie chaque soir les rappels des RDV planifiés du lendemain, et une file pour les annulations ;
  - une table des envois (RDV, type, instant, statut, erreur), pour ne jamais envoyer deux fois ; écrite hors de la ligne versionnée du RDV ;
  - aucun contenu médical dans le SMS (date, heure, clinique, sans le motif) ; aucun numéro dans les logs ;
  - tests avec un faux fournisseur injecté.

## Pagination du journal d’audit par curseur

**À livrer avec un changement d’écran côté front, si le journal devient très gros.**

- **Aujourd’hui** (lot 5) : `GET /audit?page=&taille=`, en OFFSET. L’écran l’impose : `?page=N` est dans l’adresse, il affiche « 21 – 40 sur N » (donc `total`) et permet de revenir en arrière.
- **Pourquoi elle peut attendre** : sur 300 000 entrées, la première page prend 0,03 ms et la page 9 999, 31 ms. Le comptage total (22 ms) coûte plus que la page.
- **Ce qui existe déjà** : l’ordre est total (`date`, puis `numero`), et les deux index du lot 5 le suivent.
- **À faire** :
  - API : un paramètre `apres` opaque (date et numéro de la dernière entrée lue), `WHERE (date, numero) < (…)`, et une réponse avec `suivant` au lieu de `total` ;
  - front : des boutons « Plus anciennes » et « Plus récentes » au lieu des numéros de page, sans total, ou avec un total calculé à part ;
  - tests : une entrée ajoutée entre deux lectures ne décale rien.

## Côté front : corrections du cahier des charges

- **`docs/api/regles-statistiques.md` § 4** annonce **154** RDV en décembre ; les données de démo en donnent **158**, comme le vérifie `scripts/verif/tests-stats.sh`. Corriger le cahier des charges : le total du mois, les chiffres qui en découlent (répartition par statut, taux d’annulation, RDV par semaine), et la phrase « décembre compte 154 RDV contre 222 en novembre ».
