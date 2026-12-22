param(
    [string]$LogPath = "D:\steam\steamapps\common\Potato Please\BepInEx\LogOutput.log",
    [string]$OutFile = (Join-Path $PSScriptRoot "PotatoPlease_HandshakeProbe_log.txt")
)
$ErrorActionPreference = 'Stop'
if (!(Test-Path $LogPath)) { throw "Log not found: $LogPath" }

$pattern = 'HandshakeProbe|Coop4Patch|Coop4 UI Patch|STEAM LOBBY LIMIT|Potato Please Coop4 Handshake Probe'
$hits = Select-String -Path $LogPath -Pattern $pattern -Encoding UTF8
if (-not $hits) { throw "No probe lines found in $LogPath" }

"Probe lines: $($hits.Count)" | Set-Content -Path $OutFile -Encoding UTF8
$hits | ForEach-Object { $_.Line } | Add-Content -Path $OutFile -Encoding UTF8

"Extracted $($hits.Count) lines to $OutFile ($([math]::Round((Get-Item $OutFile).Length / 1KB, 1)) KB)"
