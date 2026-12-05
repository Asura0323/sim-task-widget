using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace SimTaskWidget
{
    /// <summary>
    /// Read-only process snapshot. Toolhelp is the primary source (cheap tree,
    /// names, parents, creation times and CPU); WMI is used only to fill command
    /// lines/paths for candidate processes, with a full WMI fallback if Toolhelp
    /// itself fails.
    /// </summary>
    internal static class Scanner
    {
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static List<ProcNode> Scan()
        {
            Exception toolError = null;
            try
            {
                List<ProcNode> nodes = ScanToolhelp();
                if (nodes.Count > 0) return nodes;
            }
            catch (Exception ex) { toolError = ex; }
            try
            {
                List<ProcNode> nodes = ScanWmi();
                if (nodes.Count > 0) return nodes;
            }
            catch (Exception ex)
            {
                string detail = toolError != null ? "Toolhelp：" + toolError.Message + "；WMI：" + ex.Message : ex.Message;
                throw new InvalidOperationException("进程采样失败：" + detail);
            }
            if (toolError != null) throw new InvalidOperationException("进程采样失败：" + toolError.Message);
            return new List<ProcNode>();
        }

        public static List<ProcNode> ScanWithCommands(RuleSet rules)
        {
            List<ProcNode> nodes = Scan();
            List<ProcNode> candidates = SelectCandidates(nodes, rules);
            for (int offset = 0; offset < candidates.Count; offset += 40)
            {
                int count = Math.Min(40, candidates.Count - offset);
                try { QueryCommandLines(candidates.GetRange(offset, count)); }
                catch (Exception) { break; }
            }
            return nodes;
        }

        public static List<ProcNode> SelectCandidates(IList<ProcNode> nodes, RuleSet rules)
        {
            List<ProcNode> direct = new List<ProcNode>();
            List<ProcNode> workers = new List<ProcNode>();
            if (nodes == null || rules == null) return direct;

            HashSet<int> directPids = new HashSet<int>();
            HashSet<int> workerPids = new HashSet<int>();
            foreach (ToolRule tool in rules.Tools)
            {
                foreach (ProcNode node in nodes)
                {
                    bool isDirect = tool.IsGui(node.Name) ||
                                    Contains(tool.Launchers, node.Name) || Contains(tool.Engines, node.Name);
                    if (isDirect)
                    {
                        if (directPids.Add(node.Id)) direct.Add(node);
                    }
                    else if (tool.IsWorker(node.Name) && workerPids.Add(node.Id))
                    {
                        workers.Add(node);
                    }
                }
            }

            // Small/medium trees: keep every worker so concurrent same-parent
            // runs still get their own command line. Huge MPI jobs: one worker
            // per (parent, name) is enough for the project/version clue.
            if (direct.Count + workers.Count <= 80) return Concat(direct, workers);

            HashSet<string> groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<ProcNode> selected = new List<ProcNode>(direct);
            foreach (ProcNode node in workers)
            {
                string key = node.Parent + "|" + node.Name;
                if (groups.Add(key)) selected.Add(node);
            }
            return selected;
        }

        private static List<ProcNode> Concat(List<ProcNode> a, List<ProcNode> b)
        {
            List<ProcNode> result = new List<ProcNode>(a.Count + b.Count);
            result.AddRange(a);
            result.AddRange(b);
            return result;
        }

        private static bool Contains(string[] values, string name)
        {
            for (int i = 0; i < values.Length; i++) if (values[i] == name) return true;
            return false;
        }

        /// <summary>
        /// Fetch command lines/executable paths for a small set of candidate PIDs.
        /// Toolhelp already supplies names/parents/times; WMI is only needed for
        /// project-clue arguments, so this is called for new candidates only.
        /// </summary>
        public static void QueryCommandLines(IList<ProcNode> candidates)
        {
            if (candidates == null || candidates.Count == 0) return;
            StringBuilder where = new StringBuilder();
            foreach (ProcNode node in candidates)
            {
                if (where.Length > 0) where.Append(" OR ");
                where.Append("ProcessId=").Append(node.Id);
            }
            string query = "SELECT ProcessId,CreationDate,CommandLine,ExecutablePath FROM Win32_Process WHERE " + where;
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject row in results)
                {
                    using (row)
                    {
                        try
                        {
                            int id = Convert.ToInt32(row["ProcessId"]);
                            ProcNode node = null;
                            foreach (ProcNode candidate in candidates)
                                if (candidate.Id == id) { node = candidate; break; }
                            if (node == null) continue;
                            string created = row["CreationDate"] as string;
                            if (!String.IsNullOrEmpty(created) && node.BornMs > 0)
                            {
                                long born = (long)(ManagementDateTimeConverter.ToDateTime(created).ToUniversalTime() - Epoch).TotalMilliseconds;
                                if (Math.Abs(born - node.BornMs) > 2000) continue; // PID was reused
                            }
                            try { node.CommandLine = row["CommandLine"] as string; } catch (ManagementException) { }
                            try
                            {
                                string path = row["ExecutablePath"] as string;
                                if (!String.IsNullOrEmpty(path)) node.Path = path;
                            }
                            catch (ManagementException) { }
                        }
                        catch (Exception) { }
                    }
                }
            }
        }

        private static List<ProcNode> ScanWmi()
        {
            List<ProcNode> nodes = new List<ProcNode>();
            string query = "SELECT Name,ProcessId,ParentProcessId,CreationDate,CommandLine,ExecutablePath,KernelModeTime,UserModeTime FROM Win32_Process";
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject row in results)
                {
                    using (row)
                    {
                        try
                        {
                            string name = Convert.ToString(row["Name"]);
                            if (String.IsNullOrEmpty(name)) continue;
                            string created = row["CreationDate"] as string;
                            if (String.IsNullOrEmpty(created)) continue;
                            ProcNode n = new ProcNode();
                            n.Id = Convert.ToInt32(row["ProcessId"]);
                            n.Parent = Convert.ToInt32(row["ParentProcessId"]);
                            n.Name = name.Trim().ToLowerInvariant();
                            n.BornMs = (long)(ManagementDateTimeConverter.ToDateTime(created).ToUniversalTime() - Epoch).TotalMilliseconds;
                            try { n.CommandLine = row["CommandLine"] as string; } catch (ManagementException) { }
                            try { n.Path = row["ExecutablePath"] as string; } catch (ManagementException) { }
                            try
                            {
                                long kernel = Convert.ToInt64(row["KernelModeTime"]);
                                long user = Convert.ToInt64(row["UserModeTime"]);
                                n.CpuMs = (kernel + user) / 10000L;
                            }
                            catch (Exception) { }
                            nodes.Add(n);
                        }
                        catch (Exception) { } // one unreadable process must not abort the sample
                    }
                }
            }
            return nodes;
        }

        // ---------- Toolhelp fallback (no command lines) ----------

        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32First(IntPtr snapshot, ref PROCESSENTRY32 entry);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32Next(IntPtr snapshot, ref PROCESSENTRY32 entry);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out FILETIME creation, out FILETIME exit, out FILETIME kernel, out FILETIME user);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private static List<ProcNode> ScanToolhelp()
        {
            List<ProcNode> nodes = new List<ProcNode>();
            IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
                throw new InvalidOperationException("CreateToolhelp32Snapshot 失败");
            try
            {
                PROCESSENTRY32 entry = new PROCESSENTRY32();
                entry.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
                if (!Process32First(snapshot, ref entry)) throw new InvalidOperationException("Process32First 失败");
                do
                {
                    try
                    {
                        if (String.IsNullOrEmpty(entry.szExeFile)) continue;
                        ProcNode n = new ProcNode();
                        n.Id = unchecked((int)entry.th32ProcessID);
                        n.Parent = unchecked((int)entry.th32ParentProcessID);
                        n.Name = entry.szExeFile.Trim().ToLowerInvariant();
                        n.BornMs = BornOf(n.Id);
                        n.CpuMs = CpuOf(n.Id);
                        n.Path = PathOf(n.Id);
                        nodes.Add(n);
                    }
                    catch (Exception) { }
                    entry.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
                } while (Process32Next(snapshot, ref entry));
            }
            finally { CloseHandle(snapshot); }
            return nodes;
        }

        private static long BornOf(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                FILETIME created, exited, kernel, user;
                if (!GetProcessTimes(h, out created, out exited, out kernel, out user)) return 0;
                long ticks = ((long)created.dwHighDateTime << 32) | created.dwLowDateTime;
                return (ticks - 116444736000000000L) / 10000L;
            }
            finally { CloseHandle(h); }
        }

        private static long CpuOf(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                FILETIME created, exited, kernel, user;
                if (!GetProcessTimes(h, out created, out exited, out kernel, out user)) return 0;
                long kernelTicks = ((long)kernel.dwHighDateTime << 32) | kernel.dwLowDateTime;
                long userTicks = ((long)user.dwHighDateTime << 32) | user.dwLowDateTime;
                return (kernelTicks + userTicks) / 10000L;
            }
            finally { CloseHandle(h); }
        }

        private static string PathOf(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                uint capacity = 1024;
                StringBuilder buffer = new StringBuilder((int)capacity);
                if (!QueryFullProcessImageName(h, 0, buffer, ref capacity)) return null;
                return buffer.ToString();
            }
            finally { CloseHandle(h); }
        }

        // ---------- helpers used by diagnostics ----------

        public static string OwnProcessList()
        {
            StringBuilder text = new StringBuilder();
            foreach (Process p in Process.GetProcesses())
            {
                using (p)
                {
                    try { text.AppendLine(p.Id + " " + p.ProcessName); }
                    catch (Exception) { }
                }
            }
            return text.ToString();
        }
    }
}
