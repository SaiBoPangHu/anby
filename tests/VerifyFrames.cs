// Offline checks only. Never run the application, query a foreground window or launch PresentMon.
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;

internal static class VerifyFrames
{
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    private const string Digest = "B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF";

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    private static object Create(Type type, object arg)
    {
        return Activator.CreateInstance(type, Instance, null, new[] { arg }, null);
    }

    private static void TestGames(Assembly pet)
    {
        const string library = @"D:\Game\steam\steamapps\common\";
        var matches = pet.GetType("AnbyPet.AnbyGames", true).GetMethod("Matches", Static);
        var extras = pet.GetType("AnbyPet.FrameRateMonitor", true).GetField("DefaultGames", Static).GetValue(null);
        Func<string, bool> game = path => (bool)matches.Invoke(null, new[] { Path.GetFileName(path), path, extras });
        foreach (string path in new[] {
            library + @"Terraria\Terraria.exe", library + @"New Title\x64\play.exe",
            library + @"RPG\jre\bin\javaw.exe", @"D:\Game\Battlenet\Hearthstone\Hearthstone.exe",
            @"D:\Game\hong jing\Ra2.exe", @"D:\Game\hong jing\game.exe",
            @"D:\Game\PlantsVsZombies\杂交版\pvzHE\PlantsVsZombies.exe",
            @"D:\Game\WeGame\WeGameApps\英雄联盟\Game\League of Legends.exe",
            @"D:\Game\WeGame\WeGameApps\英雄联盟\TFT\TFTTencentClient.exe",
            @"E:\Other\GenshinImpact.exe", @"E:\Other\starrail.EXE"
        }) Check(game(path), "Game missed: " + path);
        foreach (string path in new[] {
            @"C:\Windows\explorer.exe", @"C:\Tools\frame-test.exe", @"D:\Game\steam\steam.exe",
            @"D:\Game\other\game.exe", @"D:\Game\unlisted\Tool.exe", @"D:\Game\other\wallpaper64.exe",
            library + @"wallpaper_engine\bin\web.exe", library + @"Wallpaper Engine\renderer.exe",
            library + @"Terraria\TerrariaServer.exe", library + @"New Title\launcher.exe",
            library + @"New Title\UnityCrashHandler64.exe", library + @"New Title\jre\bin\helper.exe",
            library + @"Game\Redist\install.exe", library + @"Game\..\tool.exe"
        }) Check(!game(path), "Non-game accepted: " + path);
    }

    private static void TestCsv(Assembly pet)
    {
        var parser = pet.GetType("AnbyShared.SharedFrames+Intervals", true);
        var intervals = Create(parser, 47);
        var accept = parser.GetMethod("Accept", Instance);
        var take = parser.GetMethod("Take", Instance);
        Action<string> send = s => accept.Invoke(intervals, new object[] { s });
        send("Application,ProcessID,SwapChainAddress,msBetweenDisplayChange,Extra");
        foreach (var live in new[] { "16.667", "33.333" })
        {
            for (int i = 0; i < 20; ++i)
            {
                send("tool,99,other,100.0,unused");
                send("game,47,primary,NaN,unused");
                send("game,47,primary,-1.0,unused");
                send("title,with,commas,47,primary," + live + ",unused");
            }
            send("game,47,overlay,5.0,unused");
            int us = live == "16.667" ? 16667 : 33333;
            var frameTimes = (int[])take.Invoke(intervals, null);
            Check(frameTimes.Length == 20 && frameTimes.All(t => t == us), "CSV filtering or timing");
            Check(take.Invoke(intervals, null) == null, "Previous frame batch leaked");
        }
    }

    private static void TestDisplay(Assembly pet)
    {
        var format = pet.GetType("AnbyPet.Board", true).GetMethod("FrameRate", Static);
        Func<double?, string> display = value => (string)format.Invoke(null, new object[] { value });
        // The three batches that differed from the phone in the 1.4.0 Red Alert 2 session.
        foreach (double raw in new[] { 58.46207811149026, 58.49578099179597, 58.4714269626909 })
            Check(display(raw) == "58 FPS", "Double rounding at " + raw);
        Check(display(58.5) == "59 FPS" && display(59.5) == "60 FPS", "Positive half boundary");
        Check(display(0.8) == "<1 FPS" && display(1.0) == "1 FPS", "Slow frames");
        Check(display(null) == "—" && display(0) == "—" && display(double.NaN) == "—" &&
              display(double.PositiveInfinity) == "—", "Missing or invalid frames");
    }

    private static void TestSharedPrecision(Assembly pet, object frames)
    {
        // Use an anonymous map so this test cannot touch a running user's stream.
        var producer = frames.GetType();
        var sample = pet.GetType("AnbyShared.FrameSample", true);
        var display = pet.GetType("AnbyPet.Board", true).GetMethod("FrameRate", Static);
        var read = producer.GetMethod("ReadLatest", Instance);
        var wanted = producer.GetField("wanted", Instance);
        var fps = sample.GetField("Fps");
        var at = sample.GetField("At");
        int size = (int)producer.GetField("Size", Static).GetRawConstantValue();
        using (var map = MemoryMappedFile.CreateNew(null, size))
        using (var view = map.CreateViewAccessor())
        using (var write = new Mutex())
        {
            wanted.SetValue(frames, 47);
            var us = new[] { 17100, 17104 };
            producer.GetMethod("Publish", Instance).Invoke(frames, new object[] { 47, 71L, 1, 1L, us, write, view });
            var owner = read.Invoke(frames, new object[] { 47 });
            var follower = producer.GetMethod("Snapshot", Static).Invoke(null, new object[] { 47, view, false });
            foreach (var row in new[] { owner, follower })
            {
                double rate = (double)fps.GetValue(row);
                Check(rate == 2000000.0 / us.Sum(), "Shared stream lost precision");
                Check((string)display.Invoke(null, new object[] { rate }) == "58 FPS", "Shared stream double rounding");
            }
            long stamp = (long)at.GetValue(owner);
            at.SetValue(owner, stamp - 1200);
            Check(ReferenceEquals(owner, read.Invoke(frames, new object[] { 47 })), "Short gap replaced the batch");
            Check(fps.GetValue(read.Invoke(frames, new object[] { 12 })) == null, "Wrong game's batch");
            at.SetValue(owner, stamp - 3000);
            Check(fps.GetValue(read.Invoke(frames, new object[] { 47 })) == null, "Expired batch retained");
            wanted.SetValue(frames, 0);
        }
    }

    private static void TestDiagnosticGate(Assembly pet)
    {
        const string name = "ANBYPET_FRAME_CHECK";
        var gate = pet.GetType("AnbyPet.FrameDiagnostics", true).GetMethod("ForStartup", Static);
        var original = Environment.GetEnvironmentVariable(name);
        try
        {
            foreach (string value in new[] { null, "1", "RA2-1.4.0", "record-v1-extra" })
            {
                Environment.SetEnvironmentVariable(name, value);
                Check(gate.Invoke(null, new object[] { true }) == null, "Unexpected diagnostic mode");
            }
            Environment.SetEnvironmentVariable(name, "record-v1");
            Check(gate.Invoke(null, new object[] { false }) == null, "Manual launch entered diagnostic mode");
        }
        finally { Environment.SetEnvironmentVariable(name, original); }
    }

    private static string Hash(string file)
    {
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(file))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }

    private static void TestPackage(Assembly pet, DirectoryInfo tests)
    {
        string root = Path.Combine(tests.FullName, "offline-" + Guid.NewGuid().ToString("N"));
        var store = Create(pet.GetType("AnbyPet.LocalStore", true), Path.Combine(root, "AnbyPet.exe"));
        string folder = Path.Combine(root, "AnbyPet", "fps");
        string expected = Path.Combine(folder, "PresentMon-2.6.0-x64.exe");
        string license = Path.Combine(folder, "PresentMon-LICENSE.txt");
        var monitor = pet.GetType("AnbyPet.FrameRateMonitor", true);
        using (var instance = (IDisposable)Create(monitor, store))
        {
            var extract = monitor.GetMethod("PrepareCollector", Instance);
            Check(!Directory.Exists(root), "Dashboard initialization created collector files eagerly");
            string actual = (string)extract.Invoke(instance, null);
            Check(expected == actual && Hash(expected) == Digest && File.Exists(license), "Resource paths or hash");
            File.WriteAllText(expected, "damaged offline fixture");
            extract.Invoke(instance, null);
            Check(Hash(expected) == Digest, "Corrupt cache was not replaced");
            var frames = monitor.GetField("frames", Instance).GetValue(instance);
            TestSharedPrecision(pet, frames);
            Check(frames.GetType().GetField("thread", Instance).GetValue(frames) == null, "Unexpected worker");
        }
        File.Delete(expected);
        File.Delete(license);
        Directory.Delete(folder);
        Directory.Delete(Path.Combine(root, "AnbyPet"));
        Directory.Delete(root);
    }

    private static void Main()
    {
        var tests = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        var pet = Assembly.LoadFrom(Path.Combine(tests.Parent.FullName, "AnbyPet.exe"));
        Check(pet.GetName().Version == new Version(1, 4, 3, 0), "Assembly version");
        TestGames(pet);
        TestCsv(pet);
        TestDisplay(pet);
        TestDiagnosticGate(pet);
        TestPackage(pet, tests);
        Console.WriteLine("PASS desktop pet v1.4.3: 25 game paths, batch parsing, FPS precision, diagnostic gate, lazy extraction and integrity recovery.");
    }
}
