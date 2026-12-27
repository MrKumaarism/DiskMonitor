using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DiskMonitor;

// Ways to open the card while every click passes through the bar:
// - the pointer rests on the bar, a small button appears just outside it (HoverRule), a click on the button or the bar opens;
// - the icon in the notification area, always there;
// - optional: a double-click on the bar (ClickPair). After a first click, a window of the size of Windows' double-click
//   area waits at that point for the rest of the double-click time. The first click is never delayed, changed or repeated.
public partial class MainForm
{
    private const int ButtonWidth = 52, ButtonHeight = 25; // directly at the edge of the bar
    private const int ButtonSide = 8, ButtonBelow = 12;    // around the visible tab: not seen, but takes the click
    private const int FollowWindows = 0; // the hover time set in Windows
    private static readonly int[] HoverDelays = { FollowWindows, 600, 800 };

    private readonly ToolStripMenuItem doubleItem = new("Also Open with a Double-Click") { CheckOnClick = true };
    private readonly NotifyIcon trayIcon = new();
    private Icon? trayPicture;
    private readonly RawMouse mouse = new();
    private readonly HoverRule hover = new(Ui.Px(4), Ui.Px(12));
    private readonly ClickPair clicks = new(SystemInformation.DoubleClickTime, SystemInformation.DoubleClickSize);
    private readonly System.Windows.Forms.Timer secondClickTimer = new();
    private readonly Func<Point> pointerNow = () => Cursor.Position;
    private readonly Func<int> clockNow = () => Environment.TickCount;
    private readonly Func<bool> buttonDown = () => ScreenState.MouseButtonDown;
    private OpenButton? openButton;
    private SecondClick? secondClick;
    private int hoverSetting;
    private int buttonOffset; // from the left edge of the bar
    private bool buttonAbove;
    private Rectangle ButtonPlace { get; set; } // of the visible button with its margins
    private int openedAt; // by a click, for the second half of a double-click
    private Point openedFrom;
    private IntPtr previousWindow;

    private int HoverDelay => hoverSetting == FollowWindows ? SystemInformation.MouseHoverTime : hoverSetting;

    private ToolStripItem[] CreateOpeningMenu()
    {
        doubleItem.Checked = Settings.Read("DoubleClick", 0) != 0; // off: fast clicks on one spot also look like a double-click
        doubleItem.CheckedChanged += (_, _) => { Settings.Write("DoubleClick", doubleItem.Checked ? 1 : 0); PrepareSecondClick(); };

        hoverSetting = Settings.Read("HoverDelay", FollowWindows);
        if (!HoverDelays.Contains(hoverSetting)) hoverSetting = FollowWindows;
        var delays = new ToolStripMenuItem("Button Appears After");
        foreach (int ms in HoverDelays)
            delays.DropDownItems.Add(new ToolStripMenuItem(ms == FollowWindows ? "Windows Hover Time" : $"{ms / 1000.0:0.0} s", null,
                (_, _) => { hoverSetting = ms; Settings.Write("HoverDelay", ms); }) { Tag = ms });
        delays.DropDownOpening += (_, _) => { foreach (ToolStripMenuItem item in delays.DropDownItems) item.Checked = (int)item.Tag == hoverSetting; };
        return new ToolStripItem[] { delays, doubleItem };
    }

    private void StartActivation()
    {
        openButton = new OpenButton(this) { Owner = this };
        PrepareSecondClick();
        trayIcon.Icon = trayPicture = AppIcon.Load(SystemInformation.SmallIconSize.Width) ?? Icon;
        trayIcon.Text = AppName;
        trayIcon.ContextMenuStrip = menu;
        trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (expanded) ToggleExpanded(); else OpenByUser();
        };
        trayIcon.Visible = true;
        mouse.Moved += OnMouseMoved;
        mouse.Pressed += OnFirstPress;
        mouse.Released += OnFirstRelease;
        mouse.Other += () => { NoteBarUse(); Disarm(); };
        secondClickTimer.Tick += (_, _) => { if (secondClick is not { Held: true }) Disarm(); };
        LocationChanged += (_, _) => PlaceButton();
        SizeChanged += (_, _) => PlaceButton();
        menu.Closed += (_, _) => BeginInvoke(new Action(() => { if (!expanded) ReturnFocus(); }));
        FormClosed += (_, _) => { secondClickTimer.Dispose(); mouse.Dispose(); trayIcon.Dispose(); trayPicture?.Dispose(); openButton.Dispose(); secondClick?.Dispose(); };
    }

    // Nothing of this is active while the card is open or the bar is hidden.
    private void StopActivation()
    {
        hover.Hide();
        Disarm();
        mouse.Listen(false);
        ShowButton();
    }

    // ---- button beside the bar ----

    private void NoteBarUse()
    {
        hover.Used(pointerNow(), Bounds, ButtonPlace);
        ShowButton();
    }

    // Brings the window in line with the rule.
    private void ShowButton()
    {
        if (openButton == null || openButton.Visible == hover.Shown) return;
        if (hover.Shown)
        {
            buttonOffset = hover.RestPoint.X - Left - Ui.Px(ButtonWidth) / 2;
            PlaceButton();
            openButton.Appear();
        }
        else openButton.Visible = false;
        Invalidate(); // its frame opens and closes
    }

    // At the edge of the bar, beside its round corners and near the pointer; above the bar when there is no room below.
    private void PlaceButton()
    {
        if (openButton == null || !hover.Shown) return;
        int w = Ui.Px(ButtonWidth), h = Ui.Px(ButtonHeight), corner = Ui.Px(Theme.Corner - ButtonSide);
        buttonOffset = Math.Max(corner, Math.Min(Width - w - corner, buttonOffset));
        buttonAbove = Bottom + h > Screen.FromControl(this).WorkingArea.Bottom;
        ButtonPlace = new Rectangle(Left + buttonOffset, buttonAbove ? Top - h : Bottom, w, h);
        // Its window also covers the bar, unseen, and takes the clicks there. The bar itself always lets them pass, so
        // hiding this one window is enough to give everything back to the program below.
        openButton.Bounds = Rectangle.Union(Bounds, ButtonPlace);
    }

    private void OnMouseMoved()
    {
        hover.Moved(clockNow());
        // While the pointer rests, Windows wakes us at the first movement; there is nothing to look at until then.
        if (lookTimer.Interval != LookMs || !Watching) return;
        stillLooks = 0;
        Look(ScreenState.GetForegroundWindow(), pointerNow());
    }

    // ---- second click ----

    // Its window exists only while the option is on.
    private void PrepareSecondClick()
    {
        if (!overlayReady) return;
        Disarm();
        if (doubleItem.Checked) secondClick ??= new SecondClick(this);
        else { secondClick?.Dispose(); secondClick = null; }
    }

    private void OnFirstPress(int time)
    {
        Point p = pointerNow();
        NoteBarUse();
        clicks.Down(time, p, Watching && doubleItem.Checked && Bounds.Contains(p) && !(openButton!.Visible && openButton.Bounds.Contains(p)));
        if (!clicks.Armed) Disarm(false);
    }

    private void OnFirstRelease(int time)
    {
        if (secondClick == null || secondClick.Held || !clicks.Up(time, pointerNow())) return;
        secondClick.WaitAt(clicks.Area);
        secondClickTimer.Interval = Math.Max(1, clicks.Deadline - time);
        secondClickTimer.Start();
    }

    private void Disarm() => Disarm(true);

    private void Disarm(bool reset)
    {
        if (reset) clicks.Reset();
        secondClickTimer.Stop();
        if (secondClick != null && !secondClick.Held) secondClick.GoAway();
    }

    // ---- opening and focus ----

    private void OpenByUser()
    {
        RememberFocus();
        if (!expanded) ToggleExpanded();
        Activate();
    }

    private void RememberFocus()
    {
        IntPtr now = ScreenState.GetForegroundWindow();
        if (now == Handle || now == openButton?.Handle || now == secondClick?.Handle) return;
        previousWindow = ScreenState.IsTaskbar(now) ? lastProgram : now; // the icon was clicked
    }

    // After use, the keyboard goes back to the program the user came from.
    private void ReturnFocus()
    {
        IntPtr now = ScreenState.GetForegroundWindow();
        if (previousWindow != IntPtr.Zero && (now == Handle || now == openButton?.Handle)) SetForegroundWindow(previousWindow);
        previousWindow = IntPtr.Zero;
    }
}
