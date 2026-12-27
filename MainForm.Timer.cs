using System;
using System.Drawing;
using System.Media;
using System.Threading;
using System.Windows.Forms;

namespace DiskMonitor;

// The power timer in the window: starting, the warning, the action, and its part of the card.
// The rules (when to warn, when never to act) are in PowerTimer.cs.
public partial class MainForm
{
    private bool powerTimerPressed;
    private bool powerTimerSectionExpanded;
    private readonly PowerTimer powerTimer = new(() => GetTickCount64());
    private readonly IPowerActions powerActions;
    private int powerTimerAction; // choice in the setup view: 0=Shutdown, 1=Sleep, 2=Hibernate
    private int powerTimerSelectedMinutes = 30;
    private System.Windows.Forms.Timer? powerTimerTickTimer;
    private WarningForm? powerTimerWarning;
    private Mutex? timerActiveMutex;
    private TextBox? customMinutesBox;

    // Power Timer hit-test regions (set during paint)
    private RectangleF ptHeaderRect;
    private readonly RectangleF[] ptActionRects = new RectangleF[3];
    private readonly RectangleF[] ptPresetRects = new RectangleF[4];
    private RectangleF ptCustomBoxRect;
    private RectangleF ptStartBtnRect;
    private RectangleF ptCancelBtnRect;

    private static readonly string[] PowerActionNames = { "Shutdown", "Sleep", "Hibernate" };
    private static readonly int[] PresetMinutes = { 15, 30, 45, 60 };

    private void QuickPowerTimer(int action, int minutes)
    {
        StartPowerTimer((PowerAction)action, minutes);
    }

    private void StartPowerTimer(PowerAction action, int minutes)
    {
        string? problem = powerActions.Unavailable(action);
        if (problem != null)
        {
            Notify(problem + " No timer was started.");
            return;
        }

        CloseWarning();
        powerTimerAction = (int)action;
        powerTimerSelectedMinutes = minutes;
        powerTimer.Start(action, minutes);
        timerActiveMutex ??= new Mutex(false, Program.TimerActiveMutexName);

        if (customMinutesBox != null)
            customMinutesBox.Visible = false;

        if (powerTimerTickTimer == null)
        {
            powerTimerTickTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            powerTimerTickTimer.Tick += OnPowerTimerTick;
        }

        powerTimerTickTimer.Start();
        SavePowerTimerPreference();

        if (!expanded)
        {
            StartSizeAnimation();
            return;
        }

        Invalidate();

        // Auto-collapse after 1.5 seconds of activating the timer
        var startCollapseDelay = new System.Windows.Forms.Timer { Interval = 1500 };
        startCollapseDelay.Tick += (_, _) =>
        {
            startCollapseDelay.Stop();
            startCollapseDelay.Dispose();
            if (expanded && powerTimer.Active)
                ToggleExpanded();
        };
        startCollapseDelay.Start();
    }

    private void CancelPowerTimer()
    {
        powerTimer.Cancel();
        EndPowerTimer();
    }

    // Brings the window back to its normal state after the timer was cancelled, done or missed.
    private void EndPowerTimer()
    {
        powerTimerTickTimer?.Stop();
        timerActiveMutex?.Dispose();
        timerActiveMutex = null;
        CloseWarning();

        if (!expanded)
        {
            StartSizeAnimation();
        }
        else if (powerTimerSectionExpanded)
        {
            EnsureCustomMinutesBox();
        }
        Invalidate();
    }

    private void CloseWarning()
    {
        WarningForm? warning = powerTimerWarning;
        powerTimerWarning = null;
        warning?.Dispose();
    }

    private void OnPowerTimerTick(object? sender, EventArgs e)
    {
        if (powerTimerWarning != null) ScreenState.Raise(powerTimerWarning);
        switch (powerTimer.Tick(powerTimerWarning == null || warningIsSeen(powerTimerWarning)))
        {
            case TimerEvent.WarningStarted:
                if (ShowPowerTimerWarning()) break;
                CancelPowerTimer();
                Notify("The timer was cancelled because its warning could not be shown.");
                return;

            case TimerEvent.Due:
                PerformPowerAction();
                return;

            case TimerEvent.Missed:
                EndPowerTimer();
                Notify($"The {PowerActionNames[(int)powerTimer.Action].ToLowerInvariant()} timer ended while this PC was asleep. Nothing was done.");
                return;

            case TimerEvent.Unseen:
                EndPowerTimer();
                Notify($"The {PowerActionNames[(int)powerTimer.Action].ToLowerInvariant()} timer ended while its warning could not be seen (locked PC or full-screen game). Nothing was done.");
                return;
        }

        if (powerTimerWarning != null && !powerTimerWarning.Visible)
        {
            // never act on a warning that is not on the screen
            CancelPowerTimer();
            Notify("The timer was cancelled because its warning was closed.");
            return;
        }
        powerTimerWarning?.UpdateCountdown((int)Math.Ceiling(powerTimer.Remaining.TotalSeconds));
        Invalidate();
    }

    private void PerformPowerAction()
    {
        EndPowerTimer();
        Update();
        string? problem = powerActions.Execute(powerTimer.Action);
        if (problem != null)
            Notify($"{PowerActionNames[(int)powerTimer.Action]} did not happen. {problem}");
    }

    private readonly Func<Form, bool> warningIsSeen = ScreenState.UserSees;

    private void PlaceWarning()
    {
        if (powerTimerWarning == null) return;
        Rectangle area = Screen.FromControl(this).WorkingArea;
        powerTimerWarning.Location = new Point(
            area.Left + (area.Width - powerTimerWarning.Width) / 2,
            area.Top + (area.Height - powerTimerWarning.Height) / 2);
    }

    private bool ShowPowerTimerWarning()
    {
        try
        {
            CloseWarning();
            var warning = new WarningForm(PowerActionNames[(int)powerTimer.Action]);
            powerTimerWarning = warning;
            warning.CancelRequested += (_, _) => { if (powerTimerWarning == warning) CancelPowerTimer(); };
            warning.ProceedRequested += (_, _) => { if (powerTimer.Proceed()) PerformPowerAction(); };

            PlaceWarning();
            warning.Show();
            warning.Activate();
            SystemSounds.Exclamation.Play();
            return warning.Visible;
        }
        catch
        {
            return false;
        }
    }

    private void SavePowerTimerPreference() => Settings.Write("LastPowerAction", powerTimerAction);

    private void LoadPowerTimerPreference()
    {
        int saved = Settings.Read("LastPowerAction", powerTimerAction);
        if (saved >= 0 && saved <= 2) powerTimerAction = saved;
    }

    private bool HandlePowerTimerClick(PointF location)
    {
        // Power timer header click — toggle section
        if (ptHeaderRect.Contains(location))
        {
            powerTimerSectionExpanded = !powerTimerSectionExpanded;

            if (!powerTimerSectionExpanded && customMinutesBox != null)
                customMinutesBox.Visible = false;

            StartSizeAnimation();

            if (powerTimerSectionExpanded)
            {
                if (!powerTimer.Active)
                    EnsureCustomMinutesBox();
                StartCollapseTimer(); // reset auto-collapse
            }

            return true;
        }

        if (!powerTimerSectionExpanded) return false;

        // Action buttons (Shutdown / Sleep / Hibernate)
        for (int i = 0; i < 3; i++)
        {
            if (ptActionRects[i].Contains(location) && !powerTimer.Active)
            {
                powerTimerAction = i;
                StartCollapseTimer();
                Invalidate();
                return true;
            }
        }

        // Preset buttons (15, 30, 45, 60)
        for (int i = 0; i < PresetMinutes.Length; i++)
        {
            if (ptPresetRects[i].Contains(location) && !powerTimer.Active)
            {
                powerTimerSelectedMinutes = PresetMinutes[i];
                if (customMinutesBox != null)
                    customMinutesBox.Text = powerTimerSelectedMinutes.ToString();
                StartCollapseTimer();
                Invalidate();
                return true;
            }
        }

        // Start button
        if (ptStartBtnRect.Contains(location) && !powerTimer.Active)
        {
            // Read custom box value
            if (customMinutesBox != null && int.TryParse(customMinutesBox.Text, out int mins) && mins > 0)
                powerTimerSelectedMinutes = mins;

            StartPowerTimer((PowerAction)powerTimerAction, powerTimerSelectedMinutes);
            StartCollapseTimer();
            return true;
        }

        // Cancel button
        if (ptCancelBtnRect.Contains(location) && powerTimer.Active)
        {
            CancelPowerTimer();
            StartCollapseTimer();
            return true;
        }

        // Click inside section — consume but don't toggle expanded
        float ptSectionTop = ptHeaderRect.Bottom;
        if (location.Y >= ptSectionTop && location.Y <= ptSectionTop + PowerTimerContentHeight)
        {
            StartCollapseTimer();
            return true;
        }

        return false;
    }

    private void EnsureCustomMinutesBox()
    {
        if (customMinutesBox != null && !customMinutesBox.IsDisposed)
        {
            customMinutesBox.Visible = true;
            return;
        }

        customMinutesBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Raised,
            ForeColor = Theme.Text,
            Font = new Font("Segoe UI", 19f * Ui.Scale, FontStyle.Regular, GraphicsUnit.Pixel),
            TextAlign = HorizontalAlignment.Center,
            MaxLength = 4,
            Text = powerTimerSelectedMinutes.ToString()
        };

        customMinutesBox.KeyPress += (_, ke) =>
        {
            if (!char.IsDigit(ke.KeyChar) && ke.KeyChar != (char)8) // allow backspace
                ke.Handled = true;
        };

        customMinutesBox.KeyDown += (_, ke) =>
        {
            if (ke.KeyCode == Keys.Enter)
            {
                ke.SuppressKeyPress = true;
                if (int.TryParse(customMinutesBox.Text, out int m) && m > 0)
                {
                    powerTimerSelectedMinutes = m;
                    StartPowerTimer((PowerAction)powerTimerAction, m);
                    StartCollapseTimer();
                }
            }
        };

        customMinutesBox.TextChanged += (_, _) =>
        {
            if (int.TryParse(customMinutesBox.Text, out int v) && v > 0)
            {
                powerTimerSelectedMinutes = v;
                Invalidate();
            }
        };

        customMinutesBox.GotFocus += (_, _) => customMinutesBox.SelectAll();
        customMinutesBox.MouseClick += (_, _) => customMinutesBox.SelectAll();

        Controls.Add(customMinutesBox);
        customMinutesBox.BringToFront();
    }

    private void PositionCustomMinutesBox()
    {
        if (customMinutesBox == null || customMinutesBox.IsDisposed) return;

        if (!expanded || !powerTimerSectionExpanded || powerTimer.Active)
        {
            customMinutesBox.Visible = false;
            return;
        }

        customMinutesBox.Visible = true;
        customMinutesBox.Location = new Point(
            Ui.Px(ptCustomBoxRect.X + 4),
            Ui.Px(ptCustomBoxRect.Y) + (Ui.Px(ptCustomBoxRect.Height) - customMinutesBox.PreferredHeight) / 2
        );
        customMinutesBox.Size = new Size(
            Ui.Px(ptCustomBoxRect.Width - 8),
            Ui.Px(ptCustomBoxRect.Height - 6)
        );
    }
}
