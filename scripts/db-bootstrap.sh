#!/usr/bin/env bash
#
# Apply the local schema, procedures and seed data to a SQL Server instance.
# The connection string can be supplied with the CONSOLEFORGE_* variable or as
# the first argument. Defaults to the docker-compose instance.
#
# Usage:
#   scripts/db-bootstrap.sh
#   scripts/db-bootstrap.sh 'Server=...;Database=...;...'
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

DEFAULT_CONNECTION='Server=localhost,1433;Database=ConsoleForge;User Id=sa;Password=ConsoleForge!Passw0rd;Encrypt=True;TrustServerCertificate=True'
export CONSOLEFORGE_ConnectionStrings__ConsoleForge="${1:-${CONSOLEFORGE_ConnectionStrings__ConsoleForge:-$DEFAULT_CONNECTION}}"

APP=(dotnet run --project src/ConsoleForge.App --)

echo "== db check =="
"${APP[@]}" --no-color db check

echo "== db init =="
"${APP[@]}" --no-color db init

echo "== customer list =="
"${APP[@]}" --no-color customer list

echo "database bootstrap: ok"
