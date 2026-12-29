// Compile with src/*.cs and /main:AnbyPet.VerifyQuotaTimeout. Only synthetic CLI
// processes use the isolated fixture folder. No live providers or tray instance.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AnbyPet
{
    internal static class VerifyQuotaTimeout
    {
        private const string Mode = "ANBYPET_QUOTA_FIXTURE";
        private static string Self { get { return System.Windows.Forms.Application.ExecutablePath; } }

        private static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            Console.WriteLine("PASS " + name);
        }

        // Each CLI reports its own process id before hanging, so cleanup is observable.
        private static int Respond(bool codex)
        {
            string mode = Environment.GetEnvironmentVariable(Mode);
            if (codex)
            {
                if (Console.ReadLine().IndexOf("initialize", StringComparison.Ordinal) < 0) return 1;
                Console.WriteLine("{\"id\":1,\"result\":{}}");
                Console.ReadLine();
                if (Console.ReadLine().IndexOf("account/rateLimits/read", StringComparison.Ordinal) < 0) return 1;
            }
            if (mode == "hang")
            {
                using (var current = Process.GetCurrentProcess())
                    File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME"),
                        codex ? "codex.pid" : "agy.pid"), current.Id.ToString());
                Thread.Sleep(35000);
                return 1;
            }
            if (mode == "timeout")
            {
                Console.WriteLine("{\"status\":\"ERROR\",\"error\":\"deadline exceeded\"}");
                return 1;
            }
            if (mode != "ok") return 1;
            Console.WriteLine(codex ?
                "{\"id\":2,\"result\":{\"rateLimits\":{\"primary\":{\"usedPercent\":25,\"windowDurationMins\":300}}}}" :
                "{\"status\":\"SUCCESS\",\"num_turns\":0,\"usage\":{\"total_tokens\":0},\"command\":" +
                "{\"name\":\"usage\",\"data\":{\"groups\":[{\"name\":\"test\",\"buckets\":[{\"id\":\"five_hour\"," +
                "\"name\":\"Five hours\",\"remaining_fraction\":0.75}]}]}}}");
            return 0;
        }

        private static bool Gone(string path)
        {
            int pid = int.Parse(File.ReadAllText(path));
            try { using (var process = Process.GetProcessById(pid)) return process.WaitForExit(1500); }
            catch (ArgumentException) { return true; }
        }

        private static bool Valid(QuotaSnapshot current)
        {
            return current != null && current.Windows.Count == 1 && current.Windows[0].RemainingPercent == 75;
        }

        private static void Execute(LocalStore store)
        {
            string folder = store.CheckedDirectory(true);
            Environment.SetEnvironmentVariable("CODEX_HOME", folder);
            var cli = new AntigravityCli();
            var account = new CodexAccount();
            string bin = store.CheckedDirectory(true, "agy", "bin");
            string child = Path.Combine(bin, "agy.exe");
            File.Copy(Self, child);
            Environment.SetEnvironmentVariable(Mode, "ok");
            string issue;
            Check(Valid(account.Read(store, Self, CancellationToken.None, out issue)) && issue == null, "Codex success");
            Check(Valid(cli.Query(store, CancellationToken.None).Snapshot), "Antigravity usage success");
            var cached = AntigravitySnapshots.Read(store);
            Check(Valid(cached), "Antigravity cached value");
            Environment.SetEnvironmentVariable(Mode, "timeout");
            Check(cli.Query(store, CancellationToken.None).Error == AntigravityReadError.Timeout, "CLI-reported timeout");
            Environment.SetEnvironmentVariable(Mode, "hang");
            var stalled = Task.Run(delegate
            {
                var timer = Stopwatch.StartNew();
                string reason;
                var snapshot = account.Read(store, Self, CancellationToken.None, out reason);
                long ms = timer.ElapsedMilliseconds;
                Check(snapshot == null && reason == "账号查询超时" && ms >= 9900 && ms < 13500, "Codex hang " + ms + " ms");
                Check(account.ActivePid == 0 && Gone(Path.Combine(folder, "codex.pid")), "Codex child exited");
            });
            var clock = Stopwatch.StartNew();
            var failed = cli.Query(store, CancellationToken.None);
            long elapsed = clock.ElapsedMilliseconds;
            stalled.GetAwaiter().GetResult();
            Check(failed.Error == AntigravityReadError.Timeout && elapsed >= 19900 && elapsed < 23500,
                "Antigravity hang " + elapsed + " ms");
            Check(cli.ActivePid == 0 && Gone(Path.Combine(folder, "agy.pid")), "Antigravity worker and child exited");
            var after = AntigravitySnapshots.Read(store);
            Check(Valid(after) && after.Captured == cached.Captured, "preserve reading and timestamp through timeouts");
            using (var cancel = new CancellationTokenSource(700))
            {
                clock.Restart();
                try { cli.Query(store, cancel.Token); } catch (OperationCanceledException) { }
                Check(cancel.IsCancellationRequested && clock.ElapsedMilliseconds < 4000 && cli.ActivePid == 0 &&
                    Gone(Path.Combine(folder, "agy.pid")), "Antigravity cancellation");
            }
            using (var cancel = new CancellationTokenSource(700))
            {
                clock.Restart();
                try { account.Read(store, Self, cancel.Token, out issue); } catch (OperationCanceledException) { }
                Check(cancel.IsCancellationRequested && clock.ElapsedMilliseconds < 4000 && account.ActivePid == 0 &&
                    Gone(Path.Combine(folder, "codex.pid")), "Codex cancellation");
            }
            Environment.SetEnvironmentVariable(Mode, "ok");
            Check(Valid(account.Read(store, Self, CancellationToken.None, out issue)) && issue == null, "Codex recovery");
            Check(Valid(cli.Query(store, CancellationToken.None).Snapshot), "Antigravity recovery");
        }

        public static int Main(string[] args)
        {
            try
            {
                string id = Environment.GetEnvironmentVariable("ANBY_TEST_STORE");
                Guid fixture;
                bool worker = args.Length > 0;
                if (worker && !Guid.TryParseExact(id, "N", out fixture)) return 2;
                if (!worker)
                {
                    id = Guid.NewGuid().ToString("N");
                    Environment.SetEnvironmentVariable("ANBY_TEST_STORE", id);
                }
                var store = new LocalStore(Path.Combine(Path.GetDirectoryName(Self), "timeout-" + id + ".exe"));
                if (!worker) { Execute(store); return 0; }
                if (args[0] == "app-server") return Respond(true);
                if (args[0] == "--antigravity-usage-worker") return AntigravityCli.RunUsageWorker(store);
                if (args[0] == "--disable-slash-commands=false") return Respond(false);
                return 2;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
