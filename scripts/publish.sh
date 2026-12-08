#!/usr/bin/env bash
# Builds the Windows x64 package from Linux or macOS: dist/SelvaTermica-win-x64.zip
set -euo pipefail
cd "$(dirname "$0")/.."
OUT=dist/SelvaTermica
rm -rf dist && mkdir -p "$OUT"
COMMON=(-c Release -r win-x64 --self-contained true -p:PublishReadyToRun=false -p:DebugType=none)
dotnet publish src/Selva.Service "${COMMON[@]}" -o "$OUT/service"
dotnet publish src/Selva.App "${COMMON[@]}" -o "$OUT/app"
cp scripts/install.ps1 scripts/uninstall.ps1 "$OUT/"
cp README.md "$OUT/LEEME.md"
(cd dist && zip -qr SelvaTermica-win-x64.zip SelvaTermica)
echo "dist/SelvaTermica-win-x64.zip"
