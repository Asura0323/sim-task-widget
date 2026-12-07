using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SimTaskWidget
{
    /// <summary>
    /// Background read-only collector: process scan + optional task reports,
    /// composed into one immutable snapshot for the widget.
    /// </summary>
    internal sealed class Collector
    {
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private readonly Config _config;
        private readonly RuleSet _rules;
        private readonly object _gate = new object();
        private readonly object _startGate = new object();
        private Snapshot _latest;
        private Thread _thread;
        private volatile bool _running;
        private int _seq;
        private long _prevIdle;
        private long _prevTotal;
        private long _cmdBlockedUntil;
        private readonly Dictionary<int, CmdCache> _cmdCache = new Dictionary<int, CmdCache>();
        private readonly ComsolCpuTracker _comsolCpu = new ComsolCpuTracker();
        private readonly Dictionary<int, long> _lastGuiActive = new Dictionary<int, long>();
        private readonly Dictionary<string, long> _savedGuiActive;
        private long _lastActivitySave;

        private sealed class CmdCache
        {
            public long Born;
            public string CommandLine;
            public string Path;
            public bool Queried;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        private int CpuPercent()
        {
            long idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) return 0;
            long total = kernel + user;
            int percent = 0;
            if (_prevTotal > 0 && total > _prevTotal)
            {
                double used = 1.0 - (double)(idle - _prevIdle) / (total - _prevTotal);
                if (used < 0) used = 0;
                if (used > 1) used = 1;
                percent = (int)Math.Round(used * 100);
            }
            _prevIdle = idle;
            _prevTotal = total;
            return percent;
        }

        public Collector(Config config, RuleSet rules)
        {
            _config = config;
            _rules = rules;
            _savedGuiActive = GuiActivityStore.Load();
        }

        /// <summary>
        /// Toolhelp gives the tree cheaply. WMI is only used for command lines of
        /// candidate solver/GUI processes, and results are cached per PID+birth so
        /// a steady state does no WMI work at all.
        /// </summary>
        private void EnrichCommands(List<ProcNode> nodes)
        {
            if (nodes == null || nodes.Count == 0) return;
            List<ProcNode> candidates = Scanner.SelectCandidates(nodes, _rules);
            if (candidates.Count == 0) return;

            // A large MPI job can have hundreds of identically named workers; the
            // selector already keeps one per (parent, name). Query everything that
            // survives, so a second GUI or a concurrent same-name run still gets
            // its own command line.
            List<ProcNode> query = new List<ProcNode>();
            foreach (ProcNode node in candidates)
                if (node.CommandLine == null) query.Add(node);

            long now = NowMs;
            List<ProcNode> missing = new List<ProcNode>();
            foreach (ProcNode node in query)
            {
                CmdCache cached;
                if (_cmdCache.TryGetValue(node.Id, out cached) && cached.Born == node.BornMs)
                {
                    if (cached.Queried)
                    {
                        node.CommandLine = cached.CommandLine;
                        if (!String.IsNullOrEmpty(cached.Path)) node.Path = cached.Path;
                    }
                    continue;
                }
                missing.Add(node);
            }

            if (missing.Count > 0 && now >= _cmdBlockedUntil)
            {
                try
                {
                    for (int offset = 0; offset < missing.Count; offset += 40)
                    {
                        int count = Math.Min(40, missing.Count - offset);
                        List<ProcNode> chunk = missing.GetRange(offset, count);
                        Scanner.QueryCommandLines(chunk);
                        foreach (ProcNode node in chunk)
                        {
                            CmdCache cache = new CmdCache();
                            cache.Born = node.BornMs;
                            cache.CommandLine = node.CommandLine;
                            cache.Path = node.Path;
                            cache.Queried = true;
                            _cmdCache[node.Id] = cache;
                        }
                    }
                }
                catch (Exception)
                {
                    // WMI unavailable: keep the tree, retry in a minute.
                    _cmdBlockedUntil = now + 60000;
                }
            }
            if (_cmdCache.Count > 512) _cmdCache.Clear();
        }

        public static long NowMs
        {
            get { return (long)(DateTime.UtcNow - Epoch).TotalMilliseconds; }
        }

        public Snapshot Latest
        {
            get { lock (_gate) { return _latest; } }
        }

        public void Start()
        {
            lock (_startGate)
            {
                if (_running) return;
                _running = true;
                _thread = new Thread(Loop);
                _thread.IsBackground = true;
                _thread.Name = "sim-task-sampler";
                _thread.Start();
            }
        }

        public void Stop()
        {
            lock (_startGate)
            {
                _running = false;
                Thread thread = _thread;
                _thread = null;
                if (thread != null) thread.Join(2000);
            }
            Snapshot latest;
            lock (_gate) { latest = _latest; }
            GuiActivityStore.Save(latest);
        }

        private void Loop()
        {
            while (_running)
            {
                try
                {
                    long started = NowMs;
                    List<ProcNode> nodes = null;
                    string scanError = null;
                    try
                    {
                        nodes = Scanner.Scan();
                        EnrichCommands(nodes);
                    }
                    catch (Exception ex) { scanError = ex.Message; }

                    QueueReadResult queue = QueueSource.Read(_config.ReportsDirectory);
                    Snapshot previous;
                    lock (_gate) { previous = _latest; }
                    List<ComsolCpuHit> cpuHits = UpdateComsolCpu(nodes, started);
                    Snapshot snapshot = Compose(nodes, scanError, _rules, queue, started, previous, cpuHits, _lastGuiActive, _savedGuiActive);
                    snapshot.Seq = Interlocked.Increment(ref _seq);
                    lock (_gate) { _latest = snapshot; }
                    if (started - _lastActivitySave >= 30000)
                    {
                        GuiActivityStore.Save(snapshot);
                        _lastActivitySave = started;
                    }

                    int interval = _rules.ScanIntervalMs;
                    if (snapshot.Rows.Count == 0) interval = _rules.IdleIntervalMs;
                    else if (CpuPercent() >= _rules.HighLoadCpuPercent) interval = _rules.HighLoadIntervalMs;

                    int wait = interval - (int)(NowMs - started);
                    if (wait < 600) wait = 600;
                    int step = 0;
                    while (_running && step < wait)
                    {
                        int slice = Math.Min(200, wait - step);
                        Thread.Sleep(slice);
                        step += slice;
                    }
                }
                catch (Exception ex)
                {
                    // A bug in one sample must not kill the collector thread.
                    try
                    {
                        Snapshot previous;
                        lock (_gate) { previous = _latest; }
                        Snapshot bad = Compose(null, "采集循环异常：" + ex.Message, _rules, null, NowMs, previous);
                        bad.Seq = Interlocked.Increment(ref _seq);
                        lock (_gate) { _latest = bad; }
                    }
                    catch (Exception) { }
                    if (_running) Thread.Sleep(2000);
                }
            }
        }

        /// <summary>
        /// Pure composition step, also used by the self-test with synthetic process
        /// trees. A scan error keeps the last known rows but marks the sample bad.
        /// </summary>
        internal static Snapshot Compose(IList<ProcNode> nodes, string scanError, RuleSet rules,
                                         QueueReadResult queue, long nowMs, Snapshot previous,
                                         IList<ComsolCpuHit> comsolCpuHits = null,
                                         IDictionary<int, long> guiActivity = null,
                                         IDictionary<string, long> savedGuiActivity = null)
        {
            Snapshot snapshot = new Snapshot();
            snapshot.AtMs = nowMs;
            snapshot.RulesSource = rules.Source;
            snapshot.QueueError = queue == null ? null : queue.Error;

            List<TaskRow> rows = new List<TaskRow>();
            List<SessionInfo> sessions = new List<SessionInfo>();

            if (nodes != null)
            {
                GroupResult groups = Grouping.Build(nodes, rules, nowMs);
                sessions = groups.Sessions;
                snapshot.IdleGuis = groups.IdleGuis;
                foreach (SessionInfo session in sessions)
                    rows.Add(AutoRow(session));
                if (queue != null) MergeReports(rows, sessions, queue.Reports, rules, nowMs);
                AddComsolLogs(rows, sessions, snapshot.IdleGuis, nodes, rules, nowMs);
                AddComsolCpuRows(rows, sessions, snapshot.IdleGuis, comsolCpuHits, rules, nowMs);
                ApplyIdleProjects(snapshot, nodes, rules);
                ApplyGuiActivity(snapshot, sessions, rows, guiActivity, savedGuiActivity, nowMs);
                snapshot.Ok = true;
                snapshot.LastOkAtMs = nowMs;
            }
            else
            {
                snapshot.Ok = false;
                snapshot.Error = scanError;
                if (previous != null)
                {
                    rows.AddRange(previous.Rows);
                    snapshot.IdleGuis = previous.IdleGuis;
                    snapshot.LastOkAtMs = previous.LastOkAtMs;
                }
            }

            SortRows(rows);
            snapshot.Rows = rows;
            snapshot.Running = 0;
            snapshot.Queued = 0;
            snapshot.Cpu = 0;
            foreach (TaskRow row in rows)
            {
                if (row.StatusKey == "running") snapshot.Running++;
                else if (row.StatusKey == "queued") snapshot.Queued++;
                else if (row.StatusKey == "cpu") snapshot.Cpu++;
            }
            return snapshot;
        }

        private List<ComsolCpuHit> UpdateComsolCpu(IList<ProcNode> nodes, long nowMs)
        {
            if (nodes == null) return null;
            ToolRule comsol = null;
            foreach (ToolRule tool in _rules.Tools)
                if (tool.Id == "comsol") { comsol = tool; break; }
            if (comsol == null) return null;
            return _comsolCpu.Update(nodes, comsol, _rules, nowMs);
        }

        private static void AddComsolCpuRows(List<TaskRow> rows, List<SessionInfo> sessions, List<GuiInfo> idle,
                                              IList<ComsolCpuHit> hits, RuleSet rules, long nowMs)
        {
            if (hits == null || hits.Count == 0) return;
            ToolRule comsol = null;
            foreach (ToolRule tool in rules.Tools)
                if (tool.Id == "comsol") { comsol = tool; break; }
            if (comsol == null) return;

            foreach (ComsolCpuHit hit in hits)
            {
                int pid = hit.Node.Id;
                bool duplicate = false;
                foreach (SessionInfo session in sessions)
                    if (session.Born.ContainsKey(pid)) { duplicate = true; break; }
                if (duplicate) continue;
                foreach (TaskRow existing in rows)
                    if (existing.Pids.Contains(pid)) { duplicate = true; break; }
                if (duplicate) continue;

                string project = ComsolCpuTracker.ProjectName(comsol, hit.Node);
                TaskRow row = new TaskRow();
                row.Key = "comsol-cpu:" + pid;
                row.Tool = comsol.Label;
                row.Version = Grouping.ResolveVersion(comsol, new ProcNode[] { hit.Node });
                row.Project = project ?? "";
                row.Title = String.IsNullOrEmpty(project) ? "COMSOL 求解" : project;
                row.Status = "计算中";
                row.StatusKey = "cpu";
                row.StartedMs = hit.SinceMs > 0 ? hit.SinceMs : nowMs;
                row.LastSeenMs = nowMs;
                row.GroupText = "CPU 计算 · PID " + pid;
                row.Source = "cpu";
                row.GuiPid = pid;
                row.Pids.Add(pid);
                rows.Add(row);
                for (int i = idle.Count - 1; i >= 0; i--)
                    if (idle[i].Pid == pid) idle.RemoveAt(i);
            }
        }

        private static void ApplyIdleProjects(Snapshot snapshot, IList<ProcNode> nodes, RuleSet rules)
        {
            if (snapshot == null || nodes == null) return;
            foreach (GuiInfo gui in snapshot.IdleGuis)
            {
                if (!String.IsNullOrEmpty(gui.Project)) continue;
                ToolRule tool = null;
                foreach (ToolRule candidate in rules.Tools)
                    if (candidate.Id == gui.ToolId) { tool = candidate; break; }
                if (tool == null) continue;
                ProcNode node = null;
                foreach (ProcNode candidate in nodes)
                    if (candidate.Id == gui.Pid) { node = candidate; break; }
                if (node == null) continue;
                gui.Project = Grouping.ProjectName(tool, node) ?? Grouping.WindowProject(tool, node);
            }
        }

        private static void ApplyGuiActivity(Snapshot snapshot, List<SessionInfo> sessions,
                                             List<TaskRow> rows, IDictionary<int, long> activity,
                                             IDictionary<string, long> saved, long nowMs)
        {
            if (activity == null) return;
            foreach (SessionInfo session in sessions)
                if (session.GuiPid != 0) activity[session.GuiPid] = nowMs;
            foreach (TaskRow row in rows)
            {
                if (row.Pids.Count == 0) continue;
                if (row.Source == "cpu" || row.Source == "log") activity[row.Pids[0]] = nowMs;
            }
            foreach (GuiInfo gui in snapshot.IdleGuis)
            {
                long last = 0;
                if (activity.TryGetValue(gui.Pid, out last) && last > 0 && last <= nowMs && last >= gui.StartedMs)
                    gui.IdleSinceMs = last;
                else if (saved != null &&
                         saved.TryGetValue(GuiActivityStore.Key(gui.Pid, gui.StartedMs), out last) &&
                         last > 0 && last <= nowMs && last >= gui.StartedMs)
                    gui.IdleSinceMs = last;
                else
                    gui.IdleSinceMs = gui.StartedMs;
            }
        }

        private static void AddComsolLogs(List<TaskRow> rows, List<SessionInfo> sessions, List<GuiInfo> idle,
                                          IList<ProcNode> nodes, RuleSet rules, long nowMs)
        {
            ToolRule comsol = null;
            foreach (ToolRule tool in rules.Tools)
                if (tool.Id == "comsol") { comsol = tool; break; }
            if (comsol == null) return;

            List<TaskRow> logRows = ComsolLogs.Scan(ComsolLogs.DefaultRoot, comsol, nodes, nowMs, rules.StaleAfterMs);
            foreach (TaskRow row in logRows)
            {
                if (row.Pids.Count == 0) continue;
                int pid = row.Pids[0];
                bool duplicate = false;
                foreach (SessionInfo session in sessions)
                    if (session.Born.ContainsKey(pid)) { duplicate = true; break; }
                if (duplicate) continue;
                foreach (TaskRow existing in rows)
                    if (existing.Pids.Contains(pid)) { duplicate = true; break; }
                if (duplicate) continue;

                ProcNode logNode = null;
                foreach (ProcNode candidate in nodes)
                    if (candidate.Id == pid) { logNode = candidate; break; }
                if (logNode == null) continue;
                bool isComsol = comsol.IsGui(logNode.Name) || comsol.IsWorker(logNode.Name) ||
                                (!String.IsNullOrEmpty(logNode.Path) &&
                                 logNode.Path.IndexOf("comsol", StringComparison.OrdinalIgnoreCase) >= 0);
                if (!isComsol) continue;

                rows.Add(row);
                for (int i = idle.Count - 1; i >= 0; i--)
                    if (idle[i].Pid == pid) idle.RemoveAt(i);
            }
        }

        private static TaskRow AutoRow(SessionInfo session)
        {
            TaskRow row = new TaskRow();
            row.Key = session.Key;
            row.Tool = session.Tool;
            row.Version = session.Version;
            row.Project = session.Project;
            row.Source = "auto";
            row.GuiPid = session.GuiPid;
            row.Status = "求解中";
            row.StatusKey = "running";
            row.StartedMs = session.StartedMs;
            row.LastSeenMs = session.LastSeenMs;
            row.Pids.AddRange(session.Workers);
            int groupPid = session.LeaderPid != 0 ? session.LeaderPid : session.EnginePid;
            row.GroupText = "组 PID " + groupPid + (session.Workers.Count > 1 ? " · " + session.Workers.Count + " 进程" : "");
            row.Title = String.IsNullOrEmpty(session.Project) ? "求解组 " + groupPid : session.Project;
            return row;
        }

        private static void MergeReports(List<TaskRow> rows, List<SessionInfo> sessions,
                                         List<Report> reports, RuleSet rules, long nowMs)
        {
            Dictionary<string, TaskRow> byKey = new Dictionary<string, TaskRow>(StringComparer.Ordinal);
            foreach (TaskRow row in rows) byKey[row.Key] = row;
            Dictionary<string, SessionInfo> sessionByKey = new Dictionary<string, SessionInfo>(StringComparer.Ordinal);
            foreach (SessionInfo session in sessions) sessionByKey[session.Key] = session;

            long staleMs = (long)rules.ReportStaleMinutes * 60000L;
            long keepMs = (long)rules.FinishedKeepMinutes * 60000L;

            foreach (Report report in reports)
            {
                long updatedMs = (long)(report.Updated.UtcDateTime - Epoch).TotalMilliseconds;
                bool finished = report.Status == "done" || report.Status == "failed" || report.Status == "cancelled";
                if (finished && keepMs > 0 && nowMs - updatedMs > keepMs) continue;

                SessionInfo matched = null;
                if (report.RunPid > 0)
                {
                    foreach (SessionInfo session in sessions)
                    {
                        long born;
                        if (!session.Born.TryGetValue(report.RunPid, out born)) continue;
                        if (report.RunBornMs > 0 && born != report.RunBornMs) continue;
                        matched = session;
                        break;
                    }
                }

                if (matched != null)
                {
                    TaskRow row;
                    if (byKey.TryGetValue(matched.Key, out row))
                    {
                        row.Title = String.IsNullOrEmpty(report.Title) ? row.Title : report.Title;
                        row.Source = "both";
                        row.StatusKey = QueueSource.StatusKey(report.Status);
                        row.Status = QueueSource.StatusText(report.Status);
                        if (report.Status == "queued") { row.StatusKey = "running"; row.Status = "求解中"; }
                        row.UpdatedMs = updatedMs;
                        row.Completed = report.Completed;
                        row.Total = report.Total;
                        row.Unit = report.Unit;
                        row.Detail = report.Content;
                        if (String.IsNullOrEmpty(row.Project) && !String.IsNullOrEmpty(report.Project))
                            row.Project = report.Project;
                        row.Stale = (row.StatusKey == "running" || row.StatusKey == "post") && nowMs - updatedMs > staleMs;
                    }
                    continue;
                }

                TaskRow extra = new TaskRow();
                extra.Key = "run:" + report.Id;
                extra.Tool = String.IsNullOrEmpty(report.Tool) ? "任务" : report.Tool;
                extra.Version = "";
                extra.Project = report.Project;
                extra.Title = report.Title;
                extra.Status = QueueSource.StatusText(report.Status);
                extra.StatusKey = QueueSource.StatusKey(report.Status);
                extra.UpdatedMs = updatedMs;
                extra.Completed = report.Completed;
                extra.Total = report.Total;
                extra.Unit = report.Unit;
                extra.Detail = report.Content;
                extra.Source = "report";
                extra.Stale = (extra.StatusKey == "running" || extra.StatusKey == "post") && nowMs - updatedMs > staleMs;
                if (extra.Stale) { extra.StatusKey = "stale"; extra.Status = "回报过期"; }
                rows.Add(extra);
            }
        }

        private static int StatusRank(string key)
        {
            switch (key)
            {
                case "running": return 0;
                case "queued": return 1;
                case "cpu": return 2;
                case "post": return 3;
                case "stale": return 4;
                case "blocked": return 5;
                case "failed": return 6;
                case "done": return 7;
                case "cancelled": return 8;
                default: return 9;
            }
        }

        private static void SortRows(List<TaskRow> rows)
        {
            rows.Sort(delegate(TaskRow a, TaskRow b)
            {
                int rank = StatusRank(a.StatusKey).CompareTo(StatusRank(b.StatusKey));
                if (rank != 0) return rank;
                long at = a.StartedMs > 0 ? a.StartedMs : a.UpdatedMs;
                long bt = b.StartedMs > 0 ? b.StartedMs : b.UpdatedMs;
                return bt.CompareTo(at);
            });
        }
    }
}
