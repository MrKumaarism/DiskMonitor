using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DiskMonitor.Tests;

// Opening the card. Pointer, clock and button events are SIMULATED; which window Windows hits at a point is real.
internal static class ActivationTests
{
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr w, int m, IntPtr a, IntPtr b);
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static void Pump(int ms) { var w = Stopwatch.StartNew(); do { Application.DoEvents(); System.Threading.Thread.Sleep(2); } while (w.ElapsedMilliseconds < ms); }
    private static object? Get(object o, string n) => o.GetType().GetField(n, Any)!.GetValue(o);
    private static void Call(object o, string n, params object[] a) => o.GetType().GetMethod(n, Any, null, Array.ConvertAll(a, x => x.GetType()), null)!.Invoke(o, a);

    public static void Rules(Action<string, bool> Check)
    {
        ClickPair New() => new(500, new Size(4, 4));
        var p = new Point(100, 20);
        var c = New(); c.Down(0, p, true); Check("press and release arm", c.Up(80, p) && c.Deadline == 500);
        c = New(); c.Down(0, p, true); Check("a drag does not", !c.Up(80, new Point(140, 20)));
        c = New(); c.Down(0, p, true); Check("a long press does not", !c.Up(600, p));
        c = New(); c.Down(0, p, false); Check("a click beside the bar does not", !c.Up(80, p));
        c = New(); c.Down(0, p, true); c.Up(80, p); c.Down(300, new Point(130, 20), true); Check("a click on another spot starts again", !c.Armed && c.Up(380, new Point(130, 20)));
        c = New(); c.Down(int.MaxValue - 50, p, true); Check("the clock may overflow", c.Up(int.MinValue + 30, p));

        var bar = new Rectangle(100, 0, 200, 40); var button = new Rectangle(180, 43, 44, 32); var on = new Point(200, 20); var off = new Point(500, 500);
        HoverRule At(int start) { var h = new HoverRule(4, 12); h.Look(start, off, bar, Rectangle.Empty, 400); h.Look(start + 100, on, bar, Rectangle.Empty, 400); return h; }
        foreach (int start in new[] { 0, int.MaxValue - 300 })
        {
            var h = At(start);
            bool due = h.DueIn(start + 200, on, bar, 400) == 300;
            h.Look(start + 499, on, bar, button, 400); bool early = h.Shown;
            h.Look(unchecked(start + 500), on, bar, button, 400);
            Check("button after exactly 400 ms of rest" + (start == 0 ? "" : ", also when the clock overflows"), due && !early && h.Shown);
        }
        var m = new HoverRule(4, 12); m.Look(0, off, bar, button, 400); m.Moved(30); m.Look(150, on, bar, button, 400);
        Check("the rest counts from the last movement, not from the look", m.DueIn(150, on, bar, 400) == 280);
        m = new HoverRule(4, 12); m.Moved(-5000); m.Look(0, off, bar, button, 400); m.Look(150, on, bar, button, 400);
        Check("an old movement does not shorten the rest", m.DueIn(150, on, bar, 400) == 400);
        m = At(0); for (int t = 200; t < 3000; t += 100) m.Look(t, new Point(200 + t / 100 % 2 * 3, 20), bar, button, 400);
        Check("a trembling hand still counts as rest; an unused button leaves for good", !m.Shown && m.DueIn(3000, on, bar, 400) == null);
        m = At(0); m.Look(600, on, bar, button, 400); bool was = m.Shown;
        m.Look(700, off, bar, button, 400); m.Look(1000, off, bar, button, 400); m.Look(1100, on, bar, button, 400);
        Check("coming back to the very same spot needs a new rest", was && !m.Shown);
        var random = new Random(3); int wrong = 0;
        for (int i = 0; i < 2000; i++)
        {
            // whatever happens: shown only after a full rest, gone soon after the pointer has left
            m = new HoverRule(4, 12); int t = 0, still = 0; Point at = off; bool clicked = false;
            for (int k = 0; k < 60; k++)
            {
                int step = random.Next(15, 160); t += step;
                if (random.Next(3) == 0) { Point next = random.Next(4) == 0 ? off : new Point(105 + 12 * random.Next(16), 20); still = next == at ? still + step : 0; at = next; clicked &= bar.Contains(at); }
                else still += step;
                if (random.Next(15) == 0) { clicked |= bar.Contains(at) && !m.Shown; m.Used(at, bar, button); }
                bool before = m.Shown; m.Look(t, at, bar, button, 400);
                if (m.Shown && !before && (still < 380 || clicked)) wrong++;
                if (m.Shown && at == off && still > HoverRule.GraceMs + 2 * 160) wrong++;
            }
        }
        Check($"2000 random pointer paths: never too early, never after a click, never left behind ({wrong} wrong)", wrong == 0);
    }

    // Lets the pointer rest on the bar, until the button is there.
    public static void ShowButton(MainForm f)
    {
        var timer = (Timer)Get(f, "lookTimer")!; timer.Enabled = false;
        var hover = (HoverRule)Get(f, "hover")!; var centre = new Point(f.Left + f.Width / 2, f.Top + f.Height / 2);
        int now = Environment.TickCount - 2000;
        hover.Hide(); hover.Look(now, new Point(-9999, -9999), f.Bounds, Rectangle.Empty, 400);
        hover.Look(now + 100, centre, f.Bounds, Rectangle.Empty, 400); hover.Look(Environment.TickCount, centre, f.Bounds, Rectangle.Empty, 400);
        Call(f, "ShowButton"); Pump(150);
    }

    public static void HideButton(MainForm f) { ((HoverRule)Get(f, "hover")!).Hide(); Call(f, "ShowButton"); Pump(60); }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr w, int m, IntPtr a, IntPtr b);

    // "/cost x": work of the window thread while the pointer moves without a pause. The movement messages are SIMULATED
    // (same number and way through the message queue, but without data), so this is an estimate.
    public static void Cost()
    {
        using var f = new MainForm(); f.CreateControl();
        var mouse = (RawMouse)Get(f, "mouse")!; IntPtr target = mouse.Handle;
        var clock = Stopwatch.StartNew(); bool moving = false, near = false; int rate = 0; bool end = false;
        Func<Point> pointer = () => !moving ? new Point(5, 900) : near ? new Point(f.Left + 20 + (int)(clock.ElapsedMilliseconds / 3 % 200), f.Top + f.Height / 2) : new Point((int)(clock.ElapsedMilliseconds % 900), 900);
        typeof(MainForm).GetField("pointerNow", Any)!.SetValue(f, pointer);
        var poster = new System.Threading.Thread(() =>
        {
            double due = 0, last = 0;
            while (!end)
            {
                double t = clock.Elapsed.TotalMilliseconds; due += (t - last) * rate / 1000; last = t;
                for (; due >= 1; due--) PostMessage(target, near ? 0xFF : 0x8001, IntPtr.Zero, IntPtr.Zero);
                System.Threading.Thread.Sleep(1);
            }
        }) { IsBackground = true };
        poster.Start();
        var steps = new[] { ("still", false, false, 0), ("moving far from the bar", true, false, 0), ("moving on the bar, 125 reports/s", true, true, 125), ("moving on the bar, 1000 reports/s", true, true, 1000), ("1000 empty messages/s, no movement", false, false, 1000) };
        int step = -1; ulong before = 0; double start = 0; int looks = 0;
        ((Timer)Get(f, "lookTimer")!).Tick += (_, _) => looks++;
        // One message loop for everything, as in the program itself: each step settles, then is measured.
        using var control = new Timer { Interval = 6000 };
        control.Tick += (_, _) =>
        {
            if (control.Interval == 2500) { QueryThreadCycleTime(GetCurrentThread(), out before); start = clock.Elapsed.TotalSeconds; looks = 0; control.Interval = 4000; return; }
            if (step >= 0)
            {
                QueryThreadCycleTime(GetCurrentThread(), out ulong after); double t = clock.Elapsed.TotalSeconds - start;
                Console.WriteLine($"round {step / 5 + 1}  {steps[step % 5].Item1,-36} {(after - before) / t / 1e6,6:0.0} Mcycles/s  {looks / t,4:0.0} looks/s  listening {mouse.Listening}  bar visible {f.Visible}");
            }
            if (++step == 10) { control.Stop(); end = true; poster.Join(); f.Close(); return; }
            (_, moving, near, rate) = steps[step % 5]; control.Interval = 2500;
        };
        control.Start();
        Application.Run(f);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    // Counts the wheel messages that arrive at a window.
    private sealed class WheelWatch : NativeWindow, IDisposable
    {
        public Action? Wheel;
        public WheelWatch(IntPtr window) => AssignHandle(window);
        protected override void WndProc(ref Message m) { if (m.Msg == 0x20A) Wheel?.Invoke(); base.WndProc(ref m); }
        public void Dispose() => ReleaseHandle();
    }

    public static void Run(MainForm f, Form under, Action<string, bool> Check, float scale)
    {
        object? Get(string n) => ActivationTests.Get(f, n);
        void Set(string n, object v) => typeof(MainForm).GetField(n, Any)!.SetValue(f, v);
        void Call(string n, params object[] a) => ActivationTests.Call(f, n, a);
        object oldPointer = Get("pointerNow")!, oldClock = Get("clockNow")!;
        var look = (Timer)Get("lookTimer")!; var button = (Form)Get("openButton")!;
        int now = 1000; var far = new Point(5, 900); var pointer = far;
        Set("pointerNow", (Func<Point>)(() => pointer)); Set("clockNow", (Func<int>)(() => now)); Set("hoverSetting", 400);
        bool pressed = false; object oldDown = Get("buttonDown")!; Set("buttonDown", (Func<bool>)(() => pressed));
        look.Enabled = false;
        void Look() { Call("Look", IntPtr.Zero, pointer); look.Enabled = false; }
        void Stay(int ms) { for (int t = 0; t < ms; t += 50) { now += 50; Look(); } }
        void Fresh() { Set("hover", new HoverRule(Ui.Px(4), Ui.Px(12))); ActivationTests.Call(f, "ShowButton"); }
        Point centre = new(f.Left + f.Width / 2, f.Top + f.Height / 2);
        IntPtr At(Point p) => WindowFromPoint(p);
        bool AllThrough() { for (int x = f.Left + 1; x < f.Right; x += 5) for (int y = f.Top + 1; y < f.Bottom; y += 5) if (At(new Point(x, y)) != under.Handle) return false; return true; }
        void Click(int down, int up) { Call("OnFirstPress", down); Call("OnFirstRelease", up); }
        void Press(Form w) { var at = (IntPtr)((w.Height / 2 << 16) | w.Width / 2); SendMessage(w.Handle, 0x201, (IntPtr)1, at); SendMessage(w.Handle, 0x202, IntPtr.Zero, at); Pump(400); }
        Form Second() => (Form)Get("secondClick")!;
        bool Waiting() => Get("secondClick") is Form s && s.Bounds.IntersectsWith(Screen.PrimaryScreen.Bounds);
        bool Expanded() => (bool)Get("expanded")!;
        void Close() { if (Expanded()) Call("ToggleExpanded"); Pump(500); look.Enabled = false; }
        void Rest(Point p) { pointer = far; Stay(450); pointer = p; Look(); }
        double Presence() => (double)button.GetType().GetProperty("Presence")!.GetValue(button);
        bool AllOurs() { for (int x = f.Left + Ui.Px(8); x < f.Right - Ui.Px(8); x += 5) for (int y = f.Top + 2; y < f.Bottom - 1; y += 5) if (At(new Point(x, y)) != button.Handle) return false; return true; }
        Rectangle Place() => (Rectangle)typeof(MainForm).GetProperty("ButtonPlace", Any)!.GetValue(f);
        void PressAt(Form w, Point p) { var at = (IntPtr)((p.Y - w.Top << 16) | (p.X - w.Left)); SendMessage(w.Handle, 0x201, (IntPtr)1, at); SendMessage(w.Handle, 0x202, IntPtr.Zero, at); Pump(400); }
        Point Center(Rectangle r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);
        Point Middle(Form w) => new(w.Left + w.Width / 2, w.Top + w.Height / 2);
        IntPtr Local(Form w, Point p) => (IntPtr)((p.Y - w.Top << 16) | (p.X - w.Left));
        bool shown0; using var Under = new WheelWatch(under.Handle);
        Fresh(); Look();
        Check("the whole bar passes clicks, no button", AllThrough() && !button.Visible);
        Rest(centre); now += 380; Look();
        Check("nothing appears before the delay", !button.Visible);
        now += 30; Look(); Pump(250);
        Check("then the button appears outside the bar, directly at its edge", button.Visible && Presence() > 0.99 && !Place().IntersectsWith(f.Bounds) && Place().Top == f.Bottom);
        Check("now the whole bar takes clicks", AllOurs());
        Check("the button takes clicks", At(Center(Place())) == button.Handle);
        Check("beside bar and button the program below still gets them", At(new Point(f.Left - 2, centre.Y)) == under.Handle && At(new Point(f.Right + 1, centre.Y)) == under.Handle && At(new Point(f.Left + 3, f.Bottom + 4)) == under.Handle);
        Check("bar and button are solid together, as one piece", f.Opacity > 0.9);
        pointer = new Point(centre.X, Place().Top - 1); Stay(150);
        Check("it stays while the pointer crosses the gap", button.Visible);
        pointer = Center(Place()); Stay(6000);
        Check("it stays while the pointer is on it; the bar stays solid", button.Visible && f.Opacity > 0.9);
        pointer = new Point(centre.X, button.Bottom + 60); now += 100; Look();
        bool kept = button.Visible; pointer = Center(Place()); now += 100; Look(); now += 1000; Look();
        Check("a short overshoot does not lose it", kept && button.Visible);
        PressAt(button, Center(Place()));
        Check("a click on the button opens the card", Expanded());
        Close();
        foreach (Point spot in new[] { new Point(f.Left + Ui.Px(12), centre.Y), centre, new Point(f.Right - Ui.Px(12), centre.Y) })
        {
            pointer = far; Stay(300); Rest(spot); Stay(600); bool ours = AllOurs(); IntPtr front = GetForegroundWindow();
            PressAt(button, spot);
            Check($"a click on the bar at {spot.X - f.Left} of {f.Width} opens the card and leaves the keyboard", ours && Expanded() && GetForegroundWindow() == front);
            Close();
            pointer = spot; Stay(3000);
            Check("closed with the pointer still on the bar: passive until the next visit", !button.Visible && AllThrough());
        }
        pointer = far; Stay(300); Rest(centre); Stay(600);
        Set("openedAt", 0); SendMessage(button.Handle, 0x201, (IntPtr)1, Local(button, centre)); SendMessage(button.Handle, 0x202, IntPtr.Zero, Local(button, centre));
        Set("openedFrom", centre); SendMessage(f.Handle, 0x201, (IntPtr)1, Local(f, centre)); SendMessage(f.Handle, 0x202, IntPtr.Zero, Local(f, centre)); Pump(400);
        Check("a double-click on the bar opens the card and does not close it again", Expanded());
        Set("openedAt", 0); Close();
        pointer = far; Stay(300); pressed = true; Rest(centre); Stay(3000);
        Check("held button (a drag over the bar): never ours", !button.Visible && AllThrough());
        pressed = false; Stay(3000);
        Check("and not after dropping there either, until the next visit", !button.Visible && AllThrough());
        pointer = far; Stay(300); Rest(centre); Stay(600); shown0 = button.Visible;
        int wheels = 0; Under.Wheel = () => wheels++;
        SendMessage(button.Handle, 0x20A, (IntPtr)(120 << 16), (IntPtr)((centre.Y << 16) | centre.X)); Pump(60);
        Check("the wheel goes to the program below and ends it", shown0 && wheels == 1 && !button.Visible && AllThrough());
        Under.Wheel = null;
        Check("after closing everything passes again", !Expanded() && AllThrough() && !button.Visible);

        Rest(centre); Stay(600);
        bool shown = button.Visible; pointer = new Point(f.Left + 6, centre.Y); Stay(300);
        Check("moving along the bar keeps it: every spot opens", shown && button.Visible && AllOurs());
        Stay(4000);
        Check("and it does not follow the pointer from tab to tab", !button.Visible);
        Rest(centre); Stay(200); Call("OnFirstPress", now); shown = button.Visible;
        Check("a click before the delay is for the program below", !shown && AllThrough());
        Stay(3000);
        Check("and it stays away until the next visit", !button.Visible);
        Rest(centre); Stay(600); shown = button.Visible; pointer = far; Look(); Check("just outside, before the grace time, only bar and button are ours", At(new Point(f.Left - 3, centre.Y)) == under.Handle); Call("NoteBarUse");
        Check("a click elsewhere removes it too", shown && !button.Visible);
        Rest(centre); Stay(600); shown = button.Visible; Stay(2300);
        Check("unused, it goes away after 2 s and stays away; the bar is see-through again", shown && !button.Visible && f.Opacity < 0.3);
        pointer = far; Stay(300); shown = false;
        for (int x = f.Left + 5; x < f.Right; x += 12) { pointer = new Point(x, centre.Y); Stay(150); shown |= button.Visible; }
        Check("no button while the pointer moves across", !shown);
        pointer = new Point(centre.X, f.Bottom + 1); Stay(5000); pointer = new Point(centre.X, f.Bottom - 1); Look();
        Check("a long rest beside the bar does not count", !button.Visible);
        foreach (int x in new[] { f.Left + 2, f.Right - 3 })
        {
            Rest(new Point(x, centre.Y)); Stay(600);
            Check("at an end of the bar the button stays within its width", button.Visible && Place().Left >= f.Left && Place().Right <= f.Right);
        }
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        f.Top = area.Bottom - f.Height; centre = Middle(f); Rest(centre); Stay(600);
        Check("at the bottom of the screen the button is above the bar", button.Visible && Place().Bottom <= f.Top && area.Contains(button.Bounds) && AllOurs());
        pointer = far; Stay(300); Call("PlaceWindow"); centre = Middle(f);

        var real = new List<double>();
        Set("clockNow", (Func<int>)(() => Environment.TickCount));
        Fresh(); look.Interval = 150; look.Enabled = true;
        var random = new Random(7);
        for (int i = 0; i < 6; i++)
        {
            pointer = far; Call("OnMouseMoved"); Pump(400 + random.Next(150));
            for (int k = 20; k >= 0; k--) { pointer = new Point(centre.X + 12 * k, centre.Y + 6 * k); Call("OnMouseMoved"); Pump(8); }
            var stopped = Stopwatch.StartNew();
            while (!button.Visible && stopped.ElapsedMilliseconds < 1500) Pump(1);
            real.Add(stopped.Elapsed.TotalMilliseconds);
        }
        real.Sort(); look.Enabled = false;
        Check($"real timer, delay 400 ms: the button appears after {real[0]:0} to {real[5]:0} ms, median {real[3]:0} ms", real[0] >= 385 && real[3] < 500 && real[5] < 700);
        pointer = far; Set("clockNow", (Func<int>)(() => now)); Fresh(); Look(); Pump(300); Stay(600);

        pointer = centre; Look();
        int wait = SystemInformation.DoubleClickTime;
        int t0 = Environment.TickCount; Click(t0 - 60, t0);
        Check("double-click is off by default", !Waiting());
        ((ToolStripMenuItem)Get("doubleItem")!).Checked = true; look.Enabled = false;
        var clock = Stopwatch.StartNew(); int tick = Environment.TickCount; Click(tick - 60, tick); double ready = clock.Elapsed.TotalMilliseconds;
        Check($"double: after the first click only its spot is ours ({Second().Width} x {Second().Height} px, ready in {ready:0.0} ms)",
            At(centre) == Second().Handle && Second().Size == SystemInformation.DoubleClickSize && At(new Point(centre.X + 6, centre.Y)) == under.Handle && At(new Point(centre.X, centre.Y + 6)) == under.Handle);
        Pump(wait + 100);
        Check("double: without a second click it is gone in time", !Waiting() && At(centre) == under.Handle);
        tick = Environment.TickCount; Click(tick - 60, tick); Press(Second());
        Check("double: the second click opens the card", Expanded() && !Waiting());
        Close();
        Check("double: after closing everything passes again", !Expanded() && AllThrough());
        Call("OnFirstPress", tick); pointer = new Point(centre.X + 60, centre.Y); Call("OnFirstRelease", tick + 90);
        Check("double: dragging a tab prepares nothing", !Waiting());
        var times = new List<double>(); pointer = centre;
        for (int i = 0; i < 40; i++) { Pump(5); clock.Restart(); tick = Environment.TickCount; Click(tick - 60, tick); times.Add(clock.Elapsed.TotalMilliseconds); Call("Disarm"); }
        times.Sort(); Check($"double: ready in {times[20]:0.0} ms (median), {times[37]:0.0} ms (38 of 40), {times[39]:0.0} ms (slowest)", times[37] < 30);
        Rest(centre); Stay(600);
        Check("double-click on: resting still shows the button", button.Visible && AllOurs());
        Rest(centre); Stay(600);
        f.ContextMenuStrip!.Show(button, 5, 5); Pump(50); pointer = far; Stay(600);
        Check("the menu opened from the button stays when the button leaves", !button.Visible && f.ContextMenuStrip.Visible);
        f.ContextMenuStrip.Close(); Pump(50);
        ((ToolStripMenuItem)Get("doubleItem")!).Checked = false;
        Check("double-click off again: its window is gone", Get("secondClick") == null);
        pointer = centre; Stay(4000);
        Check("a still pointer is looked at once per second", look.Interval == 1000 || !((RawMouse)Get("mouse")!).Listening && look.Interval == 600);

        pointer = far; Stay(600);
        Set("pointerNow", oldPointer); Set("clockNow", oldClock); Set("buttonDown", oldDown); Set("hoverSetting", 0); Fresh();
        Call("UpdateOverlay");
    }
}
