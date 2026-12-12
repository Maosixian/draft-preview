using System;
using System.IO;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace DraftPreviewApp {
    internal static class Status {
        private static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
        internal static void Record(string code) {
            // Only fixed stage names, no source text, window titles, IDs or editor values.
            try {
                File.WriteAllText(Path.Combine(Root,"last-status.txt"),code+Environment.NewLine,new UTF8Encoding(false));
                string path=Path.Combine(Root,"recent-stages.txt");
                if (File.Exists(path) && new FileInfo(path).Length>16000)
                    File.WriteAllText(path,"",new UTF8Encoding(false));
                File.AppendAllText(path,DateTime.Now.ToString("HH:mm:ss.fff")+" "+code+Environment.NewLine,new UTF8Encoding(false));
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
    }

    internal sealed class RestoreRecord {
        public string original {get;set;}
        public string field {get;set;}
        public string chat {get;set;}
        public string result {get;set;}
        public long expires {get;set;}
        internal bool Matches(Snapshot snap,string link) {
            return !String.IsNullOrWhiteSpace(original) && expires>DateTime.UtcNow.Ticks &&
                snap.Text==result && snap.Field==field && link==chat;
        }
    }

    internal sealed class TrayApp : Form {
        private const int Hotkey=0x5A4;
        private readonly NotifyIcon icon;
        private readonly Timer fallback=new Timer {Interval=1000};
        private readonly Timer forget=new Timer {Interval=120000};
        private readonly Native.ForegroundEvent callback;
        private IntPtr eventHandle;
        private bool registered, paused, closing;
        private IntPtr foreground, window;
        private PopupView prepared, openView;
        private PopupController controller;
        private RestoreRecord undo;
        private uint preparedDpi;
        private readonly Timer warmup = new Timer {Interval=850};

        internal TrayApp() {
            var menu=new ContextMenuStrip();
            menu.Items.Add("Ctrl+G   改写当前草稿").Enabled=false;
            var pause=new ToolStripMenuItem("暂停快捷键");
            pause.Click+=(s,e)=>{
                paused=!paused;pause.Checked=paused;
                UpdateHotkey(true);
                if(paused) DismissChild();
            };
            menu.Items.Add(pause);
            menu.Items.Add("退出",null,(s,e)=>Close());
            icon=new NotifyIcon {Icon=SystemIcons.Application,Text="Draft Preview · Ctrl+G 改写草稿", ContextMenuStrip=menu,Visible=true};
            ShowInTaskbar=false;
            FormBorderStyle=FormBorderStyle.None;
            var hidden=Handle;
            callback=OnForeground;
            eventHandle=Native.WatchForeground(callback);
            fallback.Tick+=(s,e)=>UpdateHotkey(false);
            if(eventHandle==IntPtr.Zero)fallback.Start();
            forget.Tick+=(s,e)=>{forget.Stop();undo=null;};
            warmup.Tick+=(s,e)=>{warmup.Stop();PrepareView();};
            warmup.Start();
            Status.Record("ready");
            UpdateHotkey(true);
        }
        protected override void SetVisibleCore(bool visible) { base.SetVisibleCore(false); }
        private void OnForeground(IntPtr hook,uint type,IntPtr hwnd,int objectId,int childId,uint thread,uint time) {
            if(!closing && !IsDisposed) UpdateHotkey(false);
        }
        private void UpdateHotkey(bool force) {
            var current=Native.GetForegroundWindow();
            if(!force && current==foreground)return;
            foreground=current;
            bool enabled=!paused && !closing && Native.IsCodex(current);
            if(enabled && !registered) {
                registered=Native.RegisterHotKey(Handle,Hotkey,Native.IndependentKey,Native.KeyG);
                if(!registered){
                    Status.Record("shortcut-in-use");
                    icon.ShowBalloonTip(3500,"Draft Preview","Ctrl+G 已被其他程序占用。",ToolTipIcon.Warning);
                }
            } else if(!enabled && registered) {
                Native.UnregisterHotKey(Handle,Hotkey);
                registered=false;
            }
        }
        private void PrepareView() {
            if(closing || paused || openView!=null || prepared!=null)return;
            var active=Native.GetForegroundWindow();
            preparedDpi=Native.WindowDpi(active);
            prepared=new PopupView(Screen.FromHandle(active).WorkingArea,preparedDpi);
            prepared.Prepare();
        }
        private void DismissChild() {
            if(controller!=null)controller.Cancel();
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==Native.HotKeyMessage && m.WParam.ToInt32()==Hotkey && registered && !paused) {
                var target=Native.GetForegroundWindow();
                if(Native.IsCodex(target))OpenPopup(target);
                return;
            }
            base.WndProc(ref m);
        }
        private void OpenPopup(IntPtr target) {
            if(controller!=null && controller.CanRecapture) {
                controller.Cancel();
            }
            if(openView!=null) {
                if (openView.Visible && !openView.InCapture) {
                    Native.SetForegroundWindow(openView.Handle);
                    openView.Activate();
                }
                return;
            }
            Status.Record("requested");
            var area=Screen.FromHandle(target).WorkingArea;
            uint dpi=Native.WindowDpi(target);
            if(prepared!=null && (preparedDpi!=dpi || prepared.Width>area.Width || prepared.Height>area.Height)) {
                prepared.Dispose();
                prepared=null;
            }
            var popup=prepared ?? new PopupView(area,dpi);
            prepared=null;
            openView=popup;
            popup.Location=new Point(area.Left+(area.Width-popup.Width)/2,area.Top+Math.Max(4,(area.Height-popup.Height)/2));
            var session=new PopupController(popup,target,new DesktopEditor());
            controller=session;
            session.SavedUndo=window==target?undo:null;
            session.OnSaved=record=>{
                window=target;
                undo=record;
                forget.Stop();
                if(undo!=null)forget.Start();
            };
            Application.AddMessageFilter(session);
            popup.FormClosed+=(s,e)=>{
                Application.RemoveMessageFilter(session);
                session.Dispose();
                controller=null;
                openView=null;
                if(!closing) {
                    warmup.Start();
                    UpdateHotkey(true);
                }
            };
            session.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            closing=true;
            if(eventHandle!=IntPtr.Zero)Native.UnhookWinEvent(eventHandle);
            if(registered) Native.UnregisterHotKey(Handle,Hotkey);
            DismissChild();
            warmup.Dispose();
            if(prepared!=null)prepared.Dispose();
            fallback.Dispose();forget.Dispose();
            icon.Visible=false;icon.Dispose();
            Status.Record("closed");
            base.OnFormClosing(e);
        }
    }

    internal static class Program {
        [STAThread]
        public static void Main(string[] args) {
            try {Native.EnableDpi();} catch(EntryPointNotFoundException){}
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool owner;
            using(var mutex=new Mutex(true,@"Local\DraftPreviewOnDemandV1",out owner)) {
                if(!owner)return;
                using(var app=new TrayApp())Application.Run(app);
            }
        }
    }
}
