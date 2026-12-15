param(
    [Parameter(Mandatory = $true)][string]$GamePath,
    [string]$SrmlReferencePath,
    [switch]$PairTest,
    [string]$OutputPath = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GamePath).Path
$managed = Join-Path $game 'SlimeRancher_Data/Managed'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The Windows .NET Framework C# compiler is required.'
}
if (-not $SrmlReferencePath) { $SrmlReferencePath = $managed }
$srml = Join-Path $SrmlReferencePath 'SRML.dll'

$managedReferences = @(
    'mscorlib.dll', 'System.dll', 'System.Core.dll',
    'Assembly-CSharp.dll', 'Assembly-CSharp-firstpass.dll', 'InControl.dll',
    'UnityEngine.AudioModule.dll', 'UnityEngine.UI.dll', 'UnityEngine.UIModule.dll', 'Unity.TextMeshPro.dll', 'UnityEngine.ParticleSystemModule.dll', 'UnityEngine.CoreModule.dll', 'UnityEngine.AnimationModule.dll', 'UnityEngine.IMGUIModule.dll', 'UnityEngine.InputLegacyModule.dll',
    'UnityEngine.ImageConversionModule.dll', 'UnityEngine.PhysicsModule.dll', 'UnityEngine.TextRenderingModule.dll', 'UnityEngine.ScreenCaptureModule.dll'
)
$references = @($managedReferences | ForEach-Object { Join-Path $managed $_ })
$references += $srml
$harmony = Join-Path $SrmlReferencePath '0Harmony.dll'
if (-not (Test-Path -LiteralPath $harmony -PathType Leaf)) { $harmony = Join-Path $game 'SRML/Libs/0Harmony.dll' }
$references += $harmony
foreach ($reference in $references) {
    if (-not (Test-Path -LiteralPath $reference -PathType Leaf)) { throw "Missing build reference: $reference" }
}

$sources = @(Get-ChildItem -LiteralPath @((Join-Path $PSScriptRoot 'Core'),
    (Join-Path $PSScriptRoot 'Networking'),
    (Join-Path $PSScriptRoot 'Players'), (Join-Path $PSScriptRoot 'SaveSystem'),
    (Join-Path $PSScriptRoot 'SteamLobby'), (Join-Path $PSScriptRoot 'SteamTransport'),
    (Join-Path $PSScriptRoot 'UI')) -Filter '*.cs' -File)
$target = Join-Path $OutputPath 'SlimeRancherMultiplayer'
New-Item -ItemType Directory -Path $target -Force | Out-Null
$dll = Join-Path $target 'SlimeRancherMultiplayer.dll'
$flags = @('/nologo', '/target:library', '/nostdlib+', '/noconfig', '/optimize+', '/warnaserror+', "/out:$dll")
$flags += @($references | ForEach-Object { "/reference:$_" })
$flags += @($sources | ForEach-Object { $_.FullName })
if ($PairTest) {
    $flags += '/define:SRMP_PAIR_TEST'
    $flags += (Join-Path $PSScriptRoot 'Tests/PairProbe.cs')
}
& $compiler @flags
if ($LASTEXITCODE -ne 0) { throw "Mod compilation failed ($LASTEXITCODE)." }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'modinfo.json') -Destination $target -Force
Write-Output $dll
