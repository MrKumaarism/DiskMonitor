using System.Drawing;
using System.Windows.Forms;

namespace DiskMonitor;

// "About DiskMonitor". A click closes it.
internal sealed class InfoPopup : Form
{
    private readonly string name, details;
    private readonly Icon? icon = AppIcon.Load(Ui.Px(48));

    public InfoPopup(string name, string version, string developer)
    {
        this.name = name;
        details = $"Version {version}, by {developer}";
        Text = AccessibleName = $"{name} {version} by {developer}";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        BackColor = Theme.Back;
        ClientSize = new Size(Ui.Px(312), Ui.Px(88));
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        if (!Theme.RoundBySystem(this)) Theme.Cut(this, Theme.Corner);
        Click += (_, _) => Hide();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void Dispose(bool disposing)
    {
        if (disposing) icon?.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Theme.Begin(g);
        using var strong = Theme.Strong(11.5f);
        using var regular = Theme.Regular(9f);
        Theme.Write(g, name, strong, Theme.Text, new RectangleF(84, 18, 200, 26));
        Theme.Write(g, details, regular, Theme.Muted, new RectangleF(84, 45, 200, 22));
        Theme.Frame(g, Width / Ui.Scale, Height / Ui.Scale);
        g.ResetTransform();
        if (icon != null) g.DrawIcon(icon, Ui.Px(20), Ui.Px(20));
    }
}
