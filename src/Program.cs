using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SimTaskWidget
{
    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);

        [STAThread]
        private static int Main(string[] args)
        {
            if (Has(args, "--selftest"))
                return RunSelfTest();

            if (Has(args, "--check"))
                return RunCheck(ValueAfter(args, "--rules"), ValueAfter(args, "--reports"));

            if (Has(args, "--inspect"))
            {
                AttachConsole(-1);
                int seconds = 0;
                for (int i = 0; i < args.Length - 1; i++)
                    if (args[i] == "--inspect") Int32.TryParse(args[i + 1], out seconds);
                try
                {
                    RuleSet rules = RuleSet.Load();
                    Config config = Config.Load();
                    string path = Diagnose.Write(rules, config, seconds);
                    Console.WriteLine("诊断已生成：" + path);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("诊断失败：" + ex.Message);
                    return 1;
                }
                return 0;
            }

            bool demo = Has(args, "--demo");
            bool created;
            using (Mutex mutex = new Mutex(true, "Local\\SimTaskWidget", out created))
            {
                if (!created) return 0;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new App(demo));
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        private static int RunCheck(string rulesPath, string reportsPath)
        {
            AttachConsole(-1);
            try
            {
                RuleSet rules = String.IsNullOrEmpty(rulesPath) ? RuleSet.Load() : RuleSet.Load(rulesPath);
                Config config = Config.Load();
                if (!String.IsNullOrEmpty(reportsPath)) config.ReportsDirectory = reportsPath;
                QueueReadResult queue = QueueSource.Read(config.ReportsDirectory);
                Snapshot snapshot = Collector.Compose(Scanner.ScanWithCommands(rules), null, rules, queue, Collector.NowMs, null);
                TextWriter output = Console.Out;
                output.WriteLine("规则：" + rules.Source);
                output.WriteLine("任务回报目录：" + config.ReportsDirectory);
                output.WriteLine("采样：" + (snapshot.Ok ? "正常" : "失败 " + snapshot.Error));
                if (!String.IsNullOrEmpty(snapshot.QueueError)) output.WriteLine("回报：" + snapshot.QueueError);
                output.WriteLine("求解 " + snapshot.Running + " · 排队 " + snapshot.Queued);
                foreach (ToolRule tool in rules.Tools)
                {
                    if (tool.Id != "comsol") continue;
                    output.WriteLine("提示：COMSOL CPU 兜底需要连续采样；--check 单帧看不到“计算”行。");
                    break;
                }
                foreach (TaskRow row in snapshot.Rows)
                {
                    output.WriteLine("[" + row.Status + "] " + row.Tool + " " + row.Version + " | " +
                        (String.IsNullOrEmpty(row.Title) ? row.Project : row.Title) + " | " + row.GroupText +
                        (row.Percent >= 0 ? " | " + row.Percent + "%" : "") +
                        (row.Stale ? " | 回报过期" : ""));
                }
                foreach (GuiInfo gui in snapshot.IdleGuis)
                    output.WriteLine("[无求解] " + gui.Tool + " " + gui.Version +
                        (String.IsNullOrEmpty(gui.Project) ? "" : " | " + gui.Project) +
                        " | GUI PID " + gui.Pid + " | 已开 " + AgeText(gui.StartedMs, snapshot.AtMs));
                if (!String.IsNullOrEmpty(snapshot.Error)) output.WriteLine("错误：" + snapshot.Error);
                return snapshot.Ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("检查失败：" + ex.Message);
                return 1;
            }
        }

        private static int RunSelfTest()
        {
            AttachConsole(-1);
            StringWriter writer = new StringWriter();
            int code = SelfTest.Run(writer);
            string text = writer.ToString();
            try
            {
                string path = Path.Combine(Diagnose.OutputDirectory, "selftest.txt");
                File.WriteAllText(path, text, new UTF8Encoding(true));
            }
            catch (Exception) { }
            try { Console.Write(text); }
            catch (Exception) { }
            return code;
        }

        private static string AgeText(long startedMs, long nowMs)
        {
            if (startedMs <= 0) return "未知";
            long seconds = Math.Max(0, nowMs - startedMs) / 1000;
            if (seconds < 60) return seconds + " 秒";
            long minutes = seconds / 60;
            if (minutes < 60) return minutes + " 分钟";
            long hours = minutes / 60;
            if (hours < 48) return hours + " 小时 " + (minutes % 60) + " 分";
            return (hours / 24) + " 天 " + (hours % 24) + " 小时";
        }

        private static bool Has(string[] args, string flag)
        {
            foreach (string arg in args)
                if (String.Equals(arg, flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string ValueAfter(string[] args, string flag)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (String.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }
    }
}
