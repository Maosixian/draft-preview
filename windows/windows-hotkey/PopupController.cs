using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace DraftPreviewApp {
    internal sealed class PopupController : IMessageFilter,IDisposable {
        private readonly PopupView view;
        private readonly IntPtr window;
        private readonly IEditor editor;
        private readonly Func<string,string,string,CancellationToken,Task<string>> generate;
        private readonly Timer clock=new Timer {Interval=180};
        private readonly Stopwatch elapsed=new Stopwatch();
        private readonly PopupState state=new PopupState();
        private readonly Dictionary<string,string> versions=new Dictionary<string,string>();
        private readonly Dictionary<string,string[]> sources=new Dictionary<string,string[]>();
        private CancellationTokenSource pending;
        private Snapshot original;
        private string chat;
        private RestoreRecord previous;
        internal RestoreRecord SavedUndo;
        internal Action<RestoreRecord> OnSaved;
        private bool restoring;
        private bool closed;
        private readonly bool test;
        internal PopupPhase Phase {get{return state.Phase;}}
        internal bool CanRecapture {get;private set;}

        internal PopupController(PopupView form,IntPtr target,IEditor source,
            Func<string,string,string,CancellationToken,Task<string>> generator=null) {
            view=form;window=target;editor=source;
            test=generator!=null;
            generate=generator??Engine.Generate;
            // Capture starts at the hotkey, before this form is allowed to take focus.
            view.Cancelled+=Cancel;
            view.Accepted+=Accept;
            view.MethodPicked+=id=>Choose(id,false);
            view.Regenerate+=Retry;
            view.Restore+=PreviewUndo;
            view.FormClosing+=(s,e)=>{
                if(state.Phase==PopupPhase.Applying && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
                else CancelPending();
            };
            clock.Tick+=(s,e)=>view.Tick((int)elapsed.Elapsed.TotalSeconds);
        }

        private void Record(string code) {if(!test)Status.Record(code);}
        private void StartProgress(string title,string detail,string badge){
            view.SetBusy(title,detail,badge);elapsed.Restart();clock.Start();
        }

        private bool started;
        internal void Start() {
            if(started || closed)return;
            started=true;
            // Creating a hidden HWND is safe. Showing it before the two reads can displace the editor.
            var handle=view.Handle;
            view.BeginInvoke(new Action(Capture));
        }

        private void ActivateForReview() {
            bool canActivate=!test && (Native.GetForegroundWindow()==window || Native.GetForegroundWindow()==view.Handle);
            view.InCapture=!canActivate;
            if(!view.Visible) {
                view.Show();
                view.Update();
                Record("popup-visible");
            }
            view.InCapture=false;
            if(canActivate) {
                Native.SetForegroundWindow(view.Handle);
                view.Activate();
            }
        }

        private async Task<Snapshot> ReadSettled(string phase) {
            int[] backoff = {45,80,130,200,320};
            for(int attempt=0;;attempt++) {
                if(closed)throw new OperationCanceledException();
                try {
                    var snap=await editor.Read(window);
                    if(original!=null && (snap.Field!=original.Field || snap.Window!=original.Window))
                        throw new InvalidOperationException("changed");
                    return snap;
                } catch(InvalidOperationException error) {
                    if((error.Message!="empty" && error.Message!="focus-pending") || attempt>=backoff.Length)
                        throw;
                    if(attempt==0)Record(phase+"-retry-"+error.Message);
                }
                await Task.Delay(backoff[attempt]);
            }
        }

        private async void Capture() {
            if(closed)return;
            try {
                Record("capture-editor");
                StartProgress("正在读取草稿","核对原输入框和聊天，完成后即可切换方向。","准备中");
                if(!test) {
                    for(int i=0;i<70 && Native.KeysHeld();i++)await Task.Delay(20);
                    if(closed)return;
                    if(Native.KeysHeld())throw new InvalidOperationException("keys");
                }
                var source=await ReadSettled("source");
                if(closed)return;
                if(original!=null && (original.Text!=source.Text || original.Selection!=source.Selection ||
                    original.Revision!=source.Revision))throw new InvalidOperationException("changed");
                original=source;
                view.SetOriginal(original.Text);
                Record("capture-link");
                chat=await editor.ReadLink(view.Handle,window);
                if(closed)return;
                Record("capture-verify");
                var verified=await ReadSettled("link");
                if(closed)return;
                if(!Guard.CanApply(original,verified,chat,chat))throw new InvalidOperationException("changed");
                if(SavedUndo!=null && SavedUndo.Matches(original,chat))previous=SavedUndo;
                view.EnableRestore(previous!=null);
                state.Captured();
                ActivateForReview();
                Choose("auto",false);
            } catch(Exception error) {
                if(closed)return;
                clock.Stop();
                ActivateForReview();
                Error(error,false);
            }
        }

        private async void Retry() {
            if(closed)return;
            if(!CanRecapture){Choose(view.ActiveMethod,true);return;}
            if(state.Phase!=PopupPhase.Capture || original==null)return;
            CanRecapture=false;
            view.SetControls(false,false,false);
            try {
                await editor.RestoreFocus(window,view);
                if(closed)return;
                view.InCapture=true;
                Capture();
            } catch(Exception e) {
                if(closed)return;
                ActivateForReview();
                Error(e,false);
            }
        }
        private void CancelPending() {
            if(pending==null)return;
            var old=pending;
            pending=null;
            old.Cancel();
            old.Dispose();
        }

        private void PreviewUndo() {
            if(closed || previous==null || !previous.Matches(original,chat) || state.Phase==PopupPhase.Applying)return;
            int ticket=state.Begin("restore");
            CancelPending();
            restoring=true;
            if(state.Complete(ticket,previous.original)) {
                clock.Stop();
                view.SetReferences(null);
                view.ShowPreview(previous.original,true);
            }
        }

        private async void Choose(string mode,bool retry) {
            if(closed || state.Phase==PopupPhase.Applying || state.Phase==PopupPhase.Capture || state.Phase==PopupPhase.Closed)return;
            if(!retry && state.Mode==mode && state.Phase==PopupPhase.Generating)return;
            int ticket=state.Begin(mode);
            CancelPending();
            view.SetSelected(mode);
            restoring=false;
            pending=new CancellationTokenSource();
            var cancellation=pending.Token;
            try {
                string cached;
                if(!retry && versions.TryGetValue(mode,out cached)) {
                    await editor.VerifyRoute(chat);
                    if(closed || !state.Complete(ticket,cached))return;
                    clock.Stop();
                    view.SetReferences(sources[mode]);
                    view.ShowPreview(cached,false);
                    Record("preview-cached");
                    return;
                }
                Record("generating-"+mode);
                StartProgress("正在改写",Directions.Find(mode).Description,"Codex");
                await Task.Delay(test?15:mode=="auto"?100:140,cancellation);
                await editor.VerifyRoute(chat);
                cancellation.ThrowIfCancellationRequested();
                var reply=test
                    ? new RewriteReply{text=await Task.Run(()=>generate(chat,original.Text,mode,cancellation),cancellation)}
                    : await Task.Run(()=>Engine.WithReferences(chat,original.Text,mode,cancellation),cancellation);
                var text=reply.text;
                if(closed || !state.Busy(ticket))return;
                await editor.VerifyRoute(chat);
                if(closed || !state.Busy(ticket))return;
                if(String.IsNullOrWhiteSpace(text))throw new InvalidOperationException("unavailable");
                clock.Stop();view.SetReferences(reply.references);view.ShowPreview(text,false);
                if (!state.Complete(ticket,text)) return;
                versions[mode]=text;
                sources[mode]=reply.references;
                Record("preview-ready");
            } catch(Exception error) {
                if(!closed && state.Failed(ticket)) {
                    clock.Stop();
                    Error(error,true);
                }
            }
        }

        internal void Cancel() {
            if(closed || state.Phase==PopupPhase.Applying)return;
            Record("dismissed");
            state.Discard();
            CancelPending();
            view.Close();
        }

        internal async void Accept() {
            if(closed || !view.HasPreview || !state.RequestApply())return;
            string result=state.Text;
            bool attempted=false;
            try {
                view.WritePending();
                Record("return-focus");
                await editor.RestoreFocus(window,view);
                Record("verify-source");
                var now=await ReadSettled("restore");
                if(!Guard.CanApply(original,now,chat,chat))throw new InvalidOperationException("changed");
                Record("verify-chat");
                string again=await editor.ReadLink(view.Handle,window);
                if(!Guard.CanApply(original,now,chat,again))throw new InvalidOperationException("changed");
                Record("writing");
                attempted=true;
                await editor.Write(original,chat,again,result);
                Record(restoring?"restored":"applied");
                state.Applied();
                if(OnSaved!=null)OnSaved(restoring?null:new RestoreRecord{
                    original=original.Text,chat=chat,field=original.Field,result=result,
                    expires=DateTime.UtcNow.AddMinutes(2).Ticks,
                });
                view.Close();
            } catch(Exception error) {
                if(closed)return;
                if(!attempted && CanRetryBeforeWrite(error.Message) && state.ResumePreview()) {
                    ActivateForReview();
                    view.RetryApply(result,restoring);
                    Record("apply-retry-ready");
                    return;
                }
                state.Discard();
                ActivateForReview();
                if(attempted && error.Message!="changed")Error(new InvalidOperationException("readback"),false);
                else Error(error,false);
            }
        }
        // Never repeat a possibly completed write. Only explicit Enter may retry the
        // original preview, with all editor, account, route and draft checks repeated.
        private static bool CanRetryBeforeWrite(string code) {
            switch(code) {
                case "focus":case "focus-pending":case "read-timeout":case "chat-provider":
                case "chat-timeout":case "chat-pending":case "chat-history":case "chat-view":
                    return true;
                default:return false;
            }
        }
        private void Error(Exception error,bool retry){
            string code=error.Message;
            string detail;
            if(code=="changed" || code=="window-changed")retry=false;
            switch(code){
                case "empty":detail=original==null ? "当前输入框里没有可读文字。请把光标放回已写好的草稿。" : "原输入框已清空，或暂时无法读取。已停止回填，原文不会被补回。";break;
                case "focus-pending":detail="原输入框还未恢复焦点。请回到原来的草稿重试。";break;
                case "window-changed":detail="当前窗口已切换。请回到原聊天后重试。";break;
                case "editor-bounds":detail="原输入框暂时不可见。请让草稿出现在当前窗口。";break;
                case "rich":detail="当前文字含有结构化引用，无法安全回填。请用普通文本草稿。";break;
                case "editor":detail="请点击 Codex 主输入框，把光标留在要改写的文字里。";break;
                case "keys":detail="请松开组合键后重试。";break;
                case "ime":detail="请先完成中文选字，再按 Ctrl+G。";break;
                case "readonly":detail="这个输入框没有提供可写的文本接口。";break;
                case "length":detail="草稿最多支持 6,000 字。";break;
                case "chat-history":case "chat-view":case "chat-provider":case "chat-timeout":case "chat-pending":
                    detail="聊天窗口暂时没有响应。原稿已保留，可以直接重试。";break;
                case "route-unavailable":detail="本机暂时没有这条聊天的记录。请确认已打开有历史消息的本地聊天。";break;
                case "chat-no-text":case "chat-unconfirmed":detail="当前窗口与聊天记录未能匹配。原稿已保留，未使用其他聊天。";break;
                case "focus":case "changed":detail="原输入框、内容或聊天有变化。关闭后在要改写的草稿里重新按 Ctrl+G。";break;
                case "read-timeout":detail="输入框响应超时。关闭弹窗后再试。";break;
                case "readback":detail="无法确认写回结果。请回到原输入框核对，避免重复操作。";break;
                case "auth":detail="本机 Codex 登录已失效。登录后再点重试，原稿已保留。";break;
                case "rate-limit":detail="当前账号达到模型使用上限，请等额度恢复后重试。";break;
                case "model":detail="当前账号无法使用所选模型。请检查模型权限或客户端版本。";break;
                case "network":detail="连接中断。请检查网络后重试，原稿已保留。";break;
                case "cli":detail="找不到 Codex 命令行程序。请重新打开桌面版后再试。";break;
                case "timeout":detail="模型响应超时。网络恢复后可点击重试。";break;
                case "chat":detail="暂时无法读取本机聊天记录，请确认该聊天已经保存。";break;
                case "constraint":detail="这版可能遗漏关键数字或限制，请换个方向或重新生成。";break;
                case "private":detail="原稿可能包含敏感凭据，请先移除。";retry=false;break;
                case "unsafe-result":detail="改写结果未通过文本检查，请重试。";break;
                case "runtime":detail="无法启动本机改写进程，请检查 Codex 和 Node 环境。";break;
                default:code=retry?"unavailable":"editor-unavailable";
                    detail=retry?"连接或生成失败。请确认联网及 Codex 登录状态，再点重试。":"当前无法读取这个输入框。请关闭弹窗后重新尝试。";break;
            }
            CanRecapture=!retry;
            Record(code);
            if(original==null)view.SetOriginal("未取得原稿");
            bool routeError=code.StartsWith("chat-",StringComparison.Ordinal) || code=="route-unavailable";
            view.SetError(detail,retry,routeError);
            if(routeError && original!=null && state.Phase==PopupPhase.Capture)view.EnableRecheck();
        }
        public bool PreFilterMessage(ref Message m) {
            if(closed || !view.Visible || m.Msg!=0x100)return false;
            var focused=Control.FromHandle(m.HWnd);
            if(focused==null || (focused!=view && !view.Contains(focused)))return false;
            if(m.WParam.ToInt32()==13){
                if((m.LParam.ToInt64() & 0x40000000)==0)Accept();
                return true;
            }
            if(m.WParam.ToInt32()==27){Cancel();return true;}
            return false;
        }
        public void Dispose() {
            if(closed)return;
            closed=true;
            clock.Dispose();
            CancelPending();
            versions.Clear();sources.Clear();
            previous=null;SavedUndo=null;OnSaved=null;
        }
    }
}
