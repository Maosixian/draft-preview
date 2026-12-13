using System;
using DraftPreviewApp;
class RecoveryTest {
    static void Assert(bool ok,string name) { if(!ok)throw new Exception(name); }
    static int Main() {
        var editor=new IntPtr(10);
        var browser=new IntPtr(20);
        int tries=0, releases=0, warnings=0;
        bool recognized=false,free=false;
        var lease=new HotkeyLease(w=>w==editor && recognized,
            ()=>{tries++;return free;},()=>{releases++;},()=>{warnings++;});
        lease.Update(editor,false);
        Assert(tries==0,"not recognized");
        recognized=true;
        lease.Update(editor,false);
        Assert(tries==1 && !lease.Registered,"recover transient identity failure");
        for(int i=0;i<4;i++)lease.Update(editor,false);
        Assert(warnings==1 && !lease.Registered,"one warning per conflict");
        free=true;
        lease.Update(editor,false);
        Assert(lease.Registered,"recover without window switch");
        int stable=tries;
        for(int i=0;i<20;i++)lease.Update(editor,false);
        Assert(tries==stable,"stable registration");
        lease.Update(browser,false);
        Assert(!lease.Registered && releases==1,"release outside host");
        lease.Update(editor,false);
        Assert(lease.Registered,"recover missed foreground callback via timer");
        lease.Update(editor,true);
        for(int i=0;i<10;i++)lease.Update(editor,true);
        Assert(!lease.Registered && releases==2,"stay paused");
        lease.Update(editor,false);
        Assert(lease.Registered,"resume");
        lease.Detach();
        Assert(!lease.Registered && releases==3,"handle destroyed");
        lease.Update(editor,false);
        Assert(lease.Registered,"handle recreated");
        lease.Update(IntPtr.Zero,false);
        Assert(!lease.Registered && releases==4,"desktop locked");
        Assert(SessionPolicy.RetryDelay(1)==1000 && SessionPolicy.RetryDelay(2)>1000,"bounded retry");
        Assert(SessionPolicy.RetryDelay(4)<0,"crash loop stops");
        Console.WriteLine("PASS: missed events, identity retry, conflict retry, single warning, stable registration, focus, pause, resume, handle replacement, lock, crash cap");
        return 0;
    }
}
