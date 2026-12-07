using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SimTaskWidget
{
    /// <summary>
    /// COMSOL Desktop can run an interactive solve inside the same comsol.exe
    /// process, so process names alone cannot tell "solving" from "idle". COMSOL
    /// writes solver logs under %USERPROFILE%\.comsol\v&lt;version&gt;\sessions\;
    /// recent mtime means a solve is in progress, and the log carries progress.
    /// </summary>
    internal static class ComsolLogs
    {
        private static readonly Regex PidSuffix = new Regex(@"_(\d+)\.log$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ProgressLine = new Regex(@"(?i)Current\s+Progress:\s*(\d{1,3})\s*%", RegexOptions.CultureInvariant);
        private static readonly Regex ProjectPath = new Regex(@"[A-Za-z]:\\[^\r\n""]*?\.mph", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string DefaultRoot
        {
            get
            {
                string custom = Environment.GetEnvironmentVariable("SIMTASKWIDGET_COMSOL_LOGS");
                if (!String.IsNullOrEmpty(custom)) return custom;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".comsol");
            }
        }

        public static List<TaskRow> Scan(string root, ToolRule tool, IList<ProcNode> nodes, long nowMs, int staleMs)
        {
            List<TaskRow> rows = new List<TaskRow>();
            if (String.IsNullOrEmpty(root) || !Directory.Exists(root)) return rows;

            long maxAge = Math.Max(30000, staleMs * 2);
            string[] versions;
            try { versions = Directory.GetDirectories(root, "v*"); }
            catch (Exception) { return rows; }

            foreach (string versionDir in versions)
            {
                string sessionsDir = Path.Combine(versionDir, "sessions");
                if (!Directory.Exists(sessionsDir)) continue;
                string[] files;
                try { files = Directory.GetFiles(sessionsDir, "solverlog_*.log"); }
                catch (Exception) { continue; }

                foreach (string file in files)
                {
                    try
                    {
                        FileInfo info = new FileInfo(file);
                        long written = ToMs(info.LastWriteTimeUtc);
                        long age = nowMs - written;
                        if (age < -5000 || age > maxAge) continue;
                        Match pidMatch = PidSuffix.Match(info.Name);
                        if (!pidMatch.Success) continue;
                        int pid = Int32.Parse(pidMatch.Groups[1].Value, CultureInfo.InvariantCulture);

                        string head = ReadStart(file, 8192);
                        string tail = ReadEnd(file, 8192);
                        string project = ProjectName(head) ?? ProjectName(tail);
                        int percent = Progress(tail);

                        ProcNode node = null;
                        if (nodes != null)
                            foreach (ProcNode candidate in nodes)
                                if (candidate.Id == pid) { node = candidate; break; }

                        TaskRow row = new TaskRow();
                        row.Key = "comsol-log:" + pid;
                        row.Tool = tool.Label;
                        row.Version = node == null ? "" : Grouping.ResolveVersion(tool, new ProcNode[] { node });
                        row.Project = project ?? "";
                        row.Title = String.IsNullOrEmpty(project) ? "COMSOL 求解" : project;
                        row.Status = "求解中";
                        row.StatusKey = "running";
                        long created = ToMs(info.CreationTimeUtc);
                        row.StartedMs = created > 0 && created <= nowMs ? created : nowMs - Math.Max(0, age);
                        row.LastSeenMs = written;
                        row.GroupText = "求解日志 PID " + pid;
                        row.Percent = percent;
                        row.Source = "log";
                        row.GuiPid = pid;
                        row.Pids.Add(pid);
                        rows.Add(row);
                    }
                    catch (Exception) { }
                }
            }
            return rows;
        }

        private static string ProjectName(string text)
        {
            if (String.IsNullOrEmpty(text)) return null;
            Match match = ProjectPath.Match(text);
            if (!match.Success) return null;
            try { return Path.GetFileName(match.Value); }
            catch (ArgumentException) { return match.Value; }
        }

        private static int Progress(string text)
        {
            if (String.IsNullOrEmpty(text)) return -1;
            MatchCollection matches = ProgressLine.Matches(text);
            if (matches.Count == 0) return -1;
            int value;
            if (!Int32.TryParse(matches[matches.Count - 1].Groups[1].Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out value)) return -1;
            if (value < 0) return 0;
            if (value > 100) return 100;
            return value;
        }

        private static long ToMs(DateTime utc)
        {
            return (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        private static string ReadStart(string file, int maxBytes)
        {
            try
            {
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int size = (int)Math.Min(maxBytes, stream.Length);
                    byte[] buffer = new byte[size];
                    int read = stream.Read(buffer, 0, size);
                    return Encoding.UTF8.GetString(buffer, 0, read);
                }
            }
            catch (Exception) { return null; }
        }

        private static string ReadEnd(string file, int maxBytes)
        {
            try
            {
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int size = (int)Math.Min(maxBytes, stream.Length);
                    if (size <= 0) return "";
                    stream.Seek(-size, SeekOrigin.End);
                    byte[] buffer = new byte[size];
                    int read = stream.Read(buffer, 0, size);
                    return Encoding.UTF8.GetString(buffer, 0, read);
                }
            }
            catch (Exception) { return null; }
        }
    }
}
