#requires -Version 7.6
param([Parameter(Mandatory)] [string]$OldFolder, [Parameter(Mandatory)] [string]$NewFolder, [switch]$Online)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
$old=(Resolve-Path $OldFolder).Path
$new=(Resolve-Path $NewFolder).Path
$sandbox=New-Item -ItemType Directory -Path "$PSScriptRoot/dist/test-$([guid]::NewGuid().ToString('N'))"
$target="$sandbox\Current"
Copy-Item "$old\LocalPilot" $target -Recurse
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$client=[Reflection.Assembly]::LoadFrom("$old\LocalPilot\LocalPilot.dll").GetType("Pilot")
$baseVersion=$client.Assembly.GetName().Version.ToString(3)
Set-Content "$target\.lp-installed" $baseVersion
$profile=New-Item "$sandbox\profile" -ItemType Directory
Set-Content "$profile\test.txt" "preserve"
$client.GetField('root',$flags).SetValue($null,$profile.FullName)
$read=$client.GetMethod('ReadRelease',$flags)
$manifest=[string](Get-Content "$new\LocalPilot.update" -Raw)
$release=$read.Invoke($null,@($manifest))
$version=$release.Item1
if($version -le [version]$baseVersion){throw 'Not a newer release'}
$rejected=$false
try{$null=$read.Invoke($null,@($manifest.Replace("$version|","999.0.0|")))}catch [System.Management.Automation.MethodInvocationException]{$rejected=$true}
if(!$rejected){throw 'Accepted modified manifest'}
$exe="$new\LocalPilotSetup.exe"
if($Online){
    $form=[Activator]::CreateInstance($client)
    try{
        $instance=[Reflection.BindingFlags]'Instance,NonPublic'
        # A headless test never raises Shown. Enable the check without starting the production timer or exit installer.
        $toggle=$client.GetField('autoUpdates',$instance)
        if($toggle){$toggle.GetValue($form).Checked=$true}
        $task=$client.GetMethod('CheckRelease',$instance).Invoke($form,@($false))
        $watch=[Diagnostics.Stopwatch]::StartNew()
        while(!$task.IsCompleted -and $watch.Elapsed.TotalMinutes -lt 3){
            [Windows.Forms.Application]::DoEvents()
            Start-Sleep -Milliseconds 20
        }
        $pending=$client.GetField('pendingRelease',$instance).GetValue($form)
        if(!$pending){throw ("No pending release. " + $client.GetField('updateButton',$instance).GetValue($form).ToolTipText)}
        $exe=$pending.Item1
    }finally{$form.Dispose()}
}
if((Get-FileHash $exe).Hash -ne $release.Item2){throw 'Wrong package'}
$setup=[Reflection.Assembly]::LoadFrom($exe).GetType("Setup")
$setup.GetField("root",$flags).SetValue($null,$sandbox.FullName)
$setup.GetField("target",$flags).SetValue($null,$target)
$setup.GetMethod('deploy',$flags).Invoke($null,@())
$links=$setup.GetMethod('links',$flags)
if($links){
    $start=[IO.Path]::Combine($sandbox.FullName,'Меню Старт')
    $desktop=[IO.Path]::Combine($sandbox.FullName,'Работен плот')
    $shell=New-Object -ComObject Shell.Application
    foreach($pass in 1,2){
        $links.Invoke($null,@($start,$true))
        $links.Invoke($null,@($desktop,$false))
        foreach($dir in $start,$desktop){
            $names=@('LocalPilot.lnk')
            if($dir -eq $start){$names+='LocalPilot Диагностика.lnk'}
            if(@(Get-ChildItem -LiteralPath $dir -Filter *.lnk).Count -ne $names.Count){throw 'Wrong shortcut count'}
            foreach($name in $names){
                $item=$shell.NameSpace($dir).ParseName($name)
                $lnk=$item.GetLink
                $expected=if($name -eq 'LocalPilot.lnk'){''}else{'--diagnostics'}
                if($lnk.Path -ne "$target\LocalPilot.exe" -or $lnk.WorkingDirectory -ne $target -or $lnk.Arguments -ne $expected){throw "Invalid shortcut $name"}
            }
        }
    }
    Write-Host 'PASS Unicode Start menu, diagnostics and desktop shortcuts, including overwrite'
}
if((Get-Content "$target\.lp-installed") -ne "$version"){throw 'Wrong version'}
if((Get-Content "$profile\test.txt") -ne 'preserve'){throw 'Profile modified'}
$files=Get-ChildItem "$new\LocalPilot" -File -Recurse
foreach($file in $files){
    $relative=[IO.Path]::GetRelativePath("$new\LocalPilot",$file.FullName)
    if((Get-FileHash "$target\$relative").Hash -ne (Get-FileHash $file.FullName).Hash){throw $relative}
}
Write-Host "PASS $baseVersion -> $version ($($files.Count) files), online $Online"
