using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AnbyPet
{
    internal static class QuotaWorker
    {
        private const uint Suspended = 0x4, NoWindow = 0x08000000, UseHandles = 0x100;
        private const uint KillOnJobClose = 0x2000, JobQuery = 0x4, QueryProcess = 0x1000;

        internal static int Run(string executable, string arguments, string directory)
        {
            int pid;
            using (var current = Process.GetCurrentProcess()) pid = current.Id;
            string name = "AnbyPetQuota-" + Guid.NewGuid().ToString("N");
            IntPtr original = GetThreadDesktop(GetCurrentThreadId());
            IntPtr desktop = CreateDesktop(name, null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
            if (desktop == IntPtr.Zero) return Failure("desktop");
            IntPtr job = IntPtr.Zero;
            var child = new ProcessInfo();
            var startup = new StartInfo { Size = Marshal.SizeOf(typeof(StartInfo)), Desktop = name, Flags = UseHandles };
            try
            {
                job = CreateJobObject(IntPtr.Zero, JobName(pid));
                if (job == IntPtr.Zero || Marshal.GetLastWin32Error() == 183) return Failure("job");
                var limits = new JobLimits { Basic = new BasicJobLimits { Flags = KillOnJobClose } };
                if (!SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(JobLimits)))) return Failure("limits");
                startup.Input = DuplicateStandardHandle(-10);
                startup.Output = DuplicateStandardHandle(-11);
                startup.Error = DuplicateStandardHandle(-12);
                if (startup.Input == IntPtr.Zero || startup.Output == IntPtr.Zero || startup.Error == IntPtr.Zero)
                    return Failure("stdio");

                // Descendants inherit this desktop even if they ask Windows for a fresh console.
                var command = new StringBuilder("\"" + executable + "\" " + arguments);
                if (!CreateProcess(executable, command, IntPtr.Zero, IntPtr.Zero, true, Suspended | NoWindow,
                    IntPtr.Zero, directory, ref startup, out child)) return Failure("create process");
                if (!AssignProcessToJobObject(job, child.Process))
                {
                    TerminateProcess(child.Process, 1);
                    return Failure("assign process");
                }
                if (ResumeThread(child.Thread) == uint.MaxValue) return Failure("resume");
                uint exit;
                // If the parent exits abruptly, closing this job still bounds the quota tree's lifetime.
                if (WaitForSingleObject(child.Process, AntigravityCli.TimeoutMs + 2000) != 0 ||
                    !GetExitCodeProcess(child.Process, out exit))
                    return Failure("exit status");
                return unchecked((int)exit);
            }
            finally
            {
                Close(job);
                Close(child.Thread);
                Close(child.Process);
                Close(startup.Input);
                Close(startup.Output);
                Close(startup.Error);
                if (original != IntPtr.Zero) SetThreadDesktop(original);
                CloseDesktop(desktop);
            }
        }

        internal static bool Owns(int workerPid, int processId)
        {
            var job = OpenJobObject(JobQuery, false, JobName(workerPid));
            if (job == IntPtr.Zero) return false;
            var process = OpenProcess(QueryProcess, false, processId);
            try
            {
                bool member;
                return process != IntPtr.Zero && IsProcessInJob(process, job, out member) && member;
            }
            finally { Close(process); Close(job); }
        }

        private static IntPtr DuplicateStandardHandle(int kind)
        {
            var current = GetCurrentProcess();
            IntPtr copy;
            return DuplicateHandle(current, GetStdHandle(kind), current, out copy, 0, true, 2) ? copy : IntPtr.Zero;
        }

        private static string JobName(int pid) { return @"Local\AnbyPetQuotaJob-" + pid; }

        private static int Failure(string step)
        {
            int error = Marshal.GetLastWin32Error();
            Console.Error.WriteLine("AnbyPet quota worker: " + step + " (" + error + ")");
            return 1;
        }

        private static void Close(IntPtr handle) { if (handle != IntPtr.Zero) CloseHandle(handle); }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct StartInfo
        {
            internal int Size;
            internal string Reserved, Desktop, Title;
            internal uint X, Y, Width, Height, ConsoleWidth, ConsoleHeight, Fill, Flags;
            internal ushort Show, ReservedLength;
            internal IntPtr Extra, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo { internal IntPtr Process, Thread; internal uint Pid, Tid; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicJobLimits
        {
            internal long ProcessTime, JobTime;
            internal uint Flags;
            internal UIntPtr MinimumWorkingSet, MaximumWorkingSet;
            internal uint ActiveProcessLimit;
            internal UIntPtr Affinity;
            internal uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobLimits
        {
            internal BasicJobLimits Basic;
            internal ulong Reads, Writes, OtherOperations, ReadBytes, WrittenBytes, OtherBytes;
            internal UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("user32.dll")] private static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DuplicateHandle(IntPtr source, IntPtr handle,
            IntPtr target, out IntPtr copy, uint access, bool inherit, uint options);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenJobObject(uint access, bool inherit, string name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr job, int kind,
            ref JobLimits limits, int size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] private static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool member);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcess(string executable, StringBuilder command, IntPtr processSecurity,
            IntPtr threadSecurity, bool inheritHandles, uint flags, IntPtr environment, string directory,
            ref StartInfo startup, out ProcessInfo process);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(IntPtr handle, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr handle, out uint exit);
        [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr handle, uint exit);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
