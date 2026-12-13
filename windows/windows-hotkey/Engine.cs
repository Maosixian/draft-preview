using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace DraftPreviewApp {
    internal class RewriteReply {
        public string text { get; set; }
        public string threadId { get; set; }
        public string error { get; set; }
        public string[] references { get; set; }
    }

    // The short-lived job owns only the model worker we create for this preview.
    internal sealed class WorkerJob : SafeHandleZeroOrMinusOneIsInvalid {
        [StructLayout(LayoutKind.Sequential)]
        private struct Limits {
            public long ProcessTime, JobTime;
            public uint Flags;
            public UIntPtr Minimum, Maximum;
            public uint ActiveLimit;
            public UIntPtr Affinity;
            public uint Priority, Scheduling;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimits {
            public Limits Basic;
            public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMem, JobMem, PeakProcess, PeakJob;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        private static extern IntPtr CreateJobObject(IntPtr attrs,string name);
        [DllImport("kernel32.dll")]
        private static extern bool SetInformationJobObject(IntPtr job,int type,ref ExtendedLimits data,int size);
        [DllImport("kernel32.dll")]
        private static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
        internal WorkerJob() : base(true) {
            SetHandle(CreateJobObject(IntPtr.Zero,null));
            var data=new ExtendedLimits();
            data.Basic.Flags=0x2000;
            if (IsInvalid || !SetInformationJobObject(handle,9,ref data,Marshal.SizeOf(typeof(ExtendedLimits))))
                throw new InvalidOperationException("runtime");
        }
        protected override bool ReleaseHandle() { return CloseHandle(handle); }
        internal void Attach(Process process) {
            if (!AssignProcessToJobObject(handle,process.Handle)) {
                try { process.Kill(); } catch (InvalidOperationException) {}
                throw new InvalidOperationException("runtime");
            }
        }
    }

    internal static class Engine {
        internal static Task<string> Generate(string link,string source) {
            return Generate(link,source,"auto",CancellationToken.None);
        }
        internal static async Task<string> Generate(string link,string source,string mode,CancellationToken cancel) {
            return (await WithReferences(link,source,mode,cancel).ConfigureAwait(false)).text;
        }
        internal static Task<RewriteReply> WithReferences(string link,string source,string mode,CancellationToken cancel) {
            return Invoke(link,new {link=link,draft=source,mode=mode},false,cancel);
        }
        internal static async Task<string[]> ReadMarkers(string link,CancellationToken cancel) {
            var json=(await Invoke(link,new {link=link},true,cancel).ConfigureAwait(false)).text;
            if(json.Length>8192)throw new InvalidOperationException("chat");
            return new JavaScriptSerializer().Deserialize<string[]>(json)??new string[0];
        }
        private static async Task<RewriteReply> Invoke(string link,object input,bool markersOnly,CancellationToken cancel) {
            string node=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\runtime\node.exe"));
            if (!File.Exists(node)) throw new InvalidOperationException("runtime");
            var utf8=new UTF8Encoding(false);
            var json=new JavaScriptSerializer();
            var bytes=utf8.GetBytes(json.Serialize(input));
            var args=new ProcessStartInfo {
                FileName=node,WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory,
                Arguments=markersOnly?"--no-warnings command.mjs --markers":"--no-warnings command.mjs",UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=utf8,StandardErrorEncoding=utf8
            };
            using(var job=new WorkerJob())
            using(var worker=new Process {StartInfo=args})
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                cancel.ThrowIfCancellationRequested();
                if(!worker.Start()) throw new InvalidOperationException("runtime");
                job.Attach(worker);
                deadline.CancelAfter(markersOnly?6500:80000);
                using(deadline.Token.Register(job.Dispose)) {
                    var stdout=worker.StandardOutput.ReadToEndAsync();
                    var stderr=worker.StandardError.ReadToEndAsync();
                    try {
                        await worker.StandardInput.BaseStream.WriteAsync(bytes,0,bytes.Length,cancel).ConfigureAwait(false);
                        worker.StandardInput.Close();
                        await Task.WhenAll(stdout,stderr).ConfigureAwait(false);
                        await Task.Run(()=>worker.WaitForExit()).ConfigureAwait(false);
                    } finally {
                        cancel.ThrowIfCancellationRequested();
                        if(deadline.IsCancellationRequested) throw new InvalidOperationException("timeout");
                    }
                    var result=json.Deserialize<RewriteReply>(stdout.Result);
                    if(result==null) throw new InvalidOperationException("unavailable");
                    if(!String.IsNullOrEmpty(result.error)) throw new InvalidOperationException(result.error);
                    if(worker.ExitCode!=0 || String.IsNullOrWhiteSpace(result.text) ||
                        !String.Equals(link,"codex://threads/"+result.threadId,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("chat");
                    return result;
                }
            }
        }
    }
}
