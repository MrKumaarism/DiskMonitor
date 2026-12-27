using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DiskMonitor.Tests;

// Films the start of a program on the real screen: every frame Windows shows (Desktop Duplication through ffmpeg) and
// every window the program makes. A plain green sheet covers the top of the screen, so nothing else is in the pictures.
// /start <exe> <folder> <name> [theme 0-2] [position]   The exe must be a preview or test build: it gets its own settings key.
internal static class StartRecorder
{
    private const int Height = 260, Rate = 165;
    private static readonly Color Green = Color.FromArgb(40, 120, 80);
    private delegate void WinEvent(IntPtr hook, uint e, IntPtr window, int obj, int child, uint thread, uint time);
    private delegate bool EnumProc(IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent callback, int process, int thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr w, out Rect r);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr w, out int process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr w, StringBuilder s, int n);

    private sealed class Seen { public double Ms; public Rectangle Box; public int White; public bool Changed; public string Text = ""; }

    private const int MostWidth = 700; // wider than any bar

    public static int Run(string exe, string folder, string name, int theme, string? position)
    {
        Directory.CreateDirectory(folder);
        string key = @"Software\DgLogiQ\DiskMonitorTests_start" + Process.GetCurrentProcess().Id;
        Registry.CurrentUser.DeleteSubKeyTree(key, false);
        if (theme >= 0) using (var k = Registry.CurrentUser.CreateSubKey(key)) { k.SetValue("Theme", theme); if (position != null) k.SetValue("Position", position); }

        int width = Screen.PrimaryScreen!.Bounds.Width;
        using var sheet = new Sheet { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, TopMost = true, BackColor = Green, Bounds = new Rectangle(0, 0, width, Height) };
        sheet.Show();
        Pump(500);

        var clock = Stopwatch.StartNew();
        var log = new List<string>();
        using var film = Process.Start(new ProcessStartInfo("ffmpeg", $"-v error -filter_complex ddagrab=framerate={Rate}:video_size={width}x{Height}:draw_mouse=0,hwdownload,format=bgra -t 7 -f rawvideo -") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var frames = new List<Seen>();
        double firstFrame = -1;
        bool foreign = false;
        var reader = new Thread(() =>
        {
            byte[] frame = new byte[width * Height * 4], before = new byte[frame.Length];
            Stream s = film.StandardOutput.BaseStream;
            Seen last = new();
            for (int n = 0; ; n++)
            {
                int got = 0, r;
                while (got < frame.Length && (r = s.Read(frame, got, frame.Length - got)) > 0) got += r;
                if (got < frame.Length) return;
                if (n == 0) firstFrame = clock.Elapsed.TotalMilliseconds;
                Seen now = Look(frame, width);
                now.Ms = n * 1000.0 / Rate;
                if (n == 0 && !now.Box.IsEmpty) { foreign = true; try { film.Kill(); } catch { } return; }
                now.Changed = n > 0 && !Same(frame, before);
                if (now.Box.Width > MostWidth) { foreign = true; try { film.Kill(); } catch { } return; } // another window: not ours to film
                if (now.Changed && frames.Count(x => x.Changed) < 60 && !now.Box.IsEmpty) Save(frame, width, now, Path.Combine(folder, $"{name}_{now.Ms:0000}.png"));
                frames.Add(now); last = now;
                (frame, before) = (before, frame);
            }
        });
        reader.Start();
        while (firstFrame < 0 && !foreign && clock.ElapsedMilliseconds < 5000) Pump(5);
        if (foreign || firstFrame < 0) { Console.WriteLine("STOPPED: the sheet was not the only thing on the screen, or no film. " + (film.HasExited ? film.StandardError.ReadToEnd() : "")); if (!film.HasExited) film.Kill(); return 2; }
        Pump(400);

        int id = 0;
        double start = 0;
        double Now() => clock.Elapsed.TotalMilliseconds - start;
        WinEvent note = (_, e, w, obj, _, _, _) =>
        {
            if (obj != 0 || w == IntPtr.Zero) return;
            GetWindowThreadProcessId(w, out int p);
            if (id == 0 || p != id) return;
            GetWindowRect(w, out Rect r);
            var t = new StringBuilder(60); GetWindowText(w, t, 60);
            string kind = e switch { 3 => "ACTIVE", 0x8000 => "created", 0x8001 => "destroyed", 0x8002 => "shown", 0x8003 => "hidden", 0x800B => "moved", _ => e.ToString("x") };
            if (e is 3 or 0x8002 or 0x8003 or 0x800B && (e != 0x800B || IsWindowVisible(w))) log.Add($"  {Now(),6:0} ms  {kind,-8} {r.L},{r.T} {r.R - r.L}x{r.B - r.T}  \"{t}\"");
        };
        IntPtr h1 = SetWinEventHook(3, 3, IntPtr.Zero, note, 0, 0, 0), h2 = SetWinEventHook(0x8000, 0x800B, IntPtr.Zero, note, 0, 0, 0);

        var info = new ProcessStartInfo(exe) { UseShellExecute = false };
        info.EnvironmentVariables["DISKMONITOR_TEST_KEY"] = key;
        start = clock.Elapsed.TotalMilliseconds;
        using Process app = Process.Start(info)!;
        id = app.Id;
        Pump(5200);
        GetWindowThreadProcessId(GetForegroundWindow(), out int owner);
        bool kept = owner != app.Id && !log.Any(l => l.Contains("ACTIVE")); // the user may switch windows meanwhile
        film.WaitForExit(5000); reader.Join(3000);
        UnhookWinEvent(h1); UnhookWinEvent(h2); GC.KeepAlive(note);
        if (!app.HasExited) app.Kill();
        app.WaitForExit(3000);
        Registry.CurrentUser.DeleteSubKeyTree(key, false);

        if (foreign) { Console.WriteLine($"RESULT {name}: DISTURBED by another window, not counted"); return 2; }
        double offset = start - firstFrame;
        Console.WriteLine($"== {name}: the program in front {(kept ? "kept" : "LOST")} the keyboard");
        foreach (string line in log.Take(30)) Console.WriteLine(line);
        var shown = frames.Where(f => !f.Box.IsEmpty).ToList();
        if (shown.Count == 0) { Console.WriteLine("  nothing appeared"); return 1; }
        Rectangle final = shown.Last().Box;
        foreach (var f in frames.Where(f => f.Changed && f.Ms < shown[0].Ms + 2500).Take(40))
            Console.WriteLine($"  film {f.Ms - offset,6:0} ms  box {f.Box.X},{f.Box.Y} {f.Box.Width}x{f.Box.Height}  white {f.White}%");
        // A window shadow and its tiny fade are fine; anything outside the final place or another size is not.
        var wrong = shown.Where(f => Math.Abs(f.Box.X - final.X) > 2 || Math.Abs(f.Box.Y - final.Y) > 2 || Math.Abs(f.Box.Width - final.Width) > 4 || Math.Abs(f.Box.Height - final.Height) > 4).ToList();
        bool blank = shown[0].White > shown.Last().White + 5;
        Console.WriteLine($"RESULT {name}: first seen {shown[0].Ms - offset:0} ms after start, wrong place or size in {wrong.Count} frames ({wrong.Count * 1000 / Rate} ms), first frame {(blank ? "BLANK WHITE" : "drawn")}, looks {shown.Select(f => f.Text).Distinct().Count()}, keyboard {(kept ? "kept" : "LOST")}");
        return wrong.Count == 0 && !blank && kept ? 0 : 1;
    }

    private static bool Same(byte[] a, byte[] b)
    {
        for (int i = 0; i < a.Length; i += 4) if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 6) return false;
        return true;
    }

    // Where is something that is not the sheet (its darker shadow does not count)?
    private static Seen Look(byte[] f, int width)
    {
        int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1, white = 0, all = 0;
        long sum = 0;
        for (int y = 0; y < Height; y++)
            for (int x = 0, i = y * width * 4; x < width; x++, i += 4)
            {
                int B = f[i], G = f[i + 1], R = f[i + 2];
                bool greenish = G > R * 2 && G > B * 1.25 && G > 60;
                if (greenish) continue;
                all++; sum = sum * 31 + (R >> 4) * 256 + (G >> 4) * 16 + (B >> 4);
                if (R > 243 && G > 243 && B > 243) white++;
                if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > b) b = y;
            }
        return new Seen { Box = r < 0 ? Rectangle.Empty : Rectangle.FromLTRB(l, t, r + 1, b + 1), White = all == 0 ? 0 : white * 100 / all, Text = sum.ToString() };
    }

    private static void Save(byte[] f, int width, Seen s, string file)
    {
        Rectangle part = Rectangle.Intersect(Rectangle.Inflate(s.Box, 12, 12), new Rectangle(0, 0, width, Height));
        using var b = new Bitmap(part.Width, part.Height, PixelFormat.Format32bppRgb);
        BitmapData d = b.LockBits(new Rectangle(0, 0, part.Width, part.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        for (int y = 0; y < part.Height; y++) Marshal.Copy(f, ((part.Y + y) * width + part.X) * 4, d.Scan0 + y * d.Stride, part.Width * 4);
        b.UnlockBits(d);
        b.Save(file);
    }

    private static void Pump(int ms) { var w = Stopwatch.StartNew(); do { Application.DoEvents(); Thread.Sleep(1); } while (w.ElapsedMilliseconds < ms); }

    private sealed class Sheet : Form
    {
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; } }
    }
}
