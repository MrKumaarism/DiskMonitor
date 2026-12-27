using System;
using System.Drawing;
using System.Windows.Forms;

namespace DiskMonitor;

// The 30-second warning before a power action. Esc cancels. Tab or the arrow keys move between
// the buttons; Enter or Space presses one, but not in the first moments, so that typing in
// another program cannot answer the warning by accident.
internal sealed class WarningForm : Form
{
    private const int KeyGuardMs = 1500;

    private readonly string actionName;
    private readonly RectangleF cancelRect = new(24, 108, 160, 38);
    private readonly RectangleF proceedRect = new(196, 108, 160, 38);
    private int countdown = PowerTimer.WarningSeconds;
    private bool proceedFocused;
    private int shownAt;

    public event EventHandler? CancelRequested;
    public event EventHandler? ProceedRequested;

    public WarningForm(string actionName)
    {
        this.actionName = actionName;
        Text = $"{actionName} warning";
        AccessibleRole = AccessibleRole.Alert;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        BackColor = Theme.Back;
        ClientSize = new Size(Ui.Px(380), Ui.Px(170));
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

        if (!Theme.RoundBySystem(this)) Theme.Cut(this, Theme.Corner);

        Shown += (_, _) => shownAt = Environment.TickCount;
        MouseClick += (_, e) =>
        {
            PointF p = Ui.Units(e.Location);
            if (cancelRect.Contains(p)) CancelRequested?.Invoke(this, EventArgs.Empty);
            else if (proceedRect.Contains(p)) ProceedRequested?.Invoke(this, EventArgs.Empty);
        };
        MouseMove += (_, e) =>
        {
            PointF p = Ui.Units(e.Location);
            Cursor = cancelRect.Contains(p) || proceedRect.Contains(p) ? Cursors.Hand : Cursors.Default;
        };
    }

    public void UpdateCountdown(int seconds)
    {
        if (seconds == countdown) return;
        countdown = seconds;
        AccessibleName = Title;
        Invalidate();
    }

    private string Title => $"{actionName} in {countdown} s";

    // Closing the warning in any other way (Alt+F4) counts as Cancel, never as consent.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        CancelRequested?.Invoke(this, EventArgs.Empty);
        base.OnFormClosing(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        switch (key)
        {
            case Keys.Escape:
                CancelRequested?.Invoke(this, EventArgs.Empty);
                return true;
            case Keys.Tab:
            case Keys.Shift | Keys.Tab:
            case Keys.Left:
            case Keys.Right:
                proceedFocused = !proceedFocused;
                Invalidate();
                return true;
            case Keys.Enter:
            case Keys.Space:
                if (unchecked(Environment.TickCount - shownAt) < KeyGuardMs) return true;
                (proceedFocused ? ProceedRequested : CancelRequested)?.Invoke(this, EventArgs.Empty);
                return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Begin(g);
        const float w = 380, h = 170;
        using var title = Theme.Strong(13f);
        using var text = Theme.Regular(9.5f);

        Theme.Ring(g, new RectangleF(24, 28, 52, 52), 5f, countdown / (double)PowerTimer.WarningSeconds, Theme.Alert);
        Theme.PowerSign(g, 50, 55, Theme.Alert, 1.1f);
        Theme.Write(g, Title, title, Theme.Text, new RectangleF(94, 25, w - 110, 30));
        Theme.Write(g, "Save your work now.", text, Theme.Muted, new RectangleF(94, 56, w - 110, 24));

        Theme.PushButton(g, cancelRect, "Cancel", Theme.Selected, Theme.SelectedText, !proceedFocused);
        Theme.PushButton(g, proceedRect, "Proceed now", Theme.Back, Theme.Alert, proceedFocused);
        Theme.Frame(g, w, h);
    }
}
