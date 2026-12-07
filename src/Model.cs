using System;
using System.Collections.Generic;

namespace SimTaskWidget
{
    /// <summary>One process observed by the background scanner.</summary>
    internal sealed class ProcNode
    {
        public int Id;
        public int Parent;
        public string Name;         // lower-case executable name
        public string Path;         // executable path, may be null (other users / WMI denied)
        public long BornMs;         // UTC milliseconds; also distinguishes PID reuse
        public long CpuMs;          // kernel+user CPU time, milliseconds
        public string CommandLine;  // may be null
    }

    /// <summary>One solver run discovered from processes (auto source).</summary>
    internal sealed class SessionInfo
    {
        public string Key;
        public string ToolId;
        public string Tool;
        public string Version;
        public string Project;
        public List<int> Workers = new List<int>();
        public int LeaderPid;
        public int EnginePid;
        public int GuiPid;
        public long StartedMs;
        public long LastSeenMs;
        public Dictionary<int, long> Born = new Dictionary<int, long>();
    }

    /// <summary>Unified row shown by the widget (auto session, task report, or both).</summary>
    internal sealed class TaskRow
    {
        public string Key;
        public string Tool;
        public string Version;
        public string Project;
        public string GroupText;
        public string Title;
        public string Status;       // display text
        public string StatusKey;    // running | queued | post | blocked | failed | done | cancelled | idle
        public string Detail;
        public long StartedMs;
        public long UpdatedMs;
        public long LastSeenMs;
        public int Completed = -1;
        public int Total = -1;
        public int Percent = -1;
        public string Unit;
        public string Source;       // auto | report | both | cpu | log
        public int GuiPid;
        public List<int> Pids = new List<int>();
        public bool Stale;
    }

    internal sealed class GuiInfo
    {
        public string Tool;
        public string ToolId;
        public string Version;
        public string Project;
        public int Pid;
        public long StartedMs;
        public long IdleSinceMs;
    }

    internal sealed class Snapshot
    {
        public long AtMs;
        public bool Ok = true;
        public string Error;
        public long LastOkAtMs;
        public List<TaskRow> Rows = new List<TaskRow>();
        public List<GuiInfo> IdleGuis = new List<GuiInfo>();
        public int Running;
        public int Queued;
        public int Cpu;
        public string QueueError;
        public int Seq;
        public string RulesSource;
    }
}
