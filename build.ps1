param(
    [string]$BepInExDirectory = "D:\steam\steamapps\common\Potato Please\BepInEx"
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'PotatoPlease.Coop4HandshakeProbe.csproj'
if (!(Test-Path $project)) { throw "Project not found: $project" }
$core = Join-Path $BepInExDirectory 'core'
foreach ($file in @('BepInEx.Core.dll','BepInEx.Unity.IL2CPP.dll','0Harmony.dll','Il2CppInterop.Runtime.dll')) {
    $path = Join-Path $core $file
    if (!(Test-Path $path)) { throw "Missing dependency: $path" }
}
dotnet build $project -c Release -p:BepInExDir="$BepInExDirectory"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }
$out = Join-Path $PSScriptRoot 'bin\Release\net6.0\PotatoPlease.Coop4HandshakeProbe.dll'
if (!(Test-Path $out)) { throw "Build output not found: $out" }
Write-Host "Built v1.1.0: $out" -ForegroundColor Green
Write-Host "Copy this DLL to: $BepInExDirectory\plugins" -ForegroundColor Cyan
