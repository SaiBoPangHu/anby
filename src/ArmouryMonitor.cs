using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Security;

namespace AnbyPet
{
    internal enum ArmouryStatus { Checking, NotRunning, Unavailable, Normal, High }

    internal sealed class ArmouryReading
    {
        internal readonly ArmouryStatus Status;
        internal readonly string ProcessName;
        internal readonly double CpuPercent, LogicalCorePercent;
        internal readonly int DurationSeconds;
        internal readonly bool AlertStarted;

        internal ArmouryReading(ArmouryStatus status, string name = null, double cpu = 0,
            double logicalCore = 0, int durationSeconds = 0, bool alertStarted = false)
        {
            Status = status;
            ProcessName = name;
            CpuPercent = cpu;
            LogicalCorePercent = logicalCore;
            DurationSeconds = durationSeconds;
            AlertStarted = alertStarted;
        }
    }

    internal sealed class ArmouryMonitor
    {
        private const long SustainedMilliseconds = 30000;
        private const long MaximumGapMilliseconds = 12000;
        private static readonly HashSet<string> ProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ArmouryCrate", "ArmouryCrate.Service", "ArmouryCrate.UserSessionHelper", "ArmourySocketServer",
            "ArmouryHtmlDebugServer", "ArmourySwAgent", "asus_framework", "LightingService", "ROGLiveService",
            "Aac3572DramHal_x86", "Aac3572MbHal_x86", "AacKingstonDramHal_x64", "AacKingstonDramHal_x86"
        };
        private Dictionary<int, ProcessHistory> history = new Dictionary<int, ProcessHistory>();

        internal ArmouryReading Sample(long time)
        {
            InstanceDataCollectionCollection counters;
            try { counters = new PerformanceCounterCategory("Process").ReadCategory(); }
            catch (InvalidOperationException) { return Unavailable(); }
            catch (Win32Exception) { return Unavailable(); }
            catch (UnauthorizedAccessException) { return Unavailable(); }
            catch (SecurityException) { return Unavailable(); }

            var ids = counters["ID Process"];
            var cpu = counters["% Processor Time"];
            var started = counters["Elapsed Time"];
            if (ids == null || cpu == null || started == null) return Unavailable();

            bool present = false;
            var samples = new List<ProcessCpu>();
            foreach (InstanceData id in ids.Values)
            {
                string instance = id.InstanceName;
                int suffix = instance.LastIndexOf('#');
                string name = suffix < 0 ? instance : instance.Substring(0, suffix);
                if (!ProcessNames.Contains(name)) continue;
                present = true;
                var used = cpu[instance];
                var begin = started[instance];
                if (id.RawValue > 0 && id.RawValue <= int.MaxValue && used != null && used.RawValue >= 0 &&
                    begin != null && begin.RawValue > 0)
                    samples.Add(new ProcessCpu((int)id.RawValue, name, begin.RawValue, used.RawValue));
            }
            return Evaluate(time, samples, present, Environment.ProcessorCount);
        }

        internal ArmouryReading Evaluate(long time, IEnumerable<ProcessCpu> samples, bool present, int processors)
        {
            var next = new Dictionary<int, ProcessHistory>();
            bool compared = false;
            ProcessHistory high = null, pendingAlert = null;
            foreach (var sample in samples)
            {
                var current = new ProcessHistory(sample, time);
                next[sample.Id] = current;
                ProcessHistory previous;
                if (!history.TryGetValue(sample.Id, out previous) || previous.Process.Start != sample.Start ||
                    !string.Equals(previous.Process.Name, sample.Name, StringComparison.OrdinalIgnoreCase)) continue;

                long elapsed = time - previous.Time;
                long used = sample.CpuTicks - previous.Process.CpuTicks;
                if (elapsed <= 0 || elapsed > MaximumGapMilliseconds || used < 0) continue;
                compared = true;
                current.LogicalCorePercent = 100 * used / (elapsed * (double)TimeSpan.TicksPerMillisecond);
                current.CpuPercent = Math.Min(100, current.LogicalCorePercent / Math.Max(1, processors));
                current.Alerted = previous.Alerted;
                if (current.CpuPercent < 10 && current.LogicalCorePercent < 90)
                {
                    current.RecoveryTime = previous.RecoveryTime + elapsed;
                    if (current.RecoveryTime >= SustainedMilliseconds) current.Alerted = false;
                    continue;
                }

                current.HighTime = previous.HighTime + elapsed;
                if (current.HighTime < SustainedMilliseconds) continue;
                if (high == null || current.LogicalCorePercent > high.LogicalCorePercent) high = current;
                if (!current.Alerted && (pendingAlert == null || current.LogicalCorePercent > pendingAlert.LogicalCorePercent))
                    pendingAlert = current;
            }
            history = next;

            if (pendingAlert != null) pendingAlert.Alerted = true;
            var detected = pendingAlert ?? high;
            if (detected != null)
                return new ArmouryReading(ArmouryStatus.High, detected.Process.Name, detected.CpuPercent,
                    detected.LogicalCorePercent, (int)Math.Min(int.MaxValue, detected.HighTime / 1000), pendingAlert != null);
            if (compared) return new ArmouryReading(ArmouryStatus.Normal);
            if (next.Count != 0) return new ArmouryReading(ArmouryStatus.Checking);
            return new ArmouryReading(present ? ArmouryStatus.Unavailable : ArmouryStatus.NotRunning);
        }

        private ArmouryReading Unavailable()
        {
            history.Clear();
            return new ArmouryReading(ArmouryStatus.Unavailable);
        }

        internal struct ProcessCpu
        {
            internal readonly int Id;
            internal readonly string Name;
            internal readonly long Start, CpuTicks;

            internal ProcessCpu(int id, string name, long start, long cpuTicks)
            {
                Id = id;
                Name = name;
                Start = start;
                CpuTicks = cpuTicks;
            }
        }

        private sealed class ProcessHistory
        {
            internal readonly ProcessCpu Process;
            internal readonly long Time;
            internal long HighTime, RecoveryTime;
            internal double CpuPercent, LogicalCorePercent;
            internal bool Alerted;

            internal ProcessHistory(ProcessCpu process, long time)
            {
                Process = process;
                Time = time;
            }
        }
    }
}
