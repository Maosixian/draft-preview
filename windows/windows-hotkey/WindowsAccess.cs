using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace DraftPreviewApp {
    internal static partial class Native {
        internal const int HotKeyMessage = 0x0312;
        internal const int IndependentKey = 0x4002; // MOD_CONTROL + MOD_NOREPEAT
        internal const uint KeyG = 0x47;

        [DllImport("user32.dll", SetLastError=true)]
        internal static extern bool RegisterHotKey(IntPtr hwnd, int id, int modifiers, uint key);
        [DllImport("user32.dll")]
        internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
        private static extern int GetPackageFamilyName(IntPtr process, ref int size, StringBuilder family);
        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetContext(IntPtr window);
        [DllImport("imm32.dll")]
        private static extern bool ImmReleaseContext(IntPtr window, IntPtr context);
        [DllImport("imm32.dll", CharSet=CharSet.Unicode)]
        private static extern int ImmGetCompositionStringW(IntPtr context, int index, IntPtr buffer, int bytes);
        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiInfo {
            public int size, flags;
            public IntPtr active, focus, capture, menuOwner, moveSize, caret;
            public int left, top, right, bottom;
        }
        internal static bool IsCodexProcess(uint pid) {
            if (pid==0) return false;
            try {
                using (var process=Process.GetProcessById((int)pid)) {
                    if (!String.Equals(process.ProcessName,"ChatGPT",StringComparison.OrdinalIgnoreCase)
                        && !String.Equals(process.ProcessName,"Codex",StringComparison.OrdinalIgnoreCase)) return false;
                    int size=256;
                    var family=new StringBuilder(size);
                    return GetPackageFamilyName(process.Handle,ref size,family)==0 &&
                        String.Equals(family.ToString(),"OpenAI.Codex_2p2nqsd0c76g0",StringComparison.OrdinalIgnoreCase);
                }
            } catch { return false; }
        }

        internal static bool IsCodex(IntPtr window) {
            uint pid;
            GetWindowThreadProcessId(window,out pid);
            return window!=IntPtr.Zero && IsCodexProcess(pid);
        }

        internal static bool IsComposing(IntPtr window) {
            uint pid;
            uint thread=GetWindowThreadProcessId(window,out pid);
            var info=new GuiInfo();
            info.size=Marshal.SizeOf(typeof(GuiInfo));
            if (thread==0 || !GetGUIThreadInfo(thread,ref info)) return true;
            var target=info.focus==IntPtr.Zero ? window : info.focus;
            var ctx=ImmGetContext(target);
            if (ctx==IntPtr.Zero) return false;
            try { return ImmGetCompositionStringW(ctx,8,IntPtr.Zero,0)>0; }
            finally { ImmReleaseContext(target,ctx); }
        }

        internal static bool KeysHeld() {
            int[] keys = { 0x47, 0x11, 0x12, 0x10, 0x5B, 0x5C };
            return keys.Any(k=>(GetAsyncKeyState(k)&0x8000)!=0);
        }

    }

    internal sealed class FocusedEditor {
        internal AutomationElement Element;
        internal ValuePattern Value;
        internal Snapshot State;

        internal static string Key(AutomationElement element) {
            return String.Join(".",element.GetRuntimeId().Select(part=>part.ToString()).ToArray());
        }

        internal static FocusedEditor Read(IntPtr window, long revision) {
            if (Native.GetForegroundWindow()!=window || !Native.IsCodex(window))
                throw new InvalidOperationException("window-changed");
            if (Native.IsComposing(window)) throw new InvalidOperationException("ime");
            var element=AutomationElement.FocusedElement;
            if (element==null) throw new InvalidOperationException("focus-pending");
            var current=element.Current;
            if (!current.HasKeyboardFocus) throw new InvalidOperationException("focus-pending");
            if (!current.IsEnabled || current.IsOffscreen || current.IsPassword ||
                !Native.IsCodexProcess((uint)current.ProcessId) ||
                (current.ControlType!=ControlType.Edit && current.ControlType!=ControlType.Document) ||
                !Guard.IsComposer(current.AutomationId,current.ClassName,current.Name,current.IsPassword))
                throw new InvalidOperationException("editor");
            // Embedded pages and third-party browser editors do not own the main composer.
            int documents=0;
            var ancestor=element;
            for(int depth=0;depth<38 && ancestor!=null;depth++) {
                if (ancestor.Current.ControlType==ControlType.Document && ++documents>1)
                    throw new InvalidOperationException("editor");
                if (ancestor.Current.NativeWindowHandle==window.ToInt32()) break;
                ancestor=TreeWalker.ControlViewWalker.GetParent(ancestor);
            }
            var box=current.BoundingRectangle;
            var frame=AutomationElement.FromHandle(window).Current.BoundingRectangle;
            if (box.IsEmpty || !frame.IntersectsWith(box)) throw new InvalidOperationException("editor-bounds");
            object pattern;
            if (!element.TryGetCurrentPattern(ValuePattern.Pattern,out pattern))
                throw new InvalidOperationException("readonly");
            var value=(ValuePattern)pattern;
            if (value.Current.IsReadOnly) throw new InvalidOperationException("readonly");
            var direct=value.Current.Value;
            string document=null;
            string selection="";
            if (element.TryGetCurrentPattern(TextPattern.Pattern,out pattern)) {
                var model=(TextPattern)pattern;
                var range=model.DocumentRange;
                if (String.IsNullOrWhiteSpace(direct)) document=range.GetText(6002);
                var children=range.GetChildren();
                if (children.Any(child=>child.Current.ControlType!=ControlType.Text &&
                    child.Current.ControlType!=ControlType.Group && child.Current.ControlType!=ControlType.Custom))
                    throw new InvalidOperationException("rich");
                var selected=model.GetSelection();
                if (selected.Length>1) throw new InvalidOperationException("rich");
                if (selected.Length==1) {
                    var prefix=range.Clone();
                    prefix.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.End,selected[0],
                        System.Windows.Automation.Text.TextPatternRangeEndpoint.Start);
                    selection=prefix.GetText(6100).Length+":"+selected[0].GetText(6100).Length;
                }
            }
            string text=Guard.ReadText(direct,document,current.Name,current.HelpText);
            if (Native.GetForegroundWindow()!=window) throw new InvalidOperationException("window-changed");
            if (!element.Current.HasKeyboardFocus) throw new InvalidOperationException("focus-pending");
            return new FocusedEditor {
                Element=element,Value=value,State=new Snapshot(window,Key(element),text,revision,selection)
            };
        }
    }
}
