#!/bin/sh
# Builds the krosplus executables into dist/: one self-contained file per platform, with the mod
# inside (mod/prebuilt/KrosPlus.dll). Users need nothing else installed.
set -e
cd "$(dirname "$0")"
rm -rf dist
for rid in osx-arm64 osx-x64 win-x64; do
  dotnet publish cli/KrosPlus.Cli.csproj -nologo -v q -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true \
    -p:DebugType=none -o "dist/$rid"
done
mkdir -p dist/release
cp dist/osx-arm64/krosplus dist/release/krosplus-macos-arm64
cp dist/osx-x64/krosplus dist/release/krosplus-macos-x64
cp dist/win-x64/krosplus.exe dist/release/krosplus-windows-x64.exe
ls -l dist/release
