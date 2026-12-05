using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace SimTaskWidget.Tests
{
    /// <summary>
    /// Test-only process tree with configurable names. Used to exercise the real
    /// WMI scanner and grouping without launching simulation software.
    /// </summary>
    internal static class FakeTree
    {
        private static int Main(string[] args)
        {
            string role = Arg(args, "role", "root");
            string dir = Arg(args, "dir", Path.Combine(Path.GetTempPath(), "simwidget-faketree"));
            string self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (role == "root")
            {
                Start(dir, self, "fakegui.exe", "role=gui dir=\"" + dir + "\"");
                Thread.Sleep(150000);
            }
            else if (role == "gui")
            {
                Start(dir, self, "fakeengine.exe", "role=engine dir=\"" + dir + "\"");
                Thread.Sleep(140000);
            }
            else if (role == "engine")
            {
                Start(dir, self, "fakempi.exe", "role=mpi dir=\"" + dir + "\" idx=0");
                Start(dir, self, "fakempi.exe", "role=mpi dir=\"" + dir + "\" idx=1");
                Thread.Sleep(130000);
            }
            else if (role == "mpi")
            {
                for (int i = 0; i < 3; i++)
                    Start(dir, self, "fakeworker.exe",
                        "role=worker dir=\"" + dir + "\" -ng -batch \"D:\\fake\\ProjectA.aedt\"");
                Thread.Sleep(120000);
            }
            else
            {
                Thread.Sleep(110000);
            }
            return 0;
        }

        private static string Arg(string[] args, string key, string fallback)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == key + "=" && i + 1 < args.Length) return args[i + 1];
                if (args[i].StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                    return args[i].Substring(key.Length + 1);
            }
            return fallback;
        }

        private static void Start(string dir, string self, string name, string args)
        {
            string bin = Path.Combine(dir, "FakeTool 2024", "bin");
            if (!Directory.Exists(bin)) Directory.CreateDirectory(bin);
            string path = Path.Combine(bin, name);
            try { File.Copy(self, path, true); }
            catch (IOException) { }
            ProcessStartInfo info = new ProcessStartInfo(path, args);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            Process.Start(info);
        }
    }
}
