using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace AnbyPet
{
    internal struct AiTaskRow
    {
        internal readonly string Name, Status;
        internal readonly bool Active, Attention;

        internal AiTaskRow(string name, string status, bool active = false, bool attention = false)
        {
            Name = name;
            Status = status;
            Active = active;
            Attention = attention;
        }
    }

    /// <summary>A reminder that stays visible until the agent stops waiting for the user.</summary>
    internal struct AiTaskWaiting
    {
        internal readonly string Key, Text;

        internal AiTaskWaiting(string key, string text)
        {
            Key = key;
            Text = text;
        }
    }

    internal sealed class AiTaskUpdate
    {
        internal readonly AiTaskRow[] Rows;
        internal readonly string[] Notices;
        internal readonly AiTaskWaiting[] Waiting;
        internal readonly bool Failed;

        internal AiTaskUpdate(AiTaskRow codex, AiTaskRow antigravity, string[] notices, AiTaskWaiting[] waiting, bool failed)
        {
            Rows = new[] { codex, antigravity };
            Notices = notices;
            Waiting = waiting;
            Failed = failed;
        }
    }

    internal sealed class AiTaskMonitor
    {
        internal static readonly AiTaskRow[] InitialRows =
            { new AiTaskRow("Codex", "未运行"), new AiTaskRow("反重力", "未运行") };
        private readonly CodexTasks codex;
        private readonly AntigravityTasks antigravity;
        private readonly DateTimeOffset started;

        // Checking a known provider's files is independent of looking for new
        // processes. Keep the five-second UI cadence for work and approvals.
        internal static int ProcessIntervalMs(AiTaskRow[] rows, bool dashboardVisible)
        {
            if (dashboardVisible || rows == null) return 5000;
            foreach (var row in rows)
                if (row.Active || row.Attention) return 5000;
            return 15000;
        }

        internal AiTaskMonitor() : this(CodexSnapshots.Profile,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity"),
            DateTimeOffset.UtcNow) { }

        internal AiTaskMonitor(string codexFolder, string antigravityFolder, DateTimeOffset started)
        {
            this.started = started;
            codex = new CodexTasks(codexFolder);
            antigravity = new AntigravityTasks(Path.Combine(antigravityFolder, "conversation_summaries.db"));
        }

        internal AiTaskUpdate Poll(bool codexRunning, bool antigravityRunning, DateTimeOffset now)
        {
            var notices = new List<string>(2);
            var c = codexRunning ? codex.Read(now, started) : InitialRows[0];
            var a = antigravityRunning ? antigravity.Read(now, started) : InitialRows[1];
            if (codexRunning && codex.Completions > 0) notices.Add(Notice("Codex", "完成", codex.Completions));
            if (antigravityRunning && antigravity.Completions > 0) notices.Add(Notice("反重力", "结束", antigravity.Completions));
            if (!codexRunning) codex.ClearActive();
            if (!antigravityRunning) antigravity.ClearActive();
            var waiting = antigravityRunning ? antigravity.Waiting : new AiTaskWaiting[0];
            bool failed = (codexRunning && codex.Failed) || (antigravityRunning && antigravity.Failed);
            return new AiTaskUpdate(c, a, notices.ToArray(), waiting, failed);
        }

        private static string Notice(string provider, string verb, int count)
        {
            return count == 1 ? provider + " 任务已" + verb : provider + " 有 " + count + " 项任务" + verb;
        }

        internal static string WaitingProto(byte[] message)
        {
            string waiting;
            bool interrupted;
            ulong reason;
            AntigravityTasks.ParseSummaryProto(message, out waiting, out interrupted, out reason);
            return waiting;
        }

        private static AiTaskRow Status(string provider, bool readable, int active, string lastStatus,
            DateTimeOffset lastTime, DateTimeOffset now, int waiting = 0)
        {
            if (!readable) return new AiTaskRow(provider, "任务状态暂不可读");
            if (waiting > 0) return new AiTaskRow(provider, "等待确认 · " + waiting + " 项", true, true);
            if (active > 0) return new AiTaskRow(provider, "执行中 · " + active + " 项", true);
            if (lastStatus != null && lastTime >= now.AddDays(-1))
                return new AiTaskRow(provider, "最近" + lastStatus + " · " + Board.QuotaTime(lastTime));
            return new AiTaskRow(provider, "空闲");
        }

        private static bool ReadTime(string text, out DateTimeOffset time)
        {
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out time);
        }

        // Modification times alone can lag while SQLite has an open writer.
        // Observe sidecar creation/growth, periodically force a real read, and
        // never pin the application's database open between checks.
        private sealed class DatabaseSnapshot
        {
            private readonly string path;
            private readonly long[] values = new long[6];
            private readonly DateTimeOffset captured;

            private DatabaseSnapshot(string path, DateTimeOffset now)
            {
                this.path = path;
                captured = now;
            }

            internal static DatabaseSnapshot Capture(string path, DateTimeOffset now)
            {
                if (string.IsNullOrEmpty(path)) return null;
                try
                {
                    var snapshot = new DatabaseSnapshot(path, now);
                    if (!snapshot.Record(path, 0)) return null;
                    snapshot.Record(path + "-wal", 2);
                    snapshot.Record(path + "-journal", 4);
                    return snapshot;
                }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
            }

            private bool Record(string file, int slot)
            {
                var info = new FileInfo(file);
                if (!info.Exists) return false;
                values[slot] = info.Length;
                values[slot + 1] = info.LastWriteTimeUtc.Ticks;
                return true;
            }

            internal bool Matches(DatabaseSnapshot current, int maxSeconds)
            {
                if (current == null || path != current.path || current.captured < captured) return false;
                // A WAL may reuse its already allocated space before the writer closes.
                if (values[3] != 0 || values[5] != 0) maxSeconds = Math.Min(maxSeconds, 15);
                return current.captured - captured < TimeSpan.FromSeconds(maxSeconds)
                    && values.SequenceEqual(current.values);
            }
        }

        private sealed class CodexTasks
        {
            private const int TailLimit = 2 * 1024 * 1024;
            private const int FileLimit = 24;
            private readonly string profile, sessions, sessionPrefix;
            private readonly Dictionary<string, Trace> traces = new Dictionary<string, Trace>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, bool> roleCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> announced = new HashSet<string>(StringComparer.Ordinal);
            private readonly Queue<string> announcedOrder = new Queue<string>();
            private byte[] buffer;
            private string index, lastStatus;
            private DatabaseSnapshot snapshot;
            private readonly List<string> indexed = new List<string>();
            private readonly HashSet<string> sqlSubagents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private DateTimeOffset lastTime;
            internal int Completions { get; private set; }
            internal bool Failed { get; private set; }

            internal CodexTasks(string profile)
            {
                this.profile = profile;
                sessions = Path.Combine(profile, "sessions");
                sessionPrefix = Path.GetFullPath(sessions).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            }

            internal void ClearActive()
            {
                snapshot = null;
                foreach (var trace in traces.Values) trace.Active = false;
            }

            private void RefreshIndex(DateTimeOffset now)
            {
                var current = DatabaseSnapshot.Capture(index, now);
                if (snapshot != null && snapshot.Matches(current, traces.Values.Any(t => t.Active) ? 15 : 30)) return;
                snapshot = null;
                if (index == null)
                {
                    indexed.Clear();
                    sqlSubagents.Clear();
                    return;
                }
                // Keep the previous hints on a transient busy/locked response.
                // Live rollouts and newly created files are checked on every poll.
                var subagents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var parents = new List<string>();
                bool rolesOk = TaskSqlite.Read(index, "SELECT rollout_path FROM threads WHERE COALESCE(source,'') LIKE '%subagent%' " +
                    "ORDER BY updated_at DESC LIMIT 512", row =>
                    {
                        string sub = NormalizePath(TaskSqlite.Text(row, 0));
                        if (sub != null) subagents.Add(sub);
                    });
                bool pathsOk = TaskSqlite.Read(index, "SELECT rollout_path FROM threads WHERE archived = 0 " +
                    "AND COALESCE(source,'') NOT LIKE '%subagent%' ORDER BY updated_at DESC LIMIT 48",
                    row => parents.Add(TaskSqlite.Text(row, 0)));
                if (rolesOk)
                {
                    sqlSubagents.Clear();
                    sqlSubagents.UnionWith(subagents);
                }
                if (pathsOk)
                {
                    indexed.Clear();
                    indexed.AddRange(parents);
                }
                if (rolesOk && pathsOk) snapshot = current;
            }

            internal AiTaskRow Read(DateTimeOffset now, DateTimeOffset started)
            {
                Completions = 0;
                Failed = false;
                if (!Directory.Exists(sessions)) return Status("Codex", false, 0, null, default(DateTimeOffset), now);
                var files = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (index == null || !File.Exists(index))
                        index = Directory.EnumerateFiles(profile, "state_*.sqlite")
                            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                    RefreshIndex(now);
                    foreach (var path in indexed) AddFile(files, path, now);

                    for (int day = -1; day <= 2; day++)
                    {
                        string folder = Path.Combine(sessions, now.LocalDateTime.Date.AddDays(-day)
                            .ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture).Replace('/', '\\'));
                        var directory = new DirectoryInfo(folder);
                        if (directory.Exists)
                            foreach (var file in directory.EnumerateFiles("rollout-*.jsonl"))
                            {
                                // Directory enumeration already supplied the metadata. Avoid
                                // another round trip for every archived file and duplicate.
                                if (files.ContainsKey(file.FullName)) continue;
                                if (traces.ContainsKey(file.FullName)) file.Refresh();
                                AddCandidate(files, file, now, false);
                            }
                    }
                    foreach (var old in traces.Where(pair => pair.Value.Active))
                        if (!files.ContainsKey(old.Key)) AddFile(files, old.Key, now, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }

                if (roleCache.Count > 1024) roleCache.Clear();
                var candidates = new List<FileInfo>(FileLimit);
                foreach (var file in files.Values.OrderByDescending(item =>
                    {
                        Trace existing;
                        return traces.TryGetValue(item.FullName, out existing) && existing.Active ? DateTime.MaxValue : item.LastWriteTimeUtc;
                    }))
                {
                    if (IsSubagentRollout(file)) continue;
                    candidates.Add(file);
                    if (candidates.Count >= FileLimit) break;
                }

                var newest = candidates.ToArray();
                var keep = new HashSet<string>(newest.Select(file => file.FullName), StringComparer.OrdinalIgnoreCase);
                foreach (var path in traces.Keys.Where(path => !keep.Contains(path)).ToArray()) traces.Remove(path);

                int active = 0, readable = 0;
                foreach (var file in newest)
                {
                    try
                    {
                        Trace trace;
                        if (!traces.TryGetValue(file.FullName, out trace)) traces[file.FullName] = trace = new Trace();
                        if (trace.Length != file.Length || trace.Modified != file.LastWriteTimeUtc)
                            ReadChanges(file, trace, started);
                        readable++;
                        if (trace.Active) active++;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return Status("Codex", newest.Length == 0 || readable > 0, active, lastStatus, lastTime, now);
            }

            private static string NormalizePath(string path)
            {
                if (string.IsNullOrEmpty(path)) return null;
                if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
                try { return Path.GetFullPath(path); }
                catch (ArgumentException) { return null; }
                catch (NotSupportedException) { return null; }
            }

            private void AddCandidate(Dictionary<string, FileInfo> files, FileInfo file, DateTimeOffset now, bool keepActive)
            {
                if (sqlSubagents.Contains(file.FullName) ||
                    !file.FullName.StartsWith(sessionPrefix, StringComparison.OrdinalIgnoreCase) ||
                    !file.Name.StartsWith("rollout-", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(file.Extension, ".jsonl", StringComparison.OrdinalIgnoreCase) || !file.Exists ||
                    (file.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    (!keepActive && file.LastWriteTimeUtc < now.UtcDateTime.AddHours(-24))) return;
                files[file.FullName] = file;
            }

            private void AddFile(Dictionary<string, FileInfo> files, string path,
                DateTimeOffset now, bool keepActive = false)
            {
                if (string.IsNullOrEmpty(path)) return;
                try
                {
                    if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
                    AddCandidate(files, new FileInfo(path), now, keepActive);
                }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            private bool IsSubagentRollout(FileInfo file)
            {
                bool subagent;
                if (roleCache.TryGetValue(file.FullName, out subagent)) return subagent;
                try
                {
                    using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        var head = new byte[2048];
                        int count = stream.Read(head, 0, head.Length);
                        if (count <= 0) return false;
                        int newline = Array.IndexOf(head, (byte)'\n', 0, count);
                        string meta = Encoding.UTF8.GetString(head, 0, newline >= 0 ? newline : count);
                        if (meta.IndexOf("\"session_meta\"", StringComparison.Ordinal) < 0 && newline < 0 && count < head.Length)
                            return false;
                        subagent = meta.IndexOf("\"parent_thread_id\":\"", StringComparison.Ordinal) >= 0 ||
                            meta.IndexOf("\"subagent\":", StringComparison.Ordinal) >= 0;
                        roleCache[file.FullName] = subagent;
                        return subagent;
                    }
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }

            private void ReadChanges(FileInfo file, Trace trace, DateTimeOffset started)
            {
                using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long length = stream.Length;
                    if (length < trace.Length || (length == trace.Length && trace.Modified != file.LastWriteTimeUtc))
                    {
                        trace.Offset = 0;
                        trace.Active = false;
                    }
                    long start = Math.Max(trace.Offset, length - TailLimit);
                    bool partial = false;
                    if (start > trace.Offset)
                    {
                        stream.Position = start - 1;
                        partial = stream.ReadByte() != '\n';
                    }
                    stream.Position = start;
                    if (buffer == null) buffer = new byte[TailLimit];
                    int size = (int)(length - start), read = 0;
                    while (read < size)
                    {
                        int count = stream.Read(buffer, read, size - read);
                        if (count == 0) break;
                        read += count;
                    }
                    int line = 0;
                    for (int i = 0; i < read; i++)
                    {
                        if (buffer[i] != '\n') continue;
                        if (!partial && i > line) ReadEvent(trace, line, i - line, started);
                        partial = false;
                        line = i + 1;
                    }
                    trace.Offset = line > 0 ? start + line : trace.Offset;
                    trace.Length = length;
                    trace.Modified = file.LastWriteTimeUtc;
                }
            }

            private void ReadEvent(Trace trace, int start, int length, DateTimeOffset started)
            {
                string head = Encoding.UTF8.GetString(buffer, start, Math.Min(256, length));
                if (head.IndexOf("\"event_msg\"", StringComparison.Ordinal) < 0 ||
                    (head.IndexOf("\"task_started\"", StringComparison.Ordinal) < 0 &&
                     head.IndexOf("\"task_complete\"", StringComparison.Ordinal) < 0 &&
                     head.IndexOf("\"turn_aborted\"", StringComparison.Ordinal) < 0)) return;
                var record = Json.Parse(length > 256 ? Encoding.UTF8.GetString(buffer, start, length) : head);
                if (Json.Text(record, "type") != "event_msg") return;
                var payload = Json.Object(Json.Value(record, "payload"));
                string kind = Json.Text(payload, "type"), turn = Json.Text(payload, "turn_id"), root = Json.Text(payload, "root_turn_id");
                DateTimeOffset time;
                if (string.IsNullOrEmpty(turn) || (!string.IsNullOrEmpty(root) && root != turn) ||
                    !ReadTime(Json.Text(record, "timestamp"), out time)) return;

                if (kind == "task_started") { trace.Active = true; trace.Turn = turn; return; }
                if (kind != "task_complete" && kind != "turn_aborted") return;
                if (trace.Turn == null || trace.Turn == turn) trace.Active = false;
                string outcome = kind == "turn_aborted" ? "中断" : Json.Value(payload, "error") == null ? "完成" : "失败";
                if (time >= lastTime) { lastStatus = outcome; lastTime = time; }
                if (outcome == "中断" || time < started) return;
                string noticeKey = turn + ":" + outcome;
                if (!announced.Add(noticeKey)) return;
                announcedOrder.Enqueue(noticeKey);
                if (announcedOrder.Count > 128) announced.Remove(announcedOrder.Dequeue());
                if (outcome == "完成") Completions++;
                else Failed = true;
            }

            private sealed class Trace
            {
                internal long Length = -1, Offset;
                internal DateTime Modified;
                internal bool Active;
                internal string Turn;
            }
        }

        private sealed class AntigravityTasks
        {
            private const string StatusPrefix = "CASCADE_RUN_STATUS_";
            // CascadeTrajectorySummary fields:
            //   8 = waiting_steps (repeated CortexTrajectoryStepWithIndex; field 2 = step_index)
            //  25 = interrupted (bool)
            //  28 = latest_executor_termination_reason (1 = ERROR, 2 = USER_CANCELED)
            private const int WaitingStepsField = 8;
            private const int InterruptedField = 25;
            private const int TerminationReasonField = 28;
            private const ulong TerminationError = 1;
            private const ulong TerminationUserCanceled = 2;

            private readonly string database;
            private DatabaseSnapshot snapshot;
            private readonly Dictionary<string, Summary> previous = new Dictionary<string, Summary>(StringComparer.Ordinal);
            private DateTimeOffset lastTime;
            private string lastStatus;
            internal int Completions { get; private set; }
            internal bool Failed { get; private set; }
            internal AiTaskWaiting[] Waiting { get; private set; }

            internal AntigravityTasks(string database) { this.database = database; Waiting = new AiTaskWaiting[0]; }

            internal void ClearActive()
            {
                snapshot = null;
                foreach (var summary in previous.Values) { summary.Active = false; summary.Pending = false; }
                Waiting = new AiTaskWaiting[0];
            }

            internal AiTaskRow Read(DateTimeOffset now, DateTimeOffset started)
            {
                Completions = 0;
                Failed = false;
                var current = DatabaseSnapshot.Capture(database, now);
                if (snapshot != null && snapshot.Matches(current, 30))
                    return Status("反重力", true, 0, lastStatus, lastTime, now);
                snapshot = null;
                var rows = new List<Summary>();
                bool readable = TaskSqlite.Read(database, "SELECT conversation_id,status,not_fully_idle,killed," +
                    "last_user_input_step_index,last_user_input_time,last_modified_time,step_count,title,preview,raw_summary " +
                    "FROM conversation_summaries " +
                    "WHERE COALESCE(parent_conversation_id,'') = '' ORDER BY " +
                    "CASE WHEN not_fully_idle != 0 OR status IN ('CASCADE_RUN_STATUS_RUNNING','CASCADE_RUN_STATUS_BUSY') " +
                    "THEN 0 ELSE 1 END, last_modified_time DESC LIMIT 96", row =>
                    {
                        string id = TaskSqlite.Text(row, 0);
                        if (string.IsNullOrEmpty(id)) return;
                        string phase = TaskSqlite.Text(row, 1);
                        bool killedOrCanceling = TaskSqlite.Number(row, 3) != 0 || phase == StatusPrefix + "CANCELING";
                        DateTimeOffset input, modified;
                        bool hasInput = ReadTime(TaskSqlite.Text(row, 5), out input) && input.Year > 1;
                        ReadTime(TaskSqlite.Text(row, 6), out modified);
                        // On turn 1 (user prompt at step 0), last_user_input_step_index can be -1 before indexing and 0 after.
                        long inputStep = hasInput ? Math.Max(0L, TaskSqlite.Number(row, 4)) : -1L;

                        string waitingSteps;
                        bool interrupted;
                        ulong terminationReason;
                        ParseSummaryProto(TaskSqlite.Blob(row, 10), out waitingSteps, out interrupted, out terminationReason);

                        bool recent = modified >= now.AddHours(-24);
                        bool isWaiting = !killedOrCanceling && recent && waitingSteps != null;
                        bool idle = !isWaiting && phase == StatusPrefix + "IDLE" && TaskSqlite.Number(row, 2) == 0;
                        bool active = recent && (isWaiting || phase == StatusPrefix + "RUNNING" ||
                            phase == StatusPrefix + "BUSY" || phase == StatusPrefix + "CANCELING" || TaskSqlite.Number(row, 2) != 0);

                        var summary = new Summary(id, active, idle, killedOrCanceling, inputStep, input, modified,
                            TaskSqlite.Number(row, 7));
                        string title = TaskSqlite.Text(row, 8);
                        if (string.IsNullOrWhiteSpace(title)) title = TaskSqlite.Text(row, 9);
                        summary.Title = title;
                        summary.WaitingSteps = isWaiting ? waitingSteps : null;
                        summary.Interrupted = interrupted;
                        summary.TerminationReason = terminationReason;
                        rows.Add(summary);
                    });
                if (!readable)
                {
                    Waiting = new AiTaskWaiting[0];
                    return Status("反重力", false, 0, null, default(DateTimeOffset), now);
                }

                int activeCount = 0;
                var waiting = new List<AiTaskWaiting>();
                foreach (var row in rows)
                {
                    Summary old;
                    previous.TryGetValue(row.Id, out old);
                    bool same = old != null && old.InputStep == row.InputStep && old.InputTime == row.InputTime;
                    if (row.Active) activeCount++;
                    if (row.WaitingSteps != null)
                        waiting.Add(new AiTaskWaiting(row.Id + ":" + row.WaitingSteps,
                            "反重力等待确认 · " + (string.IsNullOrWhiteSpace(row.Title) ? "当前对话" : row.Title.Trim())));
                    row.Reported = same && old.Reported;
                    row.Canceled |= same && old.Canceled;

                    bool completedTurn = row.Idle && row.InputStep >= 0 && row.StepCount > row.InputStep + 1 &&
                        row.Modified >= row.InputTime;
                    // A short turn may begin and finish between reads. Wait for a stable idle summary with an agent step.
                    row.Pending = completedTurn && row.InputTime >= started;

                    string outcome = TurnOutcome(row);
                    if (completedTurn && !row.Pending && row.InputTime < started && row.Modified >= lastTime)
                    {
                        lastTime = row.Modified;
                        lastStatus = outcome;
                    }

                    bool ended = row.Idle && same && (old.Active || (row.Pending && old.Pending && row.StepCount == old.StepCount));
                    if (ended && !row.Reported)
                    {
                        row.Reported = true;
                        if (row.Modified >= lastTime)
                        {
                            lastTime = row.Modified;
                            lastStatus = outcome;
                        }
                        if (outcome == "结束") Completions++;
                        else if (outcome == "失败") Failed = true;
                    }
                    previous[row.Id] = row;
                }
                var seen = new HashSet<string>(rows.Select(row => row.Id), StringComparer.Ordinal);
                foreach (var id in previous.Keys.Where(id => !seen.Contains(id)).ToArray()) previous.Remove(id);
                Waiting = waiting.ToArray();
                // A newly discovered short turn needs a second stable reading
                // even if no more bytes are appended to the SQLite database.
                if (activeCount == 0 && rows.All(row => row.Idle && (!row.Pending || row.Reported)))
                    snapshot = current;
                return Status("反重力", rows.Count == 0 || rows.Any(row => row.Idle || row.Active), activeCount, lastStatus,
                    lastTime, now, waiting.Count);
            }

            private static string TurnOutcome(Summary row)
            {
                if (row.Canceled || row.Interrupted || row.TerminationReason == TerminationUserCanceled)
                    return "取消";
                if (row.TerminationReason == TerminationError)
                    return "失败";
                return "结束";
            }

            internal static bool ParseSummaryProto(byte[] message, out string waitingSteps, out bool interrupted,
                out ulong terminationReason)
            {
                waitingSteps = null;
                interrupted = false;
                terminationReason = 0;
                if (message == null) return false;
                StringBuilder found = null;
                int i = 0;
                while (i < message.Length)
                {
                    ulong key;
                    if (!Varint(message, ref i, out key)) { return false; }
                    int wire = (int)(key & 7);
                    ulong number = key >> 3;
                    if (wire == 0)
                    {
                        ulong val;
                        if (!Varint(message, ref i, out val)) return false;
                        if (number == InterruptedField) interrupted = val != 0;
                        else if (number == TerminationReasonField) terminationReason = val;
                        continue;
                    }
                    ulong size;
                    switch (wire)
                    {
                        case 1: size = 8; break;
                        case 2: if (!Varint(message, ref i, out size)) return false; break;
                        case 5: size = 4; break;
                        default: return false;
                    }
                    if (size > (ulong)(message.Length - i)) return false;
                    if (wire == 2 && number == WaitingStepsField)
                    {
                        if (found == null) found = new StringBuilder();
                        found.Append(WaitingStepId(message, i, (int)size)).Append(';');
                    }
                    i += (int)size;
                }
                if (found != null) waitingSteps = found.ToString();
                return true;
            }

            private static string WaitingStepId(byte[] message, int start, int length)
            {
                int i = start, end = start + length;
                bool hasIndex = false, sawStep = false, valid = true;
                ulong stepIndex = 0;
                while (i < end)
                {
                    ulong key;
                    if (!Varint(message, end, ref i, out key)) { valid = false; break; }
                    int wire = (int)(key & 7);
                    ulong number = key >> 3;
                    if (wire == 0)
                    {
                        ulong val;
                        if (!Varint(message, end, ref i, out val)) { valid = false; break; }
                        if (number == 2) { stepIndex = val; hasIndex = true; }
                        continue;
                    }
                    ulong size;
                    switch (wire)
                    {
                        case 1: size = 8; break;
                        case 2: if (!Varint(message, end, ref i, out size)) { valid = false; size = 0; } break;
                        case 5: size = 4; break;
                        default: valid = false; size = 0; break;
                    }
                    if (!valid || size > (ulong)(end - i)) { valid = false; break; }
                    if (wire == 2 && number == 1) sawStep = true;
                    i += (int)size;
                }
                if (valid && hasIndex) return stepIndex.ToString(CultureInfo.InvariantCulture);
                if (valid && sawStep) return "0";
                var hex = new StringBuilder(length * 2 + 2);
                hex.Append("b:");
                for (int b = start; b < end; b++) hex.Append(message[b].ToString("x2", CultureInfo.InvariantCulture));
                return hex.ToString();
            }

            private static bool Varint(byte[] data, ref int index, out ulong value)
            {
                return Varint(data, data.Length, ref index, out value);
            }

            private static bool Varint(byte[] data, int limit, ref int index, out ulong value)
            {
                value = 0;
                for (int shift = 0; shift < 64 && index < limit; shift += 7)
                {
                    byte b = data[index++];
                    value |= (ulong)(b & 0x7f) << shift;
                    if (b < 0x80) return true;
                }
                return false;
            }

            private sealed class Summary
            {
                internal readonly string Id;
                internal readonly long InputStep, StepCount;
                internal readonly DateTimeOffset InputTime, Modified;
                internal readonly bool Idle;
                internal bool Active, Canceled, Interrupted, Pending, Reported;
                internal ulong TerminationReason;
                internal string Title, WaitingSteps;

                internal Summary(string id, bool active, bool idle, bool canceled, long inputStep,
                    DateTimeOffset input, DateTimeOffset modified, long stepCount)
                {
                    Id = id; Active = active; Idle = idle; Canceled = canceled; InputStep = inputStep;
                    InputTime = input; Modified = modified; StepCount = stepCount;
                }
            }
        }
    }

    internal static class TaskSqlite
    {
        private const int OpenReadOnly = 1, Row = 100, Done = 101;

        internal static bool Read(string database, string query, Action<IntPtr> onRow)
        {
            if (!File.Exists(database)) return false;
            IntPtr db = IntPtr.Zero, statement = IntPtr.Zero;
            try
            {
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(database + "\0"), out db, OpenReadOnly, IntPtr.Zero) != 0)
                    return false;
                sqlite3_busy_timeout(db, 50);
                if (sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(query + "\0"), -1, out statement, IntPtr.Zero) != 0)
                    return false;
                int result;
                while ((result = sqlite3_step(statement)) == Row) onRow(statement);
                return result == Done;
            }
            catch (DllNotFoundException) { return false; }
            finally
            {
                if (statement != IntPtr.Zero) sqlite3_finalize(statement);
                if (db != IntPtr.Zero) sqlite3_close(db);
            }
        }

        internal static string Text(IntPtr row, int column) { return Marshal.PtrToStringUni(sqlite3_column_text16(row, column)); }
        internal static long Number(IntPtr row, int column) { return sqlite3_column_int64(row, column); }

        internal static byte[] Blob(IntPtr row, int column)
        {
            IntPtr data = sqlite3_column_blob(row, column);
            int size = sqlite3_column_bytes(row, column);
            if (data == IntPtr.Zero || size <= 0) return null;
            var bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, size);
            return bytes;
        }

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_blob(IntPtr row, int column);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(IntPtr row, int column);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr statement, IntPtr tail);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text16(IntPtr row, int column);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern long sqlite3_column_int64(IntPtr row, int column);
    }
}
