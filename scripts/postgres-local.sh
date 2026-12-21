#!/usr/bin/env bash
# Prépare l'environnement de développement local : base PostgreSQL et user-secrets. Idempotent : relançable sans risque.
#
# Prérequis : PostgreSQL 16 sur localhost:5432, un rôle « devapi » avec le droit CREATEDB, et son mot de passe
# dans ~/.pgpass (lu par psql et par Npgsql : aucun mot de passe dans les user-secrets ni dans le dépôt).
#
# Sur une nouvelle machine, une fois (seul passage qui demande sudo) :
#   sudo -u postgres psql -c "CREATE ROLE devapi LOGIN CREATEDB PASSWORD 'un-mot-de-passe-solide'"
#   sudo -u postgres psql -c "CREATE DATABASE clinirdv OWNER devapi"
#   echo 'localhost:5432:*:devapi:un-mot-de-passe-solide' >> ~/.pgpass && chmod 600 ~/.pgpass
#
# Ce script :
#   1. vérifie la connexion de devapi et crée la base « clinirdv » si elle manque ;
#   2. écrit les user-secrets de l'API : ConnectionStrings:CliniRdv (sans mot de passe), et une clé JWT et une clé BFF
#      de développement si elles manquent ;
#   3. écrit les user-secrets des tests : Tests:Postgres (base de maintenance, où devapi crée et supprime les bases
#      jetables clinirdv_tests_*).
# Les bases jetables des tests sont créées par devapi lui-même : aucun autre rôle n'est nécessaire.
set -euo pipefail

cd "$(dirname "$0")/.."

HOTE="${PGHOST:-localhost}"
PORT="${PGPORT:-5432}"
ROLE="${PGUSER:-devapi}"
BASE="${CLINIRDV_BASE:-clinirdv}"
API="src/CliniRdv.Api"
TESTS="tests/CliniRdv.Tests"

psql_devapi() { psql -h "$HOTE" -p "$PORT" -U "$ROLE" -w -v ON_ERROR_STOP=1 -Atq "$@"; }

echo "1. PostgreSQL ($ROLE@$HOTE:$PORT)"
if ! psql_devapi -d postgres -c "select 1" >/dev/null 2>&1 && ! psql_devapi -d "$BASE" -c "select 1" >/dev/null 2>&1; then
  echo "   Connexion impossible avec le rôle $ROLE : vérifiez le rôle et ~/.pgpass (voir l'en-tête de ce script)." >&2
  exit 1
fi
if psql_devapi -d "$BASE" -c "select 1" >/dev/null 2>&1; then
  echo "   Base $BASE : présente."
else
  psql_devapi -d postgres -c "CREATE DATABASE \"$BASE\""
  echo "   Base $BASE : créée."
fi
echo "   Serveur : $(psql_devapi -d "$BASE" -c 'show server_version')"

CHAINE="Host=$HOTE;Port=$PORT;Database=$BASE;Username=$ROLE"

secret_present() { dotnet user-secrets list --project "$1" 2>/dev/null | grep -q "^$2 = "; }
definir() { dotnet user-secrets set "$2" "$3" --project "$1" >/dev/null; }

echo "2. user-secrets de l'API"
definir "$API" "ConnectionStrings:CliniRdv" "$CHAINE"
echo "   ConnectionStrings:CliniRdv = $CHAINE"
for cle in "Jwt:CleSignature" "Bff:Cle"; do
  if secret_present "$API" "$cle"; then
    echo "   $cle : déjà définie (conservée)."
  else
    definir "$API" "$cle" "$(openssl rand -base64 48)"
    echo "   $cle : générée."
  fi
done

echo "3. user-secrets des tests"
definir "$TESTS" "Tests:Postgres" "$CHAINE"
echo "   Tests:Postgres = $CHAINE (bases jetables clinirdv_tests_* créées par $ROLE)"

echo "Terminé. Appliquer les migrations : dotnet run --project $API -- migrer"
