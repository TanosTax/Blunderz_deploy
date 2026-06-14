#!/bin/sh
set -e

# Official entrypoint in background (handles initdb on first run, etc.)
docker-entrypoint.sh "$@" &
child=$!

until pg_isready -U "${POSTGRES_USER:-postgres}" -d "${POSTGRES_DB:-postgres}" -q 2>/dev/null; do
  sleep 1
done

# Volume keeps the old password after POSTGRES_PASSWORD env changes — sync on every start.
escaped_pw=$(printf '%s' "$POSTGRES_PASSWORD" | sed "s/'/''/g")
psql -v ON_ERROR_STOP=1 -U "${POSTGRES_USER:-postgres}" -d "${POSTGRES_DB:-postgres}" \
  -c "ALTER USER \"${POSTGRES_USER:-postgres}\" WITH PASSWORD '${escaped_pw}';"

wait $child
