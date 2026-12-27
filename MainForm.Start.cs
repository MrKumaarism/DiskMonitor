using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DiskMonitor;

// The bar becomes visible once: at its place, in its size, painted, and without taking the keyboard.
public partial class MainForm
{
    // A sleeping or failing disk can take seconds. After this time the bar comes without the drives.
    private const int LongestWaitForDrives = 1500;

    // The drives decide the width, so they are read while the window is being prepared.
    private Task<List<DriveStat>>? firstRead = Task.Run(DriveStat.ReadAll);
    private bool mayShow, preparing;

    protected override void SetVisibleCore(bool value)
    {
        if (value && !mayShow)
        {
            base.SetVisibleCore(false);
            if (!preparing) ShowWhenReady();
            return;
        }
        if (!value || Visible)
        {
            base.SetVisibleCore(value);
            return;
        }

        // Windows shows a new window white until it is painted, so it is painted while it is still transparent.
        double opacity = Opacity;
        Opacity = 0;
        base.SetVisibleCore(true);
        Refresh();
        ScreenState.KeepOnTop(this, alwaysOnTop);
        Opacity = opacity;
    }

    private async void ShowWhenReady()
    {
        preparing = true;
        _ = Handle; // reachable for the installer and a second start from now on
        Task<List<DriveStat>> read = firstRead!;
        if (!read.IsCompleted) await Task.WhenAny(read, Task.Delay(LongestWaitForDrives));
        if (IsDisposed) return;
        if (read.Status == TaskStatus.RanToCompletion)
        {
            firstRead = null;
            ShowDrives(read.Result);
        }
        PlaceWindow();
        mayShow = true;
        Visible = true;
    }
}
