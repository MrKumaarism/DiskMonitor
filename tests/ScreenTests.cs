using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace DiskMonitor.Tests;

// What is really on the screen, with everything Windows adds (border, corners, transparency).
internal static class ScreenTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    private static object? Get(object o, string n) => typeof(MainForm).GetField(n, Any)!.GetValue(o);
    private static void Set(object o, string n, object? v) => typeof(MainForm).GetField(n, Any)!.SetValue(o, v);
    private static object? Call(object o, string n, params object[] a) => typeof(MainForm).GetMethod(n, Any, null, Array.ConvertAll(a, x => x.GetType()), null)!.Invoke(o, a);
    private static void Pump(int ms) { var w = System.Diagnostics.Stopwatch.StartNew(); do { Application.DoEvents(); Thread.Sleep(2); } while (w.ElapsedMilliseconds < ms); }

    public static void Run(Action<string, bool> check, string folder)
    {
        // A plain sheet behind, so that nothing of the user's screen is in the pictures.
        Rectangle area = Screen.PrimaryScreen!.WorkingArea;
        using var sheet = new Sheet { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, TopMost = true, BackColor = Color.FromArgb(120, 126, 136) };
        sheet.Bounds = new Rectangle(area.Right - Ui.Px(480), area.Bottom - Ui.Px(500), Ui.Px(480), Ui.Px(500));
        sheet.Show();
        foreach (var (name, choice) in new[] { ("dark", Theme.AlwaysDark), ("light", Theme.AlwaysLight) })
        {
            Settings.Write("Theme", choice);
            using var f = new MainForm();
            // The user's pointer must not matter here.
            Set(f, "pointerNow", new Func<Point>(() => new Point(-9999, -9999)));
            f.Show(); Pump(700);
            ((System.Windows.Forms.Timer)Get(f, "refreshTimer")!).Stop();
            LookTests.Drives(f, 72, 20);
            Set(f, "position", BarPosition.From(Screen.PrimaryScreen.DeviceName, area, new Rectangle(sheet.Left + (sheet.Width - f.Width) / 2, sheet.Top + Ui.Px(20), f.Width, f.Height), f.Height));
            Call(f, "PlaceWindow"); Pump(300);
            Shot(f, $"{name}_bar");
            ActivationTests.ShowButton(f); ((System.Windows.Forms.Timer)Get(f, "lookTimer")!).Stop(); Pump(300);
            Shot(f, $"{name}_hover");
            Call(f, "StopActivation");
            f.Visible = false; Pump(100); f.Visible = true; Pump(200);
            Shot(f, $"{name}_bar_shown_again");
            Call(f, "StartPowerTimer", PowerAction.Shutdown, 45); Pump(600);
            Shot(f, $"{name}_bar_timer");
            Call(f, "CancelPowerTimer"); Pump(500);
            Set(f, "powerTimerSectionExpanded", true); Call(f, "ToggleExpanded"); Set(f, "powerTimerSectionExpanded", true); Call(f, "EnsureCustomMinutesBox"); Pump(500);
            LookTests.Drives(f, 94, 36); Pump(100);
            Shot(f, $"{name}_card");
            Call(f, "ToggleExpanded"); Pump(500);
            using (var about = new InfoPopup("DiskMonitor", "1.0.8", "DgLogiQ") { TopMost = true, Location = new Point(sheet.Left + 40, sheet.Top + Ui.Px(150)) }) { about.Show(); Pump(250); Shot(about, $"{name}_about"); }
            using (var notice = new NoticeForm("The shutdown timer ended while this PC was asleep. Nothing was done.") { Location = new Point(sheet.Left + 10, sheet.Top + Ui.Px(150)) }) { notice.Show(); Pump(250); Shot(notice, $"{name}_notice"); }
            // Windows colours the border only of the active window, so these are activated (no keys, no buttons are pressed).
            using (var warning = new WarningForm("Shutdown") { StartPosition = FormStartPosition.Manual, Location = new Point(sheet.Left + 40, sheet.Top + Ui.Px(150)) }) { warning.Show(); warning.UpdateCountdown(24); warning.Activate(); Pump(300); check($"screen, {name}: the warning is active (needed for this check)", GetForegroundWindow() == warning.Handle); Shot(warning, $"{name}_warning_active"); }
            f.Activate(); Pump(300); check($"screen, {name}: the bar is active (needed for this check)", GetForegroundWindow() == f.Handle); Shot(f, $"{name}_bar_active");
            var menu = f.ContextMenuStrip!; menu.AutoClose = false;
            menu.Show(new Point(sheet.Left + 20, sheet.Top + 20)); Pump(250); Shot(menu, $"{name}_menu"); menu.AutoClose = true; menu.Close(); Pump(50);
            f.Close();

            void Shot(Control w, string file)
            {
                Rectangle r = Rectangle.Inflate(w.Bounds, Ui.Px(8), Ui.Px(8));
                if (file.EndsWith("hover")) r.Height += Ui.Px(24);
                using var b = new Bitmap(r.Width, r.Height);
                using (var g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                // Never keep a picture of anything but our own sheet and window.
                Color behind = Color.FromArgb(120, 126, 136);
                // The colour profile and the shadow of the window may change the sheet a little, but it stays plain grey.
                bool Near(int x, int y) { Color c = b.GetPixel(x, y); return behind.R - c.R is >= -4 and <= 24 && behind.G - c.G is >= -4 and <= 24 && behind.B - c.B is >= -4 and <= 24; }
                bool ours = sheet.Bounds.Contains(r) && Near(0, 0) && Near(b.Width - 1, 0) && Near(0, b.Height - 1) && Near(b.Width - 1, b.Height - 1);
                if (!ours) { check($"screen, {file}: only the test's own windows are in the picture (corners {b.GetPixel(0, 0).Name} {b.GetPixel(b.Width - 1, 0).Name} {b.GetPixel(0, b.Height - 1).Name} {b.GetPixel(b.Width - 1, b.Height - 1).Name}, picture {r}, sheet {sheet.Bounds})", false); return; }
                b.Save(Path.Combine(folder, $"screen_{file}.png"));
                // The middle of the four edges: our own quiet line, nothing colourful.
                int m = Ui.Px(8), worst = 0; Color at = Color.Empty;
                foreach (var (x, y, dx, dy) in new[] { (r.Width * 2 / 5, m, 0, 1), (r.Width * 1 / 5, m + w.Height - 1, 0, -1), (m, r.Height / 3, 1, 0), (m + w.Width - 1, r.Height / 3, -1, 0) })
                    for (int i = -1; i < 3; i++)
                    {
                        Color c = b.GetPixel(x + i * dx, y + i * dy);
                        int colour = Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
                        if (colour > worst) { worst = colour; at = c; }
                    }
                check($"screen, {file}: the edge has no bright colour (strongest {at.R},{at.G},{at.B})", worst < 30);
            }
        }
    }

    internal sealed class Sheet : Form
    {
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; } }
    }
}
