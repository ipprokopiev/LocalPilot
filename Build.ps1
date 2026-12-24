#requires -Version 7.0
param([string]$SigningKey,[switch]$Publish)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$version=([xml](Get-Content app/LocalPilot.csproj -Raw)).Project.PropertyGroup.Version
if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid version'}
$dir=New-Item -ItemType Directory -Path "dist/$version-$([guid]::NewGuid().ToString('N'))"
dotnet publish app -c Release -r win-x64 --self-contained true -o "$dir/LocalPilot" -p:NuGetAudit=false -p:DebugType=None
if($LASTEXITCODE){throw 'Publish failed'}
[IO.Compression.ZipFile]::CreateFromDirectory("$dir/LocalPilot","$dir/app.zip",[IO.Compression.CompressionLevel]::Optimal,$true)
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$compiler="C:\Program Files\dotnet\sdk\$(dotnet --version)\Roslyn\bincore\csc.dll"
$refs='mscorlib','System','System.Drawing','System.Windows.Forms','System.Core','System.Net.Http','System.IO.Compression','System.IO.Compression.FileSystem','System.Web.Extensions','Microsoft.CSharp' | ForEach-Object { "/r:$fx\$_.dll" }
foreach($name in 'Setup.cs','Setup.manifest'){
 (Get-Content "installer/$name" -Raw).Replace('__VERSION__',$version) | Set-Content "$dir/$name" -Encoding utf8
}
$exe="$dir/LocalPilotSetup.exe"
dotnet $compiler /noconfig /nostdlib /target:winexe /platform:x64 "/win32manifest:$dir/Setup.manifest" /win32icon:app/Pilot.ico "/resource:$dir/app.zip,payload" "/out:$exe" @refs "$dir/Setup.cs"
if($LASTEXITCODE){throw 'Installer compilation failed'}
Write-Host $exe
if(!$SigningKey){if($Publish){throw 'Signing key required'};return}
$rsa=[Security.Cryptography.RSA]::Create()
try{
 $rsa.ImportPkcs8PrivateKey([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes((Resolve-Path $SigningKey).Path),$null,0),[ref]$null)
 if([Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo()) -cne (Get-Content app/update.pub -Raw).Trim()){throw 'Wrong release key'}
 $data="$version|$((Get-FileHash $exe -Algorithm SHA256).Hash)"
 $sig=$rsa.SignData([Text.Encoding]::ASCII.GetBytes($data),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
 "$data|$([Convert]::ToBase64String($sig))"|Set-Content "$dir/LocalPilot.update" -Encoding ascii
}finally{$rsa.Dispose()}
if($Publish){
 if(git status --porcelain){throw 'Commit changes first'}
 $commit=git rev-parse HEAD
 git push origin HEAD:main
 if($LASTEXITCODE){throw 'Push failed'}
 gh release create "v$version" $exe "$dir/LocalPilot.update" --repo ipprokopiev/LocalPilot --target $commit --title "LocalPilot $version" --generate-notes --draft
 if($LASTEXITCODE){throw 'Upload failed'}
 Write-Host "Review the draft and publish v$version on GitHub."
}
