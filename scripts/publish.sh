#!/usr/bin/env bash
#
# Publish the host and every plugin into a folder layout the host discovers at
# runtime:
#
#   dist/consoleforge
#   dist/plugins/ConsoleForge.Plugins.Customers/
#   dist/plugins/ConsoleForge.Plugins.Diagnostics/
#
# Usage:
#   scripts/publish.sh [rid]
#
# A runtime identifier (for example linux-x64 or osx-arm64) creates a
# self-contained publish; without one the output is framework-dependent.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST="$ROOT/dist"
RID="${1:-}"

cd "$ROOT"
rm -rf "$DIST"

PUBLISH_ARGS=(-c Release --nologo)
if [[ -n "$RID" ]]; then
  PUBLISH_ARGS+=(--runtime "$RID" --self-contained true)
fi

echo "== host =="
dotnet publish src/ConsoleForge.App/ConsoleForge.App.csproj "${PUBLISH_ARGS[@]}" -o "$DIST"

for PLUGIN in \
  plugins/ConsoleForge.Plugins.Customers/ConsoleForge.Plugins.Customers.csproj \
  plugins/ConsoleForge.Plugins.Diagnostics/ConsoleForge.Plugins.Diagnostics.csproj
do
  NAME="$(basename "$PLUGIN" .csproj)"
  echo "== plugin $NAME =="
  dotnet publish "$PLUGIN" "${PUBLISH_ARGS[@]}" -o "$DIST/plugins/$NAME"
done

echo
echo "Published to $DIST"
"$DIST/consoleforge" --version
"$DIST/consoleforge" plugins
