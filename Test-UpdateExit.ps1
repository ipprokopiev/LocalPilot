# Test the shipping setup under its own .NET Framework runtime.
param([Parameter(Mandatory)][string]$NewFolder)
$ErrorActionPreference='Stop'
if($PSVersionTable.PSEdition -ne 'Desktop'){
    & "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy RemoteSigned -File $PSCommandPath -NewFolder (Resolve-Path $NewFolder).Path
    if($LASTEXITCODE){throw 'Update exit test failed'}
    return
}
$dir=New-Item -ItemType Directory -Path "$PSScriptRoot\dist\exit-$([guid]::NewGuid().ToString('N'))"
$setup=[Reflection.Assembly]::LoadFrom("$NewFolder\LocalPilotSetup.exe").GetType('Setup')
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$setup.GetField('root',$flags).SetValue($null,$dir.FullName)
$setup.GetField('target',$flags).SetValue($null,$dir.FullName)
# The current-version marker stops Main before touching real Start menu links.
Set-Content "$dir\.lp-installed" $setup.Assembly.GetName().Version.ToString(3) -Encoding Ascii
$wait=$setup.GetMethod('waitForParent',$flags)
function Invoke-UpdateEntry([int]$parentId){
    $setup.GetMethod('Main',$flags).Invoke($null,(,[string[]]@('--update',"$parentId")))
}
if((Invoke-UpdateEntry $PID) -ne 4 -or (Invoke-UpdateEntry 0) -ne 4){throw 'Wrong parent accepted'}
Write-Host 'PASS unrelated running parent and invalid ID rejected'
Add-Type -OutputType WindowsApplication -OutputAssembly "$dir\LocalPilot.exe" -TypeDefinition 'public class ExitTest {public static void Main(string[] args){System.Threading.Thread.Sleep(int.Parse(args[0]));}}'
$child=Start-Process "$dir\LocalPilot.exe" -ArgumentList '500' -WindowStyle Hidden -PassThru
$handle=[Diagnostics.Process]::GetProcessById($child.Id)
if(!$child.WaitForExit(10000)){throw 'Child timeout'}
$oldFailed=$false
try{$null=$handle.get_ProcessName()}catch{$oldFailed=$true;Write-Host "Previous lookup: $($_.Exception.GetBaseException().Message)"}
if(!$oldFailed){throw 'Could not reproduce stale lookup'}
if(!$wait.Invoke($null,@($handle))){throw 'Exit not handled'}
if((Invoke-UpdateEntry $child.Id) -ne 0){throw 'Exited parent rejected'}
Write-Host 'PASS already exited child and stale Process object'
$child.Dispose();$handle.Dispose()
$child=Start-Process "$dir\LocalPilot.exe" -ArgumentList '1500' -WindowStyle Hidden -PassThru
if($child.HasExited -or (Invoke-UpdateEntry $child.Id) -ne 0 -or !$child.HasExited){throw 'Wait failed'}
$child.Dispose()
Write-Host 'PASS update entry waited for live LocalPilot process'
