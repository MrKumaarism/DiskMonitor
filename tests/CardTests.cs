using System;
using System.Collections;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DiskMonitor.Tests;

// The card's header, the countdown beside the drives, the edge of the opening tab, high contrast.
internal static class CardTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);

    private static object? Get(object o, string n) => typeof(MainForm).GetField(n, Any)!.GetValue(o);
    private static void Set(object o, string n, object? v) => typeof(MainForm).GetField(n, Any)!.SetValue(o, v);
    private static object? Call(object o, string n, params object[] a) => typeof(MainForm).GetMethod(n, Any, null, Array.ConvertAll(a, x => x.GetType()), null)!.Invoke(o, a);
    private static Rectangle Pixels(MainForm f, string rect)
    {
        var r = (RectangleF)typeof(MainForm).GetProperty(rect, Any)!.GetValue(f)!;
        return Rectangle.Round(new RectangleF(r.X * Ui.Scale, r.Y * Ui.Scale, r.Width * Ui.Scale, r.Height * Ui.Scale));
    }
    private static void Pump(int ms) { var w = System.Diagnostics.Stopwatch.StartNew(); do { Application.DoEvents(); Thread.Sleep(2); } while (w.ElapsedMilliseconds < ms); }
    private static void Settle(MainForm f) { do Pump(30); while ((bool)Get(f, "isAnimating")!); }
    private static bool Open(MainForm f) => (bool)Get(f, "expanded")!;
    private static void Press(MainForm f, Keys k) { typeof(MainForm).GetMethod("ProcessCmdKey", Any)!.Invoke(f, new object[] { new Message(), k }); }

    public static void Run(MainForm f, Form under, Action<string, bool> check, string pictures)
    {
        void Down(Point p) => SendMessage(f.Handle, 0x201, (IntPtr)1, (IntPtr)((p.Y << 16) | p.X));
        void Up(Point p) => SendMessage(f.Handle, 0x202, IntPtr.Zero, (IntPtr)((p.Y << 16) | p.X));
        static Point Middle(Rectangle r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        var menu = f.ContextMenuStrip!;
        ((System.Windows.Forms.Timer)Get(f, "refreshTimer")!).Stop();
        LookTests.Drives(f, 72, 20);

        // header with the mouse
        Call(f, "OpenByUser"); Settle(f);
        Point close = Middle(Pixels(f, "CloseRect")), settings = Middle(Pixels(f, "SettingsRect"));
        Down(close); Up(new Point(close.X, Ui.Px(200))); Settle(f);
        check("close: pressed, then released somewhere else: nothing happens", Open(f));
        Down(settings); Up(settings); Pump(80);
        var card = f.Bounds;
        check("settings: the menu opens at the button, on the screen", menu.Visible && Screen.FromControl(f).Bounds.Contains(menu.Bounds) && Math.Abs(menu.Right - card.Left - Pixels(f, "SettingsRect").Right) <= 2);
        typeof(System.Windows.Forms.Timer).GetMethod("OnTick", Any)!.Invoke(Get(f, "collapseTimer"), new object[] { EventArgs.Empty });
        check("the card does not close by itself while its menu is open", Open(f) && menu.Visible);
        menu.Close(); Pump(50);
        check("the card stays after the menu", Open(f));
        Down(close); Up(close); Settle(f);
        check("close: closes the card, clicks pass through again", !Open(f) && WindowFromPoint(new Point(f.Left + f.Width / 3, f.Top + f.Height / 2)) == under.Handle);

        // header with the keyboard
        Call(f, "OpenByUser"); Settle(f);
        Press(f, Keys.Tab);
        check("first Tab: Power Timer, as before", (string?)Get(f, "focusedStop") == "Power Timer");
        Press(f, Keys.Tab);
        check("then Settings", (string?)Get(f, "focusedStop") == "Settings" && f.AccessibleName == "Settings");
        Press(f, Keys.Enter); Pump(80);
        check("Enter opens the menu with its first entry chosen", menu.Visible && menu.Items[0].Selected);
        menu.Close(); Pump(50);
        Press(f, Keys.Tab); Press(f, Keys.Enter); Settle(f);
        check("Close with Enter", !Open(f));

        // a long drive name
        using (var b = new Bitmap(Ui.Px(300), Ui.Px(30)))
        using (var g = Graphics.FromImage(b))
        {
            Theme.Begin(g);
            using var font = Theme.Regular(9f);
            Theme.Write(g, "A very long name for a drive, because some people do that", font, Theme.Text, new RectangleF(10, 0, 200, 22), shorten: true);
            int last = 0;
            for (int x = 0; x < b.Width; x++) for (int y = 0; y < b.Height; y++) if (b.GetPixel(x, y).ToArgb() != Theme.Back.ToArgb()) last = x;
            check("a long drive name is shortened, not lost and not too wide", last > Ui.Px(150) && last <= Ui.Px(212));
        }

        // countdown beside the drives
        Settle(f); int before = f.Width; Rectangle place = f.Bounds;
        Call(f, "StartPowerTimer", PowerAction.Sleep, 90); Settle(f);
        int with = f.Width;
        check($"timer: the bar keeps the drives and grows by the countdown ({before} to {with} pixels), same middle",
            (int)Get(f, "barMore")! == 0 && with > before && with - before < Ui.Px(125) && Math.Abs(f.Left + f.Width / 2 - place.Left - place.Width / 2) <= 1);
        check("timer: every point of the bar still passes clicks", Passes(f, under));
        LookTests.Drives(f, 12, 100, 47, 91, 5, 6, 7, 8, 9, 10, 11, 12);
        int most = Screen.FromControl(f).WorkingArea.Width / 3;
        check($"timer with 12 drives: some drives, '+N' and the countdown in a third of the screen ({f.Width} pixels)", f.Width <= most && (int)Get(f, "barMore")! >= 8);
        LookTests.Drives(f, 72, 20);
        Call(f, "CancelPowerTimer"); Settle(f);
        check("timer ended: the bar is as before", f.Bounds == place);

        // The tab looks smaller than the area that takes the click.
        ActivationTests.ShowButton(f); Pump(150);
        var tab = (Form)Get(f, "openButton")!;
        var spot = (Rectangle)typeof(MainForm).GetProperty("ButtonPlace", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(f);
        IntPtr At(int x, int y) => WindowFromPoint(new Point(spot.Left + x, spot.Top + y));
        check("tab: its unseen edge takes the click as well", At(1, spot.Height / 2) == tab.Handle && At(spot.Width - 2, spot.Height / 2) == tab.Handle && At(spot.Width / 2, spot.Height - 2) == tab.Handle);
        check("tab: next to it the program underneath gets the click", At(-2, spot.Height / 2) == under.Handle && At(spot.Width / 2, spot.Height + 1) == under.Handle);
        Call(f, "StopActivation");
        check("after it the whole bar passes clicks", Passes(f, under));

        HighContrast(f, check, pictures);
        ((System.Windows.Forms.Timer)Get(f, "refreshTimer")!).Start();
        Call(f, "UpdateOverlay");
    }

    private static bool Passes(MainForm f, Form under)
    {
        for (int y = f.Top + 1; y < f.Bottom - 1; y += 5)
            for (int x = f.Left + 1; x < f.Right - 1; x += 5)
                if (WindowFromPoint(new Point(x, y)) != under.Handle) return false;
        return true;
    }

    // The colours of Windows 11's four contrast themes, given to the palette. Windows' own setting is not changed.
    private static void HighContrast(MainForm f, Action<string, bool> check, string pictures)
    {
        FieldInfo now = typeof(Theme).GetField("now", Any)!;
        object old = now.GetValue(null)!;
        MethodInfo make = typeof(Theme).GetMethod("HighContrast", Any)!;
        Color C(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));
        foreach (var (name, window, text, chosen, chosenText, quiet) in new[] {
            ("aquatic", 0x202020, 0xFFFFFF, 0x8EE3F0, 0x263B50, 0xA6A6A6), ("desert", 0xFFFAEF, 0x3D3D3D, 0x903909, 0xFFF5E3, 0x676767),
            ("dusk", 0x2D3236, 0xFFFFFF, 0xA1BFDE, 0x212D3B, 0xA6A6A6), ("night", 0x000000, 0xFFFFFF, 0xD6B4FD, 0x2B2B2B, 0xA6A6A6) })
        {
            now.SetValue(null, make.Invoke(null, new object[] { C(window), C(text), C(chosen), C(chosenText), C(quiet) }));
            var pairs = new[] { (Theme.Text, Theme.Back), (Theme.Muted, Theme.Back), (Theme.Line, Theme.Back), (Theme.SelectedText, Theme.Selected), (Theme.ButtonText, Theme.Button), (Theme.SelectedText, Theme.Selected) };
            check($"high contrast, {name}: text at least 4.5, signs and ring at least 3", pairs.All(p => LookTests.Contrast(p.Item1, p.Item2) >= 4.5)
                && LookTests.Contrast(Theme.SelectedSign, Theme.Selected) >= 3 && LookTests.Contrast(Theme.Accent, Theme.Back) >= 3 && Theme.NeedsOutlines);
            if (pictures == "" || name is not ("night" or "desert")) continue;
            Set(f, "expanded", true); Set(f, "powerTimerSectionExpanded", true); f.BackColor = Theme.Back; Call(f, "PlaceWindow");
            Save(f, $"contrast_{name}_timer");
            Set(f, "expanded", false); Set(f, "powerTimerSectionExpanded", false); Call(f, "PlaceWindow");
            Save(f, $"contrast_{name}_bar");
            using var warning = new WarningForm("Shutdown"); warning.UpdateCountdown(24); Save(warning, $"contrast_{name}_warning");
        }
        now.SetValue(null, old);
        f.BackColor = Theme.Back; Call(f, "PlaceWindow");

        void Save(Form form, string file) { using Bitmap b = LookTests.Draw(form); b.Save(Path.Combine(pictures, file + ".png")); }
    }
}
