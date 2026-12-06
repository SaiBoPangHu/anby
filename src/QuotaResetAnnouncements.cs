using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace AnbyPet
{
    internal sealed class QuotaResetAnnouncement
    {
        internal string PostId, Provider, Scope, Reason;
        internal Uri Post;
        internal DateTimeOffset Time;
        internal bool Banked;

        internal string Kind { get { return Banked ? "重置卡" : "额外重置"; } }
        internal string DateLabel { get { return Time.ToLocalTime().ToString("MM/dd HH:mm"); } }
    }

    internal sealed class QuotaResetAnnouncements
    {
        private const string FeedUrl = "https://www.tsalon.tech/api/reset/data/";
        private const string HistoryFile = "quota-reset-notices.json";
        private const int HistoryLimit = 128;
        private const int FeedLimit = 256 * 1024;
        private const int CachedAnnouncementLimit = 64;
        private static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);
        private static readonly Regex PostPath = new Regex(@"\A/([a-zA-Z0-9_]{1,15})/status/([0-9]{15,20})/?\z");
        private readonly LocalStore store;
        private readonly List<string> notified;
        internal DateTimeOffset? LastChecked { get; private set; }
        internal QuotaResetAnnouncement[] Latest { get; private set; }

        internal QuotaResetAnnouncements(LocalStore store)
        {
            this.store = store;
            var state = Json.Parse(store.Read(HistoryFile));
            var history = Json.Value(state, "posts") as object[] ?? new object[0];
            notified = history.OfType<string>().Where(id => id.Length <= 20).Distinct().Take(HistoryLimit).ToList();
            DateTimeOffset time;
            if (ReadTimestamp(Json.Text(state, "checkedAt"), out time)) LastChecked = time;
            Latest = ReadCached(Json.Value(state, "announcements") as object[]);
        }

        internal bool BeginCheck(DateTimeOffset now)
        {
            if (LastChecked.HasValue && now - LastChecked.Value < CheckInterval) return false;
            // Persist the attempt before querying so sleep and restarts do not shorten the interval.
            LastChecked = now.ToUniversalTime();
            Save();
            return true;
        }

        internal void Remember(QuotaResetAnnouncement[] announcements)
        {
            Latest = announcements.Take(CachedAnnouncementLimit).ToArray();
            Save();
        }

        internal bool WasNotified(QuotaResetAnnouncement item) { return notified.Contains(item.PostId); }

        internal void MarkNotified(QuotaResetAnnouncement item)
        {
            if (WasNotified(item)) return;
            if (notified.Count == HistoryLimit) notified.RemoveAt(0);
            notified.Add(item.PostId);
            Save();
        }

        private void Save()
        {
            var announcements = Latest == null ? null : Latest.Select(item => new
            {
                provider = item.Provider,
                post = item.Post.AbsoluteUri,
                time = item.Time.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                banked = item.Banked,
                scope = item.Scope,
                reason = item.Reason
            }).ToArray();
            store.Write(HistoryFile, Json.Serialize(new
            {
                posts = notified,
                checkedAt = LastChecked.HasValue ? LastChecked.Value.ToString("o", CultureInfo.InvariantCulture) : null,
                announcements = announcements
            }));
        }

        private static QuotaResetAnnouncement[] ReadCached(object[] records)
        {
            if (records == null) return null;
            var items = new List<QuotaResetAnnouncement>();
            foreach (var entry in records.Take(CachedAnnouncementLimit))
            {
                var record = Json.Object(entry);
                string provider = Json.Text(record, "provider");
                DateTimeOffset time;
                if ((provider != "Codex" && provider != "Antigravity") ||
                    !ReadTimestamp(Json.Text(record, "time"), out time)) continue;
                var item = CreateAnnouncement(provider, Json.Text(record, "post"), time, Json.Flag(record, "banked"),
                    Json.Text(record, "scope"), Json.Text(record, "reason"));
                if (item != null) items.Add(item);
            }
            return items.ToArray();
        }

        private static bool ReadTimestamp(string value, out DateTimeOffset time)
        {
            return DateTimeOffset.TryParseExact(value, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
        }

        internal static QuotaResetAnnouncement[] Read()
        {
            // Opt the standalone .NET Framework build into modern Windows TLS defaults.
            AppContext.SetSwitch("Switch.System.Net.DontEnableSchUseStrongCrypto", false);
            AppContext.SetSwitch("Switch.System.Net.DontEnableSystemDefaultTlsVersions", false);
            var request = (HttpWebRequest)WebRequest.Create(FeedUrl);
            request.Accept = "application/json";
            request.AllowAutoRedirect = false;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.Timeout = 10000;
            request.ReadWriteTimeout = 5000;
            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > FeedLimit) return null;
                    using (var stream = response.GetResponseStream())
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        var buffer = new char[FeedLimit + 1];
                        int length = reader.ReadBlock(buffer, 0, buffer.Length);
                        return length > FeedLimit ? null : Parse(new string(buffer, 0, length), DateTimeOffset.UtcNow);
                    }
                }
            }
            catch (WebException error)
            {
                if (error.Response != null) error.Response.Dispose();
                return null;
            }
            catch (IOException) { return null; }
        }

        internal static QuotaResetAnnouncement[] Parse(string body, DateTimeOffset now)
        {
            var root = Json.Parse(body);
            if (Json.Text(root, "status") != "ready") return null;
            var codex = Events(root, "codex");
            var antigravity = Events(root, "google");
            if (codex == null && antigravity == null) return null;
            var items = new List<QuotaResetAnnouncement>();
            AddEvents(items, codex, "codex", "Codex", now);
            // The feed keeps Gemini API's daily reset schedule outside the announcement events.
            AddEvents(items, antigravity, "google", "Antigravity", now);
            return items.OrderByDescending(item => item.Time)
                .GroupBy(item => item.PostId, StringComparer.Ordinal).Select(group => group.First()).ToArray();
        }

        private static object[] Events(IDictionary<string, object> root, string provider)
        {
            return Json.Value(Json.Object(Json.Value(root, provider)), "events") as object[];
        }

        private static void AddEvents(List<QuotaResetAnnouncement> items, object[] events,
            string provider, string name, DateTimeOffset now)
        {
            if (events == null) return;
            foreach (var raw in events)
            {
                var record = Json.Object(raw);
                string type = Json.Text(record, "type");
                if (Json.Text(record, "provider") != provider || (type != "reset" && type != "card")) continue;
                DateTimeOffset time;
                if (!DateTimeOffset.TryParseExact(Json.Text(record, "landedAtBeijing") + " +08:00",
                    "yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out time) || time > now)
                    continue;
                var item = CreateAnnouncement(name, Json.Text(record, "postUrl"), time, type == "card",
                    Json.Text(record, "scopeZh"), Json.Text(record, "reasonZh"));
                if (item != null) items.Add(item);
            }
        }

        private static QuotaResetAnnouncement CreateAnnouncement(string provider, string post, DateTimeOffset time,
            bool banked, string scope, string reason)
        {
            Uri link;
            if (!Uri.TryCreate(post, UriKind.Absolute, out link) ||
                link.Scheme != Uri.UriSchemeHttps || !link.IsDefaultPort || link.UserInfo.Length != 0 ||
                (link.Host != "x.com" && link.Host != "twitter.com" && link.Host != "www.twitter.com")) return null;
            var match = PostPath.Match(link.AbsolutePath);
            if (!match.Success) return null;
            return new QuotaResetAnnouncement
            {
                PostId = match.Groups[2].Value,
                Post = new Uri("https://x.com/" + match.Groups[1].Value + "/status/" + match.Groups[2].Value),
                Provider = provider,
                Banked = banked,
                Time = time,
                Scope = ShortText(scope, 30, "范围见原帖"),
                Reason = ShortText(reason, 64, "")
            };
        }

        private static string ShortText(string text, int limit, string fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            string label = new string(text.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format)
                .Take(limit).ToArray()).Trim();
            return label.Length == 0 ? fallback : label;
        }
    }
}
