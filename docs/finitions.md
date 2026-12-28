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
  - l’extension `pg_trgm`, pour les index de recherche.
- **Ce qui est vérifié** :
  - PostgreSQL 16 local (Ubuntu) : migration appliquée par le rôle `devapi`, propriétaire de la base ;
  - tests d’intégration : réussis, sur une base locale jetable.
- **À faire** sur l’hébergeur retenu (`docs/hebergement.md` : `postgres:16-alpine` sur VPS, ou Neon) :
  - vérifier que le serveur est compilé avec ICU : `SELECT count(*) FROM pg_collation WHERE collprovider = 'i';` doit être non nul ;
  - vérifier que `pg_trgm` est disponible : `SELECT * FROM pg_available_extensions WHERE name = 'pg_trgm';` ;
  - vérifier que le rôle de l’API peut créer l’extension (propriétaire de la base, ou extension créée d’avance par un administrateur) ;
  - lancer la commande `migrer` sur une base de préproduction avant la vraie.

## Lot RDV : données de démo à dates relatives

**À livrer avec le lot Rendez-vous.**

- **Besoin** : les données de démo (RDV, statistiques) doivent être créées à des dates relatives au jour courant, pour que la démo du portfolio reste vivante.
- **Contrainte** : l'horloge de l'API reste l'heure réelle (`TimeProvider.System`). On ne fige pas « maintenant » au 7 décembre 2026 comme le front.
- **À faire** : le seed calcule les dates des RDV de démonstration à partir du jour courant, au lieu de reprendre les dates fixes de `lib/demo.ts`.
