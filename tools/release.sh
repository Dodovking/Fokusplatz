#!/usr/bin/env bash
# Baut die EXE und veröffentlicht sie als GitHub-Release (Version aus der .csproj).
# Aufruf: tools/release.sh "Was ist neu …"
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=$(grep -oP '(?<=<Version>)[^<]+' src/Fokusplatz.Gui/Fokusplatz.Gui.csproj)
OUT=artifacts/release
rm -rf "$OUT" && mkdir -p "$OUT"
dotnet test
dotnet publish src/Fokusplatz.Gui -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -o "$OUT/publish"
cp "$OUT/publish/Fokusplatz.exe" "$OUT/"
(cd "$OUT" && sha256sum Fokusplatz.exe > Fokusplatz.exe.sha256 && zip -q -9 Fokusplatz.zip Fokusplatz.exe)
gh release create "v$VERSION" --title "Fokusplatz $VERSION" --notes "${1:-}" \
  "$OUT/Fokusplatz.exe" "$OUT/Fokusplatz.exe.sha256" "$OUT/Fokusplatz.zip"
