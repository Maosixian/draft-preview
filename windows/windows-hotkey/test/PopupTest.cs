using System;
using System.Linq;
using DraftPreviewApp;

class PopupTest {
    static void Check(bool condition,string name) {
        if(!condition) throw new Exception(name);
    }
    static int Main(){
        var state = new PopupState();
        Check(!state.RequestApply(),"initial Enter must not write");
        state.Captured();
        var first = state.Begin("auto");
        Check(!state.RequestApply(),"Enter during generation must not arm auto-write");
        var next = state.Begin("deep");
        Check(first!=next && !state.Complete(first,"late"),"reject late result");
        Check(state.Complete(next,"可用结果"),"take latest");
        Check(state.Phase==PopupPhase.Preview && state.Text=="可用结果","preview before write");
        Check(state.RequestApply() && !state.RequestApply(),"exactly one write per confirmation");
        state.Applied();
        Check(!state.RequestApply(),"no second commit");
        var cancelled = new PopupState();
        cancelled.Captured();
        int pending=cancelled.Begin("short");
        cancelled.Discard();
        Check(!cancelled.Complete(pending,"late") && !cancelled.RequestApply(),"Esc must win");
        var retry = new PopupState();
        retry.Captured();
        int failed=retry.Begin("plan");
        Check(retry.Failed(failed) && !retry.RequestApply(),"offline must not write");
        Check(retry.Complete(retry.Begin("plan"),"recovered"),"retry");
        Check(Directions.All.Select(d=>d.Id).Distinct().Count()==26,"all methods available");
        Check(Directions.All.First().Id=="auto","automatic first");
        Console.WriteLine("Popup gates, late result, cancel, retry, single apply and 26 choices passed.");
        return 0;
    }
}
