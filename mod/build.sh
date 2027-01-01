#!/bin/sh
# Builds KrosPlus.dll against the game's own assemblies (they are not in this repository).
# Needs the .NET SDK. Set KROSMAGA_MANAGED to the game's Managed folder if it is not the default.
set -e
cd "$(dirname "$0")"
M="${KROSMAGA_MANAGED:-/Applications/Ankama/Krosmaga/Krosmaga.app/Contents/Resources/Data/Managed}"
[ -f "$M/Main.dll" ] || { echo "Krosmaga's Managed folder not found: $M (set KROSMAGA_MANAGED)"; exit 1; }
SDK=$(dirname "$(dirname "$(command -v dotnet)")")
CSC=$(ls -d /usr/local/share/dotnet/sdk/*/Roslyn/bincore/csc.dll "$SDK"/sdk/*/Roslyn/bincore/csc.dll 2>/dev/null | tail -1)
mkdir -p build
# The version is the installer's (cli/KrosPlus.Cli.csproj), so both always say the same.
V=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' ../cli/KrosPlus.Cli.csproj)
[ -n "$V" ] || { echo "no <Version> in cli/KrosPlus.Cli.csproj"; exit 1; }
printf '[assembly: System.Reflection.AssemblyVersion("%s")]\n' "$V" > build/Version.cs
refs=""
for a in mscorlib netstandard System System.Core System.Numerics UnityEngine UnityEngine.CoreModule UnityEngine.IMGUIModule \
         UnityEngine.InputLegacyModule UnityEngine.UIModule UnityEngine.AnimationModule UnityEngine.UI UnityEngine.TextRenderingModule \
         UnityEngine.PhysicsModule UnityEngine.UnityWebRequestModule Newtonsoft.Json Main Data.Common Ankama.OMG.Data Ankama.Utilities \
         Ankama.SpinConnection Ankama.OMG.Protocol Google.Protobuf; do
  refs="$refs -r:$M/$a.dll"
done
dotnet "$CSC" -nologo -nostdlib -noconfig -target:library -unsafe -langversion:9 -optimize -deterministic \
  -nowarn:CS1701,CS1702 -out:build/KrosPlus.dll -resource:../sim/judge.net,judge.net $refs src/*.cs $(find ../sim -name "*.cs") build/Version.cs
echo "built mod/build/KrosPlus.dll $V"
