#Requires -Version 5.1
param(
    [Parameter(Mandatory = $true)][string]$Source,
    [string]$Destination = 'D:\SkyControl AI',
    [string]$ImportProfile
)

$ErrorActionPreference = 'Stop'
$sourcePath = (Resolve-Path -LiteralPath $Source).ProviderPath
$destinationPath = [IO.Path]::GetFullPath($Destination).TrimEnd('\')
if ($destinationPath -notmatch '^[D-Zd-z]:\\.+') { throw 'Bitte einen Ordner auf Laufwerk D: oder höher angeben.' }
$prefix = $destinationPath + '\'
if ($sourcePath.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) -or
    $destinationPath.StartsWith($sourcePath.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $sourcePath -ieq $destinationPath) { throw 'Quelle und Installationsordner müssen getrennt liegen.' }
foreach ($required in 'SkyControlAI.exe','SkyControlAI.dll','coreclr.dll') {
    if (-not (Test-Path -LiteralPath (Join-Path $sourcePath $required) -PathType Leaf)) {
        throw "Windows-Paket unvollständig: $required fehlt."
    }
}
if ((Test-Path -LiteralPath $destinationPath) -and
    ((Get-Item -LiteralPath $destinationPath).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Bitte einen Installationsordner ohne Verzeichnisumleitung wählen.'
}
$versions = Join-Path $destinationPath 'Versionen'
$profile = Join-Path $destinationPath 'Profile'
foreach ($location in $versions,$profile) {
    if ((Test-Path -LiteralPath $location) -and
        ((Get-Item -LiteralPath $location).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Ordner ist umgeleitet: $location"
    }
    New-Item -ItemType Directory -Path $location -Force | Out-Null
}
$revision = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$installed = Join-Path $versions $revision
& robocopy.exe $sourcePath $installed /E /XJ /XD Profile MapCache /XF ptt-settings.json preferences.json flights.jsonl /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Kopieren fehlgeschlagen. Der bestehende Start bleibt gültig." }
foreach ($required in 'SkyControlAI.exe','SkyControlAI.dll','coreclr.dll') {
    if (-not (Test-Path -LiteralPath (Join-Path $installed $required) -PathType Leaf)) {
        throw "Kopie unvollständig: $required fehlt."
    }
}
if ($ImportProfile) {
    $originalProfile = (Resolve-Path -LiteralPath $ImportProfile).ProviderPath
    foreach ($name in 'preferences.json','flights.jsonl','ptt-settings.json') {
        $original = Join-Path $originalProfile $name
        $target = Join-Path $profile $name
        if ((Test-Path -LiteralPath $original -PathType Leaf) -and -not (Test-Path -LiteralPath $target)) {
            Copy-Item -LiteralPath $original -Destination $target
        }
    }
}
$launcher = Join-Path $destinationPath 'SkyControl-starten.bat'
$temporary = "$launcher.$revision.tmp"
@"
@echo off
setlocal
set "SKYCONTROL_PROFILE_DIR=%~dp0Profile"
cd /d "%~dp0Versionen\$revision" || exit /b 1
start "" "%CD%\SkyControlAI.exe"
"@ | Set-Content -LiteralPath $temporary -Encoding Ascii
if (Test-Path -LiteralPath $launcher) {
    [IO.File]::Replace($temporary, $launcher, "$launcher.$revision.bak")
} else {
    [IO.File]::Move($temporary, $launcher)
}
Write-Output $launcher
