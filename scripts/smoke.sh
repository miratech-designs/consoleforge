#!/usr/bin/env bash
#
# Fast, database-free smoke test. Builds the solution, runs unit tests and
# exercises the in-memory provider through the real host and both plugins.
#
# Usage: scripts/smoke.sh
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

APP=(dotnet run --project src/ConsoleForge.App --no-build --)

echo "== build =="
dotnet build ConsoleForge.slnx -v q --nologo

echo "== unit tests =="
dotnet test --solution ConsoleForge.slnx --no-build

echo "== host =="
"${APP[@]}" --version
"${APP[@]}" --no-color help >/dev/null
"${APP[@]}" --no-color commands >/dev/null

echo "== plugins =="
"${APP[@]}" --no-color plugins | grep -q "customers"
"${APP[@]}" --no-color plugins | grep -q "diagnostics"

echo "== diagnostics =="
test "$("${APP[@]}" echo --upper hello world)" = "HELLO WORLD"
"${APP[@]}" --no-color sysinfo >/dev/null
"${APP[@]}" --no-color worker list >/dev/null

echo "== in-memory customers =="
export CONSOLEFORGE_ConsoleForge__Data__Provider=InMemory
"${APP[@]}" --no-color customer list >/dev/null
"${APP[@]}" --json customer list --limit 1 | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["count"] == 1, d'
"${APP[@]}" --no-color customer get 11111111-1111-1111-1111-111111111111 >/dev/null || true
"${APP[@]}" --no-color customer add "Katherine Johnson" katherine@example.com --company NASA >/dev/null
"${APP[@]}" --no-color customer list --search ada | grep -q "Ada Lovelace"
"${APP[@]}" --no-color customer import samples/customers.csv --dry-run | grep -q "Parsed"
"${APP[@]}" --json customer import samples/customers.csv --dry-run | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["dryRun"] is True, d'

echo "== expected failures =="
if "${APP[@]}" --no-color customer delete 11111111-1111-1111-1111-111111111111 >/dev/null 2>&1; then
  echo "delete without --yes unexpectedly succeeded" >&2
  exit 1
fi
if "${APP[@]}" nope >/dev/null 2>&1; then
  echo "unknown command unexpectedly succeeded" >&2
  exit 1
fi

echo "smoke: ok"
