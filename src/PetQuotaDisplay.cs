using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnbyPet
{
    internal struct FiveHourQuota
    {
        internal readonly string Name, Remaining, Note;
        internal readonly double? Percent;

        internal FiveHourQuota(string name, string remaining, string note, double? percent)
        {
            Name = name;
            Remaining = remaining;
            Note = note;
            Percent = percent;
        }
    }

    internal struct BurgerReading
    {
        internal readonly string Name;
        internal readonly double? Percent;
        internal readonly DateTimeOffset Captured;
        internal readonly bool Current;

        internal BurgerReading(string name, double? percent, DateTimeOffset captured, bool current)
        {
            Name = name;
            Percent = percent;
            Captured = captured;
            Current = current;
        }

        internal bool Replenishes(BurgerReading previous)
        {
            return Current && previous.Current && Name == previous.Name && Captured > previous.Captured &&
                previous.Percent == 0 && Percent.GetValueOrDefault() > 0;
        }
    }

    internal sealed class PetQuotaDisplay
    {
        internal readonly FiveHourQuota[] FiveHourRows;
        internal readonly double? BurgerPercent;
        internal readonly BurgerReading Burger;

        internal PetQuotaDisplay(PanelData readings, DateTimeOffset now)
        {
            var fiveHours = new List<FiveHourQuota>();
            var burger = default(BurgerReading);
            AddProvider("Codex", readings.Providers.Codex, readings.Codex, readings.CodexStatus,
                now, fiveHours, ref burger);
            AddProvider("Antigravity", readings.Providers.Antigravity, readings.Antigravity, readings.AntigravityStatus,
                now, fiveHours, ref burger);
            FiveHourRows = fiveHours.ToArray();
            Burger = burger;
            BurgerPercent = burger.Percent;
        }

        private static void AddProvider(string name, bool running, QuotaSnapshot snapshot, string status,
            DateTimeOffset now, List<FiveHourQuota> fiveHours, ref BurgerReading burger)
        {
            int fiveHourCount = fiveHours.Count;
            if (running && snapshot != null)
            {
                foreach (var window in snapshot.Windows.OrderBy(item => item.Name != null &&
                    item.Name.StartsWith("Gemini ·", StringComparison.Ordinal) ? 0 : 1))
                {
                    if (window.Period != QuotaPeriod.FiveHours) continue;
                    bool hasReset = window.Reset.HasValue && window.Reset.Value.Year > 1970;
                    bool expired = hasReset && window.Reset.Value <= now;
                    bool stale = !expired && !string.IsNullOrWhiteSpace(status);
                    string reset = hasReset && !expired ? Board.QuotaTime(window.Reset.Value) + " 重置" : "";
                    string amount = expired ? "待更新" : Amount(window);
                    var percent = expired ? null : window.RemainingPercent;
                    bool chosen = !burger.Percent.HasValue && percent.HasValue;
                    string windowName = FiveHourName(name, window.Name);
                    if (chosen) burger = new BurgerReading(windowName, percent, snapshot.Captured,
                        !stale && snapshot.Captured != default(DateTimeOffset));
                    string note = string.Join(" · ", new[] { chosen ? "汉堡" : "", stale ? "上次读数" : "", reset }
                        .Where(part => part.Length != 0));
                    fiveHours.Add(new FiveHourQuota(windowName, amount, note, percent));
                }
            }

            if (fiveHours.Count == fiveHourCount)
                fiveHours.Add(new FiveHourQuota(name, !running ? "未运行" : "暂无读数", running ? status : null, null));
        }

        private static string FiveHourName(string provider, string window)
        {
            const string suffix = " · 5 小时";
            if (string.IsNullOrWhiteSpace(window) || window == "5 小时") return provider;
            if (window.EndsWith(suffix, StringComparison.Ordinal)) window = window.Substring(0, window.Length - suffix.Length);
            return provider + " · " + window;
        }

        internal static string Amount(QuotaWindow window)
        {
            if (window.RemainingPercent.HasValue)
            {
                double percent = window.RemainingPercent.Value;
                return percent > 0 && percent < 0.01
                    ? "<0.01%" : percent.ToString("0.##", CultureInfo.CurrentCulture) + "%";
            }
            return window.RemainingAmount.HasValue
                ? window.RemainingAmount.Value.ToString("0.##", CultureInfo.CurrentCulture) : "—";
        }
    }
}
