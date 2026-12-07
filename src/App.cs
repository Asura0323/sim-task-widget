using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using SimTaskWidget.UI;

namespace SimTaskWidget
{
    /// <summary>Application host: tray icon, context menu, UI timer and collector.</summary>
    internal sealed class App : ApplicationContext
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "SimTaskWidget";

        private readonly Config _config;
        private readonly RuleSet _rules;
        private readonly Collector _collector;
        private readonly WidgetForm _widget;
        private readonly NotifyIcon _tray;
        private readonly ContextMenuStrip _menu;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly bool _demo;
        private Icon _icon;
        private int _diagnosing;
        private Snapshot _demoSnapshot;
        private bool _exiting;

        public App(bool demo)
        {
            _demo = demo;
            _config = Config.Load();
            _rules = RuleSet.Load();
            _collector = new Collector(_config, _rules);
            _icon = CreateIcon();
            _widget = new WidgetForm(_config);
            _widget.MenuProvider = GetMenu;
            _widget.OpenReportsRequested += OpenReportsFolder;
            _widget.SettingsChanged += ApplyMenuState;
            _widget.Show();

            _menu = BuildMenu();
            _tray = new NotifyIcon();
            _tray.Icon = _icon;
            _tray.Text = "仿真任务悬浮窗";
            _tray.Visible = true;
            _tray.ContextMenuStrip = _menu;
            _tray.MouseClick += OnTrayClick;

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 500;
            _timer.Tick += OnTick;
            _timer.Start();
            if (demo)
            {
                _demoSnapshot = BuildDemoSnapshot();
                _widget.SetExpanded(true);
            }
            else
            {
                _collector.Start();
            }
            OnTick(null, EventArgs.Empty);
        }

        private void OnTrayClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) ToggleWidget();
        }

        private void ToggleWidget()
        {
            if (_widget.Visible) _widget.Hide();
            else RestoreWidget();
        }

        private void RestoreWidget()
        {
            _widget.ShowRestored();
            _widget.Invalidate();
        }

        private void OnTick(object sender, EventArgs e)
        {
            try
            {
                Snapshot snapshot = _demo ? _demoSnapshot : _collector.Latest;
                _widget.UpdateData(snapshot);
                _widget.EnsureTopMost();
                UpdateTrayText(snapshot);
            }
            catch (Exception ex)
            {
                Log("tick: " + ex.Message);
            }
        }

        private void UpdateTrayText(Snapshot snapshot)
        {
            int idle = snapshot == null ? 0 : snapshot.IdleGuis.Count;
            string text;
            if (snapshot == null) text = "仿真任务悬浮窗 · 启动中";
            else if (!snapshot.Ok) text = "仿真任务悬浮窗 · 采集异常";
            else if (snapshot.Running == 0 && snapshot.Cpu == 0 && snapshot.Queued == 0 && idle == 0) text = "仿真任务悬浮窗 · 无求解";
            else
            {
                text = "仿真任务悬浮窗 · 求解 " + snapshot.Running;
                if (snapshot.Cpu > 0) text += " · 计算 " + snapshot.Cpu;
                if (snapshot.Queued > 0) text += " · 排队 " + snapshot.Queued;
                if (idle > 0) text += " · 空闲 " + idle;
            }
            if (text.Length > 63) text = text.Substring(0, 63);
            if (_tray.Text != text) _tray.Text = text;
        }

        private ContextMenuStrip GetMenu() { return _menu; }

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.Opening += delegate { ApplyMenuState(); };

            menu.Items.Add(Item("显示/隐藏悬浮窗", "toggle", delegate { ToggleWidget(); }));
            menu.Items.Add(Item("展开/收起", null, delegate { _widget.ToggleExpanded(); RestoreWidget(); }));
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem top = new ToolStripMenuItem("窗口置顶");
            top.Tag = "top";
            top.Click += delegate { ToggleTopMost(); };
            menu.Items.Add(top);
            menu.Items.Add(Item("打开任务回报目录", null, delegate { OpenReportsFolder(); }));
            menu.Items.Add(Item("生成采集诊断…", null, delegate { RunDiagnose(); }));
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem auto = new ToolStripMenuItem("开机自启动");
            auto.Tag = "autostart";
            auto.Click += delegate { ToggleAutoStart(); };
            menu.Items.Add(auto);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item("退出", null, delegate { ExitApp(); }));
            return menu;
        }

        private void ApplyMenuState()
        {
            if (_menu == null) return;
            foreach (ToolStripItem item in _menu.Items)
            {
                ToolStripMenuItem menuItem = item as ToolStripMenuItem;
                if (menuItem == null) continue;
                string tag = menuItem.Tag as string;
                if (tag == "top") menuItem.Checked = _config.TopMost;
                else if (tag == "autostart") menuItem.Checked = AutoStartEnabled;
                else if (tag == "toggle") menuItem.Text = _widget.Visible ? "隐藏悬浮窗" : "显示悬浮窗";
            }
        }

        private void ToggleTopMost()
        {
            _config.TopMost = !_config.TopMost;
            _widget.TopMost = _config.TopMost;
            _widget.EnsureTopMost();
            _config.Save();
            _widget.Invalidate();
            ApplyMenuState();
        }

        private void ToggleAutoStart()
        {
            bool wanted = !AutoStartEnabled;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null)
                    {
                        if (wanted)
                            key.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\"");
                        else
                            key.DeleteValue(RunValueName, false);
                    }
                }
                _config.AutoStart = wanted;
                _config.Save();
            }
            catch (Exception ex) { Log("autostart: " + ex.Message); }
            ApplyMenuState();
        }

        private static bool AutoStartEnabled
        {
            get
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                        return key != null && key.GetValue(RunValueName) != null;
                }
                catch (Exception) { return false; }
            }
        }

        private void OpenReportsFolder()
        {
            try
            {
                string dir = _config.ReportsDirectory;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { Log("open reports: " + ex.Message); }
        }

        private void RunDiagnose()
        {
            if (Interlocked.Exchange(ref _diagnosing, 1) == 1) return;
            Cursor.Current = Cursors.WaitCursor;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string path = null;
                string error = null;
                try { path = Diagnose.Write(_rules, _config, 8, _collector.Latest); }
                catch (Exception ex) { error = ex.Message; }

                try
                {
                    _widget.BeginInvoke(new Action(delegate
                    {
                        Interlocked.Exchange(ref _diagnosing, 0);
                        Cursor.Current = Cursors.Default;
                        if (!String.IsNullOrEmpty(error))
                            MessageBox.Show("采集诊断失败：" + error, "仿真任务悬浮窗", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        else if (!String.IsNullOrEmpty(path))
                        {
                            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); }
                            catch (Exception) { }
                        }
                    }));
                }
                catch (Exception) { Interlocked.Exchange(ref _diagnosing, 0); }
            });
        }

        private void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
            _config.Save();
            _timer.Stop();
            _collector.Stop();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            if (_widget != null) _widget.Dispose();
            if (_icon != null) { _icon.Dispose(); _icon = null; }
            ExitThread();
        }

        private static ToolStripMenuItem Item(string text, string tag, EventHandler click)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Tag = tag;
            if (click != null) item.Click += click;
            return item;
        }

        private static Icon CreateIcon()
        {
            using (Bitmap bitmap = new Bitmap(16, 16))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.FromArgb(27, 28, 33));
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(110, 214, 126)))
                    {
                        g.FillRectangle(b, 2, 9, 3, 5);
                        g.FillRectangle(b, 6, 5, 3, 9);
                        g.FillRectangle(b, 10, 2, 3, 12);
                    }
                }
                return Icon.FromHandle(bitmap.GetHicon());
            }
        }

        private static Snapshot BuildDemoSnapshot()
        {
            long now = Collector.NowMs;
            Snapshot snapshot = new Snapshot();
            snapshot.Seq = 1;
            snapshot.AtMs = now;
            snapshot.Ok = true;
            snapshot.LastOkAtMs = now;
            snapshot.Running = 3;
            snapshot.Queued = 1;

            TaskRow a = new TaskRow();
            a.Key = "demo:hfss";
            a.Tool = "HFSS";
            a.Version = "2026 R1";
            a.Project = "Coupler.aedt";
            a.Title = "Coupler.aedt";
            a.GroupText = "组 PID 23364 · 5 进程";
            a.Status = "求解中";
            a.StatusKey = "running";
            a.StartedMs = now - 15 * 60000;
            a.LastSeenMs = now - 1000;
            a.Source = "auto";
            snapshot.Rows.Add(a);

            TaskRow b = new TaskRow();
            b.Key = "demo:cst";
            b.Tool = "CST";
            b.Version = "2022";
            b.Project = "horn_array.cst";
            b.Title = "horn_array.cst";
            b.GroupText = "组 PID 18012 · 3 进程";
            b.Status = "求解中";
            b.StatusKey = "running";
            b.StartedMs = now - 42 * 1000;
            b.LastSeenMs = now - 1500;
            b.Source = "auto";
            snapshot.Rows.Add(b);

            TaskRow g = new TaskRow();
            g.Key = "demo:feko";
            g.Tool = "FEKO";
            g.Version = "2021.1";
            g.Project = "array2";
            g.Title = "array2";
            g.GroupText = "组 PID 22432 · 8 进程";
            g.Status = "求解中";
            g.StatusKey = "running";
            g.StartedMs = now - 32 * 60000;
            g.LastSeenMs = now - 800;
            g.Source = "auto";
            snapshot.Rows.Add(g);

            TaskRow c = new TaskRow();
            c.Key = "run:demo-feko";
            c.Tool = "FEKO";
            c.Title = "反射面阵列 · 扫频";
            c.Status = "排队中";
            c.StatusKey = "queued";
            c.UpdatedMs = now - 3 * 60000;
            c.Source = "report";
            c.Completed = 0;
            c.Total = 12;
            c.Unit = "频点";
            c.Detail = "等待前序任务结束";
            snapshot.Rows.Add(c);

            GuiInfo g1 = new GuiInfo();
            g1.Tool = "HFSS";
            g1.Version = "2022 R1";
            g1.Project = "dual_pol_array.aedt";
            g1.Pid = 6712;
            g1.StartedMs = now - 3 * 86400000L;
            snapshot.IdleGuis.Add(g1);

            GuiInfo g2 = new GuiInfo();
            g2.Tool = "HFSS";
            g2.Version = "2022 R1";
            g2.Project = "12array.aedt";
            g2.Pid = 14776;
            g2.StartedMs = now - 8 * 3600000L;
            snapshot.IdleGuis.Add(g2);

            GuiInfo g3 = new GuiInfo();
            g3.Tool = "FEKO";
            g3.Version = "2021.1";
            g3.Project = "array2";
            g3.Pid = 17148;
            g3.StartedMs = now - 2 * 86400000L;
            snapshot.IdleGuis.Add(g3);
            return snapshot;
        }

        private void Log(string line)
        {
            if (!_config.DebugLog) return;
            try
            {
                string dir = Config.DirectoryPath;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "log.txt"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + Environment.NewLine);
            }
            catch (Exception) { }
        }
    }
}
