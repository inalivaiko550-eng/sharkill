# -*- coding: utf-8 -*-
# Stage 6 plugin uninstall: removes the stage 6 full-body plugin and its assets
# (backs them up first) and restores the previous stage 5 FOV-only plugin DLL.
# -DryRun shows planned changes without touching anything.
[CmdletBinding()]
param(
    [string]$GameDir = 'E:\ULTRAKILL',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$plugins = Join-Path $GameDir 'BepInEx\plugins\EllenJoe'
$dst = Join-Path $plugins 'EllenJoe.dll'
$assetsDst = Join-Path $plugins 'assets'
$musicDst = Join-Path $GameDir 'BepInEx\config\EllenJoe\music'
$assetFiles = @('ellen_full.ellenfull', 'ellen_body.png', 'ellen_hair.png', 'ellen_face.png')
# First stage 6 install backup holds the stage 5 DLL (11264 bytes, SHA-256 A77D59B3...).
$prevDll = Join-Path $root 'backup\stage6_20261216_142855\EllenJoe_previous.dll'
$prevHash = 'A77D59B34C12AEF1491A4664FD54CFCF585FE4466C223ACED723DC66D0EFC9EB'
$restorePrev = (Test-Path $prevDll) -and ((Get-FileHash $prevDll).Hash -eq $prevHash)
$proc = @(Get-Process -Name ULTRAKILL* -ErrorAction SilentlyContinue)

if ($DryRun) {
    "=== DRY RUN: STAGE 6 UNINSTALL (nothing is changed) ==="
    if (Test-Path $dst) {
        if ($restorePrev) {
            "ACTION: BACKUP + REPLACE $dst with stage 5 DLL ($prevDll, 11264 bytes)"
        } else {
            "ACTION: BACKUP + REMOVE $dst (stage 5 backup DLL not found, nothing restored)"
        }
    } else {
        "DLL not present: $dst"
    }
    foreach ($a in $assetFiles) {
        $target = Join-Path $assetsDst $a
        if (Test-Path $target) {
            "ACTION: BACKUP + REMOVE $target ($((Get-Item $target).Length) bytes)"
        } else {
            "Asset not present: $target"
        }
    }
    if (Test-Path (Join-Path $assetsDst 'ui')) {
        "ACTION: BACKUP + REMOVE $(Join-Path $assetsDst 'ui') (Stage 7 UI assets)"
    } else {
        "UI asset folder not present: $(Join-Path $assetsDst 'ui')"
    }
    if (Test-Path (Join-Path $assetsDst 'vfx')) {
        "ACTION: BACKUP + REMOVE $(Join-Path $assetsDst 'vfx') (Stage 8 VFX assets)"
    } else {
        "VFX asset folder not present: $(Join-Path $assetsDst 'vfx')"
    }
    if (Test-Path $musicDst) {
        "ACTION: BACKUP + REMOVE $musicDst (Stage 9 music WAVs, installed copies of the user's tracks)"
    } else {
        "Music folder not present: $musicDst"
    }
    "BACKUP DIR: backup\stage6_uninstall_<timestamp>\ (EllenJoe.dll + removed stage 6/7/8 assets + music)"
    "NOT TOUCHED: stage3_*.json dumps, stage4 *.ellenmesh files, BepInEx\config\com.ivan.ellenjoe.cfg, Preferences\Prefs.json, the source MP3s in %USERPROFILE%\Music\Ulrtkll, other BepInEx files, game files"
    if ($proc.Count -gt 0) { "WARNING: game is running (PID: $($proc.Id -join ', ')) - close it before uninstall" }
    return
}

if ($proc.Count -gt 0) { throw "ULTRAKILL is running (PID $($proc.Id -join ', ')); close the game first." }

$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$backupDir = Join-Path $root "backup\stage6_uninstall_$stamp"
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null

if (Test-Path $dst) {
    Copy-Item $dst (Join-Path $backupDir 'EllenJoe_stage6.dll') -Force
    if ($restorePrev) {
        Copy-Item $prevDll $dst -Force
        "Restored stage 5 DLL: $dst (stage 6 DLL backup: $backupDir\EllenJoe_stage6.dll)"
    } else {
        Remove-Item $dst -Force
        "Removed: $dst (backup: $backupDir\EllenJoe_stage6.dll)"
    }
}

foreach ($a in $assetFiles) {
    $target = Join-Path $assetsDst $a
    if (Test-Path $target) {
        Copy-Item $target (Join-Path $backupDir $a) -Force
        Remove-Item $target -Force
        "Removed asset: $target (backup: $backupDir\$a)"
    }
}
$uiDst = Join-Path $assetsDst 'ui'
if (Test-Path $uiDst) {
    Copy-Item $uiDst (Join-Path $backupDir 'ui') -Recurse -Force
    Remove-Item $uiDst -Recurse -Force
    "Removed UI assets: $uiDst (backup: $backupDir\ui)"
}
$vfxDst = Join-Path $assetsDst 'vfx'
if (Test-Path $vfxDst) {
    Copy-Item $vfxDst (Join-Path $backupDir 'vfx') -Recurse -Force
    Remove-Item $vfxDst -Recurse -Force
    "Removed VFX assets: $vfxDst (backup: $backupDir\vfx)"
}
if (Test-Path $musicDst) {
    Copy-Item $musicDst (Join-Path $backupDir 'music') -Recurse -Force
    Remove-Item $musicDst -Recurse -Force
    "Removed music folder: $musicDst (backup: $backupDir\music)"
}
"Backup dir: $backupDir"
