# -*- coding: utf-8 -*-
# Stage 6/7/8/9 plugin install: replaces E:\ULTRAKILL\BepInEx\plugins\EllenJoe\EllenJoe.dll
# with the current build, copies the Ellen full-body assets into plugins\EllenJoe\assets,
# the Stage 7 themed UI assets into plugins\EllenJoe\assets\ui, the Stage 8 VFX assets into
# plugins\EllenJoe\assets\vfx and the Stage 9 music (user's 8 tracks converted to WAV,
# stage9\audio\*.wav) into BepInEx\config\EllenJoe\music.
# Backs up replaced files first. -DryRun shows planned changes without touching anything.
[CmdletBinding()]
param(
    [string]$GameDir = 'E:\ULTRAKILL',
    [string]$SrcDll = '',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $SrcDll) { $SrcDll = Join-Path $root 'stage6\dist\EllenJoe.dll' }
$assetSrc = Join-Path $root 'stage6\assets'
$uiSrc = Join-Path $root 'stage7\assets\ui'
$vfxSrc = Join-Path $root 'stage8\assets\vfx'
$musicSrc = Join-Path $root 'stage9\audio'

$plugins = Join-Path $GameDir 'BepInEx\plugins\EllenJoe'
$dst = Join-Path $plugins 'EllenJoe.dll'
$assetsDst = Join-Path $plugins 'assets'
$uiDst = Join-Path $assetsDst 'ui'
$vfxDst = Join-Path $assetsDst 'vfx'
$musicDst = Join-Path $GameDir 'BepInEx\config\EllenJoe\music'
if (-not (Test-Path $SrcDll)) { throw "Not found: $SrcDll" }
if (-not (Test-Path $plugins)) { throw "Not found: $plugins" }

$assetFiles = @('ellen_full.ellenfull', 'ellen_body.png', 'ellen_hair.png', 'ellen_face.png')
foreach ($a in $assetFiles) {
    if (-not (Test-Path (Join-Path $assetSrc $a))) { throw "Not found: $(Join-Path $assetSrc $a)" }
}
if (-not (Test-Path $uiSrc)) { throw "Not found: $uiSrc (run tools\stage7\make_ui_assets.py)" }
$uiFiles = @(Get-ChildItem $uiSrc -Filter '*.png' -File)
if ($uiFiles.Count -eq 0) { throw "No UI assets in $uiSrc" }
$uiBytes = ($uiFiles | Measure-Object Length -Sum).Sum
if (-not (Test-Path $vfxSrc)) { throw "Not found: $vfxSrc (run tools\stage8\make_vfx_assets.py)" }
$vfxFiles = @(Get-ChildItem $vfxSrc -Filter '*.png' -File)
if ($vfxFiles.Count -eq 0) { throw "No VFX assets in $vfxSrc" }
$vfxBytes = ($vfxFiles | Measure-Object Length -Sum).Sum
if (-not (Test-Path $musicSrc)) { throw "Not found: $musicSrc (run tools\stage9\convert_audio.py)" }
$musicFiles = @(Get-ChildItem $musicSrc -Filter '*.wav' -File | Sort-Object Name)
if ($musicFiles.Count -ne 8) { throw "Expected 8 WAV files in $musicSrc, found $($musicFiles.Count)" }
$musicBytes = ($musicFiles | Measure-Object Length -Sum).Sum

$proc = @(Get-Process -Name ULTRAKILL* -ErrorAction SilentlyContinue)

if ($DryRun) {
    "=== DRY RUN: STAGE 9 INSTALL (nothing is changed) ==="
    "Source DLL: $SrcDll ($((Get-Item $SrcDll).Length) bytes)"
    "ACTION: BACKUP + OVERWRITE $dst"
    foreach ($a in $assetFiles) {
        $target = Join-Path $assetsDst $a
        $act = if (Test-Path $target) { 'OVERWRITE' } else { 'ADD' }
        "ACTION: $act $target ($((Get-Item (Join-Path $assetSrc $a)).Length) bytes)"
    }
    $uiAct = if (Test-Path $uiDst) { 'BACKUP + OVERWRITE' } else { 'CREATE' }
    "ACTION: $uiAct $uiDst with $($uiFiles.Count) PNG files ($uiBytes bytes)"
    "BACKUP DIR: backup\stage6_<timestamp>\ (EllenJoe_previous.dll + overwritten assets + assets\ui_previous + assets\vfx_previous + config_music_previous)"
    $vfxAct = if (Test-Path $vfxDst) { 'BACKUP + OVERWRITE' } else { 'CREATE' }
    "ACTION: $vfxAct $vfxDst with $($vfxFiles.Count) PNG files ($vfxBytes bytes)"
    $musicAct = if (Test-Path $musicDst) { 'BACKUP + OVERWRITE' } else { 'CREATE' }
    "ACTION: $musicAct $musicDst with 8 WAV files ($musicBytes bytes): $((($musicFiles | Select-Object -ExpandProperty Name) -join ', '))"
    "NOT TOUCHED: other files in plugins\EllenJoe\assets (stage3_*.json dumps, stage4 ellenmesh files), BepInEx\config\com.ivan.ellenjoe.cfg (runtime config, new keys added automatically), the source MP3s in %USERPROFILE%\Music\Ulrtkll, game files"
    "RUNTIME-WRITTEN by game: Prefs.json (fieldOfView pref)"
    if ($proc.Count -gt 0) { "WARNING: game is running (PID: $($proc.Id -join ', ')) - close it before install" }
    return
}

if ($proc.Count -gt 0) { throw "ULTRAKILL is running (PID $($proc.Id -join ', ')); close the game first." }

$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$backupDir = Join-Path $root "backup\stage6_$stamp"
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
if (Test-Path $dst) {
    Copy-Item $dst (Join-Path $backupDir 'EllenJoe_previous.dll') -Force
    "Backed up: $dst -> $backupDir\EllenJoe_previous.dll"
}
Copy-Item $SrcDll $dst -Force
"Installed: $dst ($((Get-Item $dst).Length) bytes)"

New-Item -ItemType Directory -Force -Path $assetsDst | Out-Null
foreach ($a in $assetFiles) {
    $target = Join-Path $assetsDst $a
    if (Test-Path $target) {
        Copy-Item $target (Join-Path $backupDir ("asset_previous_" + $a)) -Force
    }
    Copy-Item (Join-Path $assetSrc $a) $target -Force
    "Installed asset: $target ($((Get-Item $target).Length) bytes)"
}

if (Test-Path $uiDst) {
    Copy-Item $uiDst (Join-Path $backupDir 'assets_ui_previous') -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $uiDst | Out-Null
foreach ($f in $uiFiles) {
    Copy-Item $f.FullName (Join-Path $uiDst $f.Name) -Force
}
"Installed UI assets: $($uiFiles.Count) files ($uiBytes bytes) -> $uiDst"
if (Test-Path $vfxDst) {
    Copy-Item $vfxDst (Join-Path $backupDir 'assets_vfx_previous') -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $vfxDst | Out-Null
foreach ($f in $vfxFiles) {
    Copy-Item $f.FullName (Join-Path $vfxDst $f.Name) -Force
}
"Installed VFX assets: $($vfxFiles.Count) files ($vfxBytes bytes) -> $vfxDst"

if (Test-Path $musicDst) {
    Copy-Item $musicDst (Join-Path $backupDir 'config_music_previous') -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $musicDst | Out-Null
foreach ($f in $musicFiles) {
    Copy-Item $f.FullName (Join-Path $musicDst $f.Name) -Force
}
"Installed music: $($musicFiles.Count) WAV files ($musicBytes bytes) -> $musicDst"
"Backup dir: $backupDir"
