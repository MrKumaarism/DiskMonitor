using System;
using System.Windows.Forms;

namespace DiskMonitor;

// The context menu.
public partial class MainForm
{
    private ToolStripMenuItem alwaysOnTopItem = null!;
    private ToolStripMenuItem startWithWindowsItem = null!;
    private ToolStripMenuItem powerTimerCancelItem = null!;
    private readonly StartupManager startup;

    private ContextMenuStrip CreateMenu()
    {
        var menu = new ContextMenuStrip();

        menu.Items.Add(
            "Expand",
            null,
            (_, _) => { if (expanded) ToggleExpanded(); else OpenByUser(); }
        );

        menu.Items.Add(
            "About DiskMonitor",
            null,
            (_, _) => ToggleInfoPopup()
        );

        menu.Items.Add(
            "Refresh",
            null,
            (_, _) => UpdateDrives()
        );

        menu.Items.Add(
            new ToolStripSeparator()
        );

        // Power Timer submenu
        var powerTimerMenu = new ToolStripMenuItem("Power Timer");
        powerTimerMenu.DropDownItems.Add("Shutdown in 15 min", null, (_, _) => QuickPowerTimer(0, 15));
        powerTimerMenu.DropDownItems.Add("Shutdown in 30 min", null, (_, _) => QuickPowerTimer(0, 30));
        powerTimerMenu.DropDownItems.Add("Sleep in 15 min", null, (_, _) => QuickPowerTimer(1, 15));
        powerTimerMenu.DropDownItems.Add("Sleep in 30 min", null, (_, _) => QuickPowerTimer(1, 30));
        powerTimerMenu.DropDownItems.Add(new ToolStripSeparator());
        powerTimerMenu.DropDownItems.Add("Custom...", null, (_, _) =>
        {
            OpenByUser();
            powerTimerSectionExpanded = true;
            if (!powerTimer.Active) EnsureCustomMinutesBox();
            StartSizeAnimation();
        });
        var cancelLine = new ToolStripSeparator { Visible = false };
        powerTimerMenu.DropDownItems.Add(cancelLine);
        powerTimerCancelItem = new ToolStripMenuItem("Cancel Timer", null, (_, _) => CancelPowerTimer());
        powerTimerCancelItem.Visible = false;
        powerTimerMenu.DropDownItems.Add(powerTimerCancelItem);
        menu.Items.Add(powerTimerMenu);
        menu.Opening += (_, _) =>
        {
            powerTimerCancelItem.Visible = cancelLine.Visible = powerTimer.Active;
            RefreshStartWithWindowsState(); // Task Manager may have changed it
        };

        menu.Items.Add(
            new ToolStripSeparator()
        );

        alwaysOnTopItem =
            new ToolStripMenuItem(
                "Always on Top"
            );

        alwaysOnTopItem.Click +=
            (_, _) => ToggleAlwaysOnTop();

        menu.Items.Add(
            alwaysOnTopItem
        );

        startWithWindowsItem =
            new ToolStripMenuItem(
                "Start with Windows"
            );

        startWithWindowsItem!.Click +=
            (_, _) => ToggleStartWithWindows();

        menu.Items.Add(
            startWithWindowsItem
        );

        menu.Items.AddRange(CreateOpeningMenu());
        menu.Items.Add(CreateBarMenu());
        menu.Items.Add(CreateThemeMenu());

        menu.Items.Add(
            new ToolStripSeparator()
        );

        menu.Items.Add(
            "Exit",
            null,
            (_, _) => ExitByUser()
        );
        Theme.StyleMenu(menu);
        return menu;
    }

    private int themeSetting = Settings.Read("Theme", Theme.SameAsWindows);

    private ToolStripMenuItem CreateThemeMenu()
    {
        var themes = new ToolStripMenuItem("Theme");
        foreach (var (name, choice) in new[] { ("Same as Windows", Theme.SameAsWindows), ("Dark", Theme.AlwaysDark), ("Light", Theme.AlwaysLight) })
            themes.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) => { themeSetting = choice; Settings.Write("Theme", choice); RefreshTheme(); }) { Tag = choice });
        themes.DropDownOpening += (_, _) => { foreach (ToolStripMenuItem item in themes.DropDownItems) item.Checked = (int)item.Tag == themeSetting; };
        return themes;
    }

    private void RefreshTheme()
    {
        if (IsDisposed || !Theme.Choose(themeSetting)) return;
        Theme.RenderMenu(menu);
        foreach (Form? window in new Form?[] { this, infoPopup, notice, powerTimerWarning })
        {
            if (window == null || window.IsDisposed) continue;
            window.BackColor = Theme.Back;
            window.Invalidate();
        }
        if (customMinutesBox != null) (customMinutesBox.BackColor, customMinutesBox.ForeColor) = (Theme.Raised, Theme.Text);
        openButton?.Redraw();
    }

    private void RefreshAlwaysOnTopState()
    {
        if (alwaysOnTopItem != null)
            alwaysOnTopItem.Checked = alwaysOnTop;

        ScreenState.KeepOnTop(this, alwaysOnTop);
        if (openButton != null) ScreenState.KeepOnTop(openButton, alwaysOnTop);

        if (infoPopup != null &&
            !infoPopup.IsDisposed)
        {
            infoPopup.TopMost = alwaysOnTop;
        }
    }

    private void ToggleAlwaysOnTop()
    {
        alwaysOnTop = !alwaysOnTop;
        Settings.Write(AlwaysOnTopValueName, alwaysOnTop ? 1 : 0);
        RefreshAlwaysOnTopState();
    }

    private void RefreshStartWithWindowsState()
    {
        if (startWithWindowsItem == null)
            return;

        startWithWindowsItem.Checked =
            startup.IsEnabled();
    }

    private void ToggleStartWithWindows()
    {
#if PREVIEW && !SETUPTEST
        Notify("The preview does not change Windows startup.");
#else
        if (!startup.IsEnabled() && startup.InTemporaryFolder)
        {
            Notify("DiskMonitor runs from a temporary folder. Move DiskMonitor.exe to a permanent folder first.");
            return;
        }
        bool ok = startup.SetEnabled(!startup.IsEnabled());
        RefreshStartWithWindowsState();
        if (!ok) Notify("Windows did not accept the startup setting.");
#endif
    }

    // In the background: a drive that does not answer must not hold up the bar.
    private async void RepairStartupPath()
    {
        await System.Threading.Tasks.Task.Run(startup.RepairPath);
        if (!IsDisposed) RefreshStartWithWindowsState();
    }
}
