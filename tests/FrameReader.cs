// Test host only. Load the packaged assembly without calling its entry point.
// The caller supplies the PID of a controlled renderer and the duration in ms.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;

internal static class FrameReader
{
    private const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;

    private static int Main(string[] args)
    {
        int pid, duration;
        if (args.Length != 2 || !int.TryParse(args[0], out pid) || pid < 1 ||
            !int.TryParse(args[1], out duration) || duration < 1000 || duration > 180000)
        {
            Console.Error.WriteLine("Usage: FrameReader.exe <test-pid> <1000..180000 ms>");
            return 2;
        }
        var tests = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        var app = Assembly.LoadFrom(Path.Combine(tests.Parent.FullName, "AnbyPet.exe"));
        var storeType = app.GetType("AnbyPet.LocalStore", true);
        var monitorType = app.GetType("AnbyPet.FrameRateMonitor", true);
        var work = Path.Combine(tests.FullName, "reader-" + Guid.NewGuid().ToString("N"));
        string dummy = Path.Combine(work, "AnbyPet.exe");
        var store = Activator.CreateInstance(storeType, Members, null, new object[] { dummy }, null);
        using (var monitor = (IDisposable)Activator.CreateInstance(monitorType, Members, null, new[] { store }, null))
        {
            object frames = monitorType.GetField("frames", Members).GetValue(monitor);
            var poll = frames.GetType().GetMethod("Poll", Members);
            var sample = poll.ReturnType;
            var id = sample.GetField("Pid");
            var fps = sample.GetField("Fps");
            var owner = sample.GetField("Owner");
            var status = sample.GetField("Status");
            var session = sample.GetField("Session");
            var clock = Stopwatch.StartNew();
            int valid = 0;
            try
            {
                while (clock.ElapsedMilliseconds < duration)
                {
                    var row = poll.Invoke(frames, new object[] { pid });
                    var value = fps.GetValue(row);
                    if (value != null) valid++;
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "ms={0} PID={1} FPS={2} Owner={3} Status={4} Session={5}",
                        clock.ElapsedMilliseconds, id.GetValue(row), value ?? "-", owner.GetValue(row),
                        status.GetValue(row), session.GetValue(row) ?? "-"));
                    int left = duration - (int)clock.ElapsedMilliseconds;
                    if (left > 0) Thread.Sleep(Math.Min(left, 1000));
                }
            }
            finally { poll.Invoke(frames, new object[] { 0 }); }
            return valid > 0 ? 0 : 1;
        }
    }
}
