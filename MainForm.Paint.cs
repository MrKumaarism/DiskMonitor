using System;
using System.Drawing;
using System.Windows.Forms;

namespace DiskMonitor;

// Everything the bar and the card draw. All coordinates are layout units, see Ui.
public partial class MainForm
{
    private const int MiniHeight = 44;
    private const int MiniPad = 16;    // left and right
    private const int MiniRing = 20;
    private const int MiniRingGap = 9; // ring to text
    private const int MiniTextGap = 7;
    private const int MiniGap = 26;    // drive to drive
    private const float MiniRingWidth = 3.6f;
    private const int ExpandedWidth = 440;
    private const int ExpandedRowHeight = 64;
    private const int ExpandedFooterHeight = 34;
    private const int PowerTimerHeaderHeight = 44;
    private const int PowerTimerContentHeight = 154;
    private const int Pad = 20;
    private const float TitleLeft = Pad + HeaderIcon + 8;

    private float W => Width / Ui.Scale;
    private float H => Height / Ui.Scale;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        Theme.Begin(g);
        if (H > MiniHeight + 12)
        {
            DrawExpanded(g);
            DrawKeyboardFocus(g);
        }
        else DrawMini(g);
        Theme.Frame(g, W, H);
        OpenFrameForButton(g);
    }

    // Coral and amber mean attention, and replace the usual colour of a drive.
    private static Color UsageColor(DriveStat drive, Color usual, Color caution, Color alert) => drive.AlmostFull ? alert : drive.FillingUp ? caution : usual;

    // ---- bar ----

    private const float MiniTimerSign = 16; // the action's sign before the countdown

    private int GetMiniBarWidth()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        // Fewer drives on a narrow screen or beside a countdown, so that the bar stays a small part of the screen.
        float most = TargetArea.Width / Ui.Scale * MostOfScreen - 2 * MiniPad;
        float timer = powerTimer.Active ? MiniGap + MiniTimerWidth(g) : 0, content;
        int count = MostOnBar;
        do
        {
            ChooseBarDrives(count);
            content = MiniDrivesWidth(g) + timer;
        }
        while (content > most && --count > 0);
        return MiniPad + (int)Math.Ceiling(content) + MiniPad + EndWidth;
    }

    private const float MostOfScreen = 1 / 3f;

    private float MiniDrivesWidth(Graphics g)
    {
        using var name = MiniName();
        using var value = MiniValue();
        if (drives.Count == 0) return Theme.Width(g, NoDrives, value);
        float width = (barDrives.Count - 1) * MiniGap;
        foreach (DriveStat drive in barDrives) width += MiniDriveWidth(g, drive, name, value);
        return barMore == 0 ? width : width + MiniMoreGap + Theme.Width(g, MoreText, value);
    }

    // Digits have equal widths, so the bar keeps its size while the time runs down.
    private float MiniTimerWidth(Graphics g)
    {
        string widest = FormatCountdown(TimeSpan.FromMinutes(Math.Max(powerTimerSelectedMinutes, powerTimer.Remaining.TotalMinutes)));
        using var time = MiniTime();
        return MiniTimerSign + MiniTimerGap + Theme.Width(g, widest, time);
    }

    private const int MiniTimerGap = 8;
    private static Font MiniTime() => Theme.Strong(10.5f);
    private const int MiniMoreGap = 18;
    private string MoreText => "+" + barMore;
    private const string NoDrives = "No drives";
    private static Font MiniName() => Theme.Strong(10f);
    private static Font MiniValue() => Theme.Regular(9.5f);

    // As wide as its content, so that the space left, right and between the drives looks even for any number of drives.
    private static float MiniDriveWidth(Graphics g, DriveStat drive, Font name, Font value) =>
        MiniRing + MiniRingGap + Theme.Width(g, drive.Letter, name) + MiniTextGap
        + Math.Max(Theme.Width(g, "00%", value), Theme.Width(g, $"{drive.Percentage:0}%", value));

    private void DrawMini(Graphics g)
    {
        using var name = MiniName();
        using var value = MiniValue();
        float x = MiniPad;
        if (drives.Count == 0)
        {
            Theme.Write(g, NoDrives, value, Theme.Muted, new RectangleF(x, 0, 100, MiniHeight));
            x += Theme.Width(g, NoDrives, value) + MiniGap;
        }
        foreach (DriveStat drive in barDrives)
        {
            Color color = UsageColor(drive, Theme.Accent, Theme.Caution, Theme.Alert);
            Theme.Ring(g, new RectangleF(x, (MiniHeight - MiniRing) / 2f, MiniRing, MiniRing), MiniRingWidth, drive.Percentage / 100, color);
            float text = x + MiniRing + MiniRingGap;
            Theme.Write(g, drive.Letter, name, Theme.Text, new RectangleF(text, 0, 30, MiniHeight));
            text += Theme.Width(g, drive.Letter, name) + MiniTextGap;
            Theme.Write(g, $"{drive.Percentage:0}%", value, color == Theme.Accent ? Theme.Muted : color, new RectangleF(text, 0, 60, MiniHeight));
            x += MiniDriveWidth(g, drive, name, value) + MiniGap;
        }
        if (barMore > 0)
        {
            x += MiniMoreGap - MiniGap;
            Theme.Write(g, MoreText, value, HiddenAlmostFull ? Theme.Alert : Theme.Muted, new RectangleF(x, 0, 60, MiniHeight));
            x += Theme.Width(g, MoreText, value) + MiniGap;
        }
        if (powerTimer.Active) DrawMiniTimer(g, x);
        DrawBarEnd(g);
    }

    // After the drives: a line, the sign of the action and the time that is left.
    private void DrawMiniTimer(Graphics g, float x)
    {
        TimeSpan left = powerTimer.Remaining;
        Theme.VLine(g, x - MiniGap / 2f, 12, MiniHeight - 12);
        Theme.ActionSign(g, powerTimer.Action, x + MiniTimerSign / 2, MiniHeight / 2f, TimerColor(left));
        using var time = MiniTime();
        Theme.Write(g, FormatCountdown(left), time, CountdownColor(left), new RectangleF(x + MiniTimerSign + MiniTimerGap, 0, 150, MiniHeight));
    }

    // Shows that the bar itself can be clicked, when clicks do not pass through.
    private void DrawBarEnd(Graphics g)
    {
        if (!Passive && EndWidth > 0) Theme.Chevron(g, W - MiniPad - 5, MiniHeight / 2f, false, Theme.Muted);
    }

    // The opening button continues the bar: no line between them.
    private void OpenFrameForButton(Graphics g)
    {
        if (openButton == null || !hover.Shown) return;
        float line = Theme.Hairline;
        using var back = new SolidBrush(Theme.Back);
        g.FillRectangle(back, (buttonOffset + Ui.Px(ButtonSide)) / Ui.Scale + line, buttonAbove ? 0 : H - line, (ButtonPlace.Width - 2 * Ui.Px(ButtonSide)) / Ui.Scale - 2 * line, line);
    }

    // ---- card ----

    private void DrawExpanded(Graphics g)
    {
        // While the card opens, parts below its lower edge are not drawn over the footer.
        float footerTop = H - ExpandedFooterHeight;
        var state = g.Save();
        g.SetClip(new RectangleF(0, 0, W, Math.Max(0, footerTop)));
        DrawHeader(g);
        DrawList(g);
        DrawPowerTimer(g, HeaderHeight + ListHeight);
        g.Restore(state);

        using var small = Theme.Regular(8.5f);
        var footer = new RectangleF(Pad, footerTop, W - 2 * Pad, ExpandedFooterHeight - 2);
        Theme.HLine(g, Pad, W - Pad, footerTop);
        Theme.Write(g, "by " + DeveloperName, small, Theme.Faint, footer);
        DrawListSummary(g, footer, small);
        Theme.Write(g, "v" + AppVersion, small, Theme.Faint, footer, StringAlignment.Far);
    }

    private static Font DriveMain() => Theme.Strong(10f);
    private static string FreeText(DriveStat drive) => $"{DriveStat.FormatBytes(drive.Free)} free";

    private void DrawDrive(Graphics g, DriveStat drive, float top, float capacity, Color usual)
    {
        using var letter = Theme.Regular(10f);
        using var name = Theme.Regular(9f);
        using var main = DriveMain();
        using var share = Theme.Regular(12f);
        Color color = UsageColor(drive, usual, Theme.Amber, Theme.Coral);
        const float ringSize = 38, text = Pad + ringSize + 16, right = 70, middle = ExpandedRowHeight / 2f;

        var ring = new RectangleF(Pad, top + middle - ringSize / 2, ringSize, ringSize);
        Theme.Ring(g, ring, 3.4f, drive.Percentage / 100, color);
        Theme.Write(g, drive.Letter, letter, Theme.Soft, ring, StringAlignment.Center);

        // First what it is, then the number people look for: the free space.
        Theme.Write(g, drive.Title, name, Theme.NeedsOutlines ? Theme.Text : color, new RectangleF(text, top + middle - 23, W - text - Pad - right, 22), shorten: true);
        Theme.Write(g, FreeText(drive), main, Theme.Soft, new RectangleF(text, top + middle - 2, 200, 26));
        Theme.Write(g, $"of {DriveStat.FormatBytes(drive.Total)}", name, Theme.Faint, new RectangleF(text + capacity + 14, top + middle - 1.5f, 160, 26));
        Theme.Write(g, $"{drive.Percentage:0}%", share, color == usual ? Theme.Soft : color, new RectangleF(W - Pad - right, top + middle - 23, right, 24), StringAlignment.Far);
        Theme.Write(g, "used", name, Theme.Faint, new RectangleF(W - Pad - right, top + middle - 1.5f, right, 26), StringAlignment.Far);
    }

    private void DrawPowerTimer(Graphics g, float top)
    {
        Theme.HLine(g, Pad, W - Pad, top);
        ptHeaderRect = new RectangleF(10, top + 4, W - 20, PowerTimerHeaderHeight - 8);
        using var title = Theme.Regular(10f);
        float middle = top + PowerTimerHeaderHeight / 2f;
        Theme.PowerSign(g, Pad + HeaderIcon / 2, middle, powerTimer.Active ? Theme.First : Theme.Quiet);
        Theme.Write(g, powerTimer.Active ? $"{PowerActionNames[(int)powerTimer.Action]} timer is on" : "Power timer", title, Theme.Soft,
            new RectangleF(TitleLeft, top, 300, PowerTimerHeaderHeight - 1));
        Theme.Chevron(g, W - Pad - 6, middle, powerTimerSectionExpanded, Theme.Quiet);

        if (!powerTimerSectionExpanded) return;
        if (powerTimer.Active) DrawRunningTimer(g, top + PowerTimerHeaderHeight);
        else DrawTimerSetup(g, top + PowerTimerHeaderHeight);
    }

    private void DrawTimerSetup(Graphics g, float top)
    {
        using var choice = Theme.Regular(9.5f);
        using var regular = Theme.Regular(9f);

        DrawActions(g, top, choice);
        string[] minutes = Array.ConvertAll(PresetMinutes, m => m.ToString());
        DrawChoices(g, new RectangleF(Pad, top + 49, 232, 38), minutes, ptPresetRects, Array.IndexOf(PresetMinutes, powerTimerSelectedMinutes), choice);

        ptCustomBoxRect = new RectangleF(Pad + 242, top + 49, 84, 38);
        Theme.Fill(g, ptCustomBoxRect, 9, Theme.Raised);
        Theme.Outline(g, ptCustomBoxRect, 9, Theme.Divider, Theme.Hairline);
        Theme.Write(g, "minutes", regular, Theme.Quiet, new RectangleF(Pad + 334, top + 49, W - 2 * Pad - 334, 38), StringAlignment.Far);
        PositionCustomMinutesBox();

        ptStartBtnRect = new RectangleF(Pad, top + 97, W - 2 * Pad, 42);
        Theme.PushButton(g, ptStartBtnRect, "Start timer", Theme.Start, Theme.StartText);
    }

    // Shutdown, Sleep, Hibernate: three separate buttons, because this is the choice that matters.
    private void DrawActions(Graphics g, float top, Font font)
    {
        const float gap = 6;
        float width = (W - 2 * Pad - 2 * gap) / 3;
        for (int i = 0; i < PowerActionNames.Length; i++)
        {
            bool chosen = i == powerTimerAction;
            var r = ptActionRects[i] = new RectangleF(Pad + i * (width + gap), top, width, 40);
            Theme.Fill(g, r, 9, chosen ? Theme.Selected : Theme.Raised);
            Theme.Outline(g, r, 9, chosen ? Theme.First : Theme.Divider, Theme.Hairline);
            float x = r.X + (r.Width - 16 - 7 - Theme.Width(g, PowerActionNames[i], font)) / 2;
            Theme.ActionSign(g, (PowerAction)i, x + 8, r.Y + r.Height / 2, chosen ? Theme.SelectedSign : Theme.Quiet, 0.95f);
            Theme.Write(g, PowerActionNames[i], font, chosen ? Theme.SelectedText : Theme.Quiet, new RectangleF(x + 23, r.Y, 110, r.Height));
        }
    }

    // One row of choices; the chosen one is raised.
    private static void DrawChoices(Graphics g, RectangleF row, string[] names, RectangleF[] areas, int chosen, Font font)
    {
        Theme.Fill(g, row, 9, Theme.Raised);
        if (Theme.NeedsOutlines) Theme.Outline(g, row, 9, Theme.Line, Theme.Hairline);
        float width = (row.Width - 6) / names.Length;
        for (int i = 0; i < names.Length; i++)
        {
            areas[i] = new RectangleF(row.X + 3 + i * width, row.Y + 3, width, row.Height - 6);
            if (i == chosen)
            {
                Theme.Fill(g, areas[i], 7, Theme.Selected);
                Theme.Outline(g, areas[i], 7, Theme.First, Theme.Hairline);
            }
            Theme.Write(g, names[i], font, i == chosen ? Theme.SelectedText : Theme.Quiet, areas[i], StringAlignment.Center);
        }
    }

    private void DrawRunningTimer(Graphics g, float top)
    {
        TimeSpan left = powerTimer.Remaining;
        using var big = Theme.Regular(22f);
        using var regular = Theme.Regular(9.5f);
        string[] verbs = { "Shuts down", "Sleeps", "Hibernates" };
        string time = FormatCountdown(left), when = $"{verbs[(int)powerTimer.Action]} at {DateTime.Now + left:t}";

        // The same ring as on the bar and in the warning, with the time beside it; both together in the middle.
        const float ring = 72, gap = 22;
        string widest = time.Length > 5 ? "00:00:00" : "00:00";
        float x = (W - ring - gap - Math.Max(Theme.Width(g, widest, big), Theme.Width(g, when, regular))) / 2;
        Theme.Ring(g, new RectangleF(x, top + 4, ring, ring), 4.6f, TimerShare(left), CardTimerColor(left, Theme.First));
        Theme.ActionSign(g, powerTimer.Action, x + ring / 2, top + 4 + ring / 2, CardTimerColor(left, Theme.First), 1.4f);
        x += ring + gap;
        Theme.Write(g, time, big, CardTimerColor(left, Theme.Soft), new RectangleF(x, top + 4, 260, 46));
        Theme.Write(g, when, regular, Theme.Quiet, new RectangleF(x, top + 51, 260, 24));

        ptCancelBtnRect = new RectangleF(Pad, top + 97, W - 2 * Pad, 42);
        Theme.PushButton(g, ptCancelBtnRect, "Cancel timer", Theme.Raised, Theme.Soft);
    }

    private double TimerShare(TimeSpan left) => left.TotalMinutes / Math.Max(1, powerTimerSelectedMinutes);

    private static Color TimerColor(TimeSpan left) => CountdownColor(left) == Theme.Text ? Theme.Accent : CountdownColor(left);

    private static Color CardTimerColor(TimeSpan left, Color usual) => left.TotalSeconds <= 60 ? Theme.Coral : left.TotalMinutes <= 5 ? Theme.Amber : usual;

    private static string FormatCountdown(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}" : $"{t.Minutes:D2}:{t.Seconds:D2}";

    private static Color CountdownColor(TimeSpan left) =>
        left.TotalSeconds <= 60 ? Theme.Alert : left.TotalMinutes <= 5 ? Theme.Caution : Theme.Text;
}
