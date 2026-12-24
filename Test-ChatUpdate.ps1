#requires -Version 7.0
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$test=New-Item -ItemType Directory -Path "dist/check-$([guid]::NewGuid().ToString('N'))"
Copy-Item app/*.cs,app/*.csproj,app/icons,app/update.pub,app/support.pub,app/Pilot.ico,tests/ChatUpdateChecks.cs $test -Recurse
dotnet build $test.FullName @args -c Release -p:StartupObject=ChatUpdateChecks -p:OutputType=Exe -p:DisableWinExeOutputInference=true -p:NuGetAudit=false
if($LASTEXITCODE){throw 'Test compilation failed'}
dotnet "$test/bin/Release/net10.0-windows/LocalPilot.dll"
if($LASTEXITCODE){throw 'Chat update checks failed'}
