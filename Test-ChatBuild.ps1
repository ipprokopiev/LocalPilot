#requires -Version 7.0
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$test=New-Item -ItemType Directory -Path "dist/check-$([guid]::NewGuid().ToString('N'))"
Copy-Item app/*.cs,app/*.csproj,app/icons,app/update.pub,app/support.pub,app/Pilot.ico,tests/ChatBuildChecks.cs $test -Recurse
dotnet build $test.FullName -c Release -p:StartupObject=ChatBuildChecks -p:OutputType=Exe -p:DisableWinExeOutputInference=true -p:NuGetAudit=false
if($LASTEXITCODE){throw 'Test compilation failed'}
'class Marker { static void Main(){System.IO.File.WriteAllText("ran.txt","OK");} }' | Set-Content "$test\Marker.cs"
& "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe "/out:$test\bin\Release\net10.0-windows\Marker.exe" "$test\Marker.cs"
if($LASTEXITCODE){throw 'Test child compilation failed'}
dotnet "$test/bin/Release/net10.0-windows/LocalPilot.dll"
if($LASTEXITCODE){throw 'Chat build checks failed'}
