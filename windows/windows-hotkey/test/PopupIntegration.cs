using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DraftPreviewApp;

class FixtureEditor : IEditor {
    public string Link="codex://threads/11111111-1111-4111-9111-111111111111";
    public string Source="帮我看看工具栏为什么不能显示完整，先别改设置。";
    public string Applied;
    public int Writes;
    public bool ChangeTarget,ChangeText;
    public PopupView Popup;
    public int Reads, LinkReads, RouteChecks;
    public bool ReadWhileShown;
    public string Scenario;
    private bool afterRestore;
    public Task<Snapshot> Read(IntPtr window){
        Reads++;
        if(!afterRestore && Popup.Visible)ReadWhileShown=true;
        if(Scenario=="visible-steals-focus" && !afterRestore && Popup.Visible)throw new InvalidOperationException("focus");
        if(Scenario=="empty-draft")throw new InvalidOperationException("empty");
        if(Scenario=="first-empty" && Reads==1) throw new InvalidOperationException("empty");
        if(Scenario=="blur-then-return" && afterRestore && Reads==3)throw new InvalidOperationException("focus-pending");
        if(Scenario=="return-empty" && afterRestore && Reads<=4)throw new InvalidOperationException("empty");
        if(Scenario=="source-deleted" && afterRestore)throw new InvalidOperationException("empty");
        return Task.FromResult(new Snapshot(window,"same-box",ChangeText ? Source+"新增" : Source,0,"0:0"));
    }
    public Task<string> ReadLink(IntPtr owner,IntPtr window){
        LinkReads++;
        if(Scenario=="retry-apply" && LinkReads==2)throw new InvalidOperationException("chat-provider");
        if(Scenario=="retry-then-change" && LinkReads==2)throw new InvalidOperationException("chat-timeout");
        if(Scenario=="retry-route" && LinkReads==1)throw new InvalidOperationException("chat-unconfirmed");
        if(!afterRestore && Popup.Visible)ReadWhileShown=true;
        return Task.FromResult(ChangeTarget ? Link.Replace("1","2") : Link);
    }
    public Task VerifyRoute(string link) {
        RouteChecks++;
        if(Scenario=="during-generation" && RouteChecks>1)ChangeTarget=true;
        if(Link!=link || ChangeTarget) throw new InvalidOperationException("changed");
        return Task.FromResult(true);
    }
    public Task RestoreFocus(IntPtr target,PopupView view){afterRestore=true;return Task.FromResult(true);}
    public Task Write(Snapshot first,string a,string b,string replacement){
        if(!Guard.CanApply(first,new Snapshot(first.Window,"same-box",Source,0,"0:0"),a,b))throw new Exception("unexpected write");
        Writes++;
        Applied=replacement;
        if(Scenario=="uncertain-write") throw new InvalidOperationException("readback");
        return Task.FromResult(true);
    }
}

class PopupIntegration {
    const string Result="请帮我检查工具栏显示不完整的问题。先比较窗口尺寸和系统缩放，保留现有设置。";
    static void Check(bool pass,string message){if(!pass)throw new Exception(message);}
    static async Task Wait(Func<bool> ready,int timeout=12000) {
        var timer=Stopwatch.StartNew();
        while(!ready() && timer.ElapsedMilliseconds<timeout){await Task.Delay(8);}
        Check(ready(),"Test deadline exceeded");
    }
    static void Draw(PopupView form,string name){
        using(var bmp=new Bitmap(form.Width,form.Height)){
            form.DrawToBitmap(bmp,new Rectangle(Point.Empty,form.Size));
            bmp.Save(Path.Combine("test",name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static int exitCode;
    static int calls;
    static bool offline;
    static Task<string> Generate(string link,string text,string mode,CancellationToken cancel){
        calls++;
        if(offline) throw new InvalidOperationException("unavailable");
        return Task.FromResult(mode=="short"?"请检查工具栏显示异常，暂时别改设置。":Result);
    }
    static void Key(PopupController controller, Keys key,PopupView form) {
        var m=Message.Create(form.Handle,0x100,new IntPtr((int)key),IntPtr.Zero);
        Check(controller.PreFilterMessage(ref m),"Popup did not consume its key");
    }
    static async Task Run(string scenario,int dpi) {
        var mock=new FixtureEditor();
        offline=scenario=="retry";
        var clock=Stopwatch.StartNew();
        var form=new PopupView(new Rectangle(-13000,-12000,1900,1200),dpi);
        using(var controller=new PopupController(form,new IntPtr(12345),mock,Generate)){
            mock.Popup=form;mock.Scenario=scenario;
            form.Prepare();
            Console.WriteLine("Testing "+scenario);
            clock.Restart();
            controller.Start();
            controller.Start();
            controller.Accept();
            Check(!form.Visible,"Form must stay hidden until editor verification completes");
            await Wait(()=>form.Visible);
            if(controller.Phase==PopupPhase.Generating)Key(controller,Keys.Enter,form);
            Check(mock.Writes==0,"Early Enter must not commit");
            long firstPaint=clock.ElapsedMilliseconds;
            if(scenario=="during-generation") {
                await Wait(()=>controller.Phase!=PopupPhase.Generating);
                Check(!form.HasPreview && mock.Writes==0 && controller.CanRecapture,"switched during generation");
                Key(controller,Keys.Enter,form);
                Check(mock.Writes==0,"stale preview must never apply");
                Key(controller,Keys.Escape,form);
                Console.WriteLine("PASS during-generation; no stale preview, no writes");
                return;
            }
            if(scenario=="empty-draft") {
                Check(!form.HasPreview && mock.LinkReads==0 && mock.Writes==0,"Empty source must not touch link or write");
                Check(controller.CanRecapture,"An error must not trap the user in a stale popup");
                Key(controller,Keys.Escape,form);
                Console.WriteLine("PASS empty-draft; no model call, link or write");
                return;
            }
            if(scenario=="retry-route"){
                Check(controller.CanRecapture && mock.Writes==0,"initial verification must fail safely");
                var recheck=(Button)System.Linq.Enumerable.First(form.Controls.Find("again",true));
                Check(recheck.Enabled && recheck.Visible,"retry button for chat verification");
                recheck.PerformClick();
            }
            if(offline){
                await Wait(()=>controller.Phase==PopupPhase.Failure);
                Check(!form.HasPreview&&mock.Writes==0,"Error cannot apply");
                if(Environment.GetEnvironmentVariable("DP_DRAW_TESTS")=="1")Draw(form,"popup-offline");
                offline=false;
                var retry=(Button)System.Linq.Enumerable.First(form.Controls.Find("again",true));
                Console.WriteLine("retry Enabled="+retry.Enabled+" visible="+retry.Visible);
                retry.PerformClick();
                Console.WriteLine("after retry="+controller.Phase);
            }
            await Wait(()=>controller.Phase==PopupPhase.Preview);
            Console.WriteLine("preview visible="+form.HasPreview);
            Check(!mock.ReadWhileShown,"Popup was visible during source capture");
            Check(mock.LinkReads==(scenario=="retry-route"?2:1) && mock.Reads>=2,"Need a verified editor and chat before showing preview");
            Check(form.HasPreview && form.PreviewText.Contains("工具栏显示") && mock.Writes==0,"Preview must precede acceptance");
            if(Environment.GetEnvironmentVariable("DP_DRAW_TESTS")=="1")Draw(form,"popup-"+scenario);
            if(scenario=="change-chat")mock.ChangeTarget=true;
            if(scenario=="change-text")mock.ChangeText=true;
            if(scenario=="uncertain-write") {
                Key(controller,Keys.Enter,form);
                await Wait(()=>controller.Phase==PopupPhase.Closed);
                Key(controller,Keys.Enter,form);
                Check(mock.Writes==1 && !form.HasPreview,"uncertain write cannot be duplicated");
                Console.WriteLine("PASS uncertain-write; second Enter ignored");
                return;
            }
            if(scenario=="cancel") {
                Key(controller,Keys.Escape,form);
                Check(mock.Writes==0,"Esc cannot apply");
            } else if(scenario=="change-chat" || scenario=="change-text" || scenario=="source-deleted"){
                controller.Accept();
                await Wait(()=>controller.Phase==PopupPhase.Closed);
                Check(mock.Writes==0,"Stale text or wrong chat");
            } else {
                if(scenario=="retry-apply" || scenario=="retry-then-change") {
                    int callsBefore=calls;
                    Key(controller,Keys.Enter,form);
                    await Wait(()=>controller.Phase!=PopupPhase.Applying);
                    Check(controller.Phase==PopupPhase.Preview && form.HasPreview && mock.Writes==0,"preserve preview on pre-write failure");
                    Check(callsBefore==calls && form.PreviewText.Contains("工具栏显示"),"no new model call after lost focus");
                    if(scenario=="retry-then-change") {
                        mock.ChangeTarget=true;
                        Key(controller,Keys.Enter,form);
                        await Wait(()=>controller.Phase==PopupPhase.Closed);
                        Check(mock.Writes==0,"must recheck chat after retry");
                        Console.WriteLine("PASS retry-then-change; zero writes");
                        return;
                    }
                }
                if(scenario=="switch"){
                    var button=(Button)System.Linq.Enumerable.First(form.Controls.Find("slot1",true));
                    button.PerformClick();
                    await Wait(()=>controller.Phase==PopupPhase.Preview && form.ActiveMethod=="short");
                }
                Key(controller,Keys.Enter,form);
                controller.Accept();
                await Wait(()=>mock.Writes==1);
                Check(mock.Applied==(scenario=="switch"?"请检查工具栏显示异常，暂时别改设置。":Result),"Wrong direction");
            }
            if(!form.IsDisposed)form.Dispose();
            Console.WriteLine("PASS "+scenario+" at "+dpi+" dpi, capture and first paint="+firstPaint+" ms; writes="+mock.Writes);
        }
    }
    static void Report(Exception e){
        Console.Error.WriteLine("FAIL "+e.GetType().FullName);
        try{Console.Error.WriteLine(e.Message);}catch{}
        try{Console.Error.WriteLine(e.TargetSite.Name);}catch{}
        try{Console.Error.WriteLine(e.StackTrace);}catch{}
        if(e.InnerException!=null)Report(e.InnerException);
    }
    [STAThread]
    static int Main(string[] args) {
        AppDomain.CurrentDomain.UnhandledException+=(s,e)=>Report((Exception)e.ExceptionObject);
        Application.ThreadException+=(s,e)=>{Report(e.Exception);Environment.Exit(3);};
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var scenarios=args.Length>0 ? args : new[]{
            "happy","visible-steals-focus","first-empty","blur-then-return","return-empty",
            "source-deleted","empty-draft","switch","retry-route","retry-apply","retry-then-change","during-generation","uncertain-write","change-chat","change-text","cancel","retry","zoom"
        };
        using(var harness=new Control()) {
            var handle=harness.Handle;
            harness.BeginInvoke(new Action(async ()=>{
                try {
                    foreach(string scenario in scenarios) await Run(scenario,scenario=="zoom"?144:96);
                } catch (Exception error) {
                    Report(error);
                    exitCode=1;
                } finally {
                    Application.ExitThread();
                }
            }));
            Application.Run();
        }
        return exitCode;
    }
}