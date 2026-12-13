import { execFileSync } from 'node:child_process';
import { join } from 'node:path';

export function build(directory,{ test = false } = {}) {
  const framework = join(process.env.SystemRoot,'Microsoft.NET','Framework64','v4.0.30319');
  const compiler = join(framework,'csc.exe');
  const flags = ['/nologo','/codepage:65001','/platform:x64','/optimize+',
    '/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll',
    ...['UIAutomationClient.dll','UIAutomationTypes.dll','WindowsBase.dll'].map(name => '/r:'+join(framework,'WPF',name))];
  const run = (exe,args) => execFileSync(exe,args,{cwd:directory,windowsHide:true,stdio:'inherit'});
  const sources=['Guard.cs','WindowsAccess.cs','Recovery.cs',
    'ActiveChat.cs','Program.cs','WindowEvents.cs','Engine.cs','PopupState.cs','Directions.cs',
    'PopupView.cs','PopupController.cs'];
  run(compiler,[...flags,'/target:winexe','/main:DraftPreviewApp.Program','/out:DraftPreviewApp.exe',...sources]);
  run(compiler,[...flags,'/target:winexe','/main:DraftPreviewApp.DraftSession','/out:DraftPreviewSession.exe','Recovery.cs']);
  if (test) {
    run(compiler,[...flags,'/target:exe','/main:RecoveryTest','/out:RecoveryTest.exe','test\\RecoveryTest.cs','Recovery.cs']);
    run(join(directory,'RecoveryTest.exe'),[]);
    run(compiler,[...flags,'/target:exe','/main:PopupIntegration','/out:PopupIntegration.exe','test\\PopupIntegration.cs',...sources]);
    run(join(directory,'PopupIntegration.exe'),[]);
    for (const [name,inputs] of [['GuardTest',['Guard.cs']],['PopupTest',['PopupState.cs','Directions.cs']]]) {
      run(compiler,[...flags,'/target:exe','/out:'+name+'.exe','test\\'+name+'.cs',...inputs]);
      run(join(directory,name+'.exe'),[]);
    }
  }
}
