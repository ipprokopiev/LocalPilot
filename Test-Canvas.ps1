#requires -Version 7.0
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$test=New-Item -ItemType Directory -Path "dist/check-$([guid]::NewGuid().ToString('N'))"
Copy-Item app/*.cs,app/*.csproj,app/icons,app/update.pub,app/support.pub,app/Pilot.ico,tests/CanvasChecks.cs $test -Recurse
$actions=Join-Path $test 'DocumentActions.cs'
(Get-Content $actions -Raw).Replace('Path.Combine(DefaultFolder,','Path.Combine(root,')|Set-Content $actions
dotnet build $test.FullName -c Release -p:StartupObject=CanvasChecks -p:OutputType=Exe -p:DisableWinExeOutputInference=true -p:NuGetAudit=false
if($LASTEXITCODE){throw 'Test compilation failed'}
dotnet "$test/bin/Release/net10.0-windows/LocalPilot.dll"
if($LASTEXITCODE){throw 'Canvas checks failed'}
