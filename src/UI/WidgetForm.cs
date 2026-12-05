using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SimTaskWidget.UI
{
    /// <summary>
    /// Desktop floating widget: compact counters when collapsed, task list when
    /// expanded. Draggable, pin-able, tray-restorable.
    /// </summary>
    internal sealed class WidgetForm : Form
    {
        private const int WM_NCLBUTTONDOWN = 0xA1;
        private const int HTCAPTION = 2;
        private const int WM_EXITSIZEMOVE = 0x0232;
        private const int WM_DISPLAYCHANGE = 0x007E;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TOPMOST = 0x00000008;

        private static readonly Color Bg = Color.FromArgb(27, 28, 33);
        private static readonly Color HeaderBg = Color.FromArgb(33, 34, 40);
        private static readonly Color Border = Color.FromArgb(58, 61, 70);
        private static readonly Color TextMain = Color.FromArgb(236, 238, 245);
        private static readonly Color TextSub = Color.FromArgb(154, 160, 172);
        private static readonly Color TextDim = Color.FromArgb(120, 125, 137);
        private static readonly Color Accent = Color.FromArgb(110, 214, 126);
        private static readonly Color Warn = Color.FromArgb(255, 118, 118);

        private readonly Config _cfg;
        private readonly TaskList _list;
        private Snapshot _snapshot;
        private int _lastSeq = -1;
        private float _scale = 1f;
        private Font _fontTitle;
        private Font _fontBody;
        private Rectangle _pinRect;
        private Rectangle _collapseRect;
        private bool _pinHover;
        private bool _collapseHover;
        private bool _dragging;
        private bool _dragMoved;
        private Point _pressScreen;
        private Point _dragOrigin;

        public Func<ContextMenuStrip> MenuProvider;
        public event Action SettingsChanged;
        public event Action OpenReportsRequested;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            EnsureTopMost();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW;
                // Some hosts ignore later SetWindowPos(HWND_TOPMOST) calls, so the
                // initial topmost state is part of window creation.
                if (_cfg != null && _cfg.TopMost) cp.ExStyle |= WS_EX_TOPMOST;
                return cp;
            }
        }

        public WidgetForm(Config cfg)
        {
            _cfg = cfg;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = cfg.TopMost;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            Text = "仿真任务悬浮窗";
            BackColor = Bg;
            // Note: Form.Opacity makes the window layered and drops WS_EX_TOPMOST on
            // some builds, so the widget stays opaque and uses solid colors.

            _list = new TaskList();
            Controls.Add(_list);
            _list.Visible = false;
            _list.DoubleClick += delegate { if (OpenReportsRequested != null) OpenReportsRequested(); };

            RecalculateScale();
            _list.SetIdleThresholds(_cfg.IdleWarnHours, _cfg.IdleHotHours);
            PlaceInitial();
            ApplyLayout(false);
            SystemEvents.SessionSwitch += OnSessionChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        }

        // ---------- data ----------

        public void UpdateData(Snapshot snapshot)
        {
            if (snapshot == null) return;
            _snapshot = snapshot;
            _list.UpdateData(snapshot, Collector.NowMs);
            if (snapshot.Seq != _lastSeq)
            {
                _lastSeq = snapshot.Seq;
                if (_cfg.Expanded) ApplyLayout(false);
            }
            Invalidate();
        }

        public int RunningCount { get { return _snapshot == null ? 0 : _snapshot.Running; } }
        public int QueuedCount { get { return _snapshot == null ? 0 : _snapshot.Queued; } }
        public int IdleCount { get { return _snapshot == null ? 0 : _snapshot.IdleGuis.Count; } }
        public int CpuCount { get { return _snapshot == null ? 0 : _snapshot.Cpu; } }

        private string HeaderText()
        {
            if (_snapshot == null) return "启动中";
            if (!_snapshot.Ok) return "采集异常";
            List<string> parts = new List<string>();
            if (RunningCount > 0) parts.Add("求解 " + RunningCount);
            if (CpuCount > 0) parts.Add("计算 " + CpuCount);
            if (QueuedCount > 0) parts.Add("排队 " + QueuedCount);
            if (IdleCount > 0) parts.Add("空闲 " + IdleCount);
            return parts.Count == 0 ? "无求解" : String.Join(" · ", parts.ToArray());
        }

        // ---------- window geometry ----------

        private int HeaderHeight { get { return (int)(42 * _scale); } }
        private int CollapsedWidth { get { return (int)(280 * _scale); } }
        private int CollapsedHeight { get { return (int)(40 * _scale); } }
        private int ExpandedWidth { get { return (int)(400 * _scale); } }

        private int MaxListHeight
        {
            get
            {
                Rectangle area = Screen.FromPoint(new Point(Location.X + Width / 2, Location.Y + Height / 2)).WorkingArea;
                int available = area.Height - HeaderHeight - (int)(16 * _scale);
                int max = (int)(360 * _scale);
                if (available < max) max = available;
                int min = (int)(56 * _scale);
                if (max < min) max = min;
                return max;
            }
        }

        private void RecalculateScale()
        {
            using (Graphics g = CreateGraphics())
                _scale = g.DpiX / 96f;
            if (_scale < 0.8f) _scale = 0.8f;
            if (_scale > 3f) _scale = 3f;
            if (_fontTitle != null) { _fontTitle.Dispose(); _fontTitle = null; }
            if (_fontBody != null) { _fontBody.Dispose(); _fontBody = null; }
            _fontTitle = new Font("Microsoft YaHei UI", 13f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontBody = new Font("Microsoft YaHei UI", 11.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _list.SetScale(_scale);
        }

        private void PlaceInitial()
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            if (_cfg.X != Int32.MinValue && _cfg.Y != Int32.MinValue)
            {
                Location = new Point(_cfg.X, _cfg.Y);
                ClampToScreen();
            }
            else
            {
                int width = _cfg.Expanded ? ExpandedWidth : CollapsedWidth;
                Location = new Point(area.Right - width - (int)(24 * _scale), area.Top + (int)(24 * _scale));
            }
        }

        public void ClampToScreen()
        {
            Rectangle area = Screen.FromPoint(new Point(Location.X + Width / 2, Location.Y + Height / 2)).WorkingArea;
            int x = Location.X;
            int y = Location.Y;
            if (x + Width > area.Right) x = area.Right - Width;
            if (y + Height > area.Bottom) y = area.Bottom - Height;
            if (x < area.Left) x = area.Left;
            if (y < area.Top) y = area.Top;
            if (x != Location.X || y != Location.Y) Location = new Point(x, y);
        }

        public void SetExpanded(bool expanded)
        {
            if (_cfg.Expanded == expanded) return;
            _cfg.Expanded = expanded;
            ApplyLayout(true);
            _cfg.X = Location.X;
            _cfg.Y = Location.Y;
            _cfg.Save();
            if (SettingsChanged != null) SettingsChanged();
        }

        public void ToggleExpanded() { SetExpanded(!_cfg.Expanded); }

        private void ApplyLayout(bool reposition)
        {
            int x = Location.X;
            int y = Location.Y;
            int right = x + Width;
            int width, height;
            if (_cfg.Expanded)
            {
                int listHeight = _list.ContentHeight();
                if (listHeight > MaxListHeight) listHeight = MaxListHeight;
                if (listHeight < (int)(56 * _scale)) listHeight = (int)(56 * _scale);
                width = ExpandedWidth;
                height = HeaderHeight + listHeight + (int)(8 * _scale);
                _list.Bounds = new Rectangle((int)(6 * _scale), HeaderHeight + (int)(2 * _scale),
                    width - (int)(12 * _scale), listHeight);
                _list.Visible = true;
            }
            else
            {
                width = CollapsedWidth;
                height = CollapsedHeight;
                _list.Visible = false;
            }
            if (Width != width || Height != height) ClientSize = new Size(width, height);
            UpdateRegion();
            if (reposition)
            {
                // Keep the right edge stable when expanding/collapsing at the screen edge.
                Location = new Point(right - width, y);
            }
            ClampToScreen();
            LayoutButtons();
        }

        private void LayoutButtons()
        {
            if (!_cfg.Expanded) { _pinRect = Rectangle.Empty; _collapseRect = Rectangle.Empty; return; }
            int size = (int)(24 * _scale);
            int right = Width - (int)(10 * _scale);
            _collapseRect = new Rectangle(right - size, (HeaderHeight - size) / 2, size, size);
            _pinRect = new Rectangle(right - size * 2 - (int)(2 * _scale), (HeaderHeight - size) / 2, size, size);
        }

        private void UpdateRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath path = TaskList.RoundRect(new Rectangle(0, 0, Width, Height), (int)(10 * _scale)))
            {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateRegion();
            LayoutButtons();
        }

        // ---------- painting ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (SolidBrush bg = new SolidBrush(Bg))
                g.FillRectangle(bg, ClientRectangle);

            Rectangle header;
            if (_cfg.Expanded)
                header = new Rectangle(0, 0, Width, HeaderHeight);
            else
                header = new Rectangle(0, 0, Width, Height);

            using (SolidBrush hb = new SolidBrush(HeaderBg))
                g.FillRectangle(hb, header);

            int pad = (int)(12 * _scale);
            int glyph = (int)(16 * _scale);
            DrawGlyph(g, pad, header.Top + (header.Height - glyph) / 2, glyph);

            int textLeft = pad + glyph + (int)(8 * _scale);
            int textRight = _cfg.Expanded ? _pinRect.Left - (int)(6 * _scale) : Width - (int)(30 * _scale);

            bool ok = _snapshot == null || _snapshot.Ok;
            Color stateColor = !ok ? Warn : (RunningCount > 0 ? Accent : TextDim);
            using (SolidBrush dot = new SolidBrush(stateColor))
            {
                int d = (int)(7 * _scale);
                g.FillEllipse(dot, textLeft, header.Top + (header.Height - d) / 2, d, d);
            }
            textLeft += (int)(13 * _scale);

            string text = HeaderText();

            Rectangle textRect = new Rectangle(textLeft, header.Top, Math.Max(10, textRight - textLeft), header.Height);
            TextRenderer.DrawText(g, text, _fontBody, textRect, !ok ? Warn : (_cfg.Expanded ? TextMain : TextSub),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            if (_cfg.Expanded) DrawExpandedHeader(g);
            else DrawChevron(g, Width - (int)(22 * _scale), header.Top + header.Height / 2, false);

            using (Pen border = new Pen(Border, Math.Max(1f, 1f * _scale)))
                g.DrawRectangle(border, 0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        }

        private void DrawExpandedHeader(Graphics g)
        {
            DrawChevron(g, _collapseRect.Left + _collapseRect.Width / 2, _collapseRect.Top + _collapseRect.Height / 2, true);
            if (_collapseHover)
                using (SolidBrush b = new SolidBrush(Color.FromArgb(45, 255, 255, 255)))
                using (GraphicsPath p = TaskList.RoundRect(_collapseRect, (int)(5 * _scale)))
                    g.FillPath(b, p);

            Color pinColor = _cfg.TopMost ? Accent : TextSub;
            if (_pinHover)
                using (SolidBrush b = new SolidBrush(Color.FromArgb(45, 255, 255, 255)))
                using (GraphicsPath p = TaskList.RoundRect(_pinRect, (int)(5 * _scale)))
                    g.FillPath(b, p);
            DrawPin(g, _pinRect.Left + _pinRect.Width / 2, _pinRect.Top + _pinRect.Height / 2, pinColor);
        }

        private void DrawGlyph(Graphics g, int x, int y, int size)
        {
            using (SolidBrush b = new SolidBrush(TextSub))
            {
                int barW = Math.Max(2, (int)(3 * _scale));
                int gap = Math.Max(1, (int)(2 * _scale));
                int h1 = (int)(size * 0.45f);
                int h2 = (int)(size * 0.7f);
                int h3 = size;
                g.FillRectangle(b, x, y + size - h1, barW, h1);
                g.FillRectangle(b, x + barW + gap, y + size - h2, barW, h2);
                g.FillRectangle(b, x + (barW + gap) * 2, y, barW, h3);
            }
        }

        private void DrawChevron(Graphics g, int cx, int cy, bool down)
        {
            int half = (int)(4 * _scale);
            using (Pen pen = new Pen(TextSub, Math.Max(1.4f, 1.6f * _scale)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (down)
                    g.DrawLines(pen, new Point[] {
                        new Point(cx - half, cy - half / 2), new Point(cx, cy + half / 2), new Point(cx + half, cy - half / 2) });
                else
                    g.DrawLines(pen, new Point[] {
                        new Point(cx - half, cy + half / 2), new Point(cx, cy - half / 2), new Point(cx + half, cy + half / 2) });
            }
        }

        private void DrawPin(Graphics g, int cx, int cy, Color color)
        {
            int r = (int)(3.2f * _scale);
            using (SolidBrush b = new SolidBrush(color))
                g.FillEllipse(b, cx - r, cy - r - (int)(4 * _scale), r * 2, r * 2);
            using (Pen pen = new Pen(color, Math.Max(1.2f, 1.4f * _scale)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, cx, cy - (int)(1 * _scale), cx, cy + (int)(5 * _scale));
            }
        }

        // ---------- interaction ----------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging && !_dragMoved)
            {
                Point now = Cursor.Position;
                if (Math.Abs(now.X - _pressScreen.X) > 3 || Math.Abs(now.Y - _pressScreen.Y) > 3)
                    _dragMoved = true;
            }
            if (_dragging && _dragMoved)
            {
                Point now = Cursor.Position;
                Location = new Point(_dragOrigin.X + now.X - _pressScreen.X,
                                     _dragOrigin.Y + now.Y - _pressScreen.Y);
            }
            bool pin = _pinRect.Contains(e.Location);
            bool collapse = _collapseRect.Contains(e.Location);
            if (pin != _pinHover || collapse != _collapseHover)
            {
                _pinHover = pin;
                _collapseHover = collapse;
                Cursor = pin || collapse ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_pinHover || _collapseHover)
            {
                _pinHover = false;
                _collapseHover = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                if (MenuProvider != null)
                {
                    ContextMenuStrip menu = MenuProvider();
                    if (menu != null) menu.Show(Cursor.Position);
                }
                return;
            }
            if (e.Button != MouseButtons.Left) return;

            if (_cfg.Expanded && _pinRect.Contains(e.Location))
            {
                ToggleTopMost();
                return;
            }
            if (_cfg.Expanded && _collapseRect.Contains(e.Location))
            {
                ToggleExpanded();
                return;
            }
            if (!_cfg.Expanded || e.Y < HeaderHeight)
            {
                _dragging = true;
                _dragMoved = false;
                _pressScreen = Cursor.Position;
                _dragOrigin = Location;
                Capture = true;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_dragging) return;
            _dragging = false;
            Capture = false;
            if (_dragMoved) SavePosition();
            else if (!_cfg.Expanded) ToggleExpanded();
        }

        private void ToggleTopMost()
        {
            _cfg.TopMost = !_cfg.TopMost;
            TopMost = _cfg.TopMost;
            EnsureTopMost();
            _cfg.Save();
            Invalidate();
            if (SettingsChanged != null) SettingsChanged();
        }

        private void SavePosition()
        {
            _cfg.X = Location.X;
            _cfg.Y = Location.Y;
            _cfg.Save();
        }

        public void EnsureTopMost()
        {
            if (!_cfg.TopMost) return;
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        public void ShowRestored()
        {
            Show();
            EnsureTopMost();
            TakeFocus();
        }

        public void TakeFocus()
        {
            try
            {
                Activate();
                Native.SetForegroundWindow(Handle);
            }
            catch (Exception) { }
        }

        // ---------- system events ----------

        private void OnSessionChanged(object sender, SessionSwitchEventArgs e)
        {
            BeginInvoke((Action)delegate
            {
                if (e.Reason == SessionSwitchReason.SessionUnlock ||
                    e.Reason == SessionSwitchReason.RemoteConnect ||
                    e.Reason == SessionSwitchReason.ConsoleConnect)
                {
                    EnsureTopMost();
                    ClampToScreen();
                    Invalidate();
                }
            });
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            BeginInvoke((Action)delegate
            {
                RecalculateScale();
                ApplyLayout(false);
                ClampToScreen();
                Invalidate();
            });
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Closing the window only hides it; the tray keeps the process alive.
            if (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.TaskManagerClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_EXITSIZEMOVE)
            {
                SavePosition();
            }
            else if (m.Msg == WM_DISPLAYCHANGE)
            {
                ClampToScreen();
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.SessionSwitch -= OnSessionChanged;
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                if (_fontTitle != null) { _fontTitle.Dispose(); _fontTitle = null; }
                if (_fontBody != null) { _fontBody.Dispose(); _fontBody = null; }
            }
            base.Dispose(disposing);
        }
    }

    internal static class Native
    {
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const int SWP_NOSIZE = 0x0001;
        public const int SWP_NOMOVE = 0x0002;
        public const int SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, int flags);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int index);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}
