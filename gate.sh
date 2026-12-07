#!/usr/bin/env bash
# The single local authority for ReLib. Builds the whole monorepo, verifies formatting, and runs
# every suite except the network-dependent Modrinth integration cases, which have their own
# scheduled workflow.
set -euo pipefail
cd "$(dirname "$0")"

export MSBUILDDISABLENODEREUSE=1

dotnet build ReLib.slnx --configuration Release --nologo
dotnet format ReLib.slnx --verify-no-changes --no-restore
dotnet test ReLib.slnx --configuration Release --no-build --nologo \
  --filter "Category!=Integration" -m:1

printf '\n\033[32mRELIB GATE GREEN\033[0m\n'
