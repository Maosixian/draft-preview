using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Threading;
using System.Diagnostics;
using System.Web.Script.Serialization;

namespace DraftPreviewApp {
    // The saved route is a candidate, never sufficient on its own. Confirm against the
    // foreground conversation, then re-read account + route before using any history.
    internal sealed class ActiveChat {
        internal readonly string Link;
        internal readonly string[] Markers;
        private readonly string owner;
        internal static string Database {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".codex",".codex-global-state.sqlite"); }
        }

        private ActiveChat(string account,string id,string[] markers) {
            owner=account;Link="codex://threads/"+id;Markers=markers;
        }
        internal static bool Same(ActiveChat a,ActiveChat b) {
            return a!=null && b!=null && a.owner==b.owner && a.Link==b.Link;
        }
        internal static ActiveChat Verified(Func<ActiveChat> read,Func<ActiveChat,bool> confirm) {
            var before=read();
            if(before==null || !confirm(before))return null;
            var after=read();
            if(!Same(before,after))throw new InvalidOperationException("changed");
            return before;
        }
        // At most one UIA query may be outstanding, even when a provider hangs.
        private static int querying;
        internal static async Task<ActiveChat> Find(IntPtr window,Action<string> log,ActiveChat previous,
            Func<string,CancellationToken,Task<string[]>> getMarkers) {
            if(Interlocked.CompareExchange(ref querying,1,0)!=0)throw new InvalidOperationException("chat-pending");
            var elapsed=Stopwatch.StartNew();
            string reason="route-unavailable";
            using(var deadline=new CancellationTokenSource(9500)) {
            var token=deadline.Token;
            var work=Task.Run(async ()=>{
                try {
                    var before=Read(Database);
                    if(before==null)return null;
                    if(previous!=null && !Same(before,previous)){reason="changed";return null;}
                    if(previous!=null) before.extra=previous.extra;
                    reason="chat-view";
                    if(!before.VisibleIn(window)) {
                        if(!before.canCompare || token.IsCancellationRequested) {reason="chat-no-text";return null;}
                        if(!Same(before,Read(Database))) {reason="changed";return null;}
                        // This is local-only. No draft or screen text is sent to the proof reader.
                        reason="chat-history";
                        before.extra=await getMarkers(before.Link,token).ConfigureAwait(false);
                        if(token.IsCancellationRequested || before.extra.Length==0 || !before.VisibleIn(window)) {
                            reason="chat-unconfirmed";return null;
                        }
                    }
                    if(!Same(before,Read(Database))) {reason="changed";return null;}
                    return before;
                } catch(COMException) {reason="chat-provider";return null;}
                  catch(ElementNotAvailableException) {reason="changed";return null;}
                  catch(Exception) {reason="chat-view";return null;}
                finally {Interlocked.Exchange(ref querying,0);}
            });
            if(await Task.WhenAny(work,Task.Delay(9600))!=work)throw new InvalidOperationException("chat-timeout");
            var result=await work;
            if(result==null)throw new InvalidOperationException(reason);
            log("chat-"+result.proof+"-"+elapsed.ElapsedMilliseconds+"ms");
            return result;
            }
        }
        private bool canCompare;
        private string[] sent=new string[0];
        private string[] extra=new string[0];
        private string proof="unconfirmed";
        internal static bool IsProof(ActiveChat chat,string name,bool insideChat,bool isInput) {
            return chat!=null && insideChat && !isInput && !String.IsNullOrEmpty(name) &&
                chat.Markers.Contains(name.Trim(),StringComparer.Ordinal);
        }

        // The Windows inbox SQLite library is opened READONLY. Only a single account's
        // route, its short description and bounded, already sent message markers leave SQL.
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int bytes,out IntPtr stmt,IntPtr tail);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr stmt);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_text16(IntPtr stmt,int column);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr db);
        private const string Query=@"
WITH account AS (
 SELECT json_extract(value,'$') AS owner FROM settings
 WHERE scope='global' AND key='electron-renderer-content-owner'
), current AS (
 SELECT a.owner AS owner, s.scope AS scope, json_extract(s.value,'$.route') AS route
 FROM account a JOIN settings s ON s.scope='electron-owner-atoms:'||a.owner
 WHERE s.key='desktop-last-route-v1'
)
SELECT c.owner, c.route,
 substr(json_extract(d.value,'$.""'||substr(c.route,8)||'""'),1,180),
 json_extract(p.value,'$.""'||substr(c.route,8)||'""')
FROM current c
LEFT JOIN settings d ON d.scope=c.scope AND d.key='thread-descriptions-v1'
LEFT JOIN settings p ON p.scope='atom' AND p.key='prompt-history'
WHERE length(c.route)=43 AND substr(c.route,1,7)='/local/'
 AND substr(c.route,8) NOT GLOB '*[^0-9a-fA-F-]*' LIMIT 1";
        private static string Field(IntPtr stmt,int i) {
            var ptr=sqlite3_column_text16(stmt,i);
            return ptr==IntPtr.Zero ? "" : Marshal.PtrToStringUni(ptr);
        }
        internal static ActiveChat Read(string file) {
            IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
            try {
                if(!File.Exists(file))return null;
                if(sqlite3_open_v2(Encoding.UTF8.GetBytes(file+"\0"),out db,1,IntPtr.Zero)!=0)return null;
                if(sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes(Query+"\0"),-1,out stmt,IntPtr.Zero)!=0 ||
                    sqlite3_step(stmt)!=100)return null;
                var account=Field(stmt,0);
                var id=Field(stmt,1).Substring(7);
                if(!Regex.IsMatch(account,@"\A[a-fA-F0-9]{64}\z") || !Guard.IsLink("codex://threads/"+id))return null;
                var markers=new List<string>();
                var title=Field(stmt,2).Trim();
                bool hasTitle=title.Length>=6 && title.Length<180;
                var history=Field(stmt,3);
                if(history.Length>0 && history.Length<=512000) {
                    var entries=new JavaScriptSerializer().DeserializeObject(history) as object[];
                    if(entries!=null)foreach(var item in entries.Reverse().Take(8)) {
                        var dict=item as Dictionary<string,object>;
                        object raw;
                        var text=dict!=null && dict.TryGetValue("markdown",out raw)?raw as string:item as string;
                        if(String.IsNullOrEmpty(text))continue;
                        foreach(var part in text.Split('\n').Select(s=>s.Trim()).Where(s=>s.Length>=12 && s.Length<=360).Take(2))
                            if(!part.StartsWith("!["))markers.Add(part);
                    }
                }
                var prompts=markers.Distinct().ToArray();
                if(hasTitle)markers.Add(title);
                return new ActiveChat(account,id,markers.Distinct().ToArray()){sent=prompts};
            } catch(Exception) {return null;}
            finally {
                if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);
                if(db!=IntPtr.Zero)sqlite3_close(db);
            }
        }
        internal bool VisibleIn(IntPtr window) {
            if(Native.GetForegroundWindow()!=window || !Native.IsCodex(window))return false;
            var edit=AutomationElement.FocusedElement;
            if(edit==null || !edit.Current.HasKeyboardFocus || edit.Current.IsPassword ||
               !Guard.IsComposer(edit.Current.AutomationId,edit.Current.ClassName,edit.Current.Name,false))return false;
            var root=AutomationElement.FromHandle(window);
            return MatchesPane(root,edit);
        }
        internal bool MatchesPane(AutomationElement root,AutomationElement edit) {
            var composer=edit.Current.BoundingRectangle;
            var frame=root.Current.BoundingRectangle;
            if(composer.IsEmpty || frame.IsEmpty || !frame.IntersectsWith(composer))return false;
            var doc=TreeWalker.ControlViewWalker.GetParent(edit);
            for(int n=0;doc!=null && n<40;n++) {
                if(doc.Current.ControlType==ControlType.Document)break;
                doc=TreeWalker.ControlViewWalker.GetParent(doc);
            }
            if(doc==null || doc.Current.ControlType!=ControlType.Document)return false;
            object pattern;
            if(doc.TryGetCurrentPattern(ValuePattern.Pattern,out pattern)) {
                string address=((ValuePattern)pattern).Current.Value;
                var route=Regex.Match(address??"",@"/local/([a-fA-F0-9-]{36})(?:[?#/]|$)");
                if(route.Success) {
                    proof="address";
                    return String.Equals(Link,"codex://threads/"+route.Groups[1].Value,StringComparison.OrdinalIgnoreCase);
                }
            }
            if(!doc.TryGetCurrentPattern(TextPattern.Pattern,out pattern))return false;
            var model=(TextPattern)pattern;
            var timer=Stopwatch.StartNew();
            // Walk backwards from the actual composer. Never enumerate the window tree,
            // or request the geometry of all visible text ranges.
            try {
                var cursor=model.RangeFromChild(edit);
                if(cursor!=null) {
                    for(int i=0;i<32 && timer.ElapsedMilliseconds<1350;i++) {
                        if(cursor.Move(TextUnit.Paragraph,-1)==0)break;
                        cursor.ExpandToEnclosingUnit(TextUnit.Paragraph);
                        if(CheckRange(cursor,composer,frame))return true;
                    }
                }
            } catch(InvalidOperationException) {} catch(ArgumentException) {} catch(COMException) {}
            // If a long reply fills the window, recently sent prompts can be above
            // the viewport. Only local, distinct evidence before the composer counts.
            // Do not send, log or retain the document. Never count a saved title here.
            try {
                var field=model.RangeFromChild(edit);
                if(field!=null) {
                    var before=model.DocumentRange;
                    before.MoveEndpointByRange(TextPatternRangeEndpoint.End,field,TextPatternRangeEndpoint.Start);
                    var excerpt=before.GetText(384000);
                    if(!String.IsNullOrWhiteSpace(excerpt)) {
                        canCompare=true;
                        if(HasTranscriptProof(excerpt,sent.Concat(extra))) {
                            proof="transcript";return true;
                        }
                    }
                }
            } catch(InvalidOperationException) {} catch(ArgumentException) {} catch(COMException) {}
            // Chromium sometimes treats the composer as a separate embedded object.
            // Query fixed points inside the conversation column when range traversal ends early.
            double span=composer.Top-frame.Top;
            for(int i=0;i<10 && span>30 && timer.ElapsedMilliseconds<2100;i++) {
                var point=new System.Windows.Point(composer.Left+composer.Width*0.44,
                    composer.Top-span*new[]{0.08,0.2,0.36,0.55,0.75,0.91,0.15,0.45,0.65,0.85}[i]);
                try {
                    var range=model.RangeFromPoint(point);
                    if(range==null)continue;
                    range.ExpandToEnclosingUnit(TextUnit.Paragraph);
                    if(CheckRange(range,composer,frame))return true;
                } catch(InvalidOperationException) {} catch(ArgumentException) {} catch(COMException) {}
            }
            return false;
        }
        private static string Plain(string value) {
            var text=new StringBuilder(value==null?0:value.Length);
            if(value!=null)foreach(char c in value) {
                if(Char.IsLetterOrDigit(c))text.Append(Char.ToLowerInvariant(c));
            }
            return text.ToString();
        }
        internal static bool HasTranscriptProof(string excerpt,IEnumerable<string> evidence) {
            var text=Plain(excerpt);
            if(text.Length<36)return false;
            const int n=18;
            var accepted=new List<string>();
            var positions=new List<int>();
            foreach(var anchor in evidence.Select(Plain).Where(s=>s.Length>=n).Distinct()) {
                if(accepted.Any(s=>s.Contains(anchor)||anchor.Contains(s)))continue;
                int index=text.IndexOf(anchor,StringComparison.Ordinal);
                if(index<0)continue;
                bool overlaps=false;
                for(int i=0;i<positions.Count;i++) {
                    if(index<positions[i]+accepted[i].Length && positions[i]<index+anchor.Length)overlaps=true;
                }
                if(overlaps)continue;
                positions.Add(index);
                accepted.Add(anchor);
                if(positions.Count==2)return true;
            }
            return false;
        }
        internal static bool InColumn(System.Windows.Rect r,System.Windows.Rect edit,System.Windows.Rect frame) {
            return !r.IsEmpty && r.Height>=4 && r.Width>=16 &&
                Math.Min(r.Right,edit.Right)-Math.Max(r.Left,edit.Left)>=16 &&
                r.Top>=frame.Top && r.Bottom<=edit.Top+2;
        }
        internal static bool MatchesText(string value,string marker) {
            value=Plain(value);
            var target=Plain(marker);
            if(target.Length<6)return false;
            if(value==target)return true;
            if(target.Length>=14 && value.Contains(target))return true;
            if(value.Length>=20 && target.Contains(value))return true;
            if(value.Length>=22 && target.Length>=22) {
                for(int i=0;i+22<=target.Length;i+=6)
                    if(value.IndexOf(target.Substring(i,22),StringComparison.Ordinal)>=0)return true;
            }
            return false;
        }
        private bool CheckRange(TextPatternRange range,System.Windows.Rect edit,System.Windows.Rect frame) {
            var value=Plain(range.GetText(1400));
            if(value.Length<6)return false;
            if(!range.GetBoundingRectangles().Any(r=>InColumn(r,edit,frame)))return false;
            canCompare=true;
            if(Markers.Any(s=>MatchesText(value,s))) {proof="paragraph";return true;}
            if(extra.Any(s=>MatchesText(value,s))) {proof="reply";return true;}
            return false;
        }
    }
}
