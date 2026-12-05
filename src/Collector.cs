using System;
using System.Collections.Generic;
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

        public Collector(Config config, RuleSet rules)
        {
            _config = config;
            _rules = rules;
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
        }

        private void Loop()
        {
            while (_running)
            {
                long started = NowMs;
                List<ProcNode> nodes = null;
                string scanError = null;
                try { nodes = Scanner.Scan(); }
                catch (Exception ex) { scanError = ex.Message; }

                QueueReadResult queue = QueueSource.Read(_config.ReportsDirectory);
                Snapshot previous;
                lock (_gate) { previous = _latest; }
                Snapshot snapshot = Compose(nodes, scanError, _rules, queue, started, previous);
                snapshot.Seq = Interlocked.Increment(ref _seq);
                lock (_gate) { _latest = snapshot; }

                int wait = _rules.ScanIntervalMs - (int)(NowMs - started);
                if (wait < 600) wait = 600;
                int step = 0;
                while (_running && step < wait)
                {
                    int slice = Math.Min(200, wait - step);
                    Thread.Sleep(slice);
                    step += slice;
                }
            }
        }

        /// <summary>
        /// Pure composition step, also used by the self-test with synthetic process
        /// trees. A scan error keeps the last known rows but marks the sample bad.
        /// </summary>
        internal static Snapshot Compose(IList<ProcNode> nodes, string scanError, RuleSet rules,
                                         QueueReadResult queue, long nowMs, Snapshot previous)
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
            foreach (TaskRow row in rows)
            {
                if (row.StatusKey == "running") snapshot.Running++;
                else if (row.StatusKey == "queued") snapshot.Queued++;
            }
            return snapshot;
        }

        private static TaskRow AutoRow(SessionInfo session)
        {
            TaskRow row = new TaskRow();
            row.Key = session.Key;
            row.Tool = session.Tool;
            row.Version = session.Version;
            row.Project = session.Project;
            row.Source = "auto";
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
                rows.Add(extra);
            }
        }

        private static int StatusRank(string key)
        {
            switch (key)
            {
                case "running": return 0;
                case "queued": return 1;
                case "post": return 2;
                case "blocked": return 3;
                case "failed": return 4;
                case "done": return 5;
                case "cancelled": return 6;
                default: return 7;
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
