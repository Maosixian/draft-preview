using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DraftPreviewApp {
    internal static partial class Native {
        internal delegate void ForegroundEvent(IntPtr hook,uint eventId,IntPtr window,int obj,int child,uint thread,uint time);
        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr dll,ForegroundEvent callback,uint processId,uint threadId,uint flags);
        [DllImport("user32.dll")]
        internal static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")]
        internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        internal static void EnableDpi() {SetProcessDpiAwarenessContext(new IntPtr(-4));}
        internal static uint WindowDpi(IntPtr hwnd) {
            try { var dpi=GetDpiForWindow(hwnd); return dpi==0?96:dpi; }
            catch(EntryPointNotFoundException){return 96;}
        }
        internal static IntPtr WatchForeground(ForegroundEvent callback) {
            return SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,0);
        }
        internal static bool ReturnHeld() { return (GetAsyncKeyState(13)&0x8000)!=0; }
    }

    internal interface IEditor {
        Task<Snapshot> Read(IntPtr window);
        Task<string> ReadLink(IntPtr owner,IntPtr window);
        Task VerifyRoute(string link);
        Task RestoreFocus(IntPtr window,PopupView popup);
        Task Write(Snapshot original,string link,string verifiedLink,string replacement);
    }

    internal sealed class DesktopEditor : IEditor {
        private ActiveChat matched;
        public async Task<Snapshot> Read(IntPtr window) {
            var read=Task.Run(()=>FocusedEditor.Read(window,0).State);
            if(await Task.WhenAny(read,Task.Delay(4500))!=read) throw new InvalidOperationException("read-timeout");
            return await read;
        }
        public async Task<string> ReadLink(IntPtr owner,IntPtr window) {
            var current=await ActiveChat.Find(window,Status.Record,matched,Engine.ReadMarkers);
            if(Native.GetForegroundWindow()!=window || !Native.IsCodex(window))
                throw new InvalidOperationException("window-changed");
            if(matched!=null && !ActiveChat.Same(matched,current))throw new InvalidOperationException("changed");
            matched=current;
            return current.Link;
        }
        private void CheckRoute(string link) {
            if(matched==null || matched.Link!=link || !ActiveChat.Same(matched,ActiveChat.Read(ActiveChat.Database)))
                throw new InvalidOperationException("changed");
        }
        public Task VerifyRoute(string link) {return Task.Run(()=>CheckRoute(link));}
        public async Task RestoreFocus(IntPtr window,PopupView popup) {
            if(Native.GetForegroundWindow()!=popup.Handle || !Native.IsCodex(window))throw new InvalidOperationException("focus");
            for (int i=0;i<40 && (Native.ReturnHeld() || Native.KeysHeld());i++)await Task.Delay(30);
            if(Native.ReturnHeld() || Native.KeysHeld() || Native.GetForegroundWindow()!=popup.Handle)
                throw new InvalidOperationException("focus");
            // Ask the OS to return focus while the popup still owns the foreground.
            Native.SetForegroundWindow(window);
            popup.Hide();
            if(Native.GetForegroundWindow()!=window)Native.SetForegroundWindow(window);
            for(int i=0;i<12 && Native.GetForegroundWindow()!=window;i++)await Task.Delay(40);
            if(Native.GetForegroundWindow()!=window)throw new InvalidOperationException("focus");
            await Task.Delay(110);
        }
        public async Task Write(Snapshot original,string link,string verifiedLink,string replacement) {
            var stop=DateTime.UtcNow.AddSeconds(4);
            var write=Task.Run(()=>{
                var current=FocusedEditor.Read(original.Window,0);
                CheckRoute(link);
                if(!Guard.CanApply(original,current.State,link,verifiedLink) || Native.KeysHeld() ||
                    Native.ReturnHeld() || Native.GetForegroundWindow()!=original.Window || DateTime.UtcNow>stop)
                    throw new InvalidOperationException("changed");
                current.Value.SetValue(replacement);
            });
            if(await Task.WhenAny(write,Task.Delay(5000))!=write)throw new InvalidOperationException("readback");
            await write;
            for(int i=0;i<14;i++){
                await Task.Delay(115);
                Snapshot now;
                try { now=await Read(original.Window); }
                catch (InvalidOperationException error) {
                    if (error.Message=="empty" || error.Message=="focus-pending")continue;
                    throw new InvalidOperationException("readback");
                }
                if(now.Field!=original.Field)throw new InvalidOperationException("readback");
                if(now.Text.Replace("\r\n","\n")==replacement.Replace("\r\n","\n")){
                    try { await VerifyRoute(link); }
                    catch(InvalidOperationException) {throw new InvalidOperationException("readback");}
                    return;
                }
                if(now.Text!=original.Text)break;
            }
            throw new InvalidOperationException("readback");
        }
    }
}
