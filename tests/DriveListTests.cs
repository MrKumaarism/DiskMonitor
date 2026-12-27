using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DiskMonitor.Tests;

// Any number of drives: simulated data, never the drives of this PC.
internal static class DriveListTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const long GB = 1L << 30;
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    private static object? Get(object o, string n) => typeof(MainForm).GetField(n, Any)!.GetValue(o);
    private static object? Prop(object o, string n) => typeof(MainForm).GetProperty(n, Any)!.GetValue(o);
    private static void Set(object o, string n, object? v) => typeof(MainForm).GetField(n, Any)!.SetValue(o, v);
    private static object? Call(object o, string n, params object[] a) => typeof(MainForm).GetMethod(n, Any, null, Array.ConvertAll(a, x => x.GetType()), null)!.Invoke(o, a);
    private static bool Press(MainForm f, Keys k) => (bool)typeof(MainForm).GetMethod("ProcessCmdKey", Any)!.Invoke(f, new object[] { new Message(), k })!;
    private static void Pump(int ms) { var w = System.Diagnostics.Stopwatch.StartNew(); do { Application.DoEvents(); Thread.Sleep(2); } while (w.ElapsedMilliseconds < ms); }
    private static void Settle(MainForm f) { do Pump(30); while ((bool)Get(f, "isAnimating")!); }

    // Label, total, free in GB. The first two are the drives of the approved picture.
    private static readonly (string Label, double Total, double Free)[] Samples =
    {
        ("Galaxy", 951.6, 264.6), ("Creative", 476.9, 380.5), ("Projects", 1863, 316), ("Renders and exports of all client projects, 2019 to 2026", 22352.6, 9120.4),
        ("Photos", 3726, 2310), ("Backup", 14901, 1043), ("", 931.5, 610), ("Archive", 7452, 4100), ("Games", 1863, 122), ("Music", 465.8, 301.2), ("Footage", 16384, 9001), ("Scratch", 238.5, 199)
    };

    public static void Fill(MainForm f, IEnumerable<(string Label, double Total, double Free)> drives)
    {
        var list = (List<DriveStat>)Get(f, "drives")!;
        list.Clear();
        foreach (var (label, total, free) in drives)
            list.Add(new DriveStat { Name = (char)('C' + list.Count) + ":", Label = label, Total = (long)(total * GB), Free = (long)(free * GB), Used = (long)((total - free) * GB), Percentage = (total - free) * 100 / total });
        Call(f, "PlaceWindow");
    }

    private static string Letters(MainForm f) => string.Concat(((List<DriveStat>)Get(f, "barDrives")!).Select(d => d.Letter));

    public static void Run(MainForm f, Action<string, bool> check, string pictures)
    {
        ((System.Windows.Forms.Timer)Get(f, "refreshTimer")!).Stop();
        Rectangle area = Screen.FromControl(f).WorkingArea;
        void Shares(params int[] used) => Fill(f, used.Select(u => ("", 1000.0, 1000.0 - u * 10)));

        // bar
        Shares(10, 20, 30, 40); int four = f.Width;
        check("bar: four drives, no sign for more", Letters(f) == "CDEF" && (int)Get(f, "barMore")! == 0);
        Shares(10, 20, 30, 40, 50, 60, 70, 75, 10, 10, 10, 10);
        check($"bar: twelve drives are four and '+8' ({four} to {f.Width} pixels)", Letters(f) == "CDEF" && (string)Prop(f, "MoreText")! == "+8" && f.Width - four < Ui.Px(50) && !(bool)Prop(f, "HiddenAlmostFull")!);
        Shares(10, 20, 30, 40, 50, 95, 60, 91);
        check("bar: almost full drives are always shown, in the order of the letters", Letters(f) == "CDHJ" && !(bool)Prop(f, "HiddenAlmostFull")!);
        Shares(95, 95, 95, 95, 95, 10);
        check("bar: more almost full drives than places: '+2' warns", Letters(f) == "CDEF" && (bool)Prop(f, "HiddenAlmostFull")!);

        // Drives move around the limits of the warnings, read again and again like by the refresh timer.
        void Read(params double[] used) => Call(f, "ShowDrives", used.Select((u, i) => new DriveStat { Name = (char)('C' + i) + ":", Total = 1000 * GB, Free = (long)((100 - u) * 10 * GB), Used = (long)(u * 10 * GB), Percentage = u }).ToList());
        Color Shown(int i) => (Color)typeof(MainForm).GetMethod("UsageColor", Any)!.Invoke(null, new object[] { ((List<DriveStat>)Get(f, "drives")!)[i], Theme.Accent, Theme.Caution, Theme.Alert })!;
        var random = new Random(8); var bars = new HashSet<string>(); var colours = new HashSet<Color>(); bool letters = true;
        Read(10, 20, 30, 40, 50, 60, 90.1, 80.1); string began = Letters(f);
        for (int i = 0; i < 400; i++)
        {
            Read(10, 20, 30, 40, 50, 60, 89.5 + random.NextDouble(), 79.5 + random.NextDouble());
            bars.Add(Letters(f)); colours.Add(Shown(6)); colours.Add(Shown(7));
            letters &= string.Concat(((List<DriveStat>)Get(f, "drives")!).Select(d => d.Letter)) == "CDEFGHIJ";
        }
        check($"400 readings around 80 and 90 %: the same drives in the same order, the same colours ({bars.Count} and {colours.Count - 1})", letters && began == "CDEI" && bars.SetEquals(new[] { began }) && colours.SetEquals(new[] { Theme.Alert, Theme.Caution }));
        Read(10, 20, 30, 40, 50, 60, 88.9, 78.9);
        check("clearly below the limits: the warnings end", Letters(f) == "CDEF" && Shown(6) == Theme.Caution && Shown(7) == Theme.Accent);
        Read(10, 20, 30, 40, 50, 60, 89.9, 79.9); bool early = Letters(f) != "CDEF" || Shown(7) != Theme.Accent; Read(10, 20, 30, 40, 50, 60, 90, 80);
        check("and begin again exactly at 80 and 90 %", !early && Letters(f) == "CDEI" && Shown(6) == Theme.Alert && Shown(7) == Theme.Caution);

        // card
        Shares(72, 20); Call(f, "OpenByUser"); Settle(f);
        check($"card: two drives are 440 x 252 units as before ({f.Size})", f.Size == new Size(Ui.Px(440), Ui.Px(252)));
        int two = f.Height, max = 0; bool inside = true;
        foreach (int n in new[] { 1, 2, 4, 5, 6, 8, 12, 24 })
            foreach (bool timer in new[] { false, true })
                foreach (var (x, y) in new[] { (0.0, 0.0), (1.0, 1.0), (0.5, 1.0) })
                {
                    Set(f, "powerTimerSectionExpanded", timer); Set(f, "position", new BarPosition(Screen.PrimaryScreen!.DeviceName, x, y));
                    Shares(Enumerable.Range(1, n).Select(i => i * 4).ToArray());
                    inside &= area.Contains(f.Bounds); if (!timer) max = Math.Max(max, f.Height);
                }
        Set(f, "powerTimerSectionExpanded", false); Set(f, "position", null);
        check($"card: 1 to 24 drives, with and without timer, in the corners: always on the screen, highest {max} pixels", inside && max == Ui.Px(380));

        // A larger scale leaves less room, like a smaller screen.
        float own = Ui.Scale; bool fits = true, narrow = true; string rows = "";
        foreach (float scale in new[] { 1.5f, 2f, 2.5f, 3f })
        {
            Ui.Scale = scale; Set(f, "powerTimerSectionExpanded", true); Shares(Enumerable.Range(1, 12).Select(i => i * 4).ToArray());
            fits &= area.Contains(f.Bounds) && (int)Prop(f, "ListHeight")! >= 64; rows += $" {(int)Prop(f, "ListHeight")! / 64}";
            Set(f, "powerTimerSectionExpanded", false); Set(f, "expanded", false); Call(f, "PlaceWindow");
            narrow &= f.Width <= area.Width / 3 + 1 && ((List<DriveStat>)Get(f, "barDrives")!).Count > 0; rows += "/" + Letters(f).Length;
            Set(f, "expanded", true);
        }
        Ui.Scale = own; Call(f, "PlaceWindow");
        check($"little room: fewer rows and fewer drives on the bar, everything on the screen (rows/bar{rows})", fits && narrow);

        Shares(10, 20, 30, 40, 50, 95, 60, 91); f.Refresh();
        const float row = 64; float offset() => (float)Get(f, "listOffset")!;
        void Wheel(int delta) { SendMessage(f.Handle, 0x20A, (IntPtr)(delta << 16), IntPtr.Zero); Pump(20); }
        float most = (float)Prop(f, "MostOffset")!;
        check("list: four of eight rows, the rest scrolls", most == 4 * row && offset() == 0);
        Wheel(-120); float one = offset(); Wheel(-30); float touch = offset(); for (int i = 0; i < 9; i++) Wheel(-120); float end = offset(); Wheel(120 * 20);
        check($"list: wheel one row, touchpad smoothly, stops at both ends ({one}, {touch}, {end}, {offset()})", one == row && touch == row * 1.25f && end == most && offset() == 0);
        Press(f, Keys.PageDown); float page = offset(); Press(f, Keys.Home); float home = offset(); Press(f, Keys.End); float last = offset(); Press(f, Keys.PageUp);
        check("list: Page Down, Home, End, Page Up", page == most && home == 0 && last == most && offset() == 0);
        IntPtr At(float x, float y) => (IntPtr)((Ui.Px(y) << 16) | Ui.Px(x));
        SendMessage(f.Handle, 0x201, (IntPtr)1, At(434, 290)); float held = offset(); SendMessage(f.Handle, 0x200, (IntPtr)1, At(434, 60)); float dragged = offset();
        SendMessage(f.Handle, 0x202, IntPtr.Zero, At(434, 60)); Settle(f);
        check("list: the scroll line can be dragged and does not close the card", held == most && dragged == 0 && (bool)Get(f, "expanded")! && !(bool)Get(f, "scrolling")!);
        var collapse = (System.Windows.Forms.Timer)Get(f, "collapseTimer")!;
        check("list: the card stays open while it is scrolled", collapse.Enabled);
        Wheel(-240); Shares(10, 20, 30, 40, 50); f.Refresh();
        check("list: a drive is removed while scrolled: no empty space", offset() == row);
        Shares(10, 20); f.Refresh(); check("list: two drives do not scroll", offset() == 0 && !(bool)Prop(f, "ListScrolls")!);
        SendMessage(f.Handle, 0x20A, (IntPtr)(-120 << 16), IntPtr.Zero); check("list: the wheel does nothing then", offset() == 0);

        Footer(f, check);
        Shares(72, 20); Press(f, Keys.Escape); Settle(f);

        if (pictures != "") foreach (var (theme, choice) in new[] { ("dark", Theme.AlwaysDark), ("light", Theme.AlwaysLight) }) Pictures(f, pictures, theme, choice);
        Set(f, "themeSetting", Theme.SameAsWindows); Call(f, "RefreshTheme");
        LookTests.Drives(f, 72, 20);
        ((System.Windows.Forms.Timer)Get(f, "refreshTimer")!).Start();
    }

    // Longest texts: nothing may touch its neighbour. Columns between the parts of a row must be empty.
    private static void Footer(MainForm f, Action<string, bool> check)
    {
        Fill(f, new[] { ("A very long name for a drive, because some people do that", 1023.9, 1023.8), ("WWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWW", 1023.9, 0.0), ("", 16383.9 * 64, 1023.9) });
        using Bitmap b = LookTests.Draw(f);
        bool Empty(float x, float y, float h) { for (int j = Ui.Px(y); j < Ui.Px(y + h); j++) if (b.GetPixel(Ui.Px(x), j).ToArgb() != Theme.Back.ToArgb()) return false; return true; }
        bool clear = true;
        for (int i = 0; i < 3; i++) clear &= Empty(66, 46 + 64 * i, 64) && Empty(349, 46 + 64 * i, 64) && Empty(423, 46 + 64 * i, 64);
        check("card: longest names and capacities, 0 % and 100 %: the parts of a row do not touch", clear);
    }

    private static void Pictures(MainForm f, string folder, string theme, int choice)
    {
        Set(f, "themeSetting", choice); Call(f, "RefreshTheme");
        foreach (int n in new[] { 1, 2, 4, 6, 8, 12 })
        {
            Fill(f, Samples.Take(n)); Keep("bar" + n);
            Set(f, "expanded", true); Call(f, "PlaceWindow"); Keep("card" + n);
            if (n == 8) { Set(f, "listOffset", 200f); Keep("card8_scrolled"); Set(f, "listOffset", 0f); }
            Set(f, "expanded", false);
            ((PowerTimer)Get(f, "powerTimer")!).Start(PowerAction.Sleep, 90); Set(f, "powerTimerSelectedMinutes", 90); Call(f, "PlaceWindow"); Keep($"bar{n}_timer");
            ((PowerTimer)Get(f, "powerTimer")!).Cancel(); Call(f, "PlaceWindow");
        }
        void Keep(string name) { using Bitmap b = LookTests.Draw(f); b.Save(Path.Combine(folder, $"drives_{theme}_{name}.png")); }
    }

    // Photographs of the real screen, lower right, a few seconds. Takes no focus and presses nothing.
    public static void Photos(Action<string, bool> check, string folder)
    {
        Color behind = Color.FromArgb(120, 126, 136);
        Rectangle area = Screen.PrimaryScreen!.WorkingArea;
        float own = Ui.Scale; IntPtr front = GetForegroundWindow();
        foreach (var (name, choice, percent) in new[] { ("dark", Theme.AlwaysDark, 0f), ("light", Theme.AlwaysLight, 0f), ("dark100", Theme.AlwaysDark, 100f), ("dark125", Theme.AlwaysDark, 125f), ("dark200", Theme.AlwaysDark, 200f), ("light100", Theme.AlwaysLight, 100f) })
        {
            Ui.Scale = percent == 0 ? own : percent / 150f;
            Settings.Write("Theme", choice);
            using var sheet = new ScreenTests.Sheet { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, ShowInTaskbar = false, TopMost = true, BackColor = behind };
            sheet.Bounds = new Rectangle(area.Right - Ui.Px(540), area.Bottom - Ui.Px(580), Ui.Px(540), Ui.Px(580));
            sheet.Show();
            using var f = new MainForm();
            Set(f, "pointerNow", new Func<Point>(() => new Point(-9999, -9999)));
            Set(f, "position", BarPosition.From(Screen.PrimaryScreen.DeviceName, area, new Rectangle(sheet.Left + Ui.Px(50), sheet.Top + Ui.Px(20), Ui.Px(440), Ui.Px(44)), Ui.Px(44)));
            f.Show(); Pump(900);
            ((System.Windows.Forms.Timer)Get(f, "refreshTimer")!).Stop();
            foreach (int n in new[] { 2, 8 }) { Fill(f, Samples.Take(n)); Pump(120); Shot($"bar{n}"); }
            Set(f, "expanded", true); Call(f, "UpdateOverlay"); // without OpenByUser, which would take the keyboard
            foreach (int n in new[] { 2, 4, 8 }) { Fill(f, Samples.Take(n)); Pump(120); Shot($"card{n}"); }
            Call(f, "ScrollList", 256f); Pump(120); Shot("card8_scrolled");
            Fill(f, Samples.Take(2));
            Set(f, "powerTimerSectionExpanded", true); Call(f, "EnsureCustomMinutesBox"); Call(f, "PlaceWindow"); Pump(200); Shot("timer");
            Fill(f, Samples.Take(8)); Pump(200); Shot("timer8"); Fill(f, Samples.Take(2));
            ((PowerTimer)Get(f, "powerTimer")!).Start(PowerAction.Shutdown, 45); Set(f, "powerTimerSelectedMinutes", 45); Call(f, "PlaceWindow"); Pump(150); Shot("active");
            ((PowerTimer)Get(f, "powerTimer")!).Cancel();
            f.Close();

            void Shot(string file)
            {
                Rectangle r = Rectangle.Inflate(f.Bounds, Ui.Px(8), Ui.Px(8));
                using var b = new Bitmap(r.Width, r.Height);
                using (var g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                bool Near(int x, int y) { Color c = b.GetPixel(x, y); return Math.Abs(behind.R - c.R) < 25 && Math.Abs(behind.G - c.G) < 25 && Math.Abs(behind.B - c.B) < 25; }
                bool ours = sheet.Bounds.Contains(r) && Near(0, 0) && Near(b.Width - 1, 0) && Near(0, b.Height - 1) && Near(b.Width - 1, b.Height - 1);
                if (ours) b.Save(Path.Combine(folder, $"photo_{name}_{file}.png"));
                check($"photo {name} {file} ({f.Width} x {f.Height})", ours); // never keep a picture of anything else
            }
        }
        Ui.Scale = own;
        check("the program in front kept the keyboard", GetForegroundWindow() == front);
    }
}
