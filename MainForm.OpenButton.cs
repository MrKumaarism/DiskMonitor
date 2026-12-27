using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DiskMonitor;

// The two small windows that take a click for the bar.
public partial class MainForm
{
    // Click: open. Drag: move the bar. Right-click: menu.
    private abstract class ClickWindow : Form
    {
        private const int WM_MOUSEACTIVATE = 0x21;
        private const int WM_LBUTTONDOWN = 0x201;
        private const int MA_NOACTIVATE = 3;
        private const int WS_EX_TOOLWINDOW = 0x80; // not in Alt+Tab

        protected readonly MainForm bar;
        private Point grabCursor, grabBar;
        private bool held, moved;

        public bool Held => held;

        protected virtual void Finish() { }

        protected ClickWindow(MainForm bar)
        {
            this.bar = bar;
            Text = AccessibleName = "DiskMonitor: open details";
            AccessibleRole = AccessibleRole.PushButton;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            Cursor = Cursors.Hand;
            ContextMenuStrip = bar.menu;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= WS_EX_TOOLWINDOW; return p; }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                bar.RememberFocus();
                // A left click or a drag leaves the keyboard where it is. The menu needs activation to close properly.
                if (((m.LParam.ToInt64() >> 16) & 0xffff) == WM_LBUTTONDOWN)
                {
                    m.Result = (IntPtr)MA_NOACTIVATE;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key != (Keys.Alt | Keys.F4)) return base.ProcessCmdKey(ref msg, key);
            bar.ExitByUser();
            return true;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            held = true; moved = false;
            grabCursor = Cursor.Position; grabBar = bar.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!held) return;
            int dx = Cursor.Position.X - grabCursor.X, dy = Cursor.Position.Y - grabCursor.Y;
            if (Math.Abs(dx) > 4 || Math.Abs(dy) > 4) moved = bar.dragging = true;
            if (moved) bar.Location = new Point(grabBar.X + dx, grabBar.Y + dy);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Release(true);
        }

        // Windows can end a drag without a mouse-up (for example at Ctrl+Alt+Del).
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) Release(false);
        }

        private void Release(bool clicked)
        {
            if (!held) return;
            held = false;
            Finish();
            if (moved) bar.FinishDrag();
            else if (clicked)
            {
                bar.openedAt = Environment.TickCount;
                bar.openedFrom = Cursor.Position;
                bar.OpenByUser();
            }
        }
    }

    // A tab that continues the bar: same surface, same hairline, open towards the bar. Drawn with real transparency
    // (UpdateLayeredWindow), so its round corners are smooth and let clicks pass, on every Windows version.
    // The window also covers the bar with the bar's own colour, too thin to see, but enough for Windows to give it the clicks.
    private sealed class OpenButton : ClickWindow
    {
        private const int WS_EX_LAYERED = 0x80000, ULW_ALPHA = 2;
        private const int SPI_GETCLIENTAREAANIMATION = 0x1042;
        private const double FadeStep = 0.2;
        private const int AlmostNothing = 3; // of 255

        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct Blend { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll")] private static extern bool SystemParametersInfo(int action, int param, out bool value, int flags);
        [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point at, ref Size size, IntPtr source, ref Point from, int key, ref Blend blend, int flags);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);

        private readonly System.Windows.Forms.Timer fadeIn = new() { Interval = 15 };
        private readonly ToolTip tip = new();
        private bool hot;

        public double Presence { get; private set; } // 0 to 1

        public OpenButton(MainForm bar) : base(bar)
        {
            tip.SetToolTip(this, "Click: details. Drag: move. Right-click: menu.");
            MouseMove += (_, e) => SetHot(OnButton(PointToScreen(e.Location)));
            MouseLeave += (_, _) => SetHot(false);
            fadeIn.Tick += (_, _) => Fade(Presence + FadeStep);
            FormClosed += (_, _) => { tip.Dispose(); fadeIn.Dispose(); };
        }

        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= WS_EX_LAYERED; return p; }
        }

        private bool OnButton(Point p) => bar.ButtonPlace.Contains(p);

        // The look and the hint belong to the visible button only.
        private void SetHot(bool value)
        {
            if (hot == value) return;
            hot = tip.Active = value;
            Redraw();
        }

        // Scrolling is for the program below: step aside and pass this step on; Windows sends the next ones there itself.
        protected override void WndProc(ref Message m)
        {
            const int WM_MOUSEWHEEL = 0x20A, WM_MOUSEHWHEEL = 0x20E;
            if (m.Msg is not (WM_MOUSEWHEEL or WM_MOUSEHWHEEL) || Held)
            {
                base.WndProc(ref m);
                return;
            }
            bar.hover.Hide();
            bar.ShowButton();
            int at = unchecked((int)m.LParam.ToInt64());
            IntPtr below = WindowFromPoint(new Point((short)at, (short)(at >> 16)));
            if (below != IntPtr.Zero && below != Handle && below != bar.Handle) PostMessage(below, m.Msg, m.WParam, m.LParam);
        }

        // Comes with the bar, which was see-through under the pointer, within about 0.1 s;
        // at once when Windows' animation effects are off.
        public void Appear()
        {
            bool animated = !SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out bool on, 0) || on;
            hot = tip.Active = false;
            Fade(animated ? FadeStep : 1);
            Visible = true;
            if (animated) fadeIn.Start();
        }

        private void Fade(double presence)
        {
            Presence = Math.Min(1, presence);
            if (Presence > 0.99) fadeIn.Stop();
            Redraw();
            if (bar.hover.Shown) bar.Opacity = Math.Max(bar.Opacity, Presence * NormalOpacity);
        }

        public void Redraw()
        {
            if (Width <= 0 || Height <= 0) return;
            using Bitmap picture = Draw();
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero), bits = picture.GetHbitmap(Color.FromArgb(0)), old = SelectObject(dc, bits);
            try
            {
                Point at = Location, from = Point.Empty;
                Size size = Size;
                var blend = new Blend { Alpha = (byte)(255 * NormalOpacity * Presence), Format = 1 };
                UpdateLayeredWindow(Handle, IntPtr.Zero, ref at, ref size, dc, ref from, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                SelectObject(dc, old);
                DeleteObject(bits);
                DeleteDC(dc);
            }
        }

        public Bitmap Draw()
        {
            var picture = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(picture);
            Theme.Begin(g);
            float w = bar.ButtonPlace.Width / Ui.Scale, h = bar.ButtonPlace.Height / Ui.Scale - ButtonBelow, line = Theme.Hairline, side = Ui.Px(ButtonSide) / Ui.Scale;
            // Windows gives a window the clicks on every pixel that is not fully transparent.
            Color unseen = Color.FromArgb(AlmostNothing, Theme.Back);
            int left = bar.ButtonPlace.Left - Left, top = bar.ButtonPlace.Top - Top;
            g.Clear(Color.Transparent);
            Theme.Fill(g, new RectangleF(0, (bar.Top - Top) / Ui.Scale, bar.W, bar.H), Theme.Corner, unseen);
            g.TranslateTransform(left / Ui.Scale, top / Ui.Scale);
            g.SetClip(new RectangleF(0, 0, w, h + ButtonBelow)); // nothing may be drawn over the bar
            using (var margin = new SolidBrush(unseen)) g.FillRectangle(margin, 0, 0, w, h + ButtonBelow);
            if (bar.buttonAbove) { g.TranslateTransform(0, h + ButtonBelow); g.ScaleTransform(1, -1); }
            // Taller than its place, so that the side at the bar has no line and no corners.
            var shape = new RectangleF(side + line / 2, -20, w - 2 * side - line, h + 20 - line / 2);
            Theme.Fill(g, shape, 9, Theme.Back);
            Theme.Outline(g, shape, 9, Theme.Line, line);
            Theme.Chevron(g, w / 2, h / 2 - 1, false, hot ? Theme.Text : Theme.Muted);
            return picture;
        }
    }

    // Almost invisible and only as large as Windows' double-click area; waits outside the screen until it is needed.
    private sealed class SecondClick : ClickWindow
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int NoActivateNoOwner = 0x10 | 0x200 | 0x8 | 0x100 | 0x400; // also: no redraw, no copying, no notice beforehand
        private static readonly Point Away = new(-32000, -32000);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, int flags);

        public bool Waiting { get; private set; }

        public void GoAway()
        {
            if (!Waiting) return;
            Waiting = false;
            SetWindowPos(Handle, new IntPtr(-1), Away.X, Away.Y, 4, 4, NoActivateNoOwner);
        }

        public SecondClick(MainForm bar) : base(bar)
        {
            Text = AccessibleName = "DiskMonitor: second click";
            Opacity = 0.01; // Windows gives clicks to a window only when it is not fully transparent
            TopMost = true;
            Cursor = Cursors.Default;
            Bounds = new Rectangle(Away, new Size(4, 4));
            Show();
        }

        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= WS_EX_NOACTIVATE; return p; }
        }

        public void WaitAt(Rectangle area)
        {
            // Showing a window is slow, moving one is not. It stays shown and waits outside the screen.
            SetWindowPos(Handle, new IntPtr(-1), area.X, area.Y, area.Width, area.Height, NoActivateNoOwner);
            Waiting = true;
        }

        protected override void Finish() { bar.Disarm(); }
    }
}
