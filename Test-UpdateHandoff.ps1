#requires -Version 7.6
param([Parameter(Mandatory)][string]$OldFolder,[Parameter(Mandatory)][string]$NewFolder)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$old=(Resolve-Path $OldFolder).Path
$new=(Resolve-Path $NewFolder).Path
$sandbox=(New-Item -ItemType Directory -Path "$PSScriptRoot/dist/handoff-$([guid]::NewGuid().ToString('N'))").FullName
# Redirect only setup destinations. Reuse the release payload and --update entry.
$src=Get-Content "$new/Setup.cs" -Raw
$src=$src.Replace('root=local+@"\Programs\LocalPilot"','root=AppDomain.CurrentDomain.BaseDirectory.TrimEnd((char)92)').Replace('links(Environment.GetFolderPath(folder,Environment.SpecialFolderOption.Create),','links(Path.Combine(root,"StartMenu"),')
if(!$src.Contains('root=AppDomain.CurrentDomain.BaseDirectory') -or !$src.Contains('links(Path.Combine(root,"StartMenu"),')){throw 'Sandbox redirect failed'}
$src|Set-Content "$sandbox/Setup.cs"
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$compiler="C:\Program Files\dotnet\sdk\$(dotnet --version)\Roslyn\bincore\csc.dll"
$refs='mscorlib','System','System.Drawing','System.Windows.Forms','System.Core','System.Net.Http','System.IO.Compression','System.IO.Compression.FileSystem','System.Web.Extensions','Microsoft.CSharp' | ForEach-Object { "/r:$fx\$_.dll" }
dotnet $compiler /noconfig /nostdlib /target:winexe /platform:x64 "/win32manifest:$new/Setup.manifest" "/resource:$new/app.zip,payload" "/out:$sandbox/Setup.exe" @refs "$sandbox/Setup.cs"
$target="$sandbox\Current"
Copy-Item "$old/LocalPilot" $target -Recurse
$base=[Reflection.AssemblyName]::GetAssemblyName("$target/LocalPilot.dll").Version.ToString(3)
Set-Content "$target/.lp-installed" $base
@'
using System;
using System.IO;
using System.Diagnostics;
using System.Windows.Forms;
class ExitTest:Form {
 [STAThread]static void Main(){
    var form=new ExitTest{Opacity=0,ShowInTaskbar=false};
    form.Shown+=(s,e)=>form.Close();
    form.FormClosed+=(s,e)=>{
        var folder=Directory.GetParent(Application.StartupPath).FullName;
        using(var setup=Process.Start(new ProcessStartInfo(Path.Combine(folder,"Setup.exe"),"--update "+Process.GetCurrentProcess().Id){UseShellExecute=false,WorkingDirectory=folder})){
            File.WriteAllText(Path.Combine(folder,"child.txt"),setup.Id.ToString());
            System.Threading.Thread.Sleep(900);
        }
    };
    Application.Run(form);
 }
}
'@|Set-Content "$sandbox/Parent.cs"
dotnet $compiler /noconfig /nostdlib /target:winexe /platform:x64 "/out:$target/LocalPilot.exe" @refs "$sandbox/Parent.cs"
$p=Start-Process "$target/LocalPilot.exe" -WindowStyle Hidden -WorkingDirectory $target -PassThru
if(!$p.WaitForExit(15000) -or $p.ExitCode){throw 'Parent failed'}
$setup=Get-Process -Id ([int](Get-Content "$sandbox/child.txt"))
if(!$setup.WaitForExit(95000) -or $setup.ExitCode){throw 'Installer failed'}
$expected=[Reflection.AssemblyName]::GetAssemblyName("$new/LocalPilot/LocalPilot.dll").Version.ToString(3)
if((Get-Content "$target/.lp-installed") -ne $expected -or !(Test-Path "$sandbox/StartMenu/LocalPilot.lnk")){throw 'Missing marker or shortcut'}
foreach($file in Get-ChildItem "$new/LocalPilot" -File -Recurse){
    $rel=[IO.Path]::GetRelativePath("$new/LocalPilot",$file.FullName)
    if((Get-FileHash "$target/$rel").Hash -ne (Get-FileHash $file.FullName).Hash){throw $rel}
}
Write-Host "PASS FormClosed -> --update -> $base to $expected, all files and Start menu"
