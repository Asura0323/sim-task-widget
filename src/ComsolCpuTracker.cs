using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace SimTaskWidget
{
    internal sealed class ComsolCpuHit
    {
        public ProcNode Node;
        public long SinceMs;
    }

    /// <summary>
    /// COMSOL Desktop can solve inside the comsol.exe process. When no solver
    /// log is produced, sustained CPU use is the remaining local signal. This is
    /// deliberately conservative: a hit needs N consecutive samples above the
    /// threshold, and rows are labelled "计算中" rather than a confirmed solve.
    /// </summary>
    internal sealed class ComsolCpuTracker
    {
        private sealed class State
        {
            public long Born;
            public long CpuMs;
            public long AtMs;
            public long HotSinceMs;
            public int HotCount;
            public int ColdCount;
        }

        private static readonly Regex MphName = new Regex(@"[^\\/:*?""<>|\r\n]+\.mph", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private readonly Dictionary<int, State> _states = new Dictionary<int, State>();

        public List<ComsolCpuHit> Update(IList<ProcNode> nodes, ToolRule tool, RuleSet rules, long nowMs)
        {
            List<ComsolCpuHit> hits = new List<ComsolCpuHit>();
            if (nodes == null || tool == null) return hits;
            HashSet<int> seen = new HashSet<int>();
            foreach (ProcNode node in nodes)
            {
                if (!tool.IsGui(node.Name) || node.CpuMs <= 0) continue;
                seen.Add(node.Id);
                State state;
                if (!_states.TryGetValue(node.Id, out state) || state.Born != node.BornMs)
                {
                    state = new State();
                    state.Born = node.BornMs;
                    state.CpuMs = node.CpuMs;
                    state.AtMs = nowMs;
                    _states[node.Id] = state;
                    continue;
                }

                long wall = nowMs - state.AtMs;
                long cpu = node.CpuMs - state.CpuMs;
                if (wall > 0 && cpu >= 0)
                {
                    double percent = cpu * 100.0 / (wall * (double)Environment.ProcessorCount);
                    if (percent >= rules.ComsolCpuPercent)
                    {
                        if (state.HotCount == 0) state.HotSinceMs = nowMs;
                        state.HotCount++;
                        state.ColdCount = 0;
                    }
                    else
                    {
                        state.ColdCount++;
                        if (state.HotCount < rules.ComsolCpuSamples) state.HotCount = 0;
                        if (state.ColdCount >= rules.ComsolCpuColdSamples)
                        {
                            state.HotCount = 0;
                            state.HotSinceMs = 0;
                            state.ColdCount = 0;
                        }
                    }
                }
                state.CpuMs = node.CpuMs;
                state.AtMs = nowMs;
                if (state.HotCount >= rules.ComsolCpuSamples)
                {
                    ComsolCpuHit hit = new ComsolCpuHit();
                    hit.Node = node;
                    hit.SinceMs = state.HotSinceMs;
                    hits.Add(hit);
                }
            }
            List<int> gone = new List<int>();
            foreach (int pid in _states.Keys) if (!seen.Contains(pid)) gone.Add(pid);
            foreach (int pid in gone) _states.Remove(pid);
            return hits;
        }

        public static string ProjectName(ToolRule tool, ProcNode node)
        {
            string project = Grouping.ProjectName(tool, node);
            if (!String.IsNullOrEmpty(project)) return project;
            try
            {
                using (Process process = Process.GetProcessById(node.Id))
                {
                    string title = process.MainWindowTitle;
                    if (String.IsNullOrEmpty(title)) return null;
                    Match mph = MphName.Match(title);
                    if (mph.Success) return mph.Value;
                    int dash = title.IndexOf(" - COMSOL", StringComparison.OrdinalIgnoreCase);
                    if (dash > 0)
                    {
                        string prefix = title.Substring(0, dash).Trim();
                        if (prefix.Length > 0) return prefix;
                    }
                }
            }
            catch (Exception) { }
            return null;
        }
    }
}
