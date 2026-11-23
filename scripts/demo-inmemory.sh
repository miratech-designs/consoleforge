#!/usr/bin/env bash
#
# Run a short scripted tour of the in-memory provider. This demonstrates the
# same commands the interactive shell exposes, without needing SQL Server.
#
# Usage: scripts/demo-inmemory.sh
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

export CONSOLEFORGE_ConsoleForge__Data__Provider=InMemory
APP=(dotnet run --project src/ConsoleForge.App --)

"${APP[@]}" --no-color customer list
"${APP[@]}" --no-color customer get 11111111-1111-1111-1111-111111111111
"${APP[@]}" --no-color customer add "Katherine Johnson" katherine@example.com --company NASA
"${APP[@]}" --no-color customer list --search katherine
"${APP[@]}" --no-color customer import samples/customers.csv --dry-run
"${APP[@]}" --no-color worker list

echo
echo "Run without arguments in a real terminal for the interactive shell:"
echo "  CONSOLEFORGE_ConsoleForge__Data__Provider=InMemory dotnet run --project src/ConsoleForge.App"
