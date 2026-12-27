using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DiskMonitor;

// One place for colours, type and shapes. Neutral graphite; colour is used only for meaning:
// blue = used space, a running timer and the main button; amber and coral = attention.
internal static class Theme
{
    private sealed class Palette
    {
        public Color Back, Raised, Selected, SelectedText, SelectedSign, Line, Track, Text, Muted, Accent, Button, ButtonText, Caution, Alert;
        // The open card is calmer than the bar: two pastel drive colours, softer warnings and text, quieter lines.
        public Color First, Second, Amber, Coral, Soft, Quiet, Faint, Divider, Start, StartText;
    }

    private static Color Rgb(int r, int g, int b) => Color.FromArgb(r, g, b);

    private static readonly Palette Dark = new()
    {
        Back = Rgb(32, 34, 39), Raised = Rgb(43, 46, 53), Selected = Rgb(64, 68, 78), SelectedText = Rgb(244, 244, 245), SelectedSign = Rgb(133, 178, 245),
        Line = Rgb(65, 68, 74), Track = Rgb(68, 72, 83), Text = Rgb(244, 244, 245), Muted = Rgb(180, 183, 192),
        Accent = Rgb(112, 163, 237), Button = Rgb(46, 101, 201), ButtonText = Color.White, Caution = Rgb(240, 188, 90), Alert = Rgb(248, 122, 108),
        First = Rgb(138, 173, 220), Second = Rgb(173, 162, 204), Amber = Rgb(219, 186, 126), Coral = Rgb(230, 138, 126), Soft = Rgb(222, 223, 227), Quiet = Rgb(166, 169, 178), Faint = Rgb(150, 153, 163),
        Divider = Rgb(53, 55, 62), Start = Rgb(62, 84, 118), StartText = Rgb(232, 238, 247)
    };

    private static readonly Palette Light = new()
    {
        Back = Rgb(250, 250, 251), Raised = Rgb(236, 237, 241), Selected = Rgb(212, 215, 223), SelectedText = Rgb(28, 30, 35), SelectedSign = Rgb(35, 88, 180),
        Line = Rgb(200, 203, 210), Track = Rgb(214, 217, 224), Text = Rgb(28, 30, 35), Muted = Rgb(86, 90, 100),
        Accent = Rgb(44, 105, 208), Button = Rgb(42, 98, 201), ButtonText = Color.White, Caution = Rgb(146, 86, 0), Alert = Rgb(192, 46, 32),
        First = Rgb(62, 107, 170), Second = Rgb(116, 100, 168), Amber = Rgb(140, 92, 20), Coral = Rgb(184, 60, 48), Soft = Rgb(44, 47, 54), Quiet = Rgb(86, 90, 100), Faint = Rgb(100, 104, 114),
        Divider = Rgb(226, 228, 233), Start = Rgb(70, 108, 164), StartText = Color.White
    };

    // The colours the user has chosen in Windows for high contrast.
    private static Palette HighContrast(Color window, Color text, Color chosen, Color chosenText, Color quiet) => new()
    {
        Back = window, Raised = window, Selected = chosen, SelectedText = chosenText, SelectedSign = chosenText,
        Line = text, Track = quiet, Text = text, Muted = text,
        Accent = chosen, Button = chosen, ButtonText = chosenText, Caution = text, Alert = text,
        First = chosen, Second = chosen, Amber = text, Coral = text, Soft = text, Quiet = text, Faint = text, Divider = text, Start = chosen, StartText = chosenText
    };

    private static Palette now = Dark;
    public static Color Back => now.Back;
    public static Color Raised => now.Raised;
    public static Color Selected => now.Selected;
    public static Color SelectedText => now.SelectedText;
    public static Color SelectedSign => now.SelectedSign;
    public static Color Line => now.Line;
    public static bool NeedsOutlines => now.Raised == now.Back; // high contrast: surfaces do not stand out by themselves
    public static Color Track => now.Track;
    public static Color Text => now.Text;
    public static Color Muted => now.Muted;
    public static Color Accent => now.Accent;
    public static Color Button => now.Button;
    public static Color ButtonText => now.ButtonText;
    public static Color Caution => now.Caution;
    public static Color Alert => now.Alert;
    public static Color First => now.First;
    public static Color Second => now.Second;
    public static Color Amber => now.Amber;
    public static Color Coral => now.Coral;
    public static Color Soft => now.Soft;
    public static Color Quiet => now.Quiet;
    public static Color Faint => now.Faint;
    public static Color Divider => now.Divider;
    public static Color Start => now.Start;
    public static Color StartText => now.StartText;

    public const int SameAsWindows = 0, AlwaysDark = 1, AlwaysLight = 2;

    // Returns true when the colours have changed.
    public static bool Choose(int choice)
    {
        Palette old = now;
        bool light = choice == AlwaysLight || choice == SameAsWindows && WindowsIsLight();
        now = SystemInformation.HighContrast ? HighContrast(SystemColors.Window, SystemColors.WindowText, SystemColors.Highlight, SystemColors.HighlightText, SystemColors.GrayText) : light ? Light : Dark;
        return now != old;
    }

    private static bool WindowsIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch { return false; } // dark is the original design
    }

    public const float Corner = 12; // the radius Windows 11 gives a window
    private const int CornerPreference = 33, BorderColor = 34, Round = 2, NoBorder = -2;

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static Font Regular(float points) => Ui.Font("Segoe UI", points, FontStyle.Regular);
    public static Font Strong(float points) => Ui.Font("Segoe UI Semibold", points, FontStyle.Regular);

    // Windows 11 rounds the window itself, with smooth edges. Returns false on Windows 10.
    // Its own border is switched off: with "accent colour on window borders" it would be bright. We draw ours, see Frame.
    public static bool RoundBySystem(Control window)
    {
        int round = Round;
        if (DwmSetWindowAttribute(window.Handle, CornerPreference, ref round, sizeof(int)) != 0) return false;
        // Windows forgets "no border" when it is set before the window is on the screen, so it is set again then.
        window.VisibleChanged -= RemoveBorder;
        window.VisibleChanged += RemoveBorder;
        if (window is Form form)
        {
            form.Activated -= RemoveBorder;
            form.Activated += RemoveBorder;
            form.Deactivate -= RemoveBorder;
            form.Deactivate += RemoveBorder;
        }
        RemoveBorder(window, EventArgs.Empty);
        return true;
    }

    public static void RemoveBorder(object sender, EventArgs e)
    {
        if (sender is not Control { IsHandleCreated: true, IsDisposed: false } window) return;
        int none = NoBorder;
        DwmSetWindowAttribute(window.Handle, BorderColor, ref none, sizeof(int));
    }

    // Windows 10: cut the corners by hand.
    public static void Cut(Form window, float radius)
    {
        using var path = MainForm.RoundedRectangle(new RectangleF(0, 0, window.Width, window.Height), radius * Ui.Scale);
        Region? old = window.Region;
        window.Region = new Region(path);
        old?.Dispose();
    }

    public static void Begin(Graphics g)
    {
        g.Clear(Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half; // a coordinate is the edge of a pixel, so lines are exact
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.ScaleTransform(Ui.Scale, Ui.Scale);
    }

    // A hairline is a whole number of pixels at every display scale.
    public static float Hairline => Math.Max(1, (int)(Ui.Scale + 0.25f)) / Ui.Scale;

    public static void Frame(Graphics g, float w, float h, float radius = Corner)
    {
        float t = Hairline;
        Outline(g, new RectangleF(t / 2, t / 2, w - t, h - t), radius - t / 2, Line, t);
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color color)
    {
        using var brush = new SolidBrush(color);
        using var path = MainForm.RoundedRectangle(r, radius);
        g.FillPath(brush, path);
    }

    public static void Outline(Graphics g, RectangleF r, float radius, Color color, float width)
    {
        using var pen = new Pen(color, width);
        using var path = MainForm.RoundedRectangle(r, radius);
        g.DrawPath(pen, path);
    }

    public static void HLine(Graphics g, float left, float right, float y)
    {
        using var brush = new SolidBrush(Divider);
        g.FillRectangle(brush, left, (float)Math.Round(y * Ui.Scale) / Ui.Scale, right - left, Hairline);
    }

    public static void VLine(Graphics g, float x, float top, float bottom)
    {
        using var brush = new SolidBrush(Line);
        g.FillRectangle(brush, (float)Math.Round(x * Ui.Scale) / Ui.Scale, top, Hairline, bottom - top);
    }

    public static void PushButton(Graphics g, RectangleF r, string label, Color fill, Color text, bool focused = false)
    {
        using var font = Strong(9.5f);
        Fill(g, r, 9, fill);
        if (focused) Outline(g, r, 9, Text, 2f);
        else if (fill != Button && fill != Start) Outline(g, r, 9, Line, Hairline);
        Write(g, label, font, text, r, StringAlignment.Center);
    }

    // Exact widths, without the padding GDI+ adds by default.
    public static float Width(Graphics g, string text, Font font) =>
        g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width;

    public static void Write(Graphics g, string text, Font font, Color color, RectangleF area, StringAlignment align = StringAlignment.Near, bool shorten = false)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = StringAlignment.Center };
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        if (shorten)
        {
            format.Trimming = StringTrimming.EllipsisCharacter;
            format.FormatFlags &= ~StringFormatFlags.LineLimit; // with it, a line that is too long is left out completely
        }
        // The middle of a line of Segoe UI is above the middle of its capitals and digits. This puts those in the middle.
        area.Offset(0, -0.09f * font.Size);
        g.DrawString(text, font, brush, area, format);
    }

    // The signature shape: a disk whose edge shows a share.
    public static void Ring(Graphics g, RectangleF r, float width, double share, Color color)
    {
        r.Inflate(-width / 2, -width / 2);
        using var track = new Pen(Track, width);
        g.DrawEllipse(track, r);
        if (share <= 0.002) return;
        // The round ends stay inside the share, so 94 % is visibly not full.
        float end = share >= 0.995 ? 0 : (float)(width / r.Width * 180 / Math.PI);
        float sweep = (float)(360 * Math.Min(1, share)) - 2 * end;
        if (sweep < 6)
        {
            // GDI+ fails with "out of memory" on very short arcs; a dot is what they look like.
            using var dot = new SolidBrush(color);
            g.FillEllipse(dot, r.X + r.Width / 2 - width / 2, r.Y - width / 2, width, width);
            return;
        }
        using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(pen, r, -90 + end, sweep);
    }

    public static void Chevron(Graphics g, float x, float y, bool up, Color color)
    {
        float d = up ? -2.5f : 2.5f;
        using var pen = new Pen(color, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new[] { new PointF(x - 5, y - d), new PointF(x, y + d), new PointF(x + 5, y - d) });
    }

    public static void PowerSign(Graphics g, float x, float y, Color color, float size = 1)
    {
        using var pen = new Pen(color, 2f * size) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(pen, x - 7 * size, y - 6 * size, 14 * size, 14 * size, -55, 290);
        g.DrawLine(pen, x, y - 8 * size, x, y - size);
    }

    public static void Moon(Graphics g, float x, float y, Color color, float size = 1)
    {
        // Two circles; the smaller one takes a bite out of the upper right.
        float r = 6.8f * size, bite = 5.44f * size, d = 3.35f * size;
        using var pen = new Pen(color, 2f * size) { LineJoin = LineJoin.Round };
        using var path = new GraphicsPath();
        path.AddArc(x - r, y - r, 2 * r, 2 * r, 7.6f, 254.8f);
        path.AddArc(x + d - bite, y - d - bite, 2 * bite, 2 * bite, 218.6f, -167.2f);
        path.CloseFigure();
        g.DrawPath(pen, path);
    }

    public static void Snowflake(Graphics g, float x, float y, Color color, float size = 1)
    {
        using var pen = new Pen(color, 1.4f * size) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < 6; i++)
        {
            double a = Math.PI / 3 * i + Math.PI / 2;
            PointF At(double angle, float r) => new(x + (float)Math.Cos(angle) * r * size, y + (float)Math.Sin(angle) * r * size);
            g.DrawLine(pen, x, y, At(a, 7.8f).X, At(a, 7.8f).Y);
            PointF fork = At(a, 5f);
            foreach (double turn in new[] { -0.36, 0.36 }) g.DrawLine(pen, fork, At(a + turn, 7.6f));
        }
    }

    // The sign of an action; the same on the bar and in the card.
    public static void ActionSign(Graphics g, PowerAction action, float x, float y, Color color, float size = 1)
    {
        if (action == PowerAction.Sleep) Moon(g, x, y, color, size);
        else if (action == PowerAction.Hibernate) Snowflake(g, x, y, color, size);
        else PowerSign(g, x, y + size, color, size);
    }

    public static void Sliders(Graphics g, float x, float y, Color color)
    {
        using var pen = new Pen(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        foreach (var (line, knob) in new[] { (y - 4, x + 3.5f), (y + 4, x - 3.5f) })
        {
            if (knob - 2.4f > x - 7.5f) g.DrawLine(pen, x - 7.5f, line, knob - 2.4f, line);
            g.DrawLine(pen, knob + 2.4f, line, x + 7.5f, line);
            g.DrawEllipse(pen, knob - 2.4f, line - 2.4f, 4.8f, 4.8f);
        }
    }

    public static void Cross(Graphics g, float x, float y, Color color)
    {
        using var pen = new Pen(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, x - 5, y - 5, x + 5, y + 5);
        g.DrawLine(pen, x - 5, y + 5, x + 5, y - 5);
    }

    // ---- menus ----

    // Dark or light like the rest; with high contrast exactly as Windows draws menus.
    public static void StyleMenu(ToolStripDropDown menu)
    {
        RenderMenu(menu);
        StyleItems(menu);
    }

    public static void RenderMenu(ToolStripDropDown menu) =>
        menu.Renderer = SystemInformation.HighContrast ? new ToolStripSystemRenderer() : new MenuStyle();

    private static void StyleItems(ToolStripDropDown menu)
    {
        menu.HandleCreated += (_, _) => RoundBySystem(menu);
        int space = Ui.Px(4), end = Ui.Px(7);
        menu.Padding = new Padding(menu.Padding.Left, end, menu.Padding.Right, end);
        foreach (ToolStripItem item in menu.Items)
        {
            if (item is not ToolStripMenuItem entry) continue;
            entry.Padding = new Padding(0, space, 0, space);
            if (entry.HasDropDownItems) StyleItems(entry.DropDown);
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public MenuColors() { UseSystemColors = false; }
        public override Color ToolStripDropDownBackground => Back;
        public override Color ImageMarginGradientBegin => Back;
        public override Color ImageMarginGradientMiddle => Back;
        public override Color ImageMarginGradientEnd => Back;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Back;
    }

    private sealed class MenuStyle : ToolStripProfessionalRenderer
    {
        public MenuStyle() : base(new MenuColors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.ScaleTransform(Ui.Scale, Ui.Scale);
            Frame(g, e.ToolStrip.Width / Ui.Scale, e.ToolStrip.Height / Ui.Scale, Environment.OSVersion.Version.Build >= 22000 ? Corner : 0.5f);
            g.ResetTransform();
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Fill(e.Graphics, new RectangleF(Ui.Px(5), 0, e.Item.Width - 2 * Ui.Px(5), e.Item.Height - 1), Ui.Px(6), Selected);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Muted : e.Item.Selected ? SelectedText : Theme.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Muted;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            r.Y = (e.Item.Height - r.Height) / 2 - Ui.Px(2); // level with the text
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Accent, Math.Max(1.6f, r.Width / 9f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            e.Graphics.DrawLines(pen, new[]
            {
                new PointF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.52f),
                new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.72f),
                new PointF(r.X + r.Width * 0.80f, r.Y + r.Height * 0.30f)
            });
        }
    }
}
