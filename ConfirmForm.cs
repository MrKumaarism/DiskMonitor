using System.Drawing;
using System.Windows.Forms;

namespace DiskMonitor;

// One question with two answers, in the look of the warning. The safe answer is the first one and has the focus;
// Esc and closing the window mean the safe answer as well.
internal sealed class ConfirmForm : Form
{
    private const float W = 380, H = 160;
    private static readonly RectangleF KeepRect = new(24, 98, 160, 38), GoRect = new(196, 98, 160, 38);

    private readonly string question, details, keep, go;
    private bool goFocused;

    private ConfirmForm(string question, string details, string keep, string go)
    {
        this.question = question; this.details = details; this.keep = keep; this.go = go;
        Text = question;
        AccessibleRole = AccessibleRole.Alert;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Theme.Back;
        ClientSize = new Size(Ui.Px(W), Ui.Px(H));
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        if (!Theme.RoundBySystem(this)) Theme.Cut(this, Theme.Corner);
        DialogResult = DialogResult.None;
        Announce();
        MouseMove += (_, e) => Cursor = Hit(e.Location) == null ? Cursors.Default : Cursors.Hand;
        MouseClick += (_, e) => { if (e.Button == MouseButtons.Left && Hit(e.Location) is bool yes) Answer(yes); };
    }

    // True only when the user chose the second answer.
    public static bool Ask(Form owner, string question, string details, string keep, string go)
    {
        using var form = new ConfirmForm(question, details, keep, go);
        Rectangle area = Screen.FromControl(owner).WorkingArea;
        form.Location = new Point(area.Left + (area.Width - form.Width) / 2, area.Top + (area.Height - form.Height) / 2);
        return form.ShowDialog(owner) == DialogResult.Yes;
    }

    private static bool? Hit(Point pixels)
    {
        PointF p = Ui.Units(pixels);
        return GoRect.Contains(p) ? true : KeepRect.Contains(p) ? false : null;
    }

    private void Answer(bool yes) => DialogResult = yes ? DialogResult.Yes : DialogResult.No;

    private void Announce()
    {
        AccessibleName = $"{question} {details} {(goFocused ? go : keep)}";
        AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        switch (key)
        {
            case Keys.Escape:
                Answer(false);
                return true;
            case Keys.Tab or (Keys.Shift | Keys.Tab) or Keys.Left or Keys.Right:
                goFocused = !goFocused;
                Announce();
                Invalidate();
                return true;
            case Keys.Enter or Keys.Space:
                Answer(goFocused);
                return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Theme.Begin(g);
        using var title = Theme.Strong(12f);
        using var text = Theme.Regular(9.5f);
        Theme.Write(g, question, title, Theme.Text, new RectangleF(24, 20, W - 48, 30));
        Theme.Write(g, details, text, Theme.Muted, new RectangleF(24, 52, W - 48, 24));
        Theme.PushButton(g, KeepRect, keep, Theme.Selected, Theme.SelectedText, !goFocused);
        Theme.PushButton(g, GoRect, go, Theme.Back, Theme.Alert, goFocused);
        Theme.Frame(g, W, H);
    }
}
