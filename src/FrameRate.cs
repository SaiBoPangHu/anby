using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AnbyShared;
using Microsoft.Win32.SafeHandles;

namespace AnbyPet
{
    internal sealed class FrameRateMonitor : IDisposable
    {
        private static readonly string[] DefaultGames = { "ZenlessZoneZero", "YuanShen", "GenshinImpact", "StarRail" };
        private readonly LocalStore store;
        private readonly int ownPid;
        private readonly SharedFrames frames;
        private IntPtr sourceWindow;
        private int sourcePid, requested;

        internal FrameRateMonitor(LocalStore store)
        {
            this.store = store;
            using (var current = Process.GetCurrentProcess()) ownPid = current.Id;
            frames = new SharedFrames(PrepareCollector, delegate { return store.CheckedDirectory(true, "fps"); });
        }

        internal double? Sample(bool monitoringVisible, out FrameSample sample)
        {
            sample = null;
            RememberForeground();
            if (!monitoringVisible || sourcePid == 0 || !IsGame(sourcePid))
            {
                Release();
                return null;
            }
            requested = sourcePid;
            sample = frames.Poll(requested);
            return sample.Pid == requested && sample.Status == "ok" ? sample.Fps : null;
        }

        internal void Release()
        {
            if (requested == 0) return;
            requested = 0;
            frames.Poll(0);
        }

        // Remember only the window and PID so opening the panel or its tray menu
        // does not displace a game. Do not resolve paths or request frames while hidden.
        internal void RememberForeground()
        {
            var window = GetForegroundWindow();
            int pid = WindowProcess(window);
            int shell = WindowProcess(GetShellWindow());
            if (pid == ownPid || (pid != 0 && pid == shell && IsTrayWindow(window)))
            {
                window = sourceWindow;
                pid = WindowProcess(window);
                if (pid != sourcePid) pid = 0;
            }
            if (pid == ownPid || pid == shell || pid == 0 || !IsWindowVisible(window) || IsIconic(window))
            {
                sourceWindow = IntPtr.Zero;
                sourcePid = 0;
                return;
            }
            sourceWindow = window;
            sourcePid = pid;
        }

        private static bool IsGame(int pid)
        {
            using (var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid))
            {
                if (handle.IsInvalid) return false;
                var path = new StringBuilder(1024);
                int size = path.Capacity;
                if (!QueryFullProcessImageName(handle, 0, path, ref size) || size == 0) return false;
                string image = path.ToString();
                return AnbyGames.Matches(image.Substring(image.LastIndexOf('\\') + 1), image, DefaultGames);
            }
        }

        private static int WindowProcess(IntPtr window)
        {
            int pid = 0;
            if (window != IntPtr.Zero) GetWindowThreadProcessId(window, out pid);
            return pid;
        }

        private static bool IsTrayWindow(IntPtr window)
        {
            var name = new StringBuilder(48);
            GetClassName(window, name, name.Capacity);
            string windowClass = name.ToString();
            return windowClass == "Shell_TrayWnd" || windowClass == "Shell_SecondaryTrayWnd" ||
                windowClass == "NotifyIconOverflowWindow";
        }

        private string PrepareCollector()
        {
            string directory = store.CheckedDirectory(true, "fps");
            string executable = Path.Combine(directory, "PresentMon-2.6.0-x64.exe");
            ExtractResource("AnbyPet.PresentMon.LICENSE.txt", Path.Combine(directory, "PresentMon-LICENSE.txt"));
            ExtractResource("AnbyPet.PresentMon.exe", executable);
            return executable;
        }

        private static void ExtractResource(string resource, string path)
        {
            using (var embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (embedded == null) throw new IOException("Missing frame collector resource.");
                bool exists = File.Exists(path);
                if (exists)
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("The frame collector file is a reparse point.");
                    using (var installed = File.OpenRead(path))
                    using (var hash = SHA256.Create())
                    {
                        if (installed.Length == embedded.Length &&
                            hash.ComputeHash(installed).SequenceEqual(hash.ComputeHash(embedded))) return;
                    }
                    embedded.Position = 0;
                }
                string stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write)) embedded.CopyTo(output);
                    if (exists) File.Replace(stage, path, null);
                    else File.Move(stage, path);
                }
                finally { if (File.Exists(stage)) File.Delete(stage); }
            }
        }

        public void Dispose()
        {
            Release();
            frames.Dispose();
        }

        [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder name, ref int size);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window,
            StringBuilder name, int capacity);
    }
}
