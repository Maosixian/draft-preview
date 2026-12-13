import {execFileSync} from 'node:child_process';
import {existsSync} from 'node:fs';
import {join,resolve,dirname} from 'node:path';
import {fileURLToPath} from 'node:url';

const action=process.argv[2];
if(!['enable','disable'].includes(action))throw new Error('Select enable or disable.');
const root=dirname(fileURLToPath(import.meta.url));
const parent=resolve(process.env.USERPROFILE,'Programs','DraftPreviewDesktop');
if(dirname(root).toLowerCase()!==parent.toLowerCase())throw new Error('Run Login-Settings.cmd after installation.');
const dir=join(root,'windows-hotkey');
const exe=join(dir,'DraftPreviewSession.exe');
if(!existsSync(exe))throw new Error('Install the application first.');
const ps=join(process.env.SystemRoot,'System32','WindowsPowerShell','v1.0','powershell.exe');
const script=[
  "$ErrorActionPreference='Stop'",
  "$name='Draft Preview Ctrl+G'",
  "$me=[Security.Principal.WindowsIdentity]::GetCurrent().Name",
  "$old=Get-ScheduledTask -TaskName $name -TaskPath '\\' -ErrorAction SilentlyContinue",
  "if($old){",
  "  $path=$old.Actions[0].Execute",
  "  $versionDir=Split-Path (Split-Path $path -Parent) -Parent",
  "  if($old.Actions.Count -ne 1 -or $old.Triggers.Count -ne 1 -or $old.Triggers[0].UserId -ne $me -or $old.Principal.UserId -notin @($me,$env:USERNAME) -or $old.Principal.RunLevel -ne 'Limited' -or $old.Principal.LogonType -ne 'Interactive' -or (Split-Path $versionDir -Parent) -ne $env:TRAY_ROOT -or $path -ne (Join-Path $versionDir 'windows-hotkey\\DraftPreviewSession.exe')){throw 'A different task already uses this name.'}",
  "}",
  "if($env:TRAY_MODE -eq 'disable'){",
  "  if($old){Unregister-ScheduledTask -TaskName $name -TaskPath '\\' -Confirm:$false}",
  "  Write-Host 'Start on sign-in is off. The current session is unchanged.'",
  "  exit 0",
  "}",
  "$a=New-ScheduledTaskAction -Execute $env:TRAY_LAUNCHER -WorkingDirectory $env:TRAY_DIR",
  "$trigger=New-ScheduledTaskTrigger -AtLogOn -User $me",
  "$principal=New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Limited",
  "$settings=New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable",
  "if($old){",
  "  Set-ScheduledTask -TaskName $name -TaskPath '\\' -Action $a -Trigger $trigger -Settings $settings -Principal $principal | Out-Null",
  "  Enable-ScheduledTask -TaskName $name -TaskPath '\\' | Out-Null",
  "}else{",
  "  Register-ScheduledTask -TaskName $name -TaskPath '\\' -Action $a -Trigger $trigger -Settings $settings -Principal $principal -Description 'Start Draft Preview Ctrl+G in the current user session.' | Out-Null",
  "}",
  "$task=Get-ScheduledTask -TaskName $name -TaskPath '\\'",
  "if(!$task.Settings.Enabled -or $task.Triggers[0].UserId -ne $me -or $task.Actions[0].Execute -ne $env:TRAY_LAUNCHER){throw 'Could not verify sign-in settings.'}",
  "Write-Host 'Start on sign-in is on for the current user.'"
].join('\n');
try{
  execFileSync(ps,['-NoLogo','-NoProfile','-NonInteractive','-Command',script],{
    windowsHide:true,stdio:'inherit',env:{...process.env,TRAY_ROOT:parent,TRAY_DIR:dir,TRAY_LAUNCHER:exe,TRAY_MODE:action}
  });
}catch{console.error('Could not change the sign-in setting. Check Windows permissions.');process.exitCode=1;}
