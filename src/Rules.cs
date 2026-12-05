using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace SimTaskWidget
{
    /// <summary>Tiny helpers over JavaScriptSerializer's untyped object graph.</summary>
    internal static class J
    {
        public static Dictionary<string, object> Obj(object value)
        {
            return value as Dictionary<string, object>;
        }

        public static ArrayList Arr(object value)
        {
            return value as ArrayList;
        }

        public static string Str(Dictionary<string, object> o, string key, string fallback)
        {
            if (o == null) return fallback;
            object v;
            if (!o.TryGetValue(key, out v) || v == null) return fallback;
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static int Int(Dictionary<string, object> o, string key, int fallback)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static bool Bool(Dictionary<string, object> o, string key, bool fallback)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            try { return Convert.ToBoolean(v, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static string[] StrArray(Dictionary<string, object> o, string key)
        {
            ArrayList a = null;
            object v;
            if (o != null && o.TryGetValue(key, out v)) a = v as ArrayList;
            if (a == null) return new string[0];
            List<string> list = new List<string>();
            foreach (object item in a)
            {
                string s = Convert.ToString(item, CultureInfo.InvariantCulture);
                if (!String.IsNullOrEmpty(s)) list.Add(s.Trim().ToLowerInvariant());
            }
            return list.ToArray();
        }
    }

    internal sealed class VersionRule
    {
        public string Source = "path"; // path | file
        public string Pattern;
        public string Format;
        public Dictionary<string, string> Map;
        public Regex Re;
    }

    internal sealed class ToolRule
    {
        public string Id;
        public string Label;
        public string[] Guis = new string[0];
        public string[] Workers = new string[0];
        public Regex[] WorkerPatterns = new Regex[0];
        public string WorkerCommandRegex;
        public Regex WorkerCommandRe;
        public string[] Launchers = new string[0];
        public string[] Engines = new string[0];
        public string[] ProjectExtensions = new string[0];
        public string ProjectRegex;
        public string ProjectAltRegex;
        public VersionRule[] Versions = new VersionRule[0];
        public bool GroupByParent;
        public Regex ProjectRe;
        public Regex ProjectAltRe;

        public bool IsWorker(string name)
        {
            if (Contains(Workers, name)) return true;
            for (int i = 0; i < WorkerPatterns.Length; i++)
                if (WorkerPatterns[i].IsMatch(name)) return true;
            return false;
        }

        public bool IsWorkerProcess(ProcNode node)
        {
            if (IsWorker(node.Name)) return true;
            return IsGui(node.Name) && WorkerCommandRe != null &&
                   !String.IsNullOrEmpty(node.CommandLine) && WorkerCommandRe.IsMatch(node.CommandLine);
        }

        public bool IsGui(string name) { return Contains(Guis, name); }

        private static bool Contains(string[] list, string name)
        {
            for (int i = 0; i < list.Length; i++) if (list[i] == name) return true;
            return false;
        }
    }

    internal sealed class RuleSet
    {
        public int ScanIntervalMs = 3500;
        public int IdleIntervalMs = 5000;
        public int HighLoadIntervalMs = 7000;
        public int HighLoadCpuPercent = 95;
        public int ComsolCpuPercent = 10;
        public int ComsolCpuSamples = 2;
        public int ComsolCpuColdSamples = 3;
        public int StaleAfterMs = 15000;
        public int ReportStaleMinutes = 5;
        public int FinishedKeepMinutes = 30;
        public List<ToolRule> Tools = new List<ToolRule>();
        public string Source = "内置默认";
        public string LoadError;

        public static string DefaultPath
        {
            get
            {
                string root = AppDomain.CurrentDomain.BaseDirectory;
                string a = Path.Combine(root, "rules", "identify.json");
                if (File.Exists(a)) return a;
                string b = Path.Combine(root, "identify.json");
                if (File.Exists(b)) return b;
                return a;
            }
        }

        public static RuleSet Load()
        {
            return Load(DefaultPath);
        }

        public static RuleSet Load(string path)
        {
            RuleSet set = Defaults();
            if (String.IsNullOrEmpty(path) || !File.Exists(path)) return set;
            try
            {
                string text = File.ReadAllText(path, System.Text.Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(text);
                RuleSet loaded = FromJson(root);
                loaded.Source = path;
                return loaded;
            }
            catch (Exception ex)
            {
                set.LoadError = "识别规则读取失败，已用内置默认：" + ex.Message;
                return set;
            }
        }

        public static RuleSet FromJson(Dictionary<string, object> root)
        {
            RuleSet set = new RuleSet();
            if (root == null) return set;
            set.ScanIntervalMs = Clamp(J.Int(root, "scanIntervalMs", set.ScanIntervalMs), 1000, 60000);
            set.IdleIntervalMs = Clamp(J.Int(root, "idleIntervalMs", set.IdleIntervalMs), 1000, 60000);
            set.HighLoadIntervalMs = Clamp(J.Int(root, "highLoadIntervalMs", set.HighLoadIntervalMs), 1000, 60000);
            set.HighLoadCpuPercent = Clamp(J.Int(root, "highLoadCpuPercent", set.HighLoadCpuPercent), 50, 100);
            set.ComsolCpuPercent = Clamp(J.Int(root, "comsolCpuPercent", set.ComsolCpuPercent), 5, 100);
            set.ComsolCpuSamples = Clamp(J.Int(root, "comsolCpuSamples", set.ComsolCpuSamples), 2, 10);
            set.ComsolCpuColdSamples = Clamp(J.Int(root, "comsolCpuColdSamples", set.ComsolCpuColdSamples), 2, 10);
            set.StaleAfterMs = Clamp(J.Int(root, "staleAfterMs", set.StaleAfterMs), 5000, 120000);
            set.ReportStaleMinutes = Clamp(J.Int(root, "reportStaleMinutes", set.ReportStaleMinutes), 1, 1440);
            set.FinishedKeepMinutes = Clamp(J.Int(root, "finishedKeepMinutes", set.FinishedKeepMinutes), 0, 10080);
            ArrayList tools = J.Arr(Get(root, "tools"));
            if (tools == null) return set;
            foreach (object item in tools)
            {
                Dictionary<string, object> o = J.Obj(item);
                if (o == null) continue;
                ToolRule t = new ToolRule();
                t.Id = J.Str(o, "id", "").Trim().ToLowerInvariant();
                t.Label = J.Str(o, "label", t.Id);
                if (t.Id.Length == 0) continue;
                t.Guis = J.StrArray(o, "guis");
                t.Workers = J.StrArray(o, "workers");
                t.Launchers = J.StrArray(o, "launchers");
                t.Engines = J.StrArray(o, "engines");
                t.ProjectExtensions = J.StrArray(o, "projectExtensions");
                t.ProjectRegex = J.Str(o, "projectRegex", null);
                t.ProjectAltRegex = J.Str(o, "projectAltRegex", null);
                t.WorkerCommandRegex = J.Str(o, "workerCommandRegex", null);
                t.GroupByParent = J.Bool(o, "groupByParent", false);
                List<Regex> workerPatterns = new List<Regex>();
                ArrayList patterns = J.Arr(Get(o, "workerPatterns"));
                if (patterns != null)
                {
                    foreach (object pi in patterns)
                    {
                        string pattern = Convert.ToString(pi, CultureInfo.InvariantCulture);
                        if (String.IsNullOrEmpty(pattern)) continue;
                        try { workerPatterns.Add(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)); }
                        catch (ArgumentException) { }
                    }
                }
                t.WorkerPatterns = workerPatterns.ToArray();
                ArrayList versions = J.Arr(Get(o, "versions"));
                List<VersionRule> rules = new List<VersionRule>();
                if (versions != null)
                {
                    foreach (object vi in versions)
                    {
                        Dictionary<string, object> vo = J.Obj(vi);
                        if (vo == null) continue;
                        VersionRule vr = new VersionRule();
                        vr.Source = J.Str(vo, "source", "path").ToLowerInvariant();
                        vr.Pattern = J.Str(vo, "pattern", null);
                        vr.Format = J.Str(vo, "format", null);
                        if (String.IsNullOrEmpty(vr.Pattern)) continue;
                        try { vr.Re = new Regex(vr.Pattern, RegexOptions.CultureInvariant); }
                        catch (ArgumentException) { continue; }
                        Dictionary<string, object> map = J.Obj(Get(vo, "map"));
                        if (map != null)
                        {
                            vr.Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            foreach (KeyValuePair<string, object> kv in map)
                                vr.Map[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                        }
                        rules.Add(vr);
                    }
                }
                t.Versions = rules.ToArray();
                if (!String.IsNullOrEmpty(t.ProjectRegex))
                {
                    try { t.ProjectRe = new Regex(t.ProjectRegex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
                    catch (ArgumentException) { t.ProjectRe = null; }
                }
                else if (t.ProjectExtensions.Length > 0)
                {
                    t.ProjectRe = BuildProjectRegex(t.ProjectExtensions);
                }
                if (!String.IsNullOrEmpty(t.ProjectAltRegex))
                {
                    try { t.ProjectAltRe = new Regex(t.ProjectAltRegex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
                    catch (ArgumentException) { t.ProjectAltRe = null; }
                }
                if (!String.IsNullOrEmpty(t.WorkerCommandRegex))
                {
                    try { t.WorkerCommandRe = new Regex(t.WorkerCommandRegex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
                    catch (ArgumentException) { t.WorkerCommandRe = null; }
                }
                if (t.Workers.Length > 0 || t.WorkerPatterns.Length > 0) set.Tools.Add(t);
            }
            return set;
        }

        private static object Get(Dictionary<string, object> o, string key)
        {
            object v;
            return o != null && o.TryGetValue(key, out v) ? v : null;
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static Regex BuildProjectRegex(string[] extensions)
        {
            List<string> alts = new List<string>();
            foreach (string raw in extensions)
            {
                string ext = raw.Trim();
                if (ext.Length == 0) continue;
                if (!ext.StartsWith(".")) ext = "." + ext;
                alts.Add(Regex.Escape(ext));
            }
            if (alts.Count == 0) return null;
            string group = "(?:" + String.Join("|", alts.ToArray()) + ")";
            // Complete absolute path arguments only; window captions and guessed names are ignored.
            string pattern = "(?:(?:^|\\s)\"(?<p>[A-Za-z]:\\\\[^\"]+" + group + ")\"|(?:^|\\s)(?<p>[A-Za-z]:\\\\[^\\s\"]+" + group + ")(?=\\s|$))";
            try { return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
            catch (ArgumentException) { return null; }
        }

        /// <summary>Built-in defaults keep the tool usable before identify.json is tuned for a host.</summary>
        public static RuleSet Defaults()
        {
            RuleSet set = new RuleSet();
            set.Tools.Add(Hfss());
            set.Tools.Add(Cst());
            set.Tools.Add(Feko());
            set.Tools.Add(Comsol());
            foreach (ToolRule tool in set.Tools)
                if (tool.ProjectRe == null && tool.ProjectExtensions.Length > 0)
                    tool.ProjectRe = BuildProjectRegex(tool.ProjectExtensions);
            return set;
        }

        private static VersionRule V(string source, string pattern, string format, string[] keys, string[] values)
        {
            VersionRule v = new VersionRule();
            v.Source = source;
            v.Pattern = pattern;
            v.Format = format;
            v.Re = new Regex(pattern, RegexOptions.CultureInvariant);
            if (keys != null && values != null)
            {
                v.Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < keys.Length && i < values.Length; i++) v.Map[keys[i]] = values[i];
            }
            return v;
        }

        private static ToolRule Hfss()
        {
            ToolRule t = new ToolRule();
            t.Id = "hfss";
            t.Label = "HFSS";
            t.Guis = new string[] { "ansysedt.exe" };
            t.Workers = new string[] { "hf3d.exe" };
            t.Launchers = new string[] { "mpiexec.exe", "mpirun.exe" };
            t.Engines = new string[] { "hfsscomengine.exe" };
            t.ProjectExtensions = new string[] { ".aedt" };
            t.Versions = new VersionRule[] {
                V("path", @"(?i)\\v(2\d\d)\\", null,
                  new string[] { "211", "212", "221", "222", "231", "232", "241", "242", "251", "252", "261", "262" },
                  new string[] { "2021 R1", "2021 R2", "2022 R1", "2022 R2", "2023 R1", "2023 R2",
                                 "2024 R1", "2024 R2", "2025 R1", "2025 R2", "2026 R1", "2026 R2" }),
                V("path", @"(?i)AnsysEM(\d{2})\.(\d)", "{1}.{2}", null, null),
                V("path", @"(?i)HFSS(\d{2})\.(\d)", "{1}.{2}", null, null),
                V("file", @"^(\d{4})\.(\d+)\.", "{1} R{2}", null, null)
            };
            return t;
        }

        private static ToolRule Cst()
        {
            ToolRule t = new ToolRule();
            t.Id = "cst";
            t.Label = "CST";
            t.Guis = new string[] {
                "cst design environment_amd64.exe", "cst design environment.exe"
            };
            t.Workers = new string[] {
                "solver_hf_td_amd64.exe", "solver_hf_tet_fd_amd64.exe", "solver_hf_hex_fd_amd64.exe",
                "solver_hf_tlm_amd64.exe", "esolver_amd64.exe", "solver_hf_int_fd_amd64.exe"
            };
            t.WorkerPatterns = new Regex[] {
                new Regex(@"^solver_(hf|lf|eqs|se|sj|sh|temp|pp)_.*_amd64\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            };
            t.Launchers = new string[] { "mpiexec.exe", "mpirun.exe", "mpiexec.hydra.exe" };
            t.Engines = new string[0];
            t.ProjectExtensions = new string[] { ".cst" };
            t.Versions = new VersionRule[] {
                V("path", @"(?i)CST(?:\s+STUDIO\s+SUITE|\s+DESIGN\s+ENVIRONMENT)\s+(20\d\d)", "{1}", null, null),
                V("path", @"(?i)CST\s+Studio\s+Suite\s+(20\d\d)", "{1}", null, null),
                V("file", @"^(20\d\d)\.", "{1}", null, null)
            };
            return t;
        }

        private static ToolRule Feko()
        {
            ToolRule t = new ToolRule();
            t.Id = "feko";
            t.Label = "FEKO";
            t.Guis = new string[] { "cadfeko.exe", "editfeko.exe" };
            t.Workers = new string[] { "feko.exe", "prefeko.exe", "optfeko.exe", "adaptfeko.exe", "cadfeko_batch.exe" };
            t.WorkerPatterns = new Regex[] {
                new Regex(@"^feko_(?!launcher|update).*\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            };
            t.Launchers = new string[] { "runfeko.exe", "mpiexec.exe", "mpirun.exe", "mpiexec.hydra.exe" };
            t.Engines = new string[0];
            t.ProjectExtensions = new string[] { ".cfx" };
            t.ProjectAltRegex = @"(?i)(?:^|\s)(?<p>[A-Za-z0-9_.\-]+)\s+--run-from-gui";
            t.ProjectAltRe = new Regex(t.ProjectAltRegex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            t.Versions = new VersionRule[] {
                V("path", @"(?i)Altair\\(20\d\d(?:\.\d+)?)", "{1}", null, null),
                V("path", @"(?i)FEKO[^\\/]*?(20\d\d(?:\.\d+)?)", "{1}", null, null),
                V("file", @"^(20\d\d(?:\.\d+)?)", "{1}", null, null)
            };
            return t;
        }

        private static ToolRule Comsol()
        {
            ToolRule t = new ToolRule();
            t.Id = "comsol";
            t.Label = "COMSOL";
            t.Guis = new string[] { "comsol.exe", "comsolmphserver.exe" };
            t.Workers = new string[] { "comsolbatch.exe", "comsolclusterbatch.exe" };
            t.WorkerCommandRegex = @"(?i)(?:^|\s)(?:-inputfile|-batchlog|-outputfile|-batch|batch)\b";
            t.WorkerCommandRe = new Regex(t.WorkerCommandRegex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            t.Launchers = new string[] { "mpiexec.exe", "mpirun.exe", "mpiexec.hydra.exe" };
            t.Engines = new string[0];
            t.ProjectExtensions = new string[] { ".mph" };
            t.Versions = new VersionRule[] {
                V("path", @"(?i)COMSOL(\d{2})", null,
                  new string[] { "50", "51", "52", "53", "54", "55", "56", "60", "61", "62", "63", "64", "65" },
                  new string[] { "5.0", "5.1", "5.2", "5.3", "5.4", "5.5", "5.6", "6.0", "6.1", "6.2", "6.3", "6.4", "6.5" }),
                V("file", @"^(\d+)\.(\d+)", "{1}.{2}", null, null)
            };
            return t;
        }
    }
}
