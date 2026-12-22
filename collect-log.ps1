param(
    [string]$LogPath = '',
    [string]$OutFile = ''
)
$ErrorActionPreference = 'Stop'

function Get-SteamRoots {
    $roots = New-Object System.Collections.Generic.List[string]

    $regPaths = @(
        'HKCU:\Software\Valve\Steam',
        'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam',
        'HKLM:\SOFTWARE\Valve\Steam'
    )
    foreach ($reg in $regPaths) {
        try {
            $item = Get-ItemProperty -Path $reg -ErrorAction Stop
            foreach ($prop in @('SteamPath', 'InstallPath')) {
                if ($item.PSObject.Properties[$prop] -and $item.$prop) {
                    $roots.Add([string]$item.$prop)
                }
            }
        } catch { }
    }

    # Steam libraries from libraryfolders.vdf are added in a second pass below.
    return $roots
}

function Add-SteamLibraryRoots {
    param([System.Collections.Generic.List[string]]$Roots)
    $vdfCandidates = New-Object System.Collections.Generic.List[string]
    foreach ($root in @($Roots)) {
        if ($root) { $vdfCandidates.Add((Join-Path $root 'steamapps\libraryfolders.vdf')) }
    }
    foreach ($vdf in $vdfCandidates) {
        if (!(Test-Path $vdf)) { continue }
        try {
            $text = Get-Content -Path $vdf -Raw -ErrorAction Stop
            foreach ($m in [regex]::Matches($text, '"path"\s+"([^"]+)"')) {
                $lib = $m.Groups[1].Value -replace '\\\\', '\'
                if ($lib -and -not $Roots.Contains($lib)) { $Roots.Add($lib) }
            }
        } catch { }
    }
}

function Find-GameLog {
    $candidates = New-Object System.Collections.Generic.List[string]

    if ($env:POTATO_LOG_PATH) { $candidates.Add($env:POTATO_LOG_PATH) }
    $candidates.Add((Join-Path $PSScriptRoot 'LogOutput.log'))
    $candidates.Add((Join-Path $PSScriptRoot '..\LogOutput.log'))
    $candidates.Add((Join-Path (Get-Location).Path 'LogOutput.log'))
    $candidates.Add((Join-Path (Get-Location).Path 'BepInEx\LogOutput.log'))

    $roots = New-Object System.Collections.Generic.List[string]
    foreach ($r in @(Get-SteamRoots)) { if ($r) { $roots.Add([string]$r) } }
    Add-SteamLibraryRoots -Roots $roots
    foreach ($drive in (Get-PSDrive -PSProvider FileSystem | Where-Object { $_.Root -match '^[A-Za-z]:\\$' })) {
        foreach ($rel in @('steam', 'Steam', 'SteamLibrary', 'Games\Steam', 'Program Files (x86)\Steam', 'Program Files\Steam')) {
            $candidateRoot = Join-Path $drive.Root $rel
            if ((Test-Path $candidateRoot) -and -not $roots.Contains($candidateRoot)) { $roots.Add($candidateRoot) }
        }
    }

    foreach ($root in @($roots)) {
        if (-not $root) { continue }
        $candidates.Add((Join-Path $root 'steamapps\common\Potato Please\BepInEx\LogOutput.log'))
    }

    foreach ($c in $candidates) {
        if ($c -and (Test-Path -LiteralPath $c)) { return (Resolve-Path -LiteralPath $c).Path }
    }
    return ''
}

if (-not $LogPath) {
    $LogPath = Find-GameLog
    if (-not $LogPath) {
        throw "LogOutput.log not found automatically. Run with explicit path, e.g.: .\collect-log.ps1 -LogPath 'C:\Path\To\Potato Please\BepInEx\LogOutput.log'"
    }
}
if (!(Test-Path -LiteralPath $LogPath)) { throw "Log not found: $LogPath" }

if (-not $OutFile) {
    $OutFile = Join-Path $PSScriptRoot 'PotatoPlease_HandshakeProbe_log.txt'
}

$pattern = 'HandshakeProbe|Potato Please Co-op 4 Patch|Coop4Patch|STEAM LOBBY LIMIT|Loading \[Potato Please Coop4 UI Patch\]|SUCCESS: lobby UI|Readback: seats|Potato Please Coop4 Handshake Probe'
$hits = Select-String -Path $LogPath -Pattern $pattern -Encoding UTF8
if (-not $hits) { throw "No probe lines found in $LogPath" }

"Source log: $LogPath" | Set-Content -Path $OutFile -Encoding UTF8
"Probe lines: $($hits.Count)" | Add-Content -Path $OutFile -Encoding UTF8
$hits | ForEach-Object { $_.Line } | Add-Content -Path $OutFile -Encoding UTF8

"Found log: $LogPath"
"Extracted $($hits.Count) lines to $OutFile ($([math]::Round((Get-Item -LiteralPath $OutFile).Length / 1KB, 1)) KB)"
