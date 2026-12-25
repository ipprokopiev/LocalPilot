#requires -Version 7.0
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$test=New-Item -ItemType Directory -Path "dist/check-$([guid]::NewGuid().ToString('N'))"
Copy-Item app/*.cs,app/*.csproj,app/icons,app/update.pub,app/support.pub,app/Pilot.ico,tests/LanChecks.cs $test -Recurse
# Only this temporary build connects the synthetic private address to the real loopback Ollama.
$source=Join-Path $test 'OllamaServers.cs'
$copy=Get-Content $source -Raw
if(!$copy.Contains('await Task.Run(NearbyOllama,run.Token)') -or !$copy.Contains('new SocketsHttpHandler{')){throw 'LAN isolation hook missing'}
$copy.Replace('new SocketsHttpHandler{','new SocketsHttpHandler{ConnectCallback=LoopbackOnly,').Replace('await Task.Run(NearbyOllama,run.Token)','new[]{OllamaAddress("192.168.11.52")}')|Set-Content $source
dotnet build $test.FullName -c Release -p:StartupObject=LanChecks -p:OutputType=Exe -p:DisableWinExeOutputInference=true -p:NuGetAudit=false
if($LASTEXITCODE){throw 'Build failed'}
dotnet "$test/bin/Release/net10.0-windows/LocalPilot.dll"
if($LASTEXITCODE){throw 'LAN tests failed'}
