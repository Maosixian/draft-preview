using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace DraftPreviewApp {
    // Reconcile the registration on each focus notification and on the UI timer.
    // A registration failure is never cached as a successful focus transition.
    internal sealed class HotkeyLease {
        private readonly Func<IntPtr,bool> isHost;
        private readonly Func<bool> acquire;
        private readonly Action release, warn;
        private bool warned;
        private IntPtr host;
        internal bool Registered { get; private set; }

        internal HotkeyLease(Func<IntPtr,bool> eligible,Func<bool> register,Action unregister,Action conflict) {
            isHost=eligible;acquire=register;release=unregister;warn=conflict;
        }
        internal void Update(IntPtr window,bool disabled) {
            if(disabled || window==IntPtr.Zero) {Detach();return;}
            if(Registered && host==window)return;
            if(!isHost(window)){Detach();return;}
            host=window;
            if(Registered)return;
            Registered=acquire();
            if(Registered){warned=false;return;}
            if(!warned){warned=true;warn();}
        }
        internal void Detach() {
            if(Registered)release();
            Registered=false;
            host=IntPtr.Zero;
        }
    }

    internal static class SessionPolicy {
        internal static int RetryDelay(int failures) {
            switch(failures){case 1:return 1000;case 2:return 5000;case 3:return 15000;default:return -1;}
        }
    }

    // The two per-session flags distinguish intentional exit from a killed process,
    // even when Windows reports a zero exit status. Neither flag contains user data.
    internal static class SessionSignals {
        internal const string Key="DRAFT_PREVIEW_SESSION_ID";
        internal static string Name(string id,string flag) {return @"Local\DraftPreviewApp-"+id+"-"+flag;}
        internal static EventWaitHandle Open(string flag) {
            var id=Environment.GetEnvironmentVariable(Key);
            Guid parsed;
            EventWaitHandle handle;
            if(!Guid.TryParseExact(id,"N",out parsed))return null;
            return EventWaitHandle.TryOpenExisting(Name(id,flag),out handle)?handle:null;
        }
        internal static void RequestExit(){
            using(var stop=Open("exit"))if(stop!=null)stop.Set();
        }
        internal static void Pause(bool value) {
            using(var pause=Open("pause"))if(pause!=null){if(value)pause.Set();else pause.Reset();}
        }
        internal static bool Paused() {
            using(var pause=Open("pause"))return pause!=null && pause.WaitOne(0);
        }
    }

    // The launcher only waits for its child process and never reads UI state.
    internal static class DraftSession {
        private static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
        private static void Note(string message) {
            try {
                var path=Path.Combine(Root,"session-events.txt");
                if(File.Exists(path) && new FileInfo(path).Length>24576)File.WriteAllText(path,"");
                File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+message+Environment.NewLine);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal static int Main() {
            bool first;
            using(var mutex=new Mutex(true,@"Local\DraftPreviewAppSessionV1",out first)) {
                if(!first)return 0;
                var id=Guid.NewGuid().ToString("N");
                using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,SessionSignals.Name(id,"exit")))
                using(var pause=new EventWaitHandle(false,EventResetMode.ManualReset,SessionSignals.Name(id,"pause"))) {
                    var spec=new ProcessStartInfo {
                        FileName=Path.Combine(Root,"DraftPreviewApp.exe"),WorkingDirectory=Root,
                        UseShellExecute=false,CreateNoWindow=true
                    };
                    spec.EnvironmentVariables[SessionSignals.Key]=id;
                    int failures=0;
                    Note("session-start");
                    while(true) {
                        var elapsed=Stopwatch.StartNew();
                        try {
                            using(var process=Process.Start(spec)) {
                                Note("tray-start pid="+process.Id);
                                process.WaitForExit();
                                if(stop.WaitOne(0)) {Note("intentional-exit");return 0;}
                                Note("unexpected-exit code="+process.ExitCode);
                            }
                        }catch(System.ComponentModel.Win32Exception e) {Note("start-error code="+e.NativeErrorCode);}
                        catch(InvalidOperationException){Note("start-error");}
                        if(elapsed.Elapsed>=TimeSpan.FromMinutes(5))failures=0;
                        var delay=SessionPolicy.RetryDelay(++failures);
                        if(delay<0){Note("restart-limit");return 1;}
                        Note("restart-delay-ms="+delay);
                        if(stop.WaitOne(delay)){Note("intentional-exit");return 0;}
                    }
                }
            }
        }
    }
}
