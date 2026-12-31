# Builds KrosPlus.dll against the game's own assemblies (they are not in this repository).
# Needs the .NET SDK. Pass -Managed with the game's Managed folder (...\Krosmaga_Data\Managed).
param([Parameter(Mandatory = $true)][string]$Managed)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
if (-not (Test-Path (Join-Path $Managed "Main.dll"))) { throw "Krosmaga's Managed folder not found: $Managed" }
$dotnet = (Get-Command dotnet).Source
$csc = Get-ChildItem (Join-Path (Split-Path $dotnet) "sdk\*\Roslyn\bincore\csc.dll") | Sort-Object FullName | Select-Object -Last 1
New-Item -ItemType Directory -Force build | Out-Null
# The version is the installer's (cli/KrosPlus.Cli.csproj), so both always say the same.
$version = ([xml](Get-Content ..\cli\KrosPlus.Cli.csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "no <Version> in cli/KrosPlus.Cli.csproj" }
Set-Content build\Version.cs "[assembly: System.Reflection.AssemblyVersion(""$version"")]"
$names = "mscorlib","netstandard","System","System.Core","UnityEngine","UnityEngine.CoreModule","UnityEngine.IMGUIModule",
         "UnityEngine.InputLegacyModule","UnityEngine.UIModule","UnityEngine.AnimationModule","UnityEngine.UI","UnityEngine.TextRenderingModule",
         "UnityEngine.PhysicsModule","UnityEngine.UnityWebRequestModule","Newtonsoft.Json","Main","Ankama.OMG.Data","Ankama.Utilities","Ankama.SpinConnection","Ankama.OMG.Protocol","Google.Protobuf"
$refs = $names | ForEach-Object { "-r:" + (Join-Path $Managed "$_.dll") }
$src = @(Get-ChildItem src\*.cs) + @(Get-ChildItem ..\sim -Recurse -Filter *.cs) | ForEach-Object { $_.FullName }
$src += (Resolve-Path build\Version.cs).Path
& dotnet $csc.FullName -nologo -nostdlib -noconfig -target:library -unsafe -langversion:9 -optimize -deterministic `
  -nowarn:CS1701,CS1702 -out:build\KrosPlus.dll -resource:..\sim\judge.net,judge.net @refs @src
if ($LASTEXITCODE -ne 0) { throw "build failed" }
"built mod\build\KrosPlus.dll $version"
