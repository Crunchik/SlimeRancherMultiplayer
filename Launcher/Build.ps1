param(
    [string]$ModPath = (Join-Path $PSScriptRoot '../dist/SlimeRancherMultiplayer'),
    [string]$OutputPath = (Join-Path $PSScriptRoot '../../SlimeRancherMultiplayer-0.9.16.exe')
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$mod = (Resolve-Path -LiteralPath $ModPath).Path
$source = @(Get-ChildItem $PSScriptRoot -Filter '*.cs' | ForEach-Object { $_.FullName })
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
$references = @('System.Windows.Forms.dll', 'System.Drawing.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll')
$flags = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warnaserror+', "/out:$output")
$flags += @($references | ForEach-Object { "/reference:$_" })
$decoder = Join-Path $PSScriptRoot 'Decoder'
$reader = Join-Path ([IO.Path]::GetTempPath()) ("srmp-" + [guid]::NewGuid() + ".dll")
& g++ -O2 -static -s -shared -fno-strict-aliasing "$decoder/read.cpp" "$decoder/bc3.cpp" "$decoder/unitycrunch.cpp" -o $reader
if ($LASTEXITCODE) { throw "Icon reader compilation failed." }
$flags += "/resource:$reader,reader", "/resource:$decoder/LICENSE,decoder-license"
$flags += "/win32icon:$(Join-Path $PSScriptRoot '../UI/sunset.ico')"
$flags += @("/resource:$(Join-Path $mod 'SlimeRancherMultiplayer.dll'),srmp.dll",
    "/resource:$(Join-Path $mod 'modinfo.json'),modinfo.json")
try { & $compiler @flags @source } finally { Remove-Item -LiteralPath $reader }
if ($LASTEXITCODE -ne 0) { throw "Launcher compilation failed ($LASTEXITCODE)." }
$version = (Get-Content -LiteralPath (Join-Path $mod 'modinfo.json') -Raw | ConvertFrom-Json).version
$hash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash
$length = (Get-Item -LiteralPath $output).Length
$manifest = Join-Path (Split-Path -Parent $output) 'latest.txt'
[IO.File]::WriteAllText($manifest, "version=$version\nsha256=$hash\nbytes=$length\n".Replace('\n', [string][char]10))
Write-Output $output
