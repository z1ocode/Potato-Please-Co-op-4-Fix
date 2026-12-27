param(
    [string]$BepInExDirectory = "",
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'

$pluginSource = Join-Path $PSScriptRoot 'Coop4Fix\Plugin.cs'
if (!(Test-Path $pluginSource)) { throw "Plugin source not found: $pluginSource" }
$versionMatch = Select-String -Path $pluginSource -Pattern 'PluginVersion\s*=\s*"([^"]+)"' | Select-Object -First 1
if (-not $versionMatch) { throw "PluginVersion not found in $pluginSource" }
$version = $versionMatch.Matches[0].Groups[1].Value

$dll = Join-Path $PSScriptRoot 'Coop4Fix\bin\Release\net6.0\PotatoPlease.Coop4Fix.dll'
if (-not $SkipBuild) {
    $buildArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'build.ps1'), '-NoInstall')
    if ($BepInExDirectory) { $buildArgs += @('-BepInExDirectory', $BepInExDirectory) }
    & powershell @buildArgs
    if ($LASTEXITCODE -ne 0) { throw "build.ps1 failed with exit code $LASTEXITCODE" }
}
if (!(Test-Path $dll)) { throw "Build output not found: $dll" }

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$stage = Join-Path ([System.IO.Path]::GetTempPath()) ("coop4fix_pkg_" + [Guid]::NewGuid().ToString('N'))
$pluginsDir = Join-Path $stage 'BepInEx\plugins'
New-Item -ItemType Directory -Force -Path $pluginsDir | Out-Null

Copy-Item $dll (Join-Path $pluginsDir 'PotatoPlease.Coop4Fix.dll')
$legacyDlls = @('PotatoPlease.Coop4Patch.dll', 'PotatoPlease.Coop4UIExpansion.dll')
foreach ($name in $legacyDlls) {
    $src = Join-Path $PSScriptRoot (Join-Path 'legacy' $name)
    if (!(Test-Path $src)) { throw "Bundled legacy plugin not found: $src" }
    Copy-Item $src (Join-Path $pluginsDir $name)
}
foreach ($name in @('README.md', 'README_EN.md', 'CHANGELOG.md', 'LICENSE', 'NOTICE.txt', 'collect-log.ps1')) {
    $src = Join-Path $PSScriptRoot $name
    if (Test-Path $src) { Copy-Item $src $stage }
}

$zipPath = Join-Path $dist ("PotatoPlease_Coop4Fix_v{0}.zip" -f $version)
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zipPath -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force

$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path ($zipPath + '.sha256') -Value ("{0}  {1}" -f $hash, (Split-Path $zipPath -Leaf)) -Encoding ASCII
Write-Host "Packaged: $zipPath" -ForegroundColor Green
Write-Host "Version:  $version"
Write-Host "SHA256:   $hash"
