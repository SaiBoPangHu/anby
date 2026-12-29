// Anby local frame stream v1. Identical C# 5 source for the independently packaged pet and panel.
// Only numeric frame data crosses processes. No commands, executable paths or persistent logs.
#if NET8_0_OR_GREATER
#endif
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace AnbyShared
{
    internal sealed class FrameBatch
    {
        public long Seq { get; set; }
        public long At { get; set; }
        public int[] Us { get; set; }
    }

    internal sealed class FrameSample
    {
        // The ETW consumer can flush several seconds of intervals in one block.
        // A retained batch always keeps its original identity and publication time.
        internal const int FreshMs = 2500;
        public int Pid;
        public string Status;
        public string Session;
        public double? Fps;
        public long At;
        public FrameBatch[] Batches = new FrameBatch[0];
        public bool Owner;
        public FrameSample(int pid, string status) { Pid = pid; Status = status; }
        public static long Now { get { return (DateTime.UtcNow.Ticks - 621355968000000000L) / 10000; } }
    }

    internal sealed class SharedFrames : IDisposable
    {
        private readonly Func<string> prepare, temp;
        private readonly AutoResetEvent changed = new AutoResetEvent(false);
        private readonly object sync = new object();
        private Thread thread;
        private volatile bool stopped;
        private volatile int wanted, lastPoll;
        private volatile FrameSample latest = new FrameSample(0, "waiting");
        internal SharedFrames(Func<string> prepareCollector, Func<string> getTemp = null) { prepare = prepareCollector; temp = getTemp; }

        // No file, mutex or ETW work on the calling UI thread. Expire demand even if a UI stalls.
        internal FrameSample Poll(int pid)
        {
            if (pid < 0) pid = 0;
            lock (sync)
            {
                if (stopped) return new FrameSample(0, "waiting");
                lastPoll = Environment.TickCount;
                if (wanted != pid)
                {
                    wanted = pid;
                    latest = new FrameSample(pid, pid == 0 ? "waiting" : "starting");
                    if (thread == null)
                    {
                        thread = new Thread(Worker) { IsBackground = true, Name = "Anby display frames" };
                        thread.Start();
                    }
                    changed.Set();
                }
                return ReadLatest(pid);
            }
        }

        // Network snapshots can read a freshly published batch between game checks.
        // They must never start capture or extend a client's demand.
        internal FrameSample ReadLatest(int pid)
        {
            var s = latest;
            if (s.Pid != pid || pid != wanted) return new FrameSample(pid, pid == 0 ? "waiting" : "starting");
            long now = FrameSample.Now;
            if (s.Status == "ok" && (s.At < now - FrameSample.FreshMs || s.At > now + 1000))
                return new FrameSample(pid, "stale") { Session = s.Session, At = s.At, Owner = s.Owner };
            return s;
        }

        // Only a missed flush *after* a valid sample qualifies for a bounded retry.
        internal static int RetryDelay(long tick, long lastData)
        {
            if (lastData < 0 || tick < lastData || tick - lastData >= FrameSample.FreshMs) return 0;
            return (int)Math.Min(500, FrameSample.FreshMs - (tick - lastData));
        }

        private bool Wants(int pid)
        {
            return !stopped && wanted == pid && unchecked((uint)(Environment.TickCount - lastPoll)) < 8500u;
        }

        private void Worker()
        {
            while (!stopped)
            {
                int pid = wanted;
                if (pid == 0 || !Wants(pid)) { changed.WaitOne(pid == 0 ? Timeout.Infinite : 1000); continue; }
                try { Connect(pid); }
                catch (UnauthorizedAccessException) { latest = new FrameSample(pid, "permission"); }
                catch (Exception) { latest = new FrameSample(pid, "unavailable"); }
                if (Wants(pid)) changed.WaitOne(4000);
            }
        }

        private static bool Enter(Mutex mutex, int ms)
        {
            try { return mutex.WaitOne(ms); }
            catch (AbandonedMutexException) { return true; }
        }

        // One elected owner per interactive Windows user and session. The other client
        // only reads the ring, taking over if the owner closes, exits or stops sampling.
        private void Connect(int pid)
        {
            string key;
            using (var identity = WindowsIdentity.GetCurrent())
                key = @"Local\Anby.Frames.v1." + identity.User.Value;
            using (var election = new Mutex(false, key + ".owner"))
            using (var write = new Mutex(false, key + ".data"))
            using (var map = MemoryMappedFile.CreateOrOpen(key + ".ring", Size, MemoryMappedFileAccess.ReadWrite))
            using (var v = map.CreateViewAccessor(0, Size, MemoryMappedFileAccess.ReadWrite))
            {
                while (Wants(pid))
                {
                    if (Enter(election, 0))
                    {
                        try
                        {
                            if (Wants(pid)) Capture(pid, write, v);
                        }
                        finally { election.ReleaseMutex(); }
                        return;
                    }
                    if (Enter(write, 30))
                    {
                        try
                        {
                            if (v.ReadInt32(0) == pid && v.ReadInt64(8) > 0)
                            {
                                if (latest.Pid != pid || latest.At != v.ReadInt64(16) || latest.Owner)
                                    latest = Snapshot(pid, v, false);
                            }
                            else latest = new FrameSample(pid, "starting");
                        }
                        finally { write.ReleaseMutex(); }
                    }
                    changed.WaitOne(450);
                }
            }
        }

        // Header: pid, status, unique capture ticks, newest batch time, last sequence.
        // Four seconds of bounded, overlapping samples allow the phone to deduplicate.
        private const int Capacity = 2048, Slots = 4, SlotBytes = 24 + Capacity * 4, Size = 32 + Slots * SlotBytes;
        private static readonly string[] States = { "starting", "ok", "no_frames", "permission", "unavailable" };

        private void Publish(int pid, long session, int state, long seq, int[] data, Mutex write, MemoryMappedViewAccessor v)
        {
            if (!Enter(write, 100)) return;
            try
            {
                long now = FrameSample.Now;
                v.Write(0, 0);
                v.Write(4, state); v.Write(8, session); v.Write(16, now); v.Write(24, seq);
                if (data != null && data.Length > 0)
                {
                    long offset = 32 + (seq % Slots) * SlotBytes;
                    v.Write(offset, seq); v.Write(offset + 8, now); v.Write(offset + 16, data.Length);
                    v.WriteArray(offset + 24, data, 0, data.Length);
                }
                v.Write(0, pid);
                latest = Snapshot(pid, v, true);
            }
            finally { write.ReleaseMutex(); }
        }

        private static FrameSample Snapshot(int pid, MemoryMappedViewAccessor v, bool owner)
        {
            int state = v.ReadInt32(4);
            long seq = v.ReadInt64(24);
            var result = new FrameSample(pid, state >= 0 && state < States.Length ? States[state] : "unavailable")
            {
                At = v.ReadInt64(16), Session = v.ReadInt64(8).ToString("x", CultureInfo.InvariantCulture), Owner = owner
            };
            if (result.Status != "ok" || seq <= 0 || seq > int.MaxValue) return result;
            var batches = new List<FrameBatch>(Slots);
            for (long n = Math.Max(1, seq - Slots + 1); n <= seq; ++n)
            {
                long offset = 32 + (n % Slots) * SlotBytes;
                long at = v.ReadInt64(offset + 8);
                int count = v.ReadInt32(offset + 16);
                if (v.ReadInt64(offset) != n || at > result.At || at < result.At - 4800 || count < 1 || count > Capacity) continue;
                var times = new int[count];
                v.ReadArray(offset + 24, times, 0, count);
                long sum = 0;
                foreach (int us in times)
                {
                    if (us < 1 || us > 10000000) { sum = 0; break; }
                    sum += us;
                }
                if (sum < 1) continue;
                if (n == seq) result.Fps = 1000000.0 * count / sum;
                batches.Add(new FrameBatch { Seq = n, At = at, Us = times });
            }
            result.Batches = batches.ToArray();
            if (!result.Fps.HasValue) result.Status = "no_frames";
            return result;
        }

        private ProcessStartInfo Start(string exe, string arguments, bool pipe)
        {
            var start = new ProcessStartInfo
            {
                FileName = exe, Arguments = arguments, WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = pipe, RedirectStandardError = pipe
            };
            if (temp != null) start.EnvironmentVariables["TEMP"] = start.EnvironmentVariables["TMP"] = temp();
            return start;
        }

        private void Capture(int pid, Mutex write, MemoryMappedViewAccessor v)
        {
            string exe = prepare();
            if (!Wants(pid)) return;
            long session = DateTime.UtcNow.Ticks, seq = 0;
            string trace;
            using (var self = Process.GetCurrentProcess()) trace = "Anby-DisplayedFrames-v1-" + self.SessionId;
            string flags = "--process_id " + pid.ToString(CultureInfo.InvariantCulture)
                + " --output_stdout --no_console_stats --exclude_dropped --v1_metrics --no_track_gpu --no_track_input"
                + " --terminate_on_proc_exit --stop_existing_session --session_name " + trace;
            var collector = new Intervals(pid);
            int denied = 0;
            Publish(pid, session, 0, seq, null, write, v);
            using (var proc = new Process { StartInfo = Start(exe, flags, true) })
            using (var lifetime = new ChildLifetime())
            {
                proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { collector.Accept(e.Data); };
                proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    var line = e.Data;
                    if (line != null && (line.IndexOf("access denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("access is denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("privilege", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("administrator", StringComparison.OrdinalIgnoreCase) >= 0))
                        Interlocked.Exchange(ref denied, 1);
                };
                if (!proc.Start()) throw new IOException("Frame collector did not start");
                try
                {
                    lifetime.Attach(proc);
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    var since = Stopwatch.StartNew();
                    long next = 1000, lastData = -1;
                    while (Wants(pid))
                    {
                        if (proc.HasExited)
                        {
                            proc.WaitForExit();
                            Publish(pid, session, denied != 0 || proc.ExitCode == 5 ? 3 : 4, seq, null, write, v);
                            return;
                        }
                        long due = next - since.ElapsedMilliseconds;
                        if (due > 0) { changed.WaitOne((int)due); continue; }
                        long tick = since.ElapsedMilliseconds;
                        var times = collector.Take();
                        next = tick + 1000;
                        if (times != null)
                        {
                            lastData = tick;
                            Publish(pid, session, 1, ++seq, times, write, v);
                        }
                        else
                        {
                            // No timestamp or sequence update while waiting. Consumers deduplicate the same batch.
                            int retry = RetryDelay(tick, lastData);
                            if (retry > 0) next = tick + retry;
                            else Publish(pid, session, lastData < 0 && tick < 3000 ? 0 : 2, seq, null, write, v);
                        }
                    }
                }
                finally
                {
                    if (!proc.HasExited)
                    {
                        try
                        {
                            // Ask PresentMon to close just our trace. No other capture session is modified.
                            using (var end = Process.Start(Start(exe, "--terminate_existing_session --session_name " + trace, false)))
                                if (end != null && !end.WaitForExit(1000)) end.Kill();
                        }
                        catch (Exception) { }
                        try { if (!proc.WaitForExit(700)) { proc.Kill(); proc.WaitForExit(400); } }
                        catch (InvalidOperationException) { }
                    }
                    if (!Wants(pid)) Publish(pid, session, 0, seq, null, write, v);
                }
            }
        }

        public void Dispose()
        {
            Thread t;
            lock (sync)
            {
                if (stopped) return;
                stopped = true;
                t = thread;
                changed.Set();
            }
            if (t == null || t.Join(2800)) changed.Dispose();
        }

        // A Windows job releases the reader on an abnormal owner exit. The named
        // trace is reclaimed by the next elected owner even after a forced shutdown.
        private sealed class ChildLifetime : IDisposable
        {
            private IntPtr job;
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            private static extern IntPtr CreateJobObject(IntPtr attributes, string name);
            [DllImport("kernel32.dll")]
            private static extern bool SetInformationJobObject(IntPtr job, int type, IntPtr info, uint size);
            [DllImport("kernel32.dll")]
            private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
            [DllImport("kernel32.dll")]
            private static extern bool CloseHandle(IntPtr handle);

            public void Attach(Process process)
            {
                job = CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) throw new InvalidOperationException("Cannot create capture job");
                // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, BasicLimitInformation.LimitFlags
                var bytes = new byte[IntPtr.Size == 8 ? 144 : 112];
                bytes[17] = 0x20; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000
                var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try
                {
                    if (!SetInformationJobObject(job, 9, pinned.AddrOfPinnedObject(), (uint)bytes.Length)
                        || !AssignProcessToJobObject(job, process.Handle))
                        throw new InvalidOperationException("Cannot bind frame collector lifetime");
                }
                finally { pinned.Free(); }
            }
            public void Dispose() { if (job != IntPtr.Zero) CloseHandle(job); }
        }

        internal sealed class Intervals
        {
            private readonly int pid;
            private int count, idCol, chainCol, timeCol;
            private readonly Dictionary<string,List<int>> chains = new Dictionary<string,List<int>>();
            internal Intervals(int target) { pid = target; }
            internal void Accept(string line)
            {
                if (string.IsNullOrEmpty(line) || line.Length > 8192) return;
                if (count == 0)
                {
                    var names = line.Split(',');
                    idCol = Find(names, "ProcessID");
                    chainCol = Find(names, "SwapChainAddress");
                    timeCol = Find(names, "msBetweenDisplayChange");
                    if (idCol >= 1 && idCol < chainCol && chainCol < timeCol) count = names.Length;
                    return;
                }
                // Read from the right: the executable name may contain a comma.
                // Only materialize the three required fields from the per-frame CSV.
                int end = line.Length;
                string chain = null;
                double ms = 0;
                for (int col = count - 1; col >= idCol; --col)
                {
                    if (end == 0) return;
                    int comma = line.LastIndexOf(',', end - 1);
                    if (comma < 0) return;
                    if (col == timeCol)
                    {
                        if (!double.TryParse(line.Substring(comma + 1, end - comma - 1), NumberStyles.Float,
                            CultureInfo.InvariantCulture, out ms) || !(ms > 0 && ms <= 10000)) return;
                    }
                    else if (col == chainCol) chain = line.Substring(comma + 1, end - comma - 1).Trim();
                    else if (col == idCol)
                    {
                        int value;
                        if (!int.TryParse(line.Substring(comma + 1, end - comma - 1), out value) || pid != value) return;
                    }
                    end = comma;
                }
                if (string.IsNullOrEmpty(chain) || chain.Length > 64) return;
                lock (chains)
                {
                    List<int> items;
                    if (!chains.TryGetValue(chain, out items))
                    {
                        if (chains.Count >= 16) return;
                        chains.Add(chain, items = new List<int>(120));
                    }
                    if (items.Count < Capacity) items.Add(Math.Max(1, (int)Math.Round(ms * 1000)));
                }
            }

            private static int Find(string[] names, string target)
            {
                for (int i = 0; i < names.Length; ++i)
                    if (string.Equals(names[i].Trim(), target, StringComparison.OrdinalIgnoreCase)) return i;
                return -1;
            }

            internal int[] Take()
            {
                lock (chains)
                {
                    List<int> best = null;
                    foreach (var items in chains.Values)
                        if (best == null || items.Count > best.Count) best = items;
                    var result = best == null || best.Count == 0 ? null : best.ToArray();
                    chains.Clear();
                    return result;
                }
            }
        }
    }
}
