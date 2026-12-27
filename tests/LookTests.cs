using System;
using System.Collections;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace DiskMonitor.Tests;

// Colours, themes, spacing and the exit question.
internal static class LookTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private static object? Get(object o, string n) => typeof(MainForm).GetField(n, Any)!.GetValue(o);
    private static void Set(object o, string n, object? v) => typeof(MainForm).GetField(n, Any)!.SetValue(o, v);
    private static object? Call(object o, string n, params object[] a) => typeof(MainForm).GetMethod(n, Any, null, Array.ConvertAll(a, x => x.GetType()), null)!.Invoke(o, a);
    private static void Pump(int ms) { var w = System.Diagnostics.Stopwatch.StartNew(); do { Application.DoEvents(); Thread.Sleep(2); } while (w.ElapsedMilliseconds < ms); }

    private static double Light(Color c)
    {
        double P(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * P(c.R) + 0.7152 * P(c.G) + 0.0722 * P(c.B);
    }

    public static double Contrast(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

    public static void Colours(Action<string, bool> check)
    {
        foreach (var (name, choice) in new[] { ("dark", Theme.AlwaysDark), ("light", Theme.AlwaysLight) })
        {
            Theme.Choose(choice);
            double text = new[] { (Theme.Text, Theme.Back), (Theme.Muted, Theme.Back), (Theme.Alert, Theme.Back), (Theme.Caution, Theme.Back), (Theme.Text, Theme.Raised),
                (Theme.Muted, Theme.Raised), (Theme.SelectedText, Theme.Selected), (Theme.ButtonText, Theme.Button),
                (Theme.First, Theme.Back), (Theme.Second, Theme.Back), (Theme.Amber, Theme.Back), (Theme.Coral, Theme.Back), (Theme.Soft, Theme.Back), (Theme.Quiet, Theme.Back), (Theme.Faint, Theme.Back), (Theme.Quiet, Theme.Raised), (Theme.Soft, Theme.Raised), (Theme.StartText, Theme.Start) }.Min(p => Contrast(p.Item1, p.Item2));
            double ring = new[] { Theme.Accent, Theme.First, Theme.Second, Theme.Amber, Theme.Coral, Theme.Caution, Theme.Alert }.Min(c => Math.Min(Contrast(c, Theme.Back), Contrast(c, Theme.Track)));
            check($"{name}: text contrast at least 4.5 (lowest {text:0.0}), ring at least 3 ({ring:0.0})", text >= 4.5 && ring >= 3);
        }
        Theme.Choose(Theme.SameAsWindows);
    }

    public static void Drives(MainForm f, params int[] shares)
    {
        var list = (IList)Get(f, "drives")!;
        list.Clear();
        for (int i = 0; i < shares.Length; i++)
        {
            object d = Activator.CreateInstance(typeof(DriveStat))!;
            long total = 930L << 30, used = total * shares[i] / 100;
            foreach (var (p, v) in new (string, object)[] { ("Name", (char)('C' + i) + ":"), ("Label", new[] { "Windows", "Data", "", "A very long name for a drive, because some people do that", "", "", "", "", "", "", "", "" }[i]), ("Total", total), ("Free", total - used), ("Used", used), ("Percentage", (double)shares[i]) })
                typeof(DriveStat).GetProperty(p)!.SetValue(d, v);
            list.Add(d);
        }
        Call(f, "PlaceWindow");
    }

    public static Bitmap Draw(Form f)
    {
        var b = new Bitmap(f.Width, f.Height);
        using var g = Graphics.FromImage(b);
        f.GetType().GetMethod("OnPaint", Any)!.Invoke(f, new object[] { new PaintEventArgs(g, new Rectangle(Point.Empty, b.Size)) });
        return b;
    }

    // Pixels without content at the left and right end of the bar.
    private static (int Left, int Right) Margins(Bitmap b)
    {
        int background = b.GetPixel(Ui.Px(8), b.Height / 2).ToArgb();
        bool Empty(int x) { for (int y = Ui.Px(8); y < b.Height - Ui.Px(8); y++) if (b.GetPixel(x, y).ToArgb() != background) return false; return true; }
        int left = Ui.Px(3), right = Ui.Px(3);
        while (left < b.Width / 2 && Empty(left)) left++;
        while (right < b.Width / 2 && Empty(b.Width - 1 - right)) right++;
        return (left, right);
    }

    public static void Run(MainForm f, Action<string, bool> check, string pictures)
    {
        void Keep(Bitmap b, string name) { using (b) if (pictures != "") b.Save(Path.Combine(pictures, name + ".png")); }
        ((System.Windows.Forms.Timer)Get(f, "refreshTimer")!).Stop();
        ((System.Windows.Forms.Timer)Get(f, "lookTimer")!).Stop();
        Call(f, "ResetPosition");

        foreach (var (name, choice, back) in new[] { ("light", Theme.AlwaysLight, Color.FromArgb(250, 250, 251)), ("dark", Theme.AlwaysDark, Color.FromArgb(32, 34, 39)) })
        {
            Set(f, "themeSetting", choice); Call(f, "RefreshTheme");
            check($"{name} theme applies at once", f.BackColor == back);

            bool even = true; string seen = "";
            foreach (int[] shares in new[] { new[] { 72 }, new[] { 72, 20 }, new[] { 94, 36, 58 }, new[] { 12, 100, 47, 91 } })
            {
                Drives(f, shares);
                Bitmap b = Draw(f); var (left, right) = Margins(b);
                even &= Math.Abs(left - right) <= Ui.Px(3); seen += $" {left}/{right}";
                Keep(b, $"live_{name}_bar{shares.Length}");
            }
            check($"{name}: same space left and right for 1 to 4 drives ({seen.Trim()})", even);

            Drives(f, 94, 36);
            Set(f, "powerTimerAction", 0); Set(f, "powerTimerSelectedMinutes", 45); Set(f, "powerTimerSectionExpanded", true); Set(f, "expanded", true); Call(f, "EnsureCustomMinutesBox"); ((TextBox)Get(f, "customMinutesBox")!).Text = "45"; Call(f, "PlaceWindow"); Pump(80);
            var card = new Bitmap(f.Width, f.Height); f.DrawToBitmap(card, new Rectangle(Point.Empty, card.Size)); Keep(card, $"live_{name}_timer");
            Set(f, "powerTimerSectionExpanded", false); Set(f, "expanded", false); Call(f, "PlaceWindow");
            Drives(f, 72, 20);
            ActivationTests.ShowButton(f); Pump(150);
            var button = (Form)Get(f, "openButton")!;
            using (Bitmap bar = Draw(f), tab = (Bitmap)button.GetType().GetMethod("Draw")!.Invoke(button, null))
            {
                var place = (Rectangle)typeof(MainForm).GetProperty("ButtonPlace", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f);
                int left = place.Left - f.Left, top = place.Top - f.Top, x = left + place.Width / 2;
                Color surface = Theme.Back;
                bool open = bar.GetPixel(x, bar.Height - 1).ToArgb() == surface.ToArgb() && tab.GetPixel(x, top).ToArgb() == surface.ToArgb();
                bool closed = bar.GetPixel(left - Ui.Px(6), bar.Height - 1).ToArgb() != surface.ToArgb();
                check($"{name}: no line between bar and button, the rest of the frame is closed", open && closed);
                check($"{name}: over the bar the window cannot be seen", tab.GetPixel(10, top / 2).A == 3 && tab.GetPixel(tab.Width - 10, top / 2).A == 3 && tab.GetPixel(x, top / 2).A == 3 && tab.GetPixel(x, top - 1).A == 3);
                check($"{name}: the button has clear round corners", tab.GetPixel(left + Ui.Px(8), tab.Height - 1 - Ui.Px(12)).A < 128 && tab.GetPixel(left, tab.Height - 1).A == 3);
                var both = new Bitmap(tab.Width, tab.Height);
                using (var g = Graphics.FromImage(both)) { g.DrawImageUnscaled(bar, 0, 0); g.DrawImageUnscaled(tab, 0, 0); }
                Keep(both, $"live_{name}_hover");
            }
            Call(f, "StopActivation");
            Drives(f, 94, 36, 58, 12);
            Set(f, "expanded", true); Call(f, "PlaceWindow"); Keep(Draw(f), $"live_{name}_card4"); Set(f, "expanded", false);
            Drives(f, 94, 36);
            foreach (var (action, minutes) in new[] { (PowerAction.Shutdown, 45), (PowerAction.Sleep, 90), (PowerAction.Hibernate, 4), (PowerAction.Shutdown, 1) })
            {
                Set(f, "powerTimerSelectedMinutes", minutes); ((PowerTimer)Get(f, "powerTimer")!).Start(action, minutes);
                Call(f, "PlaceWindow"); Keep(Draw(f), $"live_{name}_run_{action}{minutes}");
                if (minutes != 90) continue;
                Set(f, "expanded", true); Set(f, "powerTimerSectionExpanded", true); Call(f, "PlaceWindow"); Keep(Draw(f), $"live_{name}_active_sleep");
                Set(f, "expanded", false); Set(f, "powerTimerSectionExpanded", false);
            }
            ((PowerTimer)Get(f, "powerTimer")!).Cancel(); Call(f, "PlaceWindow");
            var menu = f.ContextMenuStrip!;
            menu.Show(f, 5, 5); Pump(60);
            var shot = new Bitmap(menu.Width, menu.Height); menu.Items[1].Select(); menu.DrawToBitmap(shot, new Rectangle(Point.Empty, shot.Size)); Keep(shot, $"live_{name}_menu");
            foreach (string entry in new[] { "Bar", "Theme", "Power Timer" })
            {
                var item = menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == entry);
                item.ShowDropDown(); Pump(60);
                shot = new Bitmap(item.DropDown.Width, item.DropDown.Height); item.DropDown.DrawToBitmap(shot, new Rectangle(Point.Empty, shot.Size)); Keep(shot, $"live_{name}_menu_{entry.Replace(" ", "")}");
            }
            menu.Close(); Pump(50);
            Call(f, "StopActivation");
        }
        Set(f, "themeSetting", Theme.SameAsWindows); Call(f, "RefreshTheme");

        // The question before leaving with a running timer.
        var timer = (PowerTimer)Get(f, "powerTimer")!;
        bool? Ask(params Keys[] keys)
        {
            bool shown = false; int next = 0;
            using var press = new System.Windows.Forms.Timer { Interval = 60 };
            press.Tick += (_, _) =>
            {
                Form? form = Application.OpenForms.OfType<ConfirmForm>().FirstOrDefault();
                if (form == null) return;
                shown = true;
                if (next >= keys.Length) return;
                var message = new Message();
                typeof(ConfirmForm).GetMethod("ProcessCmdKey", Any)!.Invoke(form, new object[] { message, keys[next++] });
            };
            press.Start();
            Call(f, "ExitByUser");
            return shown ? f.IsDisposed || !f.Visible : null;
        }
        Call(f, "StartPowerTimer", PowerAction.Shutdown, 15);
        check("exit with a running timer asks; Enter keeps it running", Ask(Keys.Enter) == false && timer.Active);
        check("Esc keeps it running, also after Tab", Ask(Keys.Tab, Keys.Escape) == false && timer.Active);
        Call(f, "CancelPowerTimer");
        ((System.Windows.Forms.Timer)Get(f, "refreshTimer")!).Start();
        Call(f, "UpdateOverlay");
    }
}
