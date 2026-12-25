param(
    [string]$BepInExDirectory = "D:\steam\steamapps\common\Potato Please\BepInEx",
    [switch]$NoInstall
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Coop4Fix\PotatoPlease.Coop4Fix.csproj'
if (!(Test-Path $project)) { throw "Project not found: $project" }
$core = Join-Path $BepInExDirectory 'core'
foreach ($file in @('BepInEx.Core.dll','BepInEx.Unity.IL2CPP.dll','0Harmony.dll','Il2CppInterop.Runtime.dll')) {
    $path = Join-Path $core $file
    if (!(Test-Path $path)) { throw "Missing dependency: $path" }
}
dotnet build $project -c Release -p:BepInExDir="$BepInExDirectory"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }
$out = Join-Path $PSScriptRoot 'Coop4Fix\bin\Release\net6.0\PotatoPlease.Coop4Fix.dll'
if (!(Test-Path $out)) { throw "Build output not found: $out" }

Write-Host "Built: $out" -ForegroundColor Green
if ($NoInstall) {
    Write-Host "Copy this DLL to: $BepInExDirectory\plugins" -ForegroundColor Cyan
    return
}

$plugins = Join-Path $BepInExDirectory 'plugins'
if (!(Test-Path $plugins)) { throw "Plugins directory not found: $plugins" }

# The old handshake probe and the new fix patch the same game methods; keeping both
# would apply the 4-player fix twice. Coop4Patch v0.2 and Coop4UIExpansion v0.8 stay untouched.
$probe = Join-Path $plugins 'PotatoPlease.Coop4HandshakeProbe.dll'
if (Test-Path $probe) {
    Remove-Item $probe -Force
    Write-Host "Removed old test plugin: $probe" -ForegroundColor Yellow
}

Copy-Item $out $plugins -Force
Write-Host "Installed: $(Join-Path $plugins 'PotatoPlease.Coop4Fix.dll')" -ForegroundColor Green
