using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using AnbyShared;

namespace AnbyPet
{
    // Opt-in measurement for a single test launch. No file checks on ordinary launches.
    internal sealed class FrameDiagnostics
    {
        private readonly string csv;
        private const string Header = "LocalTime,UnixMs,Session,At,Pid,Owner,Fps,Display,Status,Visible,Seq\r\n";
        private readonly Stopwatch elapsed = Stopwatch.StartNew();
        private string previous;
        private bool disabled;

        private FrameDiagnostics(string path) { csv = path; }

        internal static FrameDiagnostics ForStartup(bool atLogon)
        {
            if (!atLogon || Environment.GetEnvironmentVariable("ANBYPET_FRAME_CHECK") != "record-v1")
                return null;
            // A test launch selects its own working folder. No other app needs to be installed.
            var root = Environment.CurrentDirectory;
            return File.Exists(Path.Combine(root, "AnbyPet.frame-test"))
                ? new FrameDiagnostics(Path.Combine(root, "pet.csv")) : null;
        }

        internal void Record(FrameSample sample, bool visible, string display)
        {
            if (disabled || elapsed.Elapsed.TotalMinutes >= 15) return;
            if (sample == null) sample = new FrameSample(0, visible ? "no_game" : "not_visible");
            var culture = CultureInfo.InvariantCulture;
            var row = string.Format(culture, "{0},{1},{2},{3},{4:R},{5},{6},{7},{8}", sample.Session,
                sample.At, sample.Pid, sample.Owner, sample.Fps, visible ? display : "—", sample.Status,
                visible, sample.Batches.Length == 0 ? 0 : sample.Batches[sample.Batches.Length - 1].Seq);
            if (previous == row) return;
            try
            {
                var file = new FileInfo(csv);
                if (file.Exists && ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length >= 1048576))
                {
                    disabled = true;
                    return;
                }
                var now = DateTimeOffset.Now;
                string header = file.Exists && file.Length > 0 ? "" : Header;
                File.AppendAllText(csv, header + now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", culture) + "," +
                    ((now.UtcTicks - 621355968000000000L) / 10000).ToString(culture) + "," + row + "\r\n",
                    new UTF8Encoding(false));
                previous = row;
            }
            catch (UnauthorizedAccessException) { disabled = true; }
            catch (IOException) { disabled = true; }
        }
    }
}
