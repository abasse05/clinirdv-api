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
