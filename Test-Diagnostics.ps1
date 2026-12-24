#requires -Version 7.0
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$test=New-Item -ItemType Directory -Path "dist/check-$([guid]::NewGuid().ToString('N'))"
Copy-Item app/*.cs,app/*.csproj,app/icons,app/update.pub,app/support.pub,app/Pilot.ico,tests/DiagnosticChecks.cs $test -Recurse
dotnet build $test.FullName -c Release -p:StartupObject=DiagnosticChecks -p:OutputType=Exe -p:DisableWinExeOutputInference=true -p:NuGetAudit=false
if($LASTEXITCODE){throw 'Test compilation failed'}
'class EarlyExit { static int Main(){return 42;} }' | Set-Content "$test\EarlyExit.cs"
& "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe "/out:$test\bin\Release\net10.0-windows\EarlyExit.exe" "$test\EarlyExit.cs"
if($LASTEXITCODE){throw 'Test child compilation failed'}
dotnet "$test/bin/Release/net10.0-windows/LocalPilot.dll"
if($LASTEXITCODE){throw 'Diagnostic checks failed'}
