using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace SimTaskWidget
{
    internal sealed class Report
    {
        public string File;
        public string Id;
        public string Title;
        public string Device;
        public string Tool;
        public string Status;
        public string Content;
        public string Unit;
        public string Step;
        public string Project;
        public DateTimeOffset Updated;
        public int Completed = -1;
        public int Total = -1;
        public int RunPid;
        public long RunBornMs;
    }

    internal sealed class QueueReadResult
    {
        public List<Report> Reports = new List<Report>();
        public List<string> Warnings = new List<string>();
        public string Error;
        public bool DirectoryMissing;
    }

    /// <summary>
    /// Reads the existing simulation task-report format (one JSON per run) and
    /// validates it the same way the desktop board does. Reports are optional.
    /// </summary>
    internal static class QueueSource
    {
        public const int MaxBytes = 256 * 1024;
        private static readonly HashSet<string> Statuses = new HashSet<string>(StringComparer.Ordinal)
        {
            "queued", "running", "postprocessing", "blocked", "failed", "done", "cancelled"
        };
        private static readonly Regex OffsetSuffix = new Regex(@"(Z|[+-]\d{2}:?\d{2})\s*$", RegexOptions.CultureInvariant);

        public static QueueReadResult Read(string directory)
        {
            QueueReadResult result = new QueueReadResult();
            if (String.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                result.DirectoryMissing = true;
                return result;
            }
            string[] files;
            try { files = Directory.GetFiles(directory, "*.json"); }
            catch (Exception ex)
            {
                result.Error = "回报目录不可读：" + ex.Message;
                return result;
            }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in files)
            {
                try
                {
                    Report report = Parse(file);
                    if (!seen.Add(report.Id))
                    {
                        result.Warnings.Add(Path.GetFileName(file) + "：任务 ID 重复（" + report.Id + "），已忽略后一个");
                        continue;
                    }
                    result.Reports.Add(report);
                }
                catch (Exception ex)
                {
                    result.Warnings.Add(Path.GetFileName(file) + "：" + ex.Message);
                }
            }
            if (result.Warnings.Count > 0)
                result.Error = result.Warnings.Count + " 个回报无效（首个：" + result.Warnings[0] + "）";
            return result;
        }

        internal static Report Parse(string path)
        {
            FileInfo info = new FileInfo(path);
            if (info.Length > MaxBytes) throw new InvalidDataException("文件超过 " + (MaxBytes / 1024) + " KB");
            string text = File.ReadAllText(path, System.Text.Encoding.UTF8);
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            Dictionary<string, object> job;
            try { job = serializer.Deserialize<Dictionary<string, object>>(text); }
            catch (Exception) { throw new InvalidDataException("不是有效 JSON"); }
            if (job == null) throw new InvalidDataException("不是 JSON 对象");

            Report r = new Report();
            r.File = path;
            r.Id = RequireText(job, "id");
            r.Title = RequireText(job, "title");
            r.Device = RequireText(job, "device");
            r.Status = RequireText(job, "status");
            if (!Statuses.Contains(r.Status)) throw new InvalidDataException("未知状态 " + r.Status);
            r.Content = RequireText(job, "content");
            string updated = RequireText(job, "updated");
            if (!OffsetSuffix.IsMatch(updated)) throw new InvalidDataException("updated 需要包含时区");
            try { r.Updated = DateTimeOffset.Parse(updated, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind); }
            catch (FormatException) { throw new InvalidDataException("updated 时间格式无效"); }

            r.Tool = OptionalText(job, "tool");
            r.Unit = OptionalText(job, "unit");
            r.Step = OptionalText(job, "step");
            r.Project = OptionalText(job, "project");

            int? done = OptionalInt(job, "completed");
            int? total = OptionalInt(job, "total");
            if (done != null || total != null)
            {
                if (done == null || total == null) throw new InvalidDataException("completed / total 需要成对出现");
                if (total.Value < 1 || done.Value < 0 || done.Value > total.Value)
                    throw new InvalidDataException("completed / total 计数无效");
                r.Completed = done.Value;
                r.Total = total.Value;
            }

            object runObj;
            if (job.TryGetValue("run", out runObj))
            {
                Dictionary<string, object> run = runObj as Dictionary<string, object>;
                if (run == null) throw new InvalidDataException("run 应为对象");
                int? pid = OptionalInt(run, "pid");
                if (pid == null || pid.Value <= 0) throw new InvalidDataException("run.pid 无效");
                r.RunPid = pid.Value;
                long? born = OptionalLong(run, "born");
                if (born != null) r.RunBornMs = born.Value;
            }
            return r;
        }

        private static string RequireText(Dictionary<string, object> job, string key)
        {
            string value = OptionalText(job, key);
            if (String.IsNullOrEmpty(value) || value.Trim().Length == 0)
                throw new InvalidDataException("缺少 " + key);
            return value;
        }

        private static string OptionalText(Dictionary<string, object> job, string key)
        {
            object value;
            if (!job.TryGetValue(key, out value) || value == null) return "";
            string text = value as string;
            if (text == null) throw new InvalidDataException(key + " 应为文本");
            return text;
        }

        private static int? OptionalInt(Dictionary<string, object> job, string key)
        {
            object value;
            if (!job.TryGetValue(key, out value) || value == null) return null;
            try { return Convert.ToInt32(value, CultureInfo.InvariantCulture); }
            catch (Exception) { throw new InvalidDataException(key + " 应为整数"); }
        }

        private static long? OptionalLong(Dictionary<string, object> job, string key)
        {
            object value;
            if (!job.TryGetValue(key, out value) || value == null) return null;
            try { return Convert.ToInt64(value, CultureInfo.InvariantCulture); }
            catch (Exception) { throw new InvalidDataException(key + " 应为整数"); }
        }

        internal static string StatusText(string status)
        {
            switch (status)
            {
                case "queued": return "排队中";
                case "running": return "求解中";
                case "postprocessing": return "后处理";
                case "blocked": return "受阻";
                case "failed": return "失败";
                case "done": return "已完成";
                case "cancelled": return "已取消";
                default: return status;
            }
        }

        internal static string StatusKey(string status)
        {
            switch (status)
            {
                case "queued": return "queued";
                case "running": return "running";
                case "postprocessing": return "post";
                case "blocked": return "blocked";
                case "failed": return "failed";
                case "done": return "done";
                case "cancelled": return "cancelled";
                default: return "queued";
            }
        }
    }
}
