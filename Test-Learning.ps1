#requires -Version 7.0
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$test=New-Item -ItemType Directory -Path "dist/check-$([guid]::NewGuid().ToString('N'))"
Copy-Item app/*.cs,app/*.csproj,app/icons,app/update.pub,app/support.pub,app/Pilot.ico,tests/LearningChecks.cs $test -Recurse
dotnet build $test.FullName -c Release -p:StartupObject=LearningChecks -p:OutputType=Exe -p:DisableWinExeOutputInference=true -p:NuGetAudit=false
if($LASTEXITCODE){throw 'Test compilation failed'}
$profilePath=New-Item -ItemType Directory -Path "$test/profile"
foreach($stage in 'seed','replay'){
    dotnet "$test/bin/Release/net10.0-windows/LocalPilot.dll" $profilePath.FullName $stage
    if($LASTEXITCODE){throw "Learning $stage failed"}
}
