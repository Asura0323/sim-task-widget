using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SimTaskWidget
{
    /// <summary>
    /// Read-only environment and process inventory. Written on the target host and
    /// copied back; used to tune identify.json and fill the version coverage table.
    /// </summary>
    internal static class Diagnose
    {
        private const int SM_REMOTESESSION = 0x1000;

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        public static string OutputDirectory
        {
            get
            {
                string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "diagnostics");
                try { Directory.CreateDirectory(beside); return beside; }
                catch (Exception) { }
                string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SimTaskWidget", "diagnostics");
                try { Directory.CreateDirectory(local); } catch (Exception) { }
                return local;
            }
        }

        public static string Write(RuleSet rules, Config config, int seconds, Snapshot current = null)
        {
            if (seconds < 0) seconds = 0;
            StringBuilder text = new StringBuilder();
            text.AppendLine("仿真任务悬浮窗 · 采集诊断");
            text.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "（本机时区）");
            text.AppendLine();

            AppendEnvironment(text);
            AppendSoftware(text);
            AppendRules(text, rules);
            AppendQueue(text, config);
            AppendComsolLogs(text);
            AppendSnapshot(text, current);

            text.AppendLine("== 进程采样（" + seconds + " 秒）==");
            text.AppendLine("说明：请让 CST / HFSS / FEKO / COMSOL 处于求解状态时运行本诊断；下面记录运行期间新出现的进程。");
            text.AppendLine();

            Dictionary<int, ProcNode> seen = new Dictionary<int, ProcNode>();
            Dictionary<int, ProcNode> latestInteresting = new Dictionary<int, ProcNode>();
            Dictionary<int, long> firstCpu = new Dictionary<int, long>();
            Dictionary<int, long> firstCpuAt = new Dictionary<int, long>();
            Stopwatch clock = Stopwatch.StartNew();
            HashSet<string> printedGroups = new HashSet<string>(StringComparer.Ordinal);
            List<ProcNode> firstSample = null;
            long deadline = Environment.TickCount + seconds * 1000L;
            int samples = 0;
            do
            {
                List<ProcNode> nodes = null;
                try { nodes = Scanner.Scan(); }
                catch (Exception ex)
                {
                    text.AppendLine("采样失败：" + ex.Message);
                    break;
                }
                samples++;
                if (firstSample == null) firstSample = nodes;

                List<ProcNode> fresh = new List<ProcNode>();
                foreach (ProcNode node in nodes)
                    if (!seen.ContainsKey(node.Id)) fresh.Add(node);
                List<ProcNode> freshInteresting = new List<ProcNode>();
                foreach (ProcNode node in fresh)
                    if (IsInteresting(node, rules)) freshInteresting.Add(node);
                for (int offset = 0; offset < freshInteresting.Count; offset += 40)
                {
                    int count = Math.Min(40, freshInteresting.Count - offset);
                    try { Scanner.QueryCommandLines(freshInteresting.GetRange(offset, count)); }
                    catch (Exception) { break; }
                }

                foreach (ProcNode node in nodes)
                {
                    if (seen.ContainsKey(node.Id)) continue;
                    seen[node.Id] = node;
                    if (IsInteresting(node, rules))
                    {
                        text.AppendLine(FormatNode(node));
                        string version = Grouping.FileVersion(node.Path);
                        if (!String.IsNullOrEmpty(version)) text.AppendLine("     文件版本：" + version);
                    }
                }
                foreach (ProcNode node in nodes)
                {
                    if (!IsInteresting(node, rules)) continue;
                    if (!firstCpu.ContainsKey(node.Id))
                    {
                        firstCpu[node.Id] = node.CpuMs;
                        firstCpuAt[node.Id] = clock.ElapsedMilliseconds;
                    }
                    latestInteresting[node.Id] = node;
                }
                GroupResult groups = Grouping.Build(nodes, rules, Collector.NowMs);
                foreach (SessionInfo session in groups.Sessions)
                {
                    string line = "会话 " + session.Tool + " " + session.Version +
                                  " key=" + session.Key +
                                  " GUI PID " + session.GuiPid +
                                  " 组 PID " + session.LeaderPid +
                                  " 引擎 " + session.EnginePid +
                                  " 工作进程 " + String.Join(",", ToStrings(session.Workers)) +
                                  " 开始 " + TimeText(session.StartedMs) +
                                  " 工程 " + (session.Project ?? "（未识别）");
                    if (printedGroups.Add(line))
                    {
                        text.AppendLine("[新会话] " + line);
                    }
                }
                if (Environment.TickCount >= deadline) break;
                Thread.Sleep(2000);
            } while (seconds > 0);

            AppendCpuUsage(text, latestInteresting, firstCpu, firstCpuAt, clock.ElapsedMilliseconds);
            if (current == null) AppendComputedState(text, rules, config, firstSample);

            text.AppendLine();
            text.AppendLine("== 首帧全部进程（pid / ppid / 名称）==");
            if (firstSample != null)
            {
                List<ProcNode> sorted = new List<ProcNode>(firstSample);
                sorted.Sort(delegate(ProcNode a, ProcNode b)
                {
                    int name = String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                    return name != 0 ? name : a.Id.CompareTo(b.Id);
                });
                foreach (ProcNode node in sorted)
                    text.AppendLine(node.Id + "\t" + node.Parent + "\t" + node.Name);
            }
            text.AppendLine("采样次数：" + samples + "，观察到进程数：" + seen.Count);
            text.AppendLine();
            text.AppendLine("== 诊断完成 ==");
            text.AppendLine("请把本文件发回给协助方；文件只包含本机已安装软件与进程信息，不含口令或求解结果。");

            string path = Path.Combine(OutputDirectory, "inspect-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".txt");
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(true));
            return path;
        }

        private static string[] ToStrings(List<int> values)
        {
            string[] result = new string[values.Count];
            for (int i = 0; i < values.Count; i++) result[i] = values[i].ToString();
            return result;
        }

        private static void AppendEnvironment(StringBuilder text)
        {
            text.AppendLine("== 系统 ==");
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key != null)
                    {
                        text.AppendLine("Windows：" + Convert.ToString(key.GetValue("ProductName")) +
                                        " " + Convert.ToString(key.GetValue("DisplayVersion")) +
                                        " (build " + Convert.ToString(key.GetValue("CurrentBuild")) + ")");
                        text.AppendLine("Edition：" + Convert.ToString(key.GetValue("EditionID")));
                    }
                }
            }
            catch (Exception ex) { text.AppendLine("Windows 版本读取失败：" + ex.Message); }
            text.AppendLine("主机名：" + Environment.MachineName + "，用户：" + Environment.UserName);
            text.AppendLine("操作系统位数：" + (Environment.Is64BitOperatingSystem ? "64 位" : "32 位") +
                            "，进程：" + (Environment.Is64BitProcess ? "64 位" : "32 位"));
            text.AppendLine(".NET Framework：" + Environment.Version);
            text.AppendLine("远程会话（RDP）：" + (GetSystemMetrics(SM_REMOTESESSION) != 0 ? "是" : "否") +
                            "，会话 ID：" + Process.GetCurrentProcess().SessionId);
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    text.AppendLine("屏幕 DPI：" + g.DpiX + " x " + g.DpiY + "（缩放 " + Math.Round(g.DpiX / 96 * 100) + "%）");
            }
            catch (Exception) { }
            text.AppendLine("显示器：" + ScreenText());
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                foreach (UnicastIPAddressInformation address in nic.GetIPProperties().UnicastAddresses)
                {
                    if (address.Address.AddressFamily == AddressFamily.InterNetwork)
                        text.AppendLine("网卡：" + nic.Name + " " + address.Address);
                }
            }
            text.AppendLine();
        }

        private static string ScreenText()
        {
            StringBuilder text = new StringBuilder();
            foreach (System.Windows.Forms.Screen screen in System.Windows.Forms.Screen.AllScreens)
            {
                if (text.Length > 0) text.Append("；");
                text.Append(screen.DeviceName + " " + screen.Bounds.Width + "x" + screen.Bounds.Height +
                            (screen.Primary ? "（主）" : ""));
            }
            return text.ToString();
        }

        private static void AppendSoftware(StringBuilder text)
        {
            text.AppendLine("== 已安装软件（注册表卸载项，按关键字筛选）==");
            List<string[]> rows = new List<string[]>();
            string[] roots = new string[] {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            foreach (RegistryKey hive in new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (string root in roots)
                {
                    try
                    {
                        using (RegistryKey key = hive.OpenSubKey(root))
                        {
                            if (key == null) continue;
                            foreach (string name in key.GetSubKeyNames())
                            {
                                using (RegistryKey sub = key.OpenSubKey(name))
                                {
                                    if (sub == null) continue;
                                    string display = Convert.ToString(sub.GetValue("DisplayName"));
                                    if (String.IsNullOrEmpty(display)) continue;
                                    if (!IsSimulationSoftware(display)) continue;
                                    string version = Convert.ToString(sub.GetValue("DisplayVersion"));
                                    string location = Convert.ToString(sub.GetValue("InstallLocation"));
                                    rows.Add(new string[] { display, version, location });
                                }
                            }
                        }
                    }
                    catch (Exception) { }
                }
            }
            rows.Sort(delegate(string[] a, string[] b) { return String.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase); });
            foreach (string[] row in rows)
                text.AppendLine(row[0] + " | 版本 " + row[1] + " | " + row[2]);
            if (rows.Count == 0) text.AppendLine("（未从注册表发现 CST / FEKO / Ansys / Altair 相关条目）");
            text.AppendLine();
        }

        private static bool IsSimulationSoftware(string name)
        {
            string lower = name.ToLowerInvariant();
            string[] keys = new string[] { "cst", "feko", "ansys", "hfss", "altair", "comsol", "electromagnetics", "simulia", "microwave", "cadfeko" };
            foreach (string key in keys) if (lower.IndexOf(key, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private static void AppendRules(StringBuilder text, RuleSet rules)
        {
            text.AppendLine("== 识别规则 ==");
            text.AppendLine("来源：" + rules.Source);
            if (!String.IsNullOrEmpty(rules.LoadError)) text.AppendLine("警告：" + rules.LoadError);
            foreach (ToolRule tool in rules.Tools)
            {
                text.AppendLine("[" + tool.Id + "] " + tool.Label +
                                " GUI=" + String.Join("/", tool.Guis) +
                                " 工作进程=" + String.Join("/", tool.Workers) +
                                " 启动器=" + String.Join("/", tool.Launchers) +
                                " 引擎=" + String.Join("/", tool.Engines) +
                                " 工程扩展=" + String.Join("/", tool.ProjectExtensions));
            }
            text.AppendLine();
        }

        private static void AppendQueue(StringBuilder text, Config config)
        {
            text.AppendLine("== 任务回报 ==");
            text.AppendLine("目录：" + config.ReportsDirectory);
            try
            {
                if (Directory.Exists(config.ReportsDirectory))
                {
                    string[] files = Directory.GetFiles(config.ReportsDirectory, "*.json");
                    text.AppendLine("JSON 数量：" + files.Length);
                    for (int i = 0; i < files.Length && i < 20; i++)
                        text.AppendLine("  " + Path.GetFileName(files[i]));
                }
                else text.AppendLine("（目录不存在）");
            }
            catch (Exception ex) { text.AppendLine("读取失败：" + ex.Message); }
            text.AppendLine();
        }

        private static void AppendComsolLogs(StringBuilder text)
        {
            text.AppendLine("== COMSOL 求解日志 ==");
            string root = ComsolLogs.DefaultRoot;
            text.AppendLine("目录：" + root);
            try
            {
                if (!Directory.Exists(root)) { text.AppendLine("（目录不存在）"); return; }
                List<FileInfo> files = new List<FileInfo>();
                foreach (string versionDir in Directory.GetDirectories(root, "v*"))
                {
                    string sessions = Path.Combine(versionDir, "sessions");
                    if (!Directory.Exists(sessions)) continue;
                    foreach (string file in Directory.GetFiles(sessions, "solverlog_*.log"))
                        files.Add(new FileInfo(file));
                }
                files.Sort(delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
                for (int i = 0; i < files.Count && i < 10; i++)
                    text.AppendLine("  " + files[i].Name + " | " + files[i].Length + " B | " + files[i].LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
                if (files.Count == 0) text.AppendLine("（没有 solverlog 文件）");
            }
            catch (Exception ex) { text.AppendLine("读取失败：" + ex.Message); }
            text.AppendLine();
        }

        private static void AppendSnapshot(StringBuilder text, Snapshot snapshot)
        {
            text.AppendLine("== 当前悬浮窗状态 ==");
            if (snapshot == null)
            {
                text.AppendLine("（来自 --inspect 命令行，没有运行实例快照；托盘菜单“生成采集诊断”会带上实际 UI 行）");
                text.AppendLine();
                return;
            }
            text.AppendLine("采样时间：" + TimeText(snapshot.AtMs) +
                            "，Ok=" + snapshot.Ok +
                            "，求解=" + snapshot.Running +
                            "，计算=" + snapshot.Cpu +
                            "，排队=" + snapshot.Queued +
                            "，行数=" + snapshot.Rows.Count +
                            "，空闲GUI=" + snapshot.IdleGuis.Count);
            if (!String.IsNullOrEmpty(snapshot.Error)) text.AppendLine("采集错误：" + snapshot.Error);
            foreach (TaskRow row in snapshot.Rows)
            {
                text.AppendLine("[行] " + (row.Status ?? "") +
                                " | key=" + (row.Key ?? "") +
                                " | " + (row.Tool ?? "") + " " + (row.Version ?? "") +
                                " | title=" + Dash(row.Title) +
                                " | project=" + Dash(row.Project) +
                                " | group=" + Dash(row.GroupText) +
                                " | gui=" + row.GuiPid +
                                " | pids=" + String.Join(",", ToStrings(row.Pids)) +
                                " | source=" + (row.Source ?? "") +
                                " | stale=" + row.Stale +
                                (row.Percent >= 0 ? " | " + row.Percent + "%" : ""));
            }
            foreach (GuiInfo gui in snapshot.IdleGuis)
            {
                text.AppendLine("[空闲] " + (gui.Tool ?? "") + " " + (gui.Version ?? "") +
                                " | project=" + Dash(gui.Project) +
                                " | gui=" + gui.Pid +
                                " | 已开=" + TimeText(gui.StartedMs) +
                                " | 闲置起点=" + TimeText(gui.IdleSinceMs));
            }
            AppendRowHints(text, snapshot.Rows);
            text.AppendLine();
        }

        private static void AppendCpuUsage(StringBuilder text, Dictionary<int, ProcNode> latest,
                                           Dictionary<int, long> firstCpu, Dictionary<int, long> firstAt, long nowMs)
        {
            text.AppendLine("== 进程 CPU（采样窗口）==");
            if (latest.Count == 0)
            {
                text.AppendLine("（采样窗口内没有仿真相关进程）");
                text.AppendLine();
                return;
            }
            foreach (KeyValuePair<int, ProcNode> pair in latest)
            {
                long first;
                long at;
                if (!firstCpu.TryGetValue(pair.Key, out first) || !firstAt.TryGetValue(pair.Key, out at)) continue;
                long wall = Math.Max(1, nowMs - at);
                long cpu = Math.Max(0, pair.Value.CpuMs - first);
                double percent = cpu * 100.0 / (wall * (double)Environment.ProcessorCount);
                text.AppendLine("PID " + pair.Key + " " + pair.Value.Name +
                                " CPU +" + cpu + " ms / " + wall + " ms = " +
                                percent.ToString("0.0", CultureInfo.InvariantCulture) + "%");
            }
            text.AppendLine();
        }

        private static void AppendComputedState(StringBuilder text, RuleSet rules, Config config, List<ProcNode> nodes)
        {
            if (nodes == null || nodes.Count == 0) return;
            try
            {
                QueueReadResult queue = QueueSource.Read(config.ReportsDirectory);
                Snapshot snapshot = Collector.Compose(nodes, null, rules, queue, Collector.NowMs, null);
                text.AppendLine("== 诊断计算行（根据本次进程树）==");
                if (snapshot.Rows.Count == 0 && snapshot.IdleGuis.Count == 0)
                    text.AppendLine("（无行）");
                foreach (TaskRow row in snapshot.Rows)
                    text.AppendLine("[行] " + (row.Status ?? "") + " | " + (row.Tool ?? "") + " " + (row.Version ?? "") +
                                    " | title=" + Dash(row.Title) + " | project=" + Dash(row.Project) +
                                    " | group=" + Dash(row.GroupText) + " | gui=" + row.GuiPid +
                                    " | pids=" + String.Join(",", ToStrings(row.Pids)) +
                                    " | source=" + (row.Source ?? "") + " | stale=" + row.Stale);
                foreach (GuiInfo gui in snapshot.IdleGuis)
                    text.AppendLine("[空闲] " + (gui.Tool ?? "") + " " + (gui.Version ?? "") +
                                    " | project=" + Dash(gui.Project) + " | gui=" + gui.Pid +
                                    " | 已开=" + TimeText(gui.StartedMs) + " | 闲置起点=" + TimeText(gui.IdleSinceMs));
                AppendRowHints(text, snapshot.Rows);
                text.AppendLine();
            }
            catch (Exception ex)
            {
                text.AppendLine("诊断计算行失败：" + ex.Message);
                text.AppendLine();
            }
        }

        private static void AppendRowHints(StringBuilder text, List<TaskRow> rows)
        {
            Dictionary<int, int> byGui = new Dictionary<int, int>();
            int blank = 0;
            foreach (TaskRow row in rows)
            {
                if (row.GuiPid != 0)
                {
                    int count;
                    byGui.TryGetValue(row.GuiPid, out count);
                    byGui[row.GuiPid] = count + 1;
                }
                if (String.IsNullOrEmpty(row.Project)) blank++;
            }
            foreach (KeyValuePair<int, int> pair in byGui)
                if (pair.Value > 1)
                    text.AppendLine("[提示] GUI PID " + pair.Key + " 同时对应 " + pair.Value + " 行（检查是否重复计数）");
            if (blank > 0)
                text.AppendLine("[提示] 有 " + blank + " 行工程名为空（project=（空）），看同段的 title/group/pids/命令行");
        }

        private static string Dash(string value)
        {
            return String.IsNullOrEmpty(value) ? "（空）" : value;
        }

        private static string TimeText(long ms)
        {
            if (ms <= 0) return "（未知）";
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                .AddMilliseconds(ms).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }

        private static string FormatNode(ProcNode node)
        {
            string born = node.BornMs > 0
                ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(node.BornMs).ToLocalTime().ToString("HH:mm:ss")
                : "?";
            return "PID " + node.Id + " 父 " + node.Parent + " " + node.Name + " 启动 " + born +
                   "\n     路径：" + (node.Path ?? "（不可读）") +
                   "\n     命令：" + (String.IsNullOrEmpty(node.CommandLine) ? "（不可读，可能属于其他用户）" : node.CommandLine);
        }

        private static bool IsInteresting(ProcNode node, RuleSet rules)
        {
            foreach (ToolRule tool in rules.Tools)
            {
                if (Contains(tool.Guis, node.Name) || Contains(tool.Workers, node.Name) ||
                    Contains(tool.Launchers, node.Name) || Contains(tool.Engines, node.Name))
                    return true;
            }
            string path = node.Path == null ? "" : node.Path.ToLowerInvariant();
            return path.IndexOf("cst", StringComparison.Ordinal) >= 0 ||
                   path.IndexOf("feko", StringComparison.Ordinal) >= 0 ||
                   path.IndexOf("ansys", StringComparison.Ordinal) >= 0 ||
                   path.IndexOf("altair", StringComparison.Ordinal) >= 0 ||
                   path.IndexOf("comsol", StringComparison.Ordinal) >= 0;
        }

        private static bool Contains(string[] values, string name)
        {
            for (int i = 0; i < values.Length; i++) if (values[i] == name) return true;
            return false;
        }
    }
}
