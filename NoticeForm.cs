using System.Drawing;
using System.Windows.Forms;

namespace DiskMonitor;

// A short message near the bar. It closes on a click or after the user could see it for 12 seconds:
// a message from a locked PC is still there after unlocking.
internal sealed class NoticeForm : Form
{
    private const float TextWidth = 380;
    private const float Pad = 18;
    private readonly string text;
    private const int VisibleSeconds = 12;
    private readonly Timer life = new() { Interval = 1000 };
    private int seconds;

    public NoticeForm(string text)
    {
        this.text = text;
        Text = text;
        AccessibleRole = AccessibleRole.Alert;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Theme.Back;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

        using (var g = Graphics.FromHwnd(System.IntPtr.Zero))
        using (var font = MessageFont())
        {
            SizeF size = g.MeasureString(text, font, (int)TextWidth);
            ClientSize = new Size(Ui.Px(TextWidth + 2 * Pad), Ui.Px(size.Height + 2 * Pad));
        }
        if (!Theme.RoundBySystem(this)) Theme.Cut(this, Theme.Corner);

        Click += (_, _) => Close();
        life.Tick += (_, _) =>
        {
            if (!ScreenState.UserSeesDesktop()) return;
            if (++seconds >= VisibleSeconds) Close();
        };
        life.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void Dispose(bool disposing)
    {
        if (disposing) life.Dispose();
        base.Dispose(disposing);
    }

    private static Font MessageFont() => Theme.Regular(9.5f);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Begin(g);
        float w = Width / Ui.Scale, h = Height / Ui.Scale;
        using var font = MessageFont();
        using var brush = new SolidBrush(Theme.Text);
        g.DrawString(text, font, brush, new RectangleF(Pad, Pad, TextWidth, h));
        Theme.Frame(g, w, h);
    }
}
