param(
    [string]$ModPath = (Join-Path $PSScriptRoot '../dist/SlimeRancherMultiplayer'),
    [string]$OutputPath = (Join-Path $PSScriptRoot '../../SlimeRancherMultiplayer-0.8.0.exe')
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$mod = (Resolve-Path -LiteralPath $ModPath).Path
$source = @(Get-ChildItem $PSScriptRoot -Filter '*.cs' | ForEach-Object { $_.FullName })
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
$references = @('System.Windows.Forms.dll', 'System.Drawing.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll')
$flags = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warnaserror+', "/out:$output")
$flags += @($references | ForEach-Object { "/reference:$_" })
$flags += "/resource:$(Join-Path $PSScriptRoot '../UI/Meadow.png'),Meadow.png"
$flags += "/win32icon:$(Join-Path $PSScriptRoot '../UI/sunset.ico')"
$flags += @("/resource:$(Join-Path $mod 'SlimeRancherMultiplayer.dll'),srmp.dll",
    "/resource:$(Join-Path $mod 'modinfo.json'),modinfo.json")
& $compiler @flags @source
if ($LASTEXITCODE -ne 0) { throw "Launcher compilation failed ($LASTEXITCODE)." }
Write-Output $output
