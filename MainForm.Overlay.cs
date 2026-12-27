using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DiskMonitor;

// How the bar behaves above other programs: clicks pass through (Windows does this itself), the bar fades under the
// pointer, hides during full screen, and has an optional shortcut. Opening it is in MainForm.Activation.cs.
public partial class MainForm
{
    private int EndWidth => passItem.Checked ? 0 : 20; // room for a chevron, when the bar itself takes clicks
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WM_HOTKEY = 0x0312;
    private const int HotKeyId = 1;
    private const string HotKeyText = "Ctrl+Alt+D";
    private const double NormalOpacity = 0.98;
    private const double FadedOpacity = 0.15;

    // The pointer is looked at often only while it is near the bar and moving.
    private const int NearMs = 150;
    private const int ShownMs = 50;  // while the opening button is shown, 2 s at most
    private const int StillMs = 600; // when Windows does not report movements to us
    private const int SoonestMs = 15;
    private const int ListenNear = 100; // units around the bar; further than a pointer comes between two looks and still clicks
    private const int StillAfterLooks = 10;
    private const int LookMs = 1000; // the pointer rests, or only the full-screen check is needed

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, System.Text.StringBuilder text, int size, uint flags, IntPtr layout);

    private readonly ToolStripMenuItem passItem = new("Let Clicks Pass Through") { CheckOnClick = true };
    private readonly ToolStripMenuItem fadeItem = new("Fade Under the Pointer") { CheckOnClick = true };
    private readonly ToolStripMenuItem hideItem = new("Hide During Full Screen") { CheckOnClick = true };
    private readonly ToolStripMenuItem hotKeyItem = new("Shortcut " + HotKeyText) { CheckOnClick = true };
    private readonly System.Windows.Forms.Timer lookTimer = new() { Interval = NearMs };
    private bool overlayReady;
    private bool hotKeyActive;
    private Point lastPointer;
    private int stillLooks;
    private IntPtr fullScreenWindow;
    private IntPtr lastForeground, lastProgram; // lastProgram: not DiskMonitor and not the taskbar
    private bool hidden; // because of fullScreenWindow

    private bool Passive => overlayReady && passItem.Checked && !expanded;
    private bool Watching => Passive && !hidden;
    private bool Fading => Watching && fadeItem.Checked;

    private ToolStripMenuItem CreateBarMenu()
    {
        passItem.Checked = Settings.Read("ClickThrough", 1) != 0;
        fadeItem.Checked = Settings.Read("Fade", 1) != 0;
        hideItem.Checked = Settings.Read("HideInFullScreen", 1) != 0;
        hotKeyItem.Checked = Settings.Read("Shortcut", 0) != 0; // off: other programs use the same keys
        passItem.CheckedChanged += (_, _) => { Settings.Write("ClickThrough", passItem.Checked ? 1 : 0); UpdateOverlay(); PlaceWindow(); };
        fadeItem.CheckedChanged += (_, _) => { Settings.Write("Fade", fadeItem.Checked ? 1 : 0); UpdateOverlay(); };
        hideItem.CheckedChanged += (_, _) => { Settings.Write("HideInFullScreen", hideItem.Checked ? 1 : 0); UpdateOverlay(); };
        hotKeyItem.CheckedChanged += (_, _) => { Settings.Write("Shortcut", hotKeyItem.Checked ? 1 : 0); UpdateHotKey(true); };

        var bar = new ToolStripMenuItem("Bar");
        bar.DropDownItems.AddRange(new ToolStripItem[]
        {
            passItem, fadeItem, hideItem, hotKeyItem, new ToolStripSeparator(),
            new ToolStripMenuItem("Reset Position", null, (_, _) => ResetPosition())
        });
        return bar;
    }

    private void StartOverlay()
    {
        overlayReady = true;
        StartActivation();
        lookTimer.Tick += (_, _) => Look(ScreenState.GetForegroundWindow(), pointerNow());
        FormClosed += (_, _) => { lookTimer.Dispose(); UnregisterHotKey(Handle, HotKeyId); };
        UpdateHotKey(false);
        UpdateOverlay();
    }

    private void UpdateOverlay()
    {
        if (openButton == null) return;
        UpdateStyles(); // CreateParams adds or removes the click-through style
        ScreenState.KeepOnTop(openButton, alwaysOnTop);
        if (!Watching) StopActivation();
        stillLooks = 0;
        lookTimer.Interval = Watching ? NearMs : LookMs;
        lookTimer.Enabled = Watching || hideItem.Checked || hidden;
        if (!Fading) Opacity = NormalOpacity;
        Invalidate();
    }

    // One timer for everything that depends on the pointer or on the program in front.
    private void Look(IntPtr foreground, Point pointer)
    {
        NoteProgram(foreground);
        CheckFullScreen(foreground);
        if (!Watching) return;

        stillLooks = pointer == lastPointer ? stillLooks + 1 : 0;
        lastPointer = pointer;
        // Never in the middle of a press or a drag that belongs to another program.
        if (!hover.Shown && buttonDown()) hover.Used(pointer, Bounds, ButtonPlace);
        if (!openButton!.Held) hover.Look(clockNow(), pointer, Bounds, ButtonPlace, HoverDelay);
        ShowButton();
        if (Fading) Fade(pointer);

        // Listen near the bar (for clicks) and while the pointer rests (to wake up), not during other movement.
        bool rests = stillLooks >= StillAfterLooks;
        int near = Ui.Px(ListenNear);
        mouse.Listen(rests || Rectangle.Inflate(Bounds, near, near).Contains(pointer));
        int interval = hover.Shown ? ShownMs : !rests ? NearMs : mouse.Listening ? LookMs : StillMs;
        // Look again exactly when the pointer has rested long enough.
        if (hover.DueIn(clockNow(), pointer, Bounds, HoverDelay) is int due) interval = Math.Max(SoonestMs, Math.Min(interval, due));
        if (lookTimer.Interval != interval) lookTimer.Interval = interval;
    }

    // Where the keyboard goes back to when the card was opened with the icon beside the clock.
    private void NoteProgram(IntPtr foreground)
    {
        if (foreground == lastForeground) return;
        lastForeground = foreground;
        if (foreground != IntPtr.Zero && !ScreenState.IsOwn(foreground) && !ScreenState.IsTaskbar(foreground)) lastProgram = foreground;
    }

    // Hides the bar while a full-screen program is in front on its monitor. Work on another monitor
    // does not bring it back; switching to a normal window on the same monitor does.
    private void CheckFullScreen(IntPtr foreground)
    {
        if (expanded || dragging || menu.Visible) return;
        Rectangle monitor = Screen.FromControl(this).Bounds;
        if (!hideItem.Checked) fullScreenWindow = IntPtr.Zero;
        else if (ScreenState.IsFullScreen(foreground, monitor)) fullScreenWindow = foreground;
        else if (fullScreenWindow != IntPtr.Zero)
        {
            bool elsewhere = foreground == IntPtr.Zero || ScreenState.IsOwn(foreground) || Screen.FromHandle(foreground).Bounds != monitor;
            if (!elsewhere || !ScreenState.IsFullScreen(fullScreenWindow, monitor)) fullScreenWindow = IntPtr.Zero;
        }
        SetHidden(fullScreenWindow != IntPtr.Zero);
    }

    // The power timer keeps running while the bar is hidden; its warning is a separate window.
    private void SetHidden(bool value)
    {
        if (hidden == value) return;
        hidden = value;
        if (hidden)
        {
            HideInfoPopup();
            refreshTimer.Stop();
            Visible = false;
        }
        else
        {
            PlaceWindow();
            Visible = true;
            ScreenState.Raise(this);
            refreshTimer.Start();
            UpdateDrives();
        }
        UpdateOverlay();
    }

    // Makes the text under the bar readable. When the opening button appears, both are solid, as one piece.
    private void Fade(Point pointer)
    {
        if (hover.Shown) return; // the button brings the bar back, see OpenButton.Appear
        double wanted = Bounds.Contains(pointer) ? FadedOpacity : NormalOpacity;
        if (Math.Abs(Opacity - wanted) > 0.01) Opacity = wanted;
    }

    // ---- shortcut ----

    // Ctrl+Alt is also AltGr. Where AltGr+D writes a letter, the shortcut would steal that letter.
    private static bool ShortcutTypesText()
    {
        const byte down = 0x80;
        const uint leaveKeyboardStateAlone = 4;
        var state = new byte[256];
        state[(int)Keys.ControlKey] = state[(int)Keys.Menu] = down;
        foreach (InputLanguage language in InputLanguage.InstalledInputLanguages)
            if (ToUnicodeEx((uint)Keys.D, 0, state, new System.Text.StringBuilder(8), 8, leaveKeyboardStateAlone, language.Handle) != 0)
                return true;
        return false;
    }

    private void UpdateHotKey(bool chosenByUser)
    {
        const int noRepeatAltControl = 0x4000 | 0x0001 | 0x0002;
        if (hotKeyActive) UnregisterHotKey(Handle, HotKeyId);
        hotKeyActive = false;

        string problem = "";
        if (hotKeyItem.Checked)
        {
            if (ShortcutTypesText()) problem = "types a letter with your keyboard layout";
            else if (!RegisterHotKey(Handle, HotKeyId, noRepeatAltControl, (int)Keys.D)) problem = "is used by another program";
            else hotKeyActive = true;
        }
        hotKeyItem.Text = "Shortcut " + HotKeyText + (problem == "" ? "" : " (not available)");
        if (problem != "" && chosenByUser) Notify($"{HotKeyText} {problem}. Rest the pointer on the bar, or use the icon beside the clock.");
    }
}
