#!/usr/bin/env bash
# Tests and publishes the self-contained Windows apps from macOS, Linux, or Git Bash.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../windows"
DOTNET="${DOTNET:-dotnet}"
"$DOTNET" test Tests/Tests.csproj
for arch in x64 arm64; do
  "$DOTNET" publish App/App.csproj -c Release -r "win-$arch" -o "../dist/windows-$arch"
done
