param([string]$OutputPath = (Join-Path $PSScriptRoot 'dist/tests'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
New-Item -ItemType Directory -Path $OutputPath -Force | Out-Null
$exe = Join-Path $OutputPath 'LobbyProtocolTests.exe'
$source = Join-Path $PSScriptRoot 'SteamLobby/LobbyProtocol.cs'
$chat = Join-Path $PSScriptRoot 'Networking/ChatFrame.cs'
$world = Join-Path $PSScriptRoot 'Networking/WorldFrame.cs'
$link = Join-Path $PSScriptRoot 'Networking/RanchLink.cs'
$replication = Join-Path $PSScriptRoot 'Networking/Replication.cs'
$entities = Join-Path $PSScriptRoot 'Networking/EntityFrame.cs'
$plot = Join-Path $PSScriptRoot 'Networking/PlotFrame.cs'
$door = Join-Path $PSScriptRoot 'Networking/DoorFrame.cs'
$team = Join-Path $PSScriptRoot 'Networking/TeamFrame.cs'
$worldsync = Join-Path $PSScriptRoot 'Networking/WorldSyncFrame.cs'
$load = Join-Path $PSScriptRoot 'Tests/ReplicationTests.cs'
$tests = Join-Path $PSScriptRoot 'Tests/LobbyProtocolTests.cs'
& $compiler /nologo /target:exe /warnaserror+ "/out:$exe" $source $chat $world $link $entities $replication $plot $door $team $worldsync $load $tests
if ($LASTEXITCODE -ne 0) { throw "Test compilation failed ($LASTEXITCODE)." }
& $exe
if ($LASTEXITCODE -ne 0) { throw "Tests failed ($LASTEXITCODE)." }
