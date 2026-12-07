using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SimTaskWidget.UI
{
    /// <summary>
    /// Scrollable task list. Rows are drawn with GDI text for crisp output on
    /// remote sessions and at high DPI.
    /// </summary>
    internal sealed class TaskList : Control
    {
        private static readonly Color TextMain = Color.FromArgb(236, 238, 245);
        private static readonly Color TextSub = Color.FromArgb(150, 156, 168);
        private static readonly Color TextDim = Color.FromArgb(112, 117, 128);
        private static readonly Color HoverBg = Color.FromArgb(20, 255, 255, 255);
        private static readonly Color BarColor = Color.FromArgb(90, 96, 108);
        private static readonly Color WarnOrange = Color.FromArgb(255, 176, 84);
        private static readonly Color HotRed = Color.FromArgb(255, 118, 118);

        private List<TaskRow> _rows = new List<TaskRow>();
        private List<GuiInfo> _idle = new List<GuiInfo>();
        private long _now;
        private int _scroll;
        private float _scale = 1f;
        private int _idleWarnHours = 48;
        private int _idleHotHours = 168;
        private int _hover = -1;
        private bool _barDrag;
        private int _barDragY;
        private int _barDragScroll;
        private Font _fontTitle;
        private Font _fontSub;
        private Font _fontStatus;

        public TaskList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(30, 31, 36);
        }

        public float ScaleFactor { get { return _scale; } }

        public void SetScale(float scale)
        {
            if (scale < 0.8f) scale = 0.8f;
            if (scale > 3f) scale = 3f;
            _scale = scale;
            DisposeFonts();
            _fontTitle = new Font("Microsoft YaHei UI", 13f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontSub = new Font("Microsoft YaHei UI", 11f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fontStatus = new Font("Microsoft YaHei UI", 11f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            Invalidate();
        }

        private void DisposeFonts()
        {
            if (_fontTitle != null) { _fontTitle.Dispose(); _fontTitle = null; }
            if (_fontSub != null) { _fontSub.Dispose(); _fontSub = null; }
            if (_fontStatus != null) { _fontStatus.Dispose(); _fontStatus = null; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeFonts();
            base.Dispose(disposing);
        }

        public void SetIdleThresholds(int warnHours, int hotHours)
        {
            _idleWarnHours = warnHours;
            _idleHotHours = hotHours;
            Invalidate();
        }

        public void UpdateData(Snapshot snapshot, long nowMs)
        {
            _rows = snapshot == null ? new List<TaskRow>() : snapshot.Rows;
            _idle = snapshot == null ? new List<GuiInfo>() : snapshot.IdleGuis;
            _now = nowMs;
            ClampScroll();
            Invalidate();
        }

        public int ContentHeight()
        {
            int h = (int)(8 * _scale);
            h += _rows.Count * RowHeight;
            h += _idle.Count * RowHeight;
            h += (int)(8 * _scale);
            if (_rows.Count == 0 && _idle.Count == 0) h = (int)(56 * _scale);
            return h;
        }

        private int RowHeight { get { return (int)(46 * _scale); } }

        private int ContentTotalHeight
        {
            get
            {
                int h = 0;
                h += _rows.Count * RowHeight;
                h += _idle.Count * RowHeight;
                return h;
            }
        }

        private bool BarVisible
        {
            get { return ContentTotalHeight > Height; }
        }

        private int BarWidth { get { return (int)(7 * _scale); } }

        private void ClampScroll()
        {
            int max = ContentTotalHeight - Height;
            if (max < 0) max = 0;
            if (_scroll > max) _scroll = max;
            if (_scroll < 0) _scroll = 0;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClampScroll();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!BarVisible) return;
            _scroll -= (int)(e.Delta * 0.6f);
            ClampScroll();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_barDrag)
            {
                int max = ContentTotalHeight - Height;
                if (max <= 0) return;
                int travel = Height - ThumbHeight();
                if (travel < 1) travel = 1;
                int delta = e.Y - _barDragY;
                int target = _barDragScroll + (int)((long)delta * max / travel);
                _scroll = target;
                ClampScroll();
                Invalidate();
                return;
            }
            int hit = RowAt(e.Y);
            if (hit != _hover) { _hover = hit; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != -1) { _hover = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && BarVisible && e.X >= Width - BarWidth - (int)(6 * _scale))
            {
                _barDrag = true;
                _barDragY = e.Y;
                _barDragScroll = _scroll;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _barDrag = false;
        }

        private int RowAt(int y)
        {
            int top = _scroll;
            if (y + top < 0) return -1;
            int row = (y + top) / RowHeight;
            if (row >= 0 && row < _rows.Count) return row;
            return -1;
        }

        private int ThumbHeight()
        {
            int total = ContentTotalHeight;
            if (total <= 0) return Height;
            int h = (int)((long)Height * Height / total);
            int min = (int)(28 * _scale);
            if (h < min) h = min;
            if (h > Height) h = Height;
            return h;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (_rows.Count == 0 && _idle.Count == 0)
            {
                TextRenderer.DrawText(g, "暂无求解任务", _fontSub, ClientRectangle, TextDim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                return;
            }

            int y = -_scroll;
            int rightPad = BarVisible ? BarWidth + (int)(8 * _scale) : (int)(10 * _scale);
            for (int i = 0; i < _rows.Count; i++)
            {
                int rowH = RowHeight;
                if (y + rowH > 0 && y < Height)
                    DrawRow(g, _rows[i], y, rowH, rightPad, i == _hover);
                y += rowH;
                if (y > Height) break;
            }
            for (int i = 0; i < _idle.Count; i++)
            {
                int rowH = RowHeight;
                if (y + rowH > 0 && y < Height)
                    DrawIdleRow(g, _idle[i], y, rowH, rightPad);
                y += rowH;
            }

            if (BarVisible) DrawBar(g);
        }

        private void DrawRow(Graphics g, TaskRow row, int y, int rowH, int rightPad, bool hover)
        {
            Rectangle bounds = new Rectangle(0, y, Width, rowH);
            if (hover)
            {
                using (GraphicsPath path = RoundRect(new Rectangle((int)(4 * _scale), y + (int)(2 * _scale),
                    Width - (int)(8 * _scale), rowH - (int)(3 * _scale)), (int)(6 * _scale)))
                using (SolidBrush brush = new SolidBrush(HoverBg))
                    g.FillPath(brush, path);
            }

            Color dot = StatusColor(row.StatusKey, row.Stale);
            int dotSize = (int)(7 * _scale);
            int dotX = (int)(12 * _scale);
            int dotY = y + (int)(15 * _scale);
            using (SolidBrush brush = new SolidBrush(dot)) g.FillEllipse(brush, dotX, dotY, dotSize, dotSize);

            int left = dotX + dotSize + (int)(8 * _scale);
            int rightWidth = (int)(92 * _scale);
            int textWidth = Width - left - rightWidth - rightPad;

            string label = row.Tool;
            if (!String.IsNullOrEmpty(row.Version)) label += " " + row.Version;
            string title = String.IsNullOrEmpty(row.Title) ? row.Project : row.Title;
            if (String.IsNullOrEmpty(title)) title = row.GroupText;

            Rectangle line1 = new Rectangle(left, y + (int)(4 * _scale), Math.Max(20, textWidth), (int)(20 * _scale));
            int labelWidth = TextRenderer.MeasureText(g, label + " · ", _fontTitle, Size.Empty,
                TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, label, _fontTitle, line1, TextSub,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            Rectangle rest = new Rectangle(left + labelWidth, line1.Y, Math.Max(20, textWidth - labelWidth), line1.Height);
            if (!String.IsNullOrEmpty(title))
                TextRenderer.DrawText(g, title, _fontTitle, rest, TextMain,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            string sub = row.GroupText;
            if (String.IsNullOrEmpty(sub)) sub = row.Detail;
            if (String.IsNullOrEmpty(sub)) sub = row.Source == "report" ? "任务回报" : "";
            if (row.Percent >= 0)
                sub += " · " + row.Percent + "%";
            else if (row.Completed >= 0 && row.Total > 0)
                sub += " · " + row.Completed + "/" + row.Total + (String.IsNullOrEmpty(row.Unit) ? "" : row.Unit);
            if (row.Source == "report" || row.LastSeenMs == 0)
                sub += " · 更新 " + Age(row.UpdatedMs);
            else
                sub += " · 最近采样 " + Age(row.LastSeenMs);
            if (row.Stale) sub += " · 回报过期";
            Rectangle line2 = new Rectangle(left, y + (int)(23 * _scale), Math.Max(20, textWidth), (int)(18 * _scale));
            TextRenderer.DrawText(g, sub, _fontSub, line2, row.Stale ? Color.FromArgb(255, 176, 84) : TextDim,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            string status = row.Stale ? "回报过期" : row.Status;
            Rectangle statusRect = new Rectangle(Width - rightPad - rightWidth, y + (int)(4 * _scale),
                rightWidth, (int)(18 * _scale));
            TextRenderer.DrawText(g, status, _fontStatus, statusRect, dot,
                TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

            if (row.StartedMs > 0)
            {
                Rectangle runRect = new Rectangle(Width - rightPad - rightWidth, y + (int)(23 * _scale),
                    rightWidth, (int)(18 * _scale));
                TextRenderer.DrawText(g, Runtime(row.StartedMs), _fontSub, runRect, TextSub,
                    TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }
        }

        private void DrawIdleRow(Graphics g, GuiInfo gui, int y, int rowH, int rightPad)
        {
            long since = gui.IdleSinceMs > 0 ? gui.IdleSinceMs : gui.StartedMs;
            double hours = since > 0 ? (_now - since) / 3600000.0 : 0;
            bool warn = _idleWarnHours > 0 && hours >= _idleWarnHours;
            bool hot = _idleHotHours > 0 && hours >= _idleHotHours;
            Color stateColor = hot ? HotRed : (warn ? WarnOrange : TextDim);

            int dotSize = (int)(7 * _scale);
            using (Pen pen = new Pen(Color.FromArgb(120, 124, 134), (float)Math.Max(1, 1.2 * _scale)))
                g.DrawEllipse(pen, (int)(12 * _scale), y + (int)(15 * _scale), dotSize, dotSize);
            if (warn)
            {
                using (SolidBrush dot = new SolidBrush(stateColor))
                    g.FillEllipse(dot, (int)(12 * _scale), y + (int)(15 * _scale), dotSize, dotSize);
            }

            int left = (int)(12 * _scale) + dotSize + (int)(8 * _scale);
            int rightWidth = (int)(92 * _scale);
            int textWidth = Width - left - rightWidth - rightPad;

            string label = gui.Tool;
            if (!String.IsNullOrEmpty(gui.Version)) label += " " + gui.Version;
            Rectangle line1 = new Rectangle(left, y + (int)(4 * _scale), Math.Max(20, textWidth), (int)(20 * _scale));
            int labelWidth = TextRenderer.MeasureText(g, label + "  ", _fontTitle, Size.Empty,
                TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, label, _fontTitle, line1, warn ? stateColor : TextSub,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            if (!String.IsNullOrEmpty(gui.Project))
            {
                Rectangle rest = new Rectangle(left + labelWidth, line1.Y,
                    Math.Max(20, textWidth - labelWidth), line1.Height);
                TextRenderer.DrawText(g, gui.Project, _fontTitle, rest, warn ? stateColor : TextDim,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }

            string sub = "GUI PID " + gui.Pid +
                (gui.StartedMs > 0 ? " · 已开 " + Uptime(gui.StartedMs) : " · 开启时间未知") +
                (since > gui.StartedMs + 60000 ? " · 闲置 " + Uptime(since) : "");
            Rectangle line2 = new Rectangle(left, y + (int)(23 * _scale), Math.Max(20, textWidth), (int)(18 * _scale));
            TextRenderer.DrawText(g, sub, _fontSub, line2, warn ? stateColor : TextDim,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            Rectangle statusRect = new Rectangle(Width - rightPad - rightWidth, y + (int)(4 * _scale),
                rightWidth, (int)(18 * _scale));
            TextRenderer.DrawText(g, warn ? "长时间未关" : "无求解", _fontStatus, statusRect, stateColor,
                TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        private void DrawBar(Graphics g)
        {
            int w = (int)(4 * _scale);
            int x = Width - (int)(7 * _scale);
            int total = ContentTotalHeight;
            int thumb = ThumbHeight();
            int travel = Height - thumb;
            int pos = total > Height && travel > 0 ? (int)((long)_scroll * travel / (total - Height)) : 0;
            using (SolidBrush track = new SolidBrush(Color.FromArgb(45, 255, 255, 255)))
                g.FillRectangle(track, x, (int)(2 * _scale), w, Height - (int)(4 * _scale));
            using (SolidBrush thumbBrush = new SolidBrush(BarColor))
            using (GraphicsPath path = RoundRect(new Rectangle(x, pos + (int)(2 * _scale), w, Math.Max(6, thumb - (int)(4 * _scale))), w / 2))
                g.FillPath(thumbBrush, path);
        }

        private Color StatusColor(string key, bool stale)
        {
            if (stale) return Color.FromArgb(255, 176, 84);
            switch (key)
            {
                case "running": return Color.FromArgb(110, 214, 126);
                case "cpu": return Color.FromArgb(255, 196, 92);
                case "queued": return Color.FromArgb(108, 168, 255);
                case "post": return Color.FromArgb(198, 160, 255);
                case "blocked":
                case "failed": return Color.FromArgb(255, 118, 118);
                case "done": return Color.FromArgb(154, 160, 170);
                case "cancelled": return Color.FromArgb(120, 124, 134);
                default: return TextSub;
            }
        }

        internal string Runtime(long startedMs)
        {
            if (startedMs <= 0) return "";
            long seconds = (Math.Max(0, _now - startedMs)) / 1000;
            if (seconds < 60) return seconds + " 秒";
            long minutes = seconds / 60;
            if (minutes < 60) return minutes + ":" + (seconds % 60).ToString("00");
            long hours = minutes / 60;
            if (hours < 48) return hours + ":" + (minutes % 60).ToString("00") + ":" + (seconds % 60).ToString("00");
            return (hours / 24) + " 天 " + (hours % 24) + " 小时";
        }

        internal string Uptime(long startedMs)
        {
            if (startedMs <= 0) return "未知";
            long seconds = Math.Max(0, _now - startedMs) / 1000;
            if (seconds < 60) return seconds + " 秒";
            long minutes = seconds / 60;
            if (minutes < 60) return minutes + " 分钟";
            long hours = minutes / 60;
            if (hours < 48) return hours + " 小时 " + (minutes % 60) + " 分";
            return (hours / 24) + " 天 " + (hours % 24) + " 小时";
        }

        internal string Age(long atMs)
        {
            if (atMs <= 0) return "—";
            long seconds = Math.Max(0, _now - atMs) / 1000;
            if (seconds < 2) return "刚刚";
            if (seconds < 60) return seconds + " 秒前";
            long minutes = seconds / 60;
            if (minutes < 60) return minutes + " 分钟前";
            return (minutes / 60) + " 小时前";
        }

        internal static GraphicsPath RoundRect(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (radius < 1) radius = 1;
            int d = radius * 2;
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
