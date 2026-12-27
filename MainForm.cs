using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DiskMonitor;

public partial class MainForm : Form
{
#if PREVIEW
    private const string AppName = "DiskMonitor Preview";
#else
    private const string AppName = "DiskMonitor";
#endif
    private const string DeveloperName = "DgLogiQ";
    private static readonly string AppVersion =
        typeof(MainForm).Assembly.GetName().Version.ToString(3);

    private const string AlwaysOnTopValueName =
        "AlwaysOnTop";
    private const string PositionValueName = "Position";
    private const string StartupMigratedValueName = "StartupMigrated";

    // Auto-collapse: seconds before expanded view collapses on its own.
    private const int AutoCollapseSeconds = 8;

    // Reading the drives is the largest part of the idle cost. Opening the card always reads at once.
    private const int RefreshCollapsedMs = 10000;
    private const int RefreshExpandedMs = 5000;

    // Smooth expand/collapse animation settings
    private const int AnimDurationMs = 340;
    private System.Windows.Forms.Timer? animTimer;
    private DateTime animStartTime;
    private Rectangle animStart;
    private Rectangle animTarget;
    private bool isAnimating;

    private readonly System.Windows.Forms.Timer refreshTimer;
    private System.Windows.Forms.Timer? collapseTimer;
    private readonly ContextMenuStrip menu;
    private readonly List<DriveStat> drives = new();

    private bool alwaysOnTop = true;
    private bool expanded;
    private bool mouseHeld;
    private bool dragging;

    private Point dragStartCursor;
    private Point dragStartWindow;

    private InfoPopup? infoPopup;

    private bool readingDrives;
    private BarPosition? position; // null: top centre of the main monitor

    [DllImport("kernel32.dll")]
    private static extern long GetTickCount64();

    [DllImport("user32.dll")]
    private static extern IntPtr RegisterSuspendResumeNotification(IntPtr window, int flags);

    [DllImport("user32.dll")]
    private static extern bool UnregisterSuspendResumeNotification(IntPtr registration);

    private IntPtr sleepNotice;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    // The installer sends this after the user has agreed to close the app.
    private static readonly int CloseMessage = RegisterWindowMessage(Program.CloseMessageName);
    private static readonly int OpenMessage = RegisterWindowMessage(Program.OpenMessageName);

    public MainForm()
    {
#if PREVIEW
        powerActions = new SimulatedPowerActions();
#else
        powerActions = new WindowsPowerActions();
#endif
        startup = new StartupManager(Application.ExecutablePath, StartupManager.DefaultShortcut);
        Text = AppName;
        Theme.Choose(themeSetting);

        // Load the icon that is embedded in this EXE
        // (set via <ApplicationIcon> in the .csproj).
        // This ensures the Start menu, Alt-Tab, and
        // Task Manager all show our custom HDD icon.
        try
        {
            Icon =
                System.Drawing.Icon
                .ExtractAssociatedIcon(
                    Application.ExecutablePath
                )!;
        }
        catch { /* fall back to default */ }

        AutoScaleMode = AutoScaleMode.None;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;

        alwaysOnTop = Settings.Read(AlwaysOnTopValueName, 1) != 0;
        position = BarPosition.Parse(Settings.Value(PositionValueName) as string);
        // The taskbar button is prevented by the tool window style in CreateParams. ShowInTaskbar = false
        // would give the window an owner, and Windows sends no broadcast to a hidden window with an owner:
        // the installer, a second start and sleep would not reach the bar during full screen.

        BackColor = Theme.Back;
        ForeColor = Theme.Text;

        DoubleBuffered = true;
        Opacity = NormalOpacity;

        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true
        );

        menu = CreateMenu();
        ContextMenuStrip = menu;

        refreshTimer =
            new System.Windows.Forms.Timer
            {
                Interval = RefreshCollapsedMs
            };

        refreshTimer.Tick +=
            (_, _) => UpdateDrives();

        MouseDown += BeginMouseAction;
        MouseMove += ContinueMouseAction;
        MouseMove += ResetCollapseTimerOnHover;
        MouseMove += (_, e) => { HoverHeader(HeaderButtonAt(Ui.Units(e.Location))); UpdateCursor(Ui.Units(e.Location)); };
        MouseLeave += (_, _) => { HoverHeader(""); Cursor = Cursors.Default; };
        MouseUp += EndMouseAction;

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        Shown += (_, _) =>
        {
            if (firstRead != null) UpdateDrives(); // still being read
            RefreshAlwaysOnTopState();
#if !PREVIEW || SETUPTEST
            // Asking the Task Scheduler is slow, so only once; a new shortcut means an old version was used again.
            if (Settings.Read(StartupMigratedValueName, 0) == 0 || File.Exists(StartupManager.DefaultShortcut))
            {
                startup.MigrateLegacy();
                Settings.Write(StartupMigratedValueName, 1);
            }
            RepairStartupPath();
#endif
            RefreshStartWithWindowsState();

            refreshTimer.Start();
            StartOverlay();

            // Startup stabilization timer:
            // At boot/logon, display drivers and the taskbar may resize or take 1-3 seconds to settle.
            // Re-assert positioning and topmost state so the widget never vanishes or clips offscreen.
            var bootTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            int bootTicks = 0;
            bootTimer.Tick += (_, _) =>
            {
                bootTicks++;
                PlaceWindow();
                ScreenState.Raise(this);
                if (bootTicks >= 3)
                {
                    bootTimer.Stop();
                    bootTimer.Dispose();
                }
            };
            FormClosed += (_, _) => bootTimer.Dispose();
            bootTimer.Start();
        };

        FormClosed += (_, _) =>
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

            animTimer?.Stop();
            animTimer?.Dispose();

            collapseTimer?.Stop();
            collapseTimer?.Dispose();

            powerTimerTickTimer?.Stop();
            powerTimerTickTimer?.Dispose();

            if (infoPopup != null &&
                !infoPopup.IsDisposed)
            {
                infoPopup.Close();
            }

            CloseWarning();
            notice?.Dispose();
            headerIcon?.Dispose();
            headerTip.Dispose();
            timerActiveMutex?.Dispose();
        };

        PlaceWindow();
    }

    // Starting, or coming back after full screen, never takes the keyboard from another program.
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int CS_DROPSHADOW = 0x00020000;

            var cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW;
            const int WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
            cp.ExStyle = (cp.ExStyle & ~WS_EX_APPWINDOW) | WS_EX_TOOLWINDOW;
            if (Passive) cp.ExStyle |= WS_EX_TRANSPARENT;

            return cp;
        }
    }

    // One short message. It never takes the keyboard focus away from another program.
    private void Notify(string text)
    {
        notice?.Dispose();
        notice = new NoticeForm(text);
        Rectangle area = Screen.FromControl(this).WorkingArea;
        int x = Math.Max(area.Left + 8, Math.Min(Left + (Width - notice.Width) / 2, area.Right - notice.Width - 8));
        int y = Bottom + 8 + notice.Height > area.Bottom ? Top - notice.Height - 8 : Bottom + 8;
        notice.Location = new Point(x, y);
        notice.Show();
    }

    private NoticeForm? notice;

    // Exit would silently drop a running timer, so ask first.
    private void ExitByUser()
    {
        if (powerTimer.Active)
        {
            string details = $"{PowerActionNames[(int)powerTimer.Action]} is scheduled at {DateTime.Now + powerTimer.Remaining:t}.";
            if (!ConfirmForm.Ask(this, "Exit and cancel the timer?", details, "Keep it running", "Exit")) return;
        }
        Close();
    }

    private const int WM_SETTINGCHANGE = 0x1A;
    private const int SPI_SETWORKAREA = 0x2F;
    private const int WM_POWERBROADCAST = 0x218;
    private const int PBT_APMSUSPEND = 4;
    private const int PBT_APMRESUMESUSPEND = 7;
    private const int PBT_APMRESUMEAUTOMATIC = 18;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == CloseMessage && CloseMessage != 0)
        {
            Close();
            return;
        }
        if (m.Msg == OpenMessage && OpenMessage != 0)
        {
            if (overlayReady) OpenByUser(); // the program was started again while it runs
            return;
        }
        if (m.Msg == WM_HOTKEY)
        {
            if (expanded) ToggleExpanded();
            else OpenByUser();
            return;
        }
        if (m.Msg == WM_POWERBROADCAST && ((int)m.WParam == PBT_APMSUSPEND || (int)m.WParam == PBT_APMRESUMESUSPEND || (int)m.WParam == PBT_APMRESUMEAUTOMATIC))
            powerTimer.NoteSleep();
        base.WndProc(ref m);
        if (m.Msg == WM_SETTINGCHANGE && (int)m.WParam == SPI_SETWORKAREA)
            PlaceWindow(); // the taskbar moved or changed its size
        if (m.Msg == WM_SETTINGCHANGE && IsHandleCreated) BeginInvoke(new Action(RefreshTheme)); // perhaps light, dark or high contrast
    }

    // ─────────────────────────────────────────────
    // Mouse Handling
    // ─────────────────────────────────────────────

    private void BeginMouseAction(
        object? sender,
        MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;

        // The second half of a double-click on the bar must not close the card that the first half opened.
        Size same = SystemInformation.DoubleClickSize;
        Point here = PointToScreen(e.Location);
        if (openedAt != 0 && unchecked(Environment.TickCount - openedAt) < SystemInformation.DoubleClickTime &&
            Math.Abs(here.X - openedFrom.X) <= same.Width && Math.Abs(here.Y - openedFrom.Y) <= same.Height) return;

        pressedHeader = HeaderButtonAt(Ui.Units(e.Location));
        if (pressedHeader != "") return; // acts when released, like every button in Windows

        // Check power timer hit regions in expanded view
        if (expanded && HandlePowerTimerClick(Ui.Units(e.Location)))
        {
            powerTimerPressed = true;
            return;
        }

        powerTimerPressed = false;
        if (OnScrollLine(Ui.Units(e.Location)))
        {
            scrolling = Capture = true;
            DragScrollLine(Ui.Units(e.Location));
            return;
        }
        mouseHeld = true;
        dragging = false;

        dragStartCursor = Cursor.Position;
        dragStartWindow = Location;

        Capture = true;
    }

    private void ContinueMouseAction(
        object? sender,
        MouseEventArgs e)
    {
        scrolling &= Capture; // another window may have taken the mouse
        if (scrolling) DragScrollLine(Ui.Units(e.Location));
        if (!mouseHeld)
            return;

        Point current = Cursor.Position;

        int dx =
            current.X - dragStartCursor.X;

        int dy =
            current.Y - dragStartCursor.Y;

        if (!dragging &&
            (Math.Abs(dx) > 4 ||
             Math.Abs(dy) > 4))
        {
            dragging = true;
        }

        if (dragging)
        {
            Location = new Point(
                dragStartWindow.X + dx,
                dragStartWindow.Y + dy
            );

            PositionInfoPopup();
        }
    }

    private void EndMouseAction(
        object? sender,
        MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;

        if (pressedHeader != "")
        {
            string pressed = pressedHeader;
            pressedHeader = "";
            if (HeaderButtonAt(Ui.Units(e.Location)) == pressed) PressHeader(pressed, false);
            return;
        }

        if (powerTimerPressed)
        {
            powerTimerPressed = false;
            return;
        }

        if (scrolling)
        {
            scrolling = Capture = false;
            Invalidate();
            return;
        }

        if (!mouseHeld) return;
        Capture = false;

        bool wasDragging = dragging;

        mouseHeld = false;
        dragging = false;

        if (wasDragging) FinishDrag();
        else if (expanded) ToggleExpanded();
        else OpenByUser();
    }

    private void UpdateCursor(PointF location)
    {
        if (mouseHeld || dragging)
        {
            Cursor = Cursors.Default;
            return;
        }

        if (!expanded)
        {
            Cursor = Cursors.Hand;
            return;
        }

        if (ptHeaderRect.Contains(location) || hotHeader != "")
        {
            Cursor = Cursors.Hand;
            return;
        }

        if (powerTimerSectionExpanded)
        {
            if (!powerTimer.Active)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (ptActionRects[i].Contains(location)) { Cursor = Cursors.Hand; return; }
                }
                for (int i = 0; i < PresetMinutes.Length; i++)
                {
                    if (ptPresetRects[i].Contains(location)) { Cursor = Cursors.Hand; return; }
                }
                if (ptStartBtnRect.Contains(location)) { Cursor = Cursors.Hand; return; }
            }
            else
            {
                if (ptCancelBtnRect.Contains(location)) { Cursor = Cursors.Hand; return; }
            }
        }

        Cursor = Cursors.Default;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        try
        {
            BeginInvoke(new Action(() =>
            {
                PlaceWindow();
                ScreenState.Raise(this);
                PlaceWarning();
                Invalidate();
            }));
        }
        catch { }
    }

    // ─────────────────────────────────────────────
    // Expand / Collapse & Animation
    // ─────────────────────────────────────────────

    private void ToggleExpanded()
    {
        HideInfoPopup();
        HoverHeader("");
        pressedHeader = "";
        scrolling = false;
        listOffset = 0;

        expanded = !expanded;
        if (expanded)
        {
            SetHidden(false); // asked for by shortcut or a second start
            notice?.Close();  // it would cover the card
        }

        menu.Items[0].Text =
            expanded
                ? "Collapse"
                : "Expand";

        if (!expanded)
        {
            powerTimerSectionExpanded = false;
            if (customMinutesBox != null)
                customMinutesBox.Visible = false;
        }
        else
        {
            // Auto-expand power timer section when timer is active
            if (powerTimer.Active)
                powerTimerSectionExpanded = true;

            // Load preference when expanding
            if (!powerTimer.Active)
                LoadPowerTimerPreference();
        }

        if (expanded)
            StartCollapseTimer();
        else
            StopCollapseTimer();

        refreshTimer.Interval = expanded ? RefreshExpandedMs : RefreshCollapsedMs;
        if (expanded) UpdateDrives();
        SetFocusedStop(null);
        if (!expanded) ReturnFocus();
        UpdateOverlay();
        StartSizeAnimation();
    }

    private Size GetTargetSize(bool isExpanded)
    {
        if (isExpanded)
        {
            int height = HeaderHeight + ListHeight + PowerTimerHeaderHeight + ExpandedFooterHeight;

            // Add power timer content if section is expanded
            if (powerTimerSectionExpanded)
                height += PowerTimerContentHeight;

            return new Size(Ui.Px(ExpandedWidth), Ui.Px(height));
        }
        else
        {
            return new Size(Ui.Px(GetMiniBarWidth()), Ui.Px(MiniHeight));
        }
    }

    private void StartSizeAnimation()
    {
        if (customMinutesBox != null)
            customMinutesBox.Visible = false;

        animStart = Bounds;
        animTarget = TargetBounds(GetTargetSize(expanded));

        if (animStart == animTarget)
        {
            PositionCustomMinutesBox();
            return;
        }

        animStartTime = DateTime.UtcNow;
        isAnimating = true;

        if (animTimer == null)
        {
            animTimer = new System.Windows.Forms.Timer { Interval = 15 };
            animTimer.Tick += OnAnimationTick;
        }

        animTimer.Stop();
        animTimer.Start();
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        double elapsed = (DateTime.UtcNow - animStartTime).TotalMilliseconds;
        double t = Math.Min(1.0, elapsed / AnimDurationMs);

        // Quartic Ease-Out for a subtle, buttery-smooth gliding deceleration
        double ease = 1.0 - Math.Pow(1.0 - t, 4);

        int Step(int from, int to) => (int)Math.Round(from + (to - from) * ease);
        int width = Step(animStart.Width, animTarget.Width);
        int center = Step(animStart.Left * 2 + animStart.Width, animTarget.Left * 2 + animTarget.Width) / 2;
        Bounds = new Rectangle(center - width / 2, Step(animStart.Top, animTarget.Top), width, Step(animStart.Height, animTarget.Height));
        UpdateRoundedRegion();
        Invalidate();

        if (t >= 1.0) PlaceWindow();
    }

    // Starts (or restarts) the auto-collapse timer.
    private void StartCollapseTimer()
    {
        if (collapseTimer == null)
        {
            collapseTimer =
                new System.Windows.Forms.Timer
                {
                    Interval =
                        AutoCollapseSeconds * 1000
                };

            collapseTimer.Tick += (_, _) =>
            {
                // An open menu belongs to the card; closing the card would close it under the pointer.
                if (menu.Visible)
                {
                    StartCollapseTimer();
                    return;
                }

                // Do not auto-collapse while actively configuring Power Timer settings or typing
                if (!powerTimer.Active && (powerTimerSectionExpanded || (customMinutesBox != null && customMinutesBox.Focused)))
                {
                    StartCollapseTimer();
                    return;
                }

                StopCollapseTimer();

                if (expanded)
                    ToggleExpanded();
            };
        }
        else
        {
            collapseTimer.Stop();
        }

        collapseTimer.Start();
    }

    // Stops and clears the auto-collapse timer.
    private void StopCollapseTimer()
    {
        collapseTimer?.Stop();
    }

    // Resets the collapse countdown whenever the
    // mouse moves over the expanded panel so the
    // user can read it without it disappearing.
    private void ResetCollapseTimerOnHover(
        object? sender,
        MouseEventArgs e)
    {
        if (expanded &&
            collapseTimer != null &&
            collapseTimer.Enabled)
        {
            collapseTimer.Stop();
            collapseTimer.Start();
        }
    }

    private void ToggleInfoPopup()
    {
        if (infoPopup != null &&
            !infoPopup.IsDisposed &&
            infoPopup.Visible)
        {
            infoPopup.Hide();
            return;
        }

        if (infoPopup == null ||
            infoPopup.IsDisposed)
        {
            infoPopup = new InfoPopup(AppName, AppVersion, DeveloperName);
        }

        PositionInfoPopup();

        infoPopup.TopMost = alwaysOnTop;
        infoPopup.Show(this);
        infoPopup.BringToFront();
    }

    private void HideInfoPopup()
    {
        if (infoPopup != null &&
            !infoPopup.IsDisposed)
        {
            infoPopup.Hide();
        }
    }

    private void PositionInfoPopup()
    {
        if (infoPopup == null ||
            infoPopup.IsDisposed)
            return;

        int x = Right + 7;

        int y =
            Top +
            (Height - infoPopup.Height) / 2;

        Rectangle workingArea =
            Screen
            .FromControl(this)
            .WorkingArea;

        // If there isn't enough space on the right,
        // place it on the left.
        if (x + infoPopup.Width >
            workingArea.Right)
        {
            x =
                Left -
                infoPopup.Width -
                7;
        }

        if (y < workingArea.Top)
            y = workingArea.Top + 4;

        if (y + infoPopup.Height >
            workingArea.Bottom)
        {
            y =
                workingArea.Bottom -
                infoPopup.Height -
                4;
        }

        infoPopup.Location =
            new Point(x, y);
    }

    // The monitor of the saved position while it is connected, otherwise the main monitor.
    private Screen? SavedScreen => position == null ? null : Array.Find(Screen.AllScreens, s => s.DeviceName == position.Screen);
    private Rectangle TargetArea => (SavedScreen ?? Screen.PrimaryScreen)?.WorkingArea ?? Rectangle.Empty;

    private Rectangle TargetBounds(Size size)
    {
        BarPosition? use = SavedScreen == null ? null : position;
        Rectangle area = TargetArea;
        if (area.Width <= 0 || area.Height <= 0) return new Rectangle(Location, size); // displays are not ready yet
        return BarPosition.Place(use, area, size, Ui.Px(MiniHeight), Ui.Px(8));
    }

    // Final size and position at once. Used after every change of the screen, the taskbar or the content.
    private void PlaceWindow()
    {
        if (dragging || IsDisposed) return;
        animTimer?.Stop();
        isAnimating = false;
        Bounds = TargetBounds(GetTargetSize(expanded));
        UpdateRoundedRegion();
        PositionCustomMinutesBox();
        PositionInfoPopup();
        Invalidate();
    }

    // Keeps the place where the user dropped the window and pulls it back when a part is off the screen.
    private void FinishDrag()
    {
        dragging = false;
        Screen screen = Screen.FromPoint(Cursor.Position);
        position = BarPosition.From(screen.DeviceName, screen.WorkingArea, Bounds, Ui.Px(MiniHeight));
        Settings.Write(PositionValueName, position.ToString());
        PlaceWindow();
    }

    private void ResetPosition()
    {
        position = null;
        Settings.Write(PositionValueName, null);
        PlaceWindow();
    }

    // A sleeping or failing disk can take seconds to answer, so drives are read in the background.
    private async void UpdateDrives()
    {
        if (readingDrives) return;
        readingDrives = true;
        try
        {
            Task<List<DriveStat>> read = firstRead ?? Task.Run(DriveStat.ReadAll);
            firstRead = null;
            List<DriveStat> found = await read;
            if (!IsDisposed) ShowDrives(found);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            // keep the last known values; the next refresh tries again
        }
        finally
        {
            readingDrives = false;
        }
    }

    private void ShowDrives(List<DriveStat> found)
    {
        bool same = found.Count == drives.Count;
        for (int i = 0; same && i < found.Count; i++)
            same = found[i].Name == drives[i].Name && found[i].Label == drives[i].Label && found[i].Total == drives[i].Total && found[i].Free == drives[i].Free;
        if (same) return;

        foreach (DriveStat drive in found)
            if (drives.Find(d => d.Name == drive.Name) is { } before) drive.Follow(before);
        drives.Clear();
        drives.AddRange(found);
        Announce();
        if (isAnimating) return; // the animation ends with the new size

        PlaceWindow();
    }

    protected override void OnResize(
        EventArgs e)
    {
        base.OnResize(e);
        UpdateRoundedRegion();
    }

    private bool roundedBySystem;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        roundedBySystem = Theme.RoundBySystem(this);
        if (roundedBySystem) Region = null; // the shape cut before the window existed
        // Also reaches a hidden window and PCs with Modern Standby.
        sleepNotice = RegisterSuspendResumeNotification(Handle, 0);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (sleepNotice != IntPtr.Zero) UnregisterSuspendResumeNotification(sleepNotice);
        sleepNotice = IntPtr.Zero;
        base.OnHandleDestroyed(e);
    }

    private void UpdateRoundedRegion()
    {
        if (!roundedBySystem && Width > 0 && Height > 0) Theme.Cut(this, Theme.Corner);
    }

    internal static GraphicsPath RoundedRectangle(RectangleF rect, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        var path = new GraphicsPath();
        if (d <= 0) { path.AddRectangle(rect); return path; }
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}