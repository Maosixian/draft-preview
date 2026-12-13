import { createHash } from 'node:crypto';
import { openSync,readSync,closeSync,copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import { execFileSync, spawn } from 'node:child_process';
import { join, dirname, resolve, basename } from 'node:path';
import { fileURLToPath } from 'node:url';
import { tmpdir } from 'node:os';
import { build } from './build.mjs';

const source = fileURLToPath(new URL('./', import.meta.url));
const check = process.argv[2] === '--check';
const stageOnly = process.argv[2] === '--stage-only';
if(process.argv[2] && !check && !stageOnly)throw new Error('Unknown installation option');
const parent = check ? (process.env.DP_TEST_PARENT || tmpdir()) : join(process.env.USERPROFILE,'Programs','DraftPreviewDesktop');
const version = '1.1.0';
const home = join(parent,'v'+version);
const system = join(process.env.SystemRoot,'System32');
const ps = join(system,'WindowsPowerShell','v1.0','powershell.exe');
const model = 'Xenova/multilingual-e5-small';
const revision = '761b726dd34fb83930e26aab4e9ac3899aa1fa78';
const hashes = {
  'config.json':'CB99455288675345E1A4F411438D5D0ADBBA5FBD3A67EA4FB03C015433B996C1',
  'tokenizer_config.json':'A1D6BC8734A6F635DC158508BEF000F8E2E5A759C7D92F984B2C86E5FF53425B',
  'tokenizer.json':'0B44A9D7B51C3C62626640CDA0E2C2F70FDACDC25BBBD68038369D14EBDF4C39',
  'onnx/model_quantized.onnx':'F80102D3F2A1229F387D3C81909990D8945513E347B0EAB049F7DE3C6F98C193'
};
const run = (exe,args,cwd=source,env=process.env) => execFileSync(exe,args,{cwd,env,windowsHide:true,stdio:'inherit'});
const ensure = folder => mkdirSync(folder,{recursive:true});
function copy(from,to) {
  ensure(dirname(to));
  copyFileSync(from,to);
}
function digest(path) {
  const sha=createHash('sha256');
  const buffer=Buffer.allocUnsafe(1024*1024);
  const file=openSync(path,'r');
  try {
    let bytes;
    while((bytes=readSync(file,buffer,0,buffer.length,null))) sha.update(buffer.subarray(0,bytes));
    return sha.digest('hex').toUpperCase();
  } finally {closeSync(file);}
}
function verify(path,hash) {
  if (digest(path) !== hash)
    throw new Error('Checksum mismatch: '+path);
}

function prepare(target) {
  console.log('Building the Ctrl+G popup ...');
  const ui = join(target,'windows-hotkey');
  const pro = join(target,'professional');
  ensure(join(target,'worker'));
  copy(process.execPath,join(target,'runtime','node.exe'));
  copy(join(dirname(process.execPath),'LICENSE'),join(target,'runtime','LICENSE'));
  const files = [
    'codex-runtime.mjs','rewrite.mjs','rewrite-schema.json','check.mjs','login.mjs',
    ...['context.mjs','intent.mjs','chat.mjs','expertise.mjs','knowledge.mjs','presets.mjs','workflow.mjs','profile.mjs',
      'writing-rules.json','rewrite-schema.json','preview-schema.json','package.json','package-lock.json'].map(f=>'professional/'+f),
    ...['Guard.cs','WindowsAccess.cs','Recovery.cs','ActiveChat.cs','Program.cs','WindowEvents.cs','Engine.cs',
      'PopupState.cs','Directions.cs','PopupView.cs','PopupController.cs','command.mjs'].map(f=>'windows-hotkey/'+f)
  ];
  if (check) files.push('windows-hotkey/test/RecoveryTest.cs','windows-hotkey/test/PopupTest.cs','windows-hotkey/test/GuardTest.cs','windows-hotkey/test/PopupIntegration.cs');
  for (const file of files) copy(join(source,file),join(target,file));
  build(ui,{test:check});
  const receipt = join(source,'knowledge-release.json');
  const skill = join(target,'skill');
  copy(receipt,join(skill,'.release.json'));
  for (const file of ['references/decisions.md','references/domains.md','references/ui-ux.md','references/methods.json']) {
    const from = resolve(source,file);
    verify(from,JSON.parse(readFileSync(receipt)).files[file].toUpperCase());
    copy(from,join(skill,file));
  }

  console.log('Installing local search dependencies ...');
    const npm = join(dirname(process.execPath),'node_modules','npm','bin','npm-cli.js');
    run(process.execPath,[npm,'ci','--ignore-scripts','--no-fund','--no-audit','--omit=dev','--prefer-offline','--no-update-notifier'],pro);
  console.log('Preparing multilingual search ...');
  for (const [file,hash] of Object.entries(hashes)) {
    const to = join(pro,'model-cache',model,file);
    {
      const cache = join(parent,'downloads',revision,file);
      ensure(dirname(cache));
      let cached = false;
      if (existsSync(cache)) {
        try { verify(cache,hash); cached = true; } catch { /* download a fresh copy */ }
      }
      if (!cached) run(join(system,'curl.exe'),['-fSL','--proto','=https','--proto-redir','=https',
        '--retry','3','--connect-timeout','25','--max-time','900','-o',cache,
        'https://huggingface.co/'+model+'/resolve/'+revision+'/'+file+'?download=true']);
      verify(cache,hash);
      copy(cache,to);
    }
    verify(to,hash);
  }
}

function validate(target) {
  console.log('Checking Codex login and indexing knowledge locally ...');
  run(join(target,'runtime','node.exe'),['--no-warnings','check.mjs'],target);
}
function verifyRunning(launcher,worker) {
  // Only the correct pair in this Windows session counts as ready.
  const script=[
    "$ErrorActionPreference='Stop'",
    "$sid=(Get-Process -Id $PID).SessionId",
    "foreach($n in 1..24){",
    "  $a=Get-Process -Name DraftPreviewSession -ErrorAction SilentlyContinue | Where-Object {$_.SessionId -eq $sid -and $_.Path -eq $env:TRAY_LAUNCHER}",
    "  $b=Get-Process -Name DraftPreviewApp -ErrorAction SilentlyContinue | Where-Object {$_.SessionId -eq $sid -and $_.Path -eq $env:TRAY_WORKER}",
    "  if($a -and $b -and $b.Responding){exit 0}",
    "  Start-Sleep -Milliseconds 250",
    "}",
    "throw 'The session and tray are not both ready. Exit any previous version and retry.'"
  ].join('\n');
  run(ps,['-NoProfile','-NonInteractive','-Command',script],home,{...process.env,TRAY_LAUNCHER:launcher,TRAY_WORKER:worker});
}

async function activate() {
  const ui = join(home,'windows-hotkey');
  const launcher = join(ui,'DraftPreviewSession.exe');
  const worker = join(ui,'DraftPreviewApp.exe');
  const previous = ['1.0.0','1.0.0-internal','1.0.1'];
  const allowed=[launcher,worker];
  for(const base of [parent,join(process.env.LOCALAPPDATA,'DraftPreviewDesktop')]) {
    for(const version of previous)for(const exe of [launcher,worker]) {
      allowed.push(join(base,'v'+version,'windows-hotkey',basename(exe)));
    }
  }
  const setup=[
    "$ErrorActionPreference='Stop'",
    "$path=Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Draft Preview Ctrl+G.lnk'",
    "$shell=New-Object -ComObject WScript.Shell",
    "$item=$shell.CreateShortcut($path)",
    "if((Test-Path -LiteralPath $path) -and $item.TargetPath -notin ($env:TRAY_ALLOWED -split ';')) {throw 'A different desktop shortcut already exists.'}"
  ];
  const options={...process.env,TRAY_LAUNCHER:launcher,TRAY_WORKER:worker,TRAY_ALLOWED:allowed.join(';')};
  run(ps,['-NoProfile','-NonInteractive','-Command',[...setup,
    "$sid=(Get-Process -Id $PID).SessionId",
    "if(Get-Process -Name DraftPreviewSession,DraftPreviewApp -ErrorAction SilentlyContinue | Where-Object {$_.SessionId -eq $sid -and $_.Path -notin @($env:TRAY_LAUNCHER,$env:TRAY_WORKER)}){throw 'Exit the previous version in the system tray first.'}"
  ].join('\n')],home,options);
  const child = spawn(launcher,[],{cwd:ui,stdio:'ignore',detached:true,windowsHide:true});
  await new Promise((resolve,reject)=>{child.once('error',reject);child.once('spawn',resolve);});
  child.unref();
  verifyRunning(launcher,worker);
  run(ps,['-NoProfile','-NonInteractive','-Command',[...setup,
    "$item.TargetPath=$env:TRAY_LAUNCHER",
    "$item.IconLocation=$env:TRAY_WORKER+',0'",
    "$item.Arguments=''",
    "$item.WorkingDirectory=Split-Path -Parent $env:TRAY_LAUNCHER",
    "$item.Save()",
    "if($shell.CreateShortcut($path).TargetPath -ne $env:TRAY_LAUNCHER){throw 'Shortcut verification failed.'}"
  ].join('\n')],home,options);
  console.log('Ready. Press Ctrl+G in Codex. Use Login-Settings.cmd if you want to start on sign-in.');
}

async function install() {
  if (process.platform !== 'win32' || process.arch !== 'x64') throw new Error('Windows x64 required.');
  run(ps,['-NoProfile','-NonInteractive','-Command',
    "if (!(Get-AppxPackage -Name OpenAI.Codex)) {throw 'Install and sign in to Codex Desktop first.'}"]);
  ensure(parent);
  if (!check && existsSync(home)) {
    if (readFileSync(join(home,'installed-version'),'utf8') !== version) throw new Error('Install directory is already in use.');
    const receipt=JSON.parse(readFileSync(join(home,'installed-files.json'),'utf8'));
    for(const [name,sha] of Object.entries(receipt)) {
      const file=resolve(home,name);
      if(!file.startsWith(home+'\\'))throw new Error('Invalid installed file path.');
      verify(file,sha);
      if(existsSync(join(source,name)) && !name.endsWith('.exe'))verify(join(source,name),sha);
    }
    validate(home);
  } else {
    const staging = mkdtempSync(join(parent,check?'xi-check-':'xi-setup-'));
    prepare(staging);
    validate(staging);
    if (check) {
      console.log('Verified without starting the tray app or creating a shortcut:',staging);
      return;
    }
    const protectedFiles=['runtime/node.exe','windows-hotkey/DraftPreviewApp.exe','windows-hotkey/DraftPreviewSession.exe','check.mjs','codex-runtime.mjs','rewrite.mjs','login.mjs',
      'windows-hotkey/command.mjs','professional/preview-schema.json',
      'skill/references/methods.json','skill/.release.json',
      ...['workflow','profile','presets','intent','chat','expertise','knowledge','context'].map(name=>'professional/'+name+'.mjs')];
    const receipt=Object.fromEntries(protectedFiles.map(file=>[file,digest(join(staging,file))]));
    writeFileSync(join(staging,'installed-files.json'),JSON.stringify(receipt,null,2));
    writeFileSync(join(staging,'installed-version'),version);
    renameSync(staging,home);
  }
  if(stageOnly){console.log('Verified locally. Tray and shortcuts unchanged:',home);return;}
  await activate();
}
install().catch(error => {console.error(error.message); process.exitCode=1;});
