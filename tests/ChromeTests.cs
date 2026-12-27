using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DiskMonitor.Tests;

// The bar above a real Chrome (own temporary profile, hidden desktop): which window does Windows hit?
internal static class ChromeTests
{
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder t, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rect r);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }

    public static void Run(string chrome, Action<string, bool> check)
    {
        foreach (string mode in new[] { "maximized", "full screen" })
        {
            string profile = Path.Combine(Path.GetTempPath(), "DiskMonitorChromeTest" + mode.Length);
            using Process p = Process.Start(new ProcessStartInfo(chrome,
                $"--user-data-dir=\"{profile}\" --no-first-run --no-default-browser-check --disable-background-networking --disable-sync " +
                (mode == "maximized" ? "--start-maximized" : "--start-fullscreen") + " about:blank about:blank about:blank") { UseShellExecute = false })!;
            Environment.SetEnvironmentVariable("DISKMONITOR_TEST_KEY", @"Software\DgLogiQ\DiskMonitorTests_chrome");
            using var bar = new MainForm();
            try
            {
                IntPtr window = IntPtr.Zero;
                for (int i = 0; i < 100 && window == IntPtr.Zero; i++) { Thread.Sleep(100); window = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Chrome_WidgetWin_1", null); }
                Thread.Sleep(1500);
                if (mode == "maximized") ShowWindow(window, 3);
                bar.Show();
                var clock = Stopwatch.StartNew(); while (clock.ElapsedMilliseconds < 1500) { Application.DoEvents(); Thread.Sleep(10); }
                GetWindowRect(window, out Rect r);
                Console.WriteLine($"      Chrome {mode}: {r.L},{r.T} to {r.R},{r.B}; bar {bar.Bounds}");

                bool full = ScreenState.IsFullScreen(window, Screen.PrimaryScreen.Bounds);
                check($"Chrome {mode}: recognised as {(mode == "maximized" ? "a normal window" : "full screen")}", full == (mode != "maximized"));

                (int chrome, int other) Hits()
                {
                    int chromeHits = 0, others = 0;
                    for (int x = bar.Left + 6; x < bar.Right - 6; x += 5)
                        for (int y = bar.Top + 6; y < bar.Bottom - 6; y += 5)
                        {
                            var name = new StringBuilder(100); GetClassName(WindowFromPoint(new Point(x, y)), name, 100);
                            if (name.ToString().StartsWith("Chrome")) chromeHits++; else others++;
                        }
                    return (chromeHits, others);
                }
                var before = Hits(); ActivationTests.ShowButton(bar); var ready = Hits(); ActivationTests.HideButton(bar); var after = Hits();
                Console.WriteLine($"      points of the bar that reach Chrome / not: at rest {before}, button shown {ready}, afterwards {after}");
                check($"Chrome {mode}: every point reaches Chrome before and after, none while the button is shown", before.chrome > 200 && before.other == 0 && ready.chrome == 0 && after == before);
            }
            finally
            {
                bar.Close();
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\DgLogiQ\DiskMonitorTests_chrome", false);
                if (!p.HasExited) p.Kill(); // the instance started above, by its process id
                p.WaitForExit(5000); Thread.Sleep(1000);
                try { Directory.Delete(profile, true); } catch (Exception e) { Console.WriteLine("      profile not removed: " + e.Message); }
            }
        }
    }
}
