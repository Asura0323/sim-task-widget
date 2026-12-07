using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace SimTaskWidget
{
    internal sealed class GroupResult
    {
        public List<SessionInfo> Sessions = new List<SessionInfo>();
        public List<GuiInfo> IdleGuis = new List<GuiInfo>();
    }

    /// <summary>
    /// Turns a flat process snapshot into solver runs. A run is identified by the
    /// nearest MPI launcher (or the worker itself for serial solves) plus its
    /// creation time, so concurrent runs and PID reuse stay distinct.
    /// </summary>
    internal static class Grouping
    {
        private static readonly Dictionary<string, string> FileVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly object FileVersionsLock = new object();

        public static GroupResult Build(IList<ProcNode> nodes, RuleSet rules, long nowMs)
        {
            GroupResult result = new GroupResult();
            Dictionary<int, ProcNode> index = new Dictionary<int, ProcNode>();
            foreach (ProcNode n in nodes) index[n.Id] = n;

            foreach (ToolRule tool in rules.Tools)
            {
                List<ProcNode> workers = new List<ProcNode>();
                List<ProcNode> guis = new List<ProcNode>();
                foreach (ProcNode n in nodes)
                {
                    if (tool.IsWorkerProcess(n)) workers.Add(n);
                    else if (tool.IsGui(n.Name)) guis.Add(n);
                }

                Dictionary<string, SessionInfo> groups = new Dictionary<string, SessionInfo>(StringComparer.Ordinal);

                foreach (ProcNode worker in workers)
                {
                    ProcNode leader = worker;
                    ProcNode engine = null;
                    ProcNode gui = null;
                    ProcNode current = worker;
                    HashSet<int> seen = new HashSet<int>();
                    while (current.Parent != 0 && index.TryGetValue(current.Parent, out current) && seen.Add(current.Id))
                    {
                        // A parent created after its child proves PID reuse: stop climbing.
                        if (current.BornMs > 0 && worker.BornMs > 0 && current.BornMs > worker.BornMs) break;
                        if (tool.IsGui(current.Name)) { gui = current; break; }
                        if (engine == null && Contains(tool.Engines, current.Name)) engine = current;
                        if (leader == worker && Contains(tool.Launchers, current.Name)) leader = current;
                    }

                    string key = leader.Id + "/" + leader.BornMs;
                    SessionInfo session;
                    if (!groups.TryGetValue(key, out session))
                    {
                        session = new SessionInfo();
                        session.Key = tool.Id + ":" + key;
                        session.ToolId = tool.Id;
                        session.Tool = tool.Label;
                        session.LeaderPid = leader.Id;
                        session.StartedMs = leader.BornMs > 0 ? leader.BornMs : worker.BornMs;
                        session.LastSeenMs = nowMs;
                        session.Born[leader.Id] = leader.BornMs;
                        groups.Add(key, session);
                    }
                    session.Workers.Add(worker.Id);
                    session.Born[worker.Id] = worker.BornMs;
                    if (engine != null)
                    {
                        if (session.EnginePid == 0) session.EnginePid = engine.Id;
                        session.Born[engine.Id] = engine.BornMs;
                    }
                    if (gui != null)
                    {
                        if (session.GuiPid == 0) session.GuiPid = gui.Id;
                        session.Born[gui.Id] = gui.BornMs;
                    }
                    string project = ProjectName(tool, worker) ?? ProjectName(tool, leader) ??
                                     ProjectName(tool, engine) ?? ProjectName(tool, gui);
                    if (!String.IsNullOrEmpty(project) && session.Project != project)
                        session.Project = session.Project == null ? project : session.Project + "、" + project;
                }

                List<SessionInfo> sessions = new List<SessionInfo>(groups.Values);
                sessions.Sort(delegate(SessionInfo a, SessionInfo b) { return a.StartedMs.CompareTo(b.StartedMs); });
                foreach (SessionInfo session in sessions)
                {
                    List<ProcNode> candidates = new List<ProcNode>();
                    AddNode(candidates, index, session.LeaderPid);
                    AddNode(candidates, index, session.EnginePid);
                    AddNode(candidates, index, session.GuiPid);
                    foreach (int pid in session.Workers) AddNode(candidates, index, pid);
                    session.Version = ResolveVersion(tool, candidates);
                }
                result.Sessions.AddRange(sessions);

                // Software opened but not solving: one row per GUI process, so
                // several open windows (and their uptime) stay visible. A GUI that
                // owns an active solve is represented by that task instead.
                HashSet<int> activeGuis = new HashSet<int>();
                foreach (SessionInfo s in sessions)
                    if (s.GuiPid != 0) activeGuis.Add(s.GuiPid);
                foreach (ProcNode gui in guis)
                {
                    if (activeGuis.Contains(gui.Id)) continue;
                    GuiInfo info = new GuiInfo();
                    info.Tool = tool.Label;
                    info.ToolId = tool.Id;
                    info.Version = ResolveVersion(tool, new ProcNode[] { gui });
                    info.Project = ProjectName(tool, gui);
                    info.Pid = gui.Id;
                    info.StartedMs = gui.BornMs;
                    info.IdleSinceMs = info.StartedMs;
                    result.IdleGuis.Add(info);
                }
            }
            result.IdleGuis.Sort(delegate(GuiInfo a, GuiInfo b) { return a.StartedMs.CompareTo(b.StartedMs); });
            return result;
        }

        private static void AddNode(List<ProcNode> list, Dictionary<int, ProcNode> index, int pid)
        {
            if (pid == 0) return;
            ProcNode n;
            if (index.TryGetValue(pid, out n)) list.Add(n);
        }

        private static bool Contains(string[] names, string name)
        {
            for (int i = 0; i < names.Length; i++) if (names[i] == name) return true;
            return false;
        }

        internal static string ProjectName(ToolRule tool, ProcNode node)
        {
            if (node == null || String.IsNullOrEmpty(node.CommandLine)) return null;
            string name = MatchProject(tool.ProjectRe, node.CommandLine);
            if (name == null) name = MatchProject(tool.ProjectAltRe, node.CommandLine);
            return name;
        }

        internal static string WindowProject(ToolRule tool, ProcNode node)
        {
            if (tool == null || node == null || tool.ProjectExtensions == null) return null;
            try
            {
                using (Process process = Process.GetProcessById(node.Id))
                {
                    string title = process.MainWindowTitle;
                    if (String.IsNullOrEmpty(title)) return null;
                    foreach (string ext in tool.ProjectExtensions)
                    {
                        Match match = Regex.Match(title,
                            @"([^\\/:*?""<>|\r\n]+" + Regex.Escape(ext) + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                        if (match.Success) return match.Groups[1].Value.Trim();
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        private static string MatchProject(Regex regex, string commandLine)
        {
            if (regex == null) return null;
            Match m = regex.Match(commandLine);
            if (!m.Success) return null;
            Group g = m.Groups["p"];
            if (!g.Success) return null;
            try { return Path.GetFileName(g.Value); }
            catch (ArgumentException) { return g.Value; }
        }

        internal static string ResolveVersion(ToolRule tool, IList<ProcNode> candidates)
        {
            foreach (VersionRule rule in tool.Versions)
            {
                foreach (ProcNode node in candidates)
                {
                    if (node == null) continue;
                    string text = rule.Source == "file" ? FileVersion(node.Path) : node.Path;
                    if (String.IsNullOrEmpty(text)) continue;
                    Match m = rule.Re.Match(text);
                    if (!m.Success) continue;
                    if (rule.Map != null)
                    {
                        string token = m.Groups.Count > 1 ? m.Groups[1].Value : m.Value;
                        string mapped;
                        if (rule.Map.TryGetValue(token, out mapped)) return mapped;
                        continue; // a mapped rule must not fall through with a guess
                    }
                    if (!String.IsNullOrEmpty(rule.Format)) return Expand(rule.Format, m);
                    return m.Value;
                }
            }
            return "";
        }

        private static string Expand(string format, Match m)
        {
            string text = format;
            for (int i = m.Groups.Count - 1; i >= 1; i--)
                text = text.Replace("{" + i + "}", m.Groups[i].Value);
            text = text.Replace("{0}", m.Value);
            return text.Trim();
        }

        internal static string FileVersion(string path)
        {
            if (String.IsNullOrEmpty(path)) return null;
            lock (FileVersionsLock)
            {
                string cached;
                if (FileVersions.TryGetValue(path, out cached)) return cached;
                string value = null;
                try
                {
                    if (File.Exists(path))
                    {
                        FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                        value = info.FileVersion;
                        if (String.IsNullOrEmpty(value)) value = info.ProductVersion;
                    }
                }
                catch (Exception) { }
                FileVersions[path] = value;
                return value;
            }
        }
    }
}
