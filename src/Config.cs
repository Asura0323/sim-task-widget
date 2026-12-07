using System;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace SimTaskWidget
{
    /// <summary>User settings in %APPDATA%\SimTaskWidget\config.xml (tolerant reader).</summary>
    internal sealed class Config
    {
        public int X = Int32.MinValue;
        public int Y = Int32.MinValue;
        public bool Expanded = true;
        public bool TopMost = true;
        public bool AutoStart = false;
        public bool ShowIdleGuis = true;
        public bool DebugLog = false;
        public int IdleWarnHours = 48;
        public int IdleHotHours = 168;
        public int IdleConfigVersion = 2;
        public string ReportsDirectory;

        public static string DirectoryPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimTaskWidget");
            }
        }

        public static string FilePath
        {
            get { return Path.Combine(DirectoryPath, "config.xml"); }
        }

        public static string DefaultReportsDirectory
        {
            get
            {
                string custom = Environment.GetEnvironmentVariable("SIMTASKWIDGET_REPORTS");
                if (!String.IsNullOrEmpty(custom))
                {
                    try { Directory.CreateDirectory(custom); return custom; }
                    catch (Exception) { }
                }
                string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reports");
                try
                {
                    if (!Directory.Exists(beside)) Directory.CreateDirectory(beside);
                    return beside;
                }
                catch (Exception) { }
                string local = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SimTaskWidget", "reports");
                try { if (!Directory.Exists(local)) Directory.CreateDirectory(local); }
                catch (Exception) { }
                return local;
            }
        }

        public static Config Load()
        {
            Config c = new Config();
            c.ReportsDirectory = DefaultReportsDirectory;
            try
            {
                if (!File.Exists(FilePath)) return c;
                XDocument doc = XDocument.Load(FilePath);
                XElement root = doc.Root;
                if (root == null) return c;
                c.X = GetInt(root, "x", c.X);
                c.Y = GetInt(root, "y", c.Y);
                // v0.1.0 wrote -1/-1 before the window was ever dragged.
                if (c.X == -1 && c.Y == -1) { c.X = Int32.MinValue; c.Y = Int32.MinValue; }
                c.Expanded = GetBool(root, "expanded", c.Expanded);
                c.TopMost = GetBool(root, "topMost", c.TopMost);
                c.AutoStart = GetBool(root, "autoStart", c.AutoStart);
                c.ShowIdleGuis = GetBool(root, "showIdleGuis", c.ShowIdleGuis);
                c.DebugLog = GetBool(root, "debugLog", c.DebugLog);
                c.IdleWarnHours = GetInt(root, "idleWarnHours", c.IdleWarnHours);
                c.IdleHotHours = GetInt(root, "idleHotHours", c.IdleHotHours);
                c.IdleConfigVersion = GetInt(root, "idleConfigVersion", 1);
                bool migrated = false;
                // Migrate v0.1.x defaults (8/24) once; a later explicit 8/24 is respected.
                if (c.IdleConfigVersion < 2)
                {
                    if (c.IdleWarnHours == 8 && c.IdleHotHours == 24)
                    {
                        c.IdleWarnHours = 48;
                        c.IdleHotHours = 168;
                    }
                    c.IdleConfigVersion = 2;
                    migrated = true;
                }
                if (c.IdleWarnHours < 0) c.IdleWarnHours = 0;
                if (c.IdleHotHours < 0) c.IdleHotHours = 0;
                if (c.IdleHotHours > 0 && c.IdleHotHours < c.IdleWarnHours) c.IdleHotHours = c.IdleWarnHours;
                if (migrated) c.Save();
            }
            catch (Exception) { }
            return c;
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(DirectoryPath)) Directory.CreateDirectory(DirectoryPath);
                XElement root = new XElement("config",
                    new XElement("x", X),
                    new XElement("y", Y),
                    new XElement("expanded", Expanded),
                    new XElement("topMost", TopMost),
                    new XElement("autoStart", AutoStart),
                    new XElement("showIdleGuis", ShowIdleGuis),
                    new XElement("debugLog", DebugLog),
                    new XElement("idleWarnHours", IdleWarnHours),
                    new XElement("idleHotHours", IdleHotHours),
                    new XElement("idleConfigVersion", IdleConfigVersion));
                root.Save(FilePath);
            }
            catch (Exception) { }
        }

        private static int GetInt(XElement root, string name, int fallback)
        {
            XElement e = root.Element(name);
            if (e == null) return fallback;
            int value;
            return Int32.TryParse(e.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        private static bool GetBool(XElement root, string name, bool fallback)
        {
            XElement e = root.Element(name);
            if (e == null) return fallback;
            bool value;
            return Boolean.TryParse(e.Value, out value) ? value : fallback;
        }

        private static string GetString(XElement root, string name, string fallback)
        {
            XElement e = root.Element(name);
            return e == null ? fallback : e.Value;
        }
    }
}
