using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace SimTaskWidget
{
    /// <summary>
    /// Persists the last activity time per GUI process so a widget restart does
    /// not turn a GUI that just finished a long solve into an immediate
    /// "idle for days" warning.
    /// </summary>
    internal static class GuiActivityStore
    {
        public static string FilePath
        {
            get { return Path.Combine(Config.DirectoryPath, "gui-activity.txt"); }
        }

        public static Dictionary<string, long> Load()
        {
            Dictionary<string, long> result = new Dictionary<string, long>(StringComparer.Ordinal);
            try
            {
                if (!File.Exists(FilePath)) return result;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length != 3) continue;
                    long started, last;
                    if (!Int64.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out started)) continue;
                    if (!Int64.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out last)) continue;
                    result[parts[0] + "|" + started.ToString(CultureInfo.InvariantCulture)] = last;
                }
            }
            catch (Exception) { }
            return result;
        }

        public static void Save(Snapshot snapshot)
        {
            if (snapshot == null) return;
            try
            {
                List<string> lines = new List<string>();
                foreach (GuiInfo gui in snapshot.IdleGuis)
                {
                    if (gui.Pid == 0 || gui.StartedMs <= 0 || gui.IdleSinceMs <= 0) continue;
                    lines.Add(gui.Pid.ToString(CultureInfo.InvariantCulture) + "\t" +
                              gui.StartedMs.ToString(CultureInfo.InvariantCulture) + "\t" +
                              gui.IdleSinceMs.ToString(CultureInfo.InvariantCulture));
                }
                if (!Directory.Exists(Config.DirectoryPath)) Directory.CreateDirectory(Config.DirectoryPath);
                File.WriteAllLines(FilePath, lines.ToArray());
            }
            catch (Exception) { }
        }

        public static string Key(int pid, long startedMs)
        {
            return pid.ToString(CultureInfo.InvariantCulture) + "|" + startedMs.ToString(CultureInfo.InvariantCulture);
        }
    }
}
