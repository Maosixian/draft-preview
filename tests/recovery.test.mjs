import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync, writeFileSync, mkdtempSync, rmSync } from 'node:fs';
import { join, resolve, dirname } from 'node:path';
import { tmpdir } from 'node:os';
import { execFileSync } from 'node:child_process';

const read=path=>readFileSync(new URL('../'+path,import.meta.url),'utf8');
test('desktop launch and verification use the session and the tray, not just a running child',()=>{
  const source=read('windows/install.mjs');
  assert.ok(source.includes("join(process.env.USERPROFILE,'Programs','DraftPreviewDesktop')"));
  assert.ok(source.includes("const launcher = join(ui,'DraftPreviewSession.exe')"));
  assert.ok(source.includes("'windows-hotkey/DraftPreviewSession.exe'"));
  assert.ok(source.includes('spawn(launcher,'));
  assert.ok(source.includes('verifyRunning'));
  assert.ok(!source.includes('Register-ScheduledTask'));
  const settings=read('windows/login.mjs');
  assert.match(settings,/-AtLogOn -User /);
  assert.match(settings,/-LogonType Interactive -RunLevel Limited/);
  assert.match(settings,/Unregister-ScheduledTask/);
  assert.ok(read('Login-Settings.cmd').includes('v1.1.0'));
});

test('recovery handles an abnormal zero exit, keeps pause, and honors normal exit', {
  skip:process.platform!=='win32', timeout:30000,
},()=>{
  const dir=mkdtempSync(join(tmpdir(),'ctrlg-check-'));
  assert.equal(dirname(resolve(dir)),resolve(tmpdir()));
  const compiler=join(process.env.SystemRoot,'Microsoft.NET','Framework64','v4.0.30319','csc.exe');
  const run=(exe,args)=>execFileSync(exe,args,{cwd:dir,windowsHide:true,timeout:18000,stdio:'pipe'});
  const flags=['/nologo','/platform:x64','/target:winexe','/codepage:65001'];
  try {
    // Isolate this test from the real session and any running tray.
    const recovery=read('windows/windows-hotkey/Recovery.cs')
      .replace(/@"Local\\[a-zA-Z0-9]+SessionV1"/,'@"Local\\FixtureSession'+process.pid+'"')
      .replace('"DraftPreviewApp.exe"','"TestWorker.exe"');
    assert.ok(recovery.includes('FixtureSession'+process.pid));
    writeFileSync(join(dir,'Recovery.cs'),recovery);
    writeFileSync(join(dir,'TestWorker.cs'),[
      'using System; using System.IO; using DraftPreviewApp;',
      'class TestWorker { static void Main(){',
      'string log="runs.txt"; bool first=!File.Exists(log);',
      'File.AppendAllText(log,SessionSignals.Paused()?"paused ":"active ");',
      'if(first)SessionSignals.Pause(true); else SessionSignals.RequestExit();',
      '}}'
    ].join('\n'));
    run(compiler,[...flags,'/main:DraftPreviewApp.DraftSession','/out:TestSession.exe','Recovery.cs']);
    run(compiler,[...flags,'/main:TestWorker','/out:TestWorker.exe','Recovery.cs','TestWorker.cs']);
    run(join(dir,'TestSession.exe'),[]);
    assert.equal(readFileSync(join(dir,'runs.txt'),'utf8'),'active paused ');
    const events=readFileSync(join(dir,'session-events.txt'),'utf8');
    assert.match(events,/unexpected-exit code=0/);
    assert.match(events,/intentional-exit/);
  } finally {
    if(existsSync(dir))rmSync(dir,{recursive:true,maxRetries:4,retryDelay:200});
  }
});
