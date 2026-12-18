# -*- coding: utf-8 -*-
# Build EllenJoe plugin (stage 6: FOV + full Ellen body) with local .NET SDK.
[CmdletBinding()]
param(
    [string]$GameDir = 'E:\ULTRAKILL',
    [string]$OutDir = ''
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $OutDir) { $OutDir = Join-Path $root 'stage6\dist' }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$sdk = Get-ChildItem (Join-Path $root 'tools\dotnet\sdk') -Directory |
    Sort-Object Name -Descending | Select-Object -First 1
if (-not $sdk) { throw 'Local .NET SDK not found.' }

$dotnet = Join-Path $root 'tools\dotnet\dotnet.exe'
$csc = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
$mb = 'C:\Program Files\Unity\Hub\Editor\6000.4.0f1\Editor\Data\MonoBleedingEdge\lib\mono\4.5'
$managed = Join-Path $GameDir 'ULTRAKILL_Data\Managed'
$bep = Join-Path $root 'tools\bepinex_ref\BepInEx\core'

foreach ($p in @($dotnet, $csc, "$mb\mscorlib.dll", "$managed\UnityEngine.CoreModule.dll", "$managed\UnityEngine.ImageConversionModule.dll", "$bep\BepInEx.dll", "$managed\Assembly-CSharp.dll")) {
    if (-not (Test-Path $p)) { throw "Missing build dependency: $p" }
}

$refs = @(
    "$mb\mscorlib.dll",
    "$mb\System.dll",
    "$mb\System.Core.dll",
    "$mb\Facades\netstandard.dll",
    (Join-Path $bep 'BepInEx.dll'),
    (Join-Path $bep '0Harmony.dll'),
    (Join-Path $managed 'UnityEngine.dll'),
    (Join-Path $managed 'UnityEngine.CoreModule.dll'),
    (Join-Path $managed 'UnityEngine.ImageConversionModule.dll'),
    (Join-Path $managed 'UnityEngine.PhysicsModule.dll'),
    (Join-Path $managed 'UnityEngine.InputLegacyModule.dll'),
    (Join-Path $managed 'UnityEngine.UI.dll'),
    (Join-Path $managed 'Unity.InputSystem.dll'),
    (Join-Path $managed 'UnityEngine.ParticleSystemModule.dll'),
    (Join-Path $managed 'UnityEngine.AudioModule.dll'),
    (Join-Path $managed 'Assembly-CSharp.dll')
)

$outDll = Join-Path $OutDir 'EllenJoe.dll'
$argsList = @(
    $csc, '/nologo', '/target:library', '/langversion:7.3', '/nostdlib+',
    "/out:$outDll"
)
foreach ($r in $refs) { $argsList += "/reference:$r" }
$src = Join-Path $root 'stage6\src'
foreach ($f in @('Plugin.cs', 'FovController.cs', 'FullBodyData.cs', 'EllenBody.cs', 'EllenUI.cs', 'EllenVfx.cs', 'EllenMusic.cs')) {
    $argsList += (Join-Path $src $f)
}

& $dotnet @argsList
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
if (-not (Test-Path $outDll)) { throw 'Output DLL was not produced.' }

$item = Get-Item $outDll
"Built: $($item.FullName) ($($item.Length) bytes)"
"csc:   $csc"
