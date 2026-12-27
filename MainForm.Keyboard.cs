using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DiskMonitor;

// Keyboard use of the open card: Tab or the arrow keys move, Enter or Space presses, Esc closes.
public partial class MainForm
{
    private string? focusedStop;

    private List<(string Name, RectangleF Area)> KeyboardStops()
    {
        var stops = new List<(string, RectangleF)> { ("Power Timer", ptHeaderRect) };
        if (powerTimerSectionExpanded) AddTimerStops(stops);
        // Last, so that the first Tab goes to the content; Shift+Tab goes here at once.
        stops.Add((SettingsName, SettingsRect));
        stops.Add((CloseName, CloseRect));
        return stops;
    }

    private void AddTimerStops(List<(string, RectangleF)> stops)
    {
        if (powerTimer.Active)
        {
            stops.Add(("Cancel Timer", ptCancelBtnRect));
            return;
        }
        for (int i = 0; i < ptActionRects.Length; i++) stops.Add((PowerActionNames[i], ptActionRects[i]));
        for (int i = 0; i < PresetMinutes.Length; i++) stops.Add(($"{PresetMinutes[i]} minutes", ptPresetRects[i]));
        stops.Add(("Minutes", ptCustomBoxRect));
        stops.Add(("Start Timer", ptStartBtnRect));
    }

    private bool TypingMinutes => customMinutesBox is { Visible: true, Focused: true };

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == (Keys.Alt | Keys.F4))
        {
            ExitByUser(); // asks first when a timer runs
            return true;
        }
        if (!expanded) return base.ProcessCmdKey(ref msg, key);

        StartCollapseTimer(); // the card stays open while it is used
        if (ScrollWithKey(key)) return true;
        switch (key)
        {
            case Keys.Escape:
                ToggleExpanded();
                return true;
            case Keys.Tab:
                MoveFocus(1);
                return true;
            case Keys.Shift | Keys.Tab:
                MoveFocus(-1);
                return true;
            case Keys.Right or Keys.Down when !TypingMinutes:
                MoveFocus(1);
                return true;
            case Keys.Left or Keys.Up when !TypingMinutes:
                MoveFocus(-1);
                return true;
            case Keys.Enter or Keys.Space when !TypingMinutes:
                PressFocused();
                return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    private void MoveFocus(int step)
    {
        var stops = KeyboardStops();
        int now = stops.FindIndex(s => s.Name == focusedStop);
        int next = now < 0 ? (step > 0 ? 0 : stops.Count - 1) : (now + step + stops.Count) % stops.Count;
        SetFocusedStop(stops[next].Name);
    }

    private void SetFocusedStop(string? name)
    {
        focusedStop = name;
        if (name == "Minutes") customMinutesBox?.Focus();
        else ActiveControl = null;
        Announce();
        Invalidate();
    }

    private void PressFocused()
    {
        var stop = KeyboardStops().Find(s => s.Name == focusedStop);
        if (stop.Name == null) return;
        if (stop.Name is SettingsName or CloseName)
        {
            PressHeader(stop.Name, true);
            return;
        }
        HandlePowerTimerClick(new PointF(stop.Area.X + stop.Area.Width / 2, stop.Area.Y + stop.Area.Height / 2));
        if (KeyboardStops().FindIndex(s => s.Name == focusedStop) < 0) focusedStop = "Power Timer";
        Announce();
        Invalidate();
    }

    // The card is one drawn window, so screen readers get its content as the window name.
    private void Announce()
    {
        string text = AppName;
        if (focusedStop != null && expanded)
        {
            bool chosen = focusedStop == PowerActionNames[powerTimerAction] || focusedStop == $"{powerTimerSelectedMinutes} minutes";
            text = focusedStop + (chosen ? ", selected" : "");
        }
        else
        {
            foreach (DriveStat drive in drives)
                text += $". {drive.Title} {drive.Name} {drive.Percentage:0}% used, {DriveStat.FormatBytes(drive.Free)} free";
        }
        if (AccessibleName == text) return;
        AccessibleName = text;
        AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
    }

    private void DrawKeyboardFocus(Graphics g)
    {
        if (focusedStop == null) return;
        var stop = KeyboardStops().Find(s => s.Name == focusedStop);
        if (stop.Name == null || stop.Area.Width <= 0) return;
        using var pen = new Pen(Theme.Text, 2f);
        using GraphicsPath path = RoundedRectangle(stop.Area, 8);
        g.DrawPath(pen, path);
    }
}
