using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DiskMonitor.Tests;

internal static class Runner
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private const string TestKey = @"Software\DgLogiQ\DiskMonitorTests";
    private static int failed, passed;
    private static readonly Stopwatch running = Stopwatch.StartNew();
    private static string pictures = "";

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb; public string? reserved; public string desktop; public string? title;
        public int x, y, w, h, cw, ch, fill, flags; public short show, cb2; public IntPtr reserved2, stdin, stdout, stderr;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string? app, StringBuilder command, IntPtr pa, IntPtr ta, bool inherit, int flags, IntPtr env, string? dir, ref StartupInfo si, [Out] IntPtr[] info);
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int which);

    // Arguments: [folder for pictures]. "/ui" is used by the runner itself.
    // "/run <exe>" starts a program on the hidden desktop and prints its process id (for measurements).
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        // Application.DoEvents takes away the context that brings background results back to the window's thread;
        // Application.Run, which the program uses, keeps it. Without this, drives could be replaced while a test reads them.
        WindowsFormsSynchronizationContext.AutoInstall = false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Application.ThreadException += (_, e) => Check("no exception, but: " + e.Exception, false);
        if (args.Length > 1 && args[0] == "/ui")
        {
            if (args[1] != "reported") SetProcessDPIAware(); // otherwise Windows reports 100 % to this process
            if (args.Length > 2) pictures = Directory.CreateDirectory(args[2]).FullName;
            StartWatchdog();
            WindowTests(args[1]);
            return Report();
        }
        if (args.Length > 0 && args[0] == "/cover") { Cover(args[1]); return 0; }
        if (args.Length > 0 && args[0] == "/soak-ui") { SetProcessDPIAware(); return Soak(int.Parse(args[1])); }

        if (args.Length > 0 && args[0] == "/cost-ui") { SetProcessDPIAware(); ActivationTests.Cost(); return 0; }

        if (args.Length > 0 && args[0] == "/old") { SetupTests.OldApp(); return 0; }
        if (args.Length > 1 && args[0] == "/chrome-ui")
        {
            SetProcessDPIAware();
            ChromeTests.Run(args[1], Check);
            return Report();
        }
        if (args.Length > 1 && args[0] == "/setup-ui")
        {
            SetProcessDPIAware();
            SetupTests.Run(args[1], args.Length > 2 ? args[2] : null, Check);
            return Report();
        }

        // On the visible desktop for a few seconds: only this shows what Windows itself adds to a window.
        // Stands at the lower right and takes the focus for a moment. Start it with Start-Process, otherwise Windows gives it no focus.
        if (args.Length > 1 && args[0] == "/screen")
        {
            SetProcessDPIAware();
            Environment.SetEnvironmentVariable("DISKMONITOR_TEST_KEY", @"Software\DgLogiQ\DiskMonitorTests_screen");
            pictures = args[1];
            if (args.Length > 2) DriveListTests.Photos(Check, pictures); else ScreenTests.Run(Check, pictures);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\DgLogiQ\DiskMonitorTests_screen", false);
            return Report();
        }

        if (args.Length > 3 && args[0] == "/start")
        {
            SetProcessDPIAware();
            return StartRecorder.Run(args[1], args[2], args[3], args.Length > 4 ? int.Parse(args[4]) : -1, args.Length > 5 ? args[5] : null);
        }

        // Windows are created on a separate desktop, so nothing appears on the user's screen.
        UseDesktop("DiskMonitorTests" + Process.GetCurrentProcess().Id); // own desktop: bars of two runs would cover each other
        if (args.Length > 1 && args[0] == "/run")
        {
            using Process app = StartHidden("\"" + args[1] + "\"");
            Console.WriteLine(app.Id);
            return app.WaitForExit(int.Parse(args[2]) * 1000) ? 1 : Stop(app);
        }

        if (args.Length > 1 && args[0] == "/soak")
        {
            Environment.SetEnvironmentVariable("DISKMONITOR_TEST_KEY", @"Software\DgLogiQ\DiskMonitorTests_soak");
            UseDesktop("DiskMonitorSoak");
            using Process soak = StartHidden($"\"{Application.ExecutablePath}\" /soak-ui {args[1]}");
            soak.WaitForExit();
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\DgLogiQ\DiskMonitorTests_soak", false);
            return GetExitCodeProcess(hiddenProcess, out int code) ? code : 1;
        }

        if (args.Length > 1 && args[0] is "/setup" or "/chrome" or "/cost")
        {
            using Process run = StartHidden($"\"{Application.ExecutablePath}\" {args[0]}-ui \"{args[1]}\"" + (args.Length > 2 ? $" \"{args[2]}\"" : ""));
            if (!run.WaitForExit(270000)) { run.Kill(); Console.WriteLine("FAIL  installer tests did not end"); return 1; }
            return GetExitCodeProcess(hiddenProcess, out int code) ? code : 1;
        }

        TimerTests();
        StartupTests();
        PositionTests();
        ActivationTests.Rules(Check);
        LookTests.Colours(Check);
        Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
        int result = Report();

        var runs = new List<(string Mode, Process Process, IntPtr Handle, string Log, string Key)>();
        foreach (string mode in new[] { "real", "reported", "125", "175", "200" })
        {
            string key = @"Software\DgLogiQ\DiskMonitorTests_" + mode, log = Path.GetTempFileName();
            Environment.SetEnvironmentVariable("DISKMONITOR_TEST_KEY", key);
            UseDesktop("DiskMonitorTests" + mode);
            string folder = args.Length > 0 && mode == "real" ? $" \"{args[0]}\"" : "";
            Process ui = StartHidden($"cmd /c \"\"{Application.ExecutablePath}\" /ui {mode}{folder} > \"{log}\"\"");
            runs.Add((mode, ui, hiddenProcess, log, key));
        }
        foreach (var run in runs)
        {
            Console.WriteLine($"== window tests: {run.Mode}");
            bool ended = run.Process.WaitForExit(95000);
            if (!ended) { Tool("taskkill", $"/t /f /pid {run.Process.Id}"); Console.WriteLine("FAIL  window tests did not end"); }
            using (var log = new StreamReader(new FileStream(run.Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))) Console.Write(log.ReadToEnd());
            if (!ended || !GetExitCodeProcess(run.Handle, out int code) || code != 0) result = 1;
            File.Delete(run.Log);
            Registry.CurrentUser.DeleteSubKeyTree(run.Key, false);
        }
        return result;
    }

    private static IntPtr hiddenProcess;
    private static string desktopName = "";
    private static void UseDesktop(string name)
    {
        CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero); // stays open until this process ends
        desktopName = name;
    }

    private static void Tool(string exe, string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
    }

    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out int code);

    private static int Stop(Process app) { app.Kill(); return 0; }

    private static Process StartHidden(string command)
    {
        var si = new StartupInfo { desktop = @"WinSta0\" + desktopName, flags = 0x100, stdin = GetStdHandle(-10), stdout = GetStdHandle(-11), stderr = GetStdHandle(-12) };
        si.cb = Marshal.SizeOf(si);
        var info = new IntPtr[3]; // two handles and two 32-bit ids
        if (!CreateProcess(null, new StringBuilder(command), IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref si, info))
            throw new System.ComponentModel.Win32Exception();
        hiddenProcess = info[0];
        return Process.GetProcessById((int)(info[2].ToInt64() & 0xffffffff));
    }

    // Prints where the window tests stand when they take too long, and ends them.
    private static void StartWatchdog()
    {
        Thread tests = Thread.CurrentThread;
        new Thread(() =>
        {
            Thread.Sleep(85000); // a laptop on battery needs about 60 s
#pragma warning disable 618 // only for this diagnosis
            tests.Suspend();
            Console.WriteLine("FAIL  stuck at:\n" + new StackTrace(tests, false));
#pragma warning restore 618
            Console.Out.Flush();
            Process.GetCurrentProcess().Kill();
        }) { IsBackground = true }.Start();
    }

    private static int Report()
    {
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string name, bool ok)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}  [{running.Elapsed.TotalSeconds:0.0} s]");
    }

    // ---- timer rules ----

    private static void TimerTests()
    {
        long now = 1000000;
        PowerTimer New(int minutes) { var t = new PowerTimer(() => now); t.Start(PowerAction.Shutdown, minutes); return t; }

        // Runs second by second and reports how long the warning lasted before the action.
        (int warned, TimerEvent end) Run(PowerTimer t, int max = 10000)
        {
            int warned = -1;
            for (int s = 0; s < max; s++)
            {
                now += 1000;
                TimerEvent e = t.Tick();
                if (e == TimerEvent.WarningStarted) warned = 0;
                else if (e != TimerEvent.None) return (warned < 0 ? -1 : warned + 1, e);
                else if (warned >= 0) warned++;
            }
            return (warned, TimerEvent.None);
        }

        long begin = now;
        var r = Run(New(15));
        Check("15 minutes: full warning, then due at the planned time", r.end == TimerEvent.Due && r.warned >= 30 && now - begin <= 901000);
        r = Run(New(1));
        Check("1 minute: full warning", r.end == TimerEvent.Due && r.warned >= 30);

        var t1 = New(30); now += 10 * 60000; r = Run(t1);
        Check("sleep before the end: rest of the time, then full warning", r.end == TimerEvent.Due && r.warned >= 30);
        t1 = New(30); now += 40 * 60000;
        Check("sleep past the end: missed, nothing due", t1.Tick() == TimerEvent.Missed && !t1.Active && Run(t1, 100).end == TimerEvent.None);
        t1 = New(30); now += 30 * 60000 + 1000;
        Check("waking 1 s after the end: missed", t1.Tick() == TimerEvent.Missed);
        t1 = New(30); now += 30 * 60000 - 5000;
        Check("waking inside the last 30 s: missed", t1.Tick() == TimerEvent.Missed);
        t1 = New(1); while (t1.Tick() != TimerEvent.WarningStarted) now += 1000;
        now += 1000; t1.NoteSleep();
        Check("even a one-second sleep during the warning ends the timer", t1.Tick() == TimerEvent.Missed && !t1.Proceed());
        t1 = New(10); t1.NoteSleep(); now += 2000; r = Run(t1);
        Check("a short sleep long before the end: the timer goes on", r.end == TimerEvent.Due && r.warned >= 30);

        t1 = New(1); while (t1.Tick() != TimerEvent.WarningStarted) now += 1000;
        now += 40000;
        Check("freeze during the warning: warning starts again", t1.Tick() == TimerEvent.None && t1.Remaining.TotalSeconds == 30);
        now += 60 * 60000;
        Check("long sleep during the warning: missed", t1.Tick() == TimerEvent.Missed);

        t1 = New(1); while (t1.Tick() != TimerEvent.WarningStarted) now += 1000;
        t1.Cancel(); now += 60000;
        Check("cancel during the warning is final", t1.Tick() == TimerEvent.None && !t1.Proceed());
        t1 = New(5);
        Check("proceed is refused without an open warning", !t1.Proceed() && t1.Active);
        t1 = New(1); while (t1.Tick() != TimerEvent.WarningStarted) now += 1000;
        Check("proceed works once", t1.Proceed() && !t1.Proceed() && t1.Tick() == TimerEvent.None);

        t1 = New(1); while (t1.Tick() != TimerEvent.WarningStarted) now += 1000;
        bool early = false; for (int i = 0; i < 119; i++) { now += 1000; early |= t1.Tick(false) != TimerEvent.None; }
        now += 1000;
        Check("warning unseen for 2 minutes: over, nothing due", !early && t1.Tick(false) == TimerEvent.Unseen && !t1.Active && !t1.Proceed());

        // Any pattern of a hidden warning: an action needs 30 seconds seen without a gap.
        var random = new Random(1); bool alwaysSeen = true; int dues = 0;
        for (int n = 0; n < 3000; n++)
        {
            var t = New(1); int run = 0; bool visible = true; int change = random.Next(2, 45);
            for (int s = 0; s < 1000 && t.Active; s++)
            {
                if (--change == 0) { visible = !visible; change = random.Next(1, 60); }
                now += 1000; TimerEvent e = t.Tick(visible);
                run = e == TimerEvent.WarningStarted || !visible ? 0 : run + 1;
                if (e == TimerEvent.Due) { dues++; if (run < 30) alwaysSeen = false; }
            }
        }
        Check($"3,000 random hide patterns ({dues} actions): always 30 seconds in view first", alwaysSeen && dues > 100);

        // Every sleep length at every moment of a 3-minute timer: never due without 30 s of ticks after the last gap.
        bool safe = true;
        for (int at = 0; at < 215; at += 1)
            foreach (int gap in new[] { 0, 2, 4, 29, 31, 60, 119, 121, 600, 86400 })
            {
                var t = New(3); int sinceGap = 0; bool warning = false;
                for (int s = 0; s < 500 && t.Active; s++)
                {
                    int step = s == at ? 1 + gap : 1;
                    now += step * 1000L;
                    if (step > 3) sinceGap = 0;
                    TimerEvent e = t.Tick();
                    if (e == TimerEvent.WarningStarted) { warning = true; sinceGap = 0; }
                    else sinceGap++;
                    if (e == TimerEvent.Due && (!warning || sinceGap < 27)) safe = false;
                }
            }
        Check("2,150 sleep positions: never an action without a warning", safe);
    }

    // ---- position ----

    private static void PositionTests()
    {
        const int bar = 44, gap = 8;
        var screen = new Rectangle(0, 0, 2560, 1520);
        var size = new Size(296, bar);
        Rectangle Put(BarPosition? p, Rectangle area, Size s) => BarPosition.Place(p, area, s, bar, gap);

        Check("default is the top centre", Put(null, screen, size) == new Rectangle(1132, 8, 296, bar));
        var dropped = new Rectangle(300, 700, 296, bar);
        Check("a dropped bar comes back to the same place", Put(BarPosition.Parse(BarPosition.From("A", screen, dropped, bar).ToString()), screen, size) == dropped);
        var corner = BarPosition.From("A", screen, new Rectangle(2560 - 296, 1520 - bar, 296, bar), bar);
        Check("card opens inside the screen from the bottom corner", screen.Contains(Put(corner, screen, new Size(520, 413))));

        bool inside = true;
        var areas = new[] { screen, new Rectangle(0, 0, 1920, 1032), new Rectangle(0, 48, 1280, 672), new Rectangle(-1920, -300, 1920, 1080), new Rectangle(62, 0, 962, 768), new Rectangle(0, 0, 1080, 1872) };
        foreach (Rectangle from in areas)
            foreach (Rectangle to in areas)
                foreach (int x in new[] { -400, 0, 500, 5000 })
                    foreach (int y in new[] { -400, 0, 500, 5000 })
                        foreach (Size s in new[] { size, new Size(520, 413), new Size(700, 600) })
                            inside &= to.Contains(Put(BarPosition.From("A", from, new Rectangle(new Point(from.X + x, from.Y + y), s), bar), to, s));
        Check("1,728 screen, taskbar and drop combinations: always fully visible", inside);

        bool rejected = new[] { null, "", "A", "A|x|1", "|0.5|0.5", "A|NaN|0", "A|2|0", "A|0.5|-1", "A|0.5|0.5|9" }.All(t => BarPosition.Parse(t) == null);
        Check("damaged saved values fall back to the default", rejected);
    }

    // ---- Windows startup, in a test key and a test folder ----

    private sealed class FakeStartup : StartupManager
    {
        public bool? Task;
        public FakeStartup(string exe, string lnk) : base(exe, lnk, TestKey) { }
        protected override bool? LegacyTaskEnabled() => Task;
        protected override bool DeleteLegacyTask() { Task = null; return true; }
    }

    private static void StartupTests()
    {
        string dir = Path.Combine(Path.GetTempPath(), "DiskMonitorTests"); Directory.CreateDirectory(dir);
        string exe = Path.Combine(dir, "DiskMonitor.exe"), lnk = Path.Combine(dir, "DiskMonitor.lnk");
        const string run = TestKey + @"\Run", okRun = TestKey + @"\Explorer\StartupApproved\Run", okDir = TestKey + @"\Explorer\StartupApproved\StartupFolder";
        File.WriteAllText(exe, "");

        void Set(string key, string name, object? value)
        {
            using var k = Registry.CurrentUser.CreateSubKey(key);
            if (value == null) k.DeleteValue(name, false); else k.SetValue(name, value);
        }
        object? Get(string key, string name) { using var k = Registry.CurrentUser.OpenSubKey(key); return k?.GetValue(name); }
        FakeStartup Old(bool? task, bool shortcut, byte runState, byte dirState)
        {
            Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
            Set(run, "DiskMonitor", "\"" + exe + "\"");
            Set(okRun, "DiskMonitor", new byte[] { runState, 0, 0 });
            Set(okDir, "DiskMonitor.lnk", new byte[] { dirState, 0, 0 });
            if (shortcut) File.WriteAllText(lnk, ""); else File.Delete(lnk);
            return new FakeStartup(exe, lnk) { Task = task };
        }

        var s = Old(true, true, 2, 2); s.MigrateLegacy();
        Check("1.0.7 enabled: only the Run entry stays, still enabled", s.IsEnabled() && s.Task == null && !File.Exists(lnk) && Get(okDir, "DiskMonitor.lnk") == null);
        s = Old(true, true, 3, 2); s.MigrateLegacy();
        Check("1.0.7 disabled in Task Manager (Run): stays off, task removed", !s.IsEnabled() && s.Task == null && !File.Exists(lnk) && Get(run, "DiskMonitor") == null);
        s = Old(true, true, 2, 3); s.MigrateLegacy();
        Check("1.0.7 disabled in Task Manager (shortcut): stays off", !s.IsEnabled() && Get(run, "DiskMonitor") == null);
        s = Old(false, true, 2, 2); s.MigrateLegacy();
        Check("task disabled by the user: stays off", !s.IsEnabled());

        s = Old(null, false, 3, 2); s.MigrateLegacy(); s.MigrateLegacy();
        Check("1.0.8 disabled in Task Manager: never switched back on", !s.IsEnabled() && ((byte[])Get(okRun, "DiskMonitor")!)[0] == 3);
        Check("an explicit choice in the menu enables it again", s.SetEnabled(true) && s.IsEnabled());
        Check("switching off removes the entry", s.SetEnabled(false) && !s.IsEnabled() && Get(run, "DiskMonitor") == null);
        var other = new FakeStartup(Path.Combine(dir, "other.exe"), lnk); s.SetEnabled(true);
        Check("another copy does not claim the entry", !other.IsEnabled());
        Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
        s = new FakeStartup(exe, lnk); s.MigrateLegacy();
        Check("new user: nothing is registered without a choice", Get(run, "DiskMonitor") == null);
        File.Delete(lnk);

        // The portable file is moved, renamed or deleted. Its folder must not be the temporary one, so the test uses its own.
        string home = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "startup"); Directory.CreateDirectory(home);
        string here = Path.Combine(home, "DiskMonitor.exe"), renamed = Path.Combine(home, "My disk bar.exe"), installed = Path.Combine(home, "installed.exe");
        File.WriteAllText(here, ""); File.WriteAllText(renamed, ""); File.WriteAllText(installed, "");
        string? Target() => Get(run, "DiskMonitor") as string;
        FakeStartup Copy(string path) => new(path, lnk);
        Copy(here).RepairPath();
        Check("start-up is off: nothing is registered by itself", Target() == null);
        Copy(here).SetEnabled(true); Copy(renamed).RepairPath();
        Check("a second copy does not take the entry while the first exists", Target() == "\"" + here + "\"");
        File.Delete(here); Set(okRun, "DiskMonitor", new byte[] { 2, 0, 0 }); s = Copy(renamed); s.RepairPath();
        Check("moved or renamed: the entry follows and stays on", Target() == "\"" + renamed + "\"" && s.IsEnabled());
        File.Delete(renamed); Set(okRun, "DiskMonitor", new byte[] { 3, 0, 0 }); s = Copy(installed); s.RepairPath();
        Check("disabled in Task Manager: the path follows, but it stays disabled", Target() == "\"" + installed + "\"" && !s.IsEnabled());
        Set(run, "DiskMonitor", "\"" + here + "\""); Copy(exe).RepairPath();
        Check("a copy in the temporary folder is never registered", Copy(exe).InTemporaryFolder && !s.InTemporaryFolder && Target() == "\"" + here + "\"");
        string gone = Enumerable.Range('A', 26).Select(c => (char)c + @":\").First(d => !Directory.Exists(d));
        Set(run, "DiskMonitor", "\"" + gone + "DiskMonitor.exe\""); s.RepairPath();
        Check("a copy on a drive that is not connected keeps its entry", Target() == "\"" + gone + "DiskMonitor.exe\"");
        foreach (string broken in new[] { "", "\"\"", "a|b<>", "DiskMonitor.exe" }) { Set(run, "DiskMonitor", broken); s.RepairPath(); s.IsEnabled(); }
        Check("a damaged entry causes no error, and the menu repairs it", s.SetEnabled(true) && s.IsEnabled());
        Set(run, "DiskMonitor", "\"" + here + "\""); s.SetEnabled(true);
        Check("switching on in one copy takes over the single entry", s.IsEnabled() && !Copy(here).IsEnabled());
        Registry.CurrentUser.DeleteSubKeyTree(TestKey, false);
        Directory.Delete(home, true); File.Delete(exe);
    }

    // ---- windows ----

    private sealed class RecordingActions : IPowerActions
    {
        public readonly List<PowerAction> Done = new();
        public string? Problem, Blocked;
        public string? Unavailable(PowerAction action) => Blocked;
        public string? Execute(PowerAction action) { Done.Add(action); return Problem; }
    }

    private static FieldInfo Field(object o, string name) => o.GetType().GetField(name, Any) ?? throw new MissingFieldException(name);
    private static T Get<T>(object o, string name) => (T)Field(o, name).GetValue(o)!;
    private static void Set(object o, string name, object? v) => Field(o, name).SetValue(o, v);
    private static object? Call(object o, string name, params object?[] a) =>
        o.GetType().GetMethods(Any).First(m => m.Name == name && m.GetParameters().Length == a.Length).Invoke(o, a);
    private static void Pump(int ms) { var w = Stopwatch.StartNew(); do { Application.DoEvents(); Thread.Sleep(5); } while (w.ElapsedMilliseconds < ms); }
    private static void Settle(MainForm f)
    {
        var clock = Stopwatch.StartNew();
        do Pump(30); while (Get<bool>(f, "isAnimating") && clock.ElapsedMilliseconds < 5000);
    }
    private static IntPtr At(int x, int y) => (IntPtr)((y << 16) | (x & 0xffff));
    private static bool Key(Form f, Keys k) { var m = new Message(); return (bool)f.GetType().GetMethod("ProcessCmdKey", Any)!.Invoke(f, new object[] { m, k })!; }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool ResultsReturn()
    {
        int own = Thread.CurrentThread.ManagedThreadId, right = 0, wrong = 0;
        async void Read() { await System.Threading.Tasks.Task.Run(() => Thread.Sleep(1)); if (Thread.CurrentThread.ManagedThreadId == own) right++; else Interlocked.Increment(ref wrong); }
        using var f = new Form();
        _ = f.Handle;
        for (int i = 0; i < 20; i++) { Application.DoEvents(); Read(); }
        Pump(200);
        return right == 20 && wrong == 0;
    }

    private static void WindowTests(string mode)
    {
        if (float.TryParse(mode, out float percent)) Ui.Scale = percent / 150f; // here: Ui reads the scale at its first use
        Console.WriteLine($"      layout scale of this run: {Ui.Scale * 150:0} %");
        // The real Windows query, read-only.
        var real = new WindowsPowerActions();
        Console.WriteLine($"      this PC: Sleep = {real.Unavailable(PowerAction.Sleep) ?? "available"}, Hibernate = {real.Unavailable(PowerAction.Hibernate) ?? "available"}");

        Check("background results come back to the window's thread, as in the program", ResultsReturn());
        Pictures();

        bool drawn = true;
        using (var b = new Bitmap(200, 200)) using (var g = Graphics.FromImage(b))
            foreach (int size in new[] { 20, 44, 48 })
                for (int i = 0; i <= 1000; i++)
                    try { Theme.Begin(g); Theme.Ring(g, new RectangleF(5, 5, size, size), size == 20 ? 3.6f : 5f, i / 1000.0, Color.Red); g.ResetTransform(); }
                    catch (OutOfMemoryException) { drawn = false; }
        Check("the ring can be drawn for every share", drawn);

        long now = 5000000;
        var acts = new RecordingActions();
        using var under = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = Screen.PrimaryScreen.Bounds, ShowInTaskbar = false };
        int clicks = 0; under.MouseDown += (_, _) => clicks++;
        under.Show();
        using var f = new MainForm();
        Set(f, "powerActions", acts);
        Set(f, "powerTimer", new PowerTimer(() => now));
        bool seen = true; Set(f, "warningIsSeen", new Func<Form, bool>(_ => seen));
        f.Show(); Pump(1200);

        var timer = Get<PowerTimer>(f, "powerTimer");
        void Tick(int seconds) { for (int i = 0; i < seconds; i++) { now += 1000; Call(f, "OnPowerTimerTick", null, EventArgs.Empty); } }
        WarningForm? Warning() => (WarningForm?)Field(f, "powerTimerWarning").GetValue(f);
        string Notice() => (Field(f, "notice").GetValue(f) as Form) is { IsDisposed: false } n ? n.Text : "";
        void ClickAt(IntPtr h, Point p) { SendMessage(h, 0x201, (IntPtr)1, At(p.X, p.Y)); SendMessage(h, 0x202, IntPtr.Zero, At(p.X, p.Y)); Pump(30); }

        // While working on the drive list: only its tests, in seconds. The full run is without this variable.
        if (Environment.GetEnvironmentVariable("DISKMONITOR_ONLY") == "drives") { DriveListTests.Run(f, Check, pictures); return; }
        Check("drives are read in the background", Get<IList>(f, "drives").Count > 0);

        Call(f, "StartPowerTimer", PowerAction.Sleep, 15); Tick(869);
        Check("no early warning", Warning() == null);
        Tick(2);
        Check("warning is visible before the action", Warning() is { Visible: true } && acts.Done.Count == 0);
        Tick(31);
        Check("action runs once after the warning, warning closed", acts.Done.SequenceEqual(new[] { PowerAction.Sleep }) && Warning() == null && !timer.Active);

        acts.Done.Clear();
        OpenWarning(); SendMessage(f.Handle, 0x218, (IntPtr)4, IntPtr.Zero); Tick(1);
        Check("Windows announces sleep during the warning: no action", acts.Done.Count == 0 && !timer.Active && Warning() == null);
        Call(f, "StartPowerTimer", PowerAction.Shutdown, 15); Tick(5); now += 3600000; Tick(1);
        Check("woken after the end: no action, clear message", acts.Done.Count == 0 && !timer.Active && Notice().Contains("Nothing was done"));

        void OpenWarning() { Call(f, "StartPowerTimer", PowerAction.Shutdown, 1); Tick(31); Pump(20); }
        OpenWarning(); ClickAt(Warning()!.Handle, new Point(Ui.Px(104), Ui.Px(127)));
        Check("Cancel button", Warning() == null && !timer.Active && acts.Done.Count == 0);
        OpenWarning(); Key(Warning()!, Keys.Escape);
        Check("Esc cancels", !timer.Active && acts.Done.Count == 0);
        OpenWarning(); Key(Warning()!, Keys.Tab); Key(Warning()!, Keys.Enter);
        Check("Enter in the first moments is ignored", timer.Active && acts.Done.Count == 0);
        Pump(1600); Key(Warning()!, Keys.Enter);
        Check("Tab and Enter proceed", acts.Done.Count == 1 && !timer.Active && Warning() == null);
        acts.Done.Clear();
        OpenWarning(); ClickAt(Warning()!.Handle, new Point(Ui.Px(276), Ui.Px(127)));
        Check("Proceed Now button acts once", acts.Done.Count == 1);
        acts.Done.Clear();
        OpenWarning(); SendMessage(Warning()!.Handle, 0x10, IntPtr.Zero, IntPtr.Zero); Pump(20);
        Check("closing the warning counts as cancel", !timer.Active && acts.Done.Count == 0);

        acts.Problem = "Test reason.";
        OpenWarning(); Tick(31);
        Check("a refused action is reported", acts.Done.Count == 1 && Notice().Contains("did not happen") && Notice().Contains("Test reason."));
        acts.Problem = null; acts.Blocked = "Hibernate is turned off in Windows.";
        Call(f, "StartPowerTimer", PowerAction.Hibernate, 15);
        Check("an unavailable action does not start a timer", !timer.Active && Notice().Contains("No timer was started"));
        acts.Blocked = null;

        Call(f, "StartPowerTimer", PowerAction.Shutdown, 15);
        bool announced = Mutex.TryOpenExisting(Program.TimerActiveMutexName, out var m1); m1?.Dispose();
        Call(f, "CancelPowerTimer");
        bool gone = !Mutex.TryOpenExisting(Program.TimerActiveMutexName, out var m2); m2?.Dispose();
        Check("the installer can see a running timer, and only then", announced && gone);

        // full screen, locked PC and the warning
        acts.Done.Clear(); OpenWarning(); seen = false; Tick(60);
        Check("warning not seen for a minute: no action, still waiting", acts.Done.Count == 0 && timer.Active && Warning() is { Visible: true });
        seen = true; Tick(29);
        Check("seen again: the full 30 seconds start again", acts.Done.Count == 0 && timer.Active);
        Tick(2);
        Check("and only then the action", acts.Done.Count == 1); acts.Done.Clear();
        OpenWarning(); seen = false; Tick(125);
        Check("never seen: the timer ends without an action and says why", acts.Done.Count == 0 && !timer.Active && Warning() == null && Notice().Contains("could not be seen"));
        seen = true;
        OpenWarning();
        Check("this desktop is not the one on the screen: the real check says 'not seen'", !ScreenState.UserSees(Warning()!) && !ScreenState.UserSeesDesktop());
        Call(f, "CancelPowerTimer");

        FullScreen(f, under, () => { OpenWarning(); return Warning() is { Visible: true }; });

        Overlay(f, under, () => clicks, ClickAt);
        CardTests.Run(f, under, Check, pictures);
        DriveListTests.Run(f, Check, pictures);
        LookTests.Run(f, Check, pictures);

        // Leaves no window or GDI objects behind.
        int g0 = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        for (int i = 0; i < 100; i++) { Call(f, "UpdateRoundedRegion"); OpenWarning(); Call(f, "CancelPowerTimer"); }
        GC.Collect(); GC.WaitForPendingFinalizers(); Pump(50);
        int g1 = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        Check($"no GDI growth over 100 warnings ({g0} to {g1})", g1 - g0 < 15);

        SendMessage(f.Handle, RegisterWindowMessage(Program.CloseMessageName), IntPtr.Zero, IntPtr.Zero);
        Check("the installer's close message ends the app", f.IsDisposed);
    }

    // ---- full screen: windows of another process, the way programs make them ----

    private static void Cover(string kind)
    {
        Rectangle all = Screen.PrimaryScreen.Bounds;
        var form = new CoverForm(kind) { Text = "cover " + kind, StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
        switch (kind)
        {
            case "full": case "overlay": form.FormBorderStyle = FormBorderStyle.None; form.Bounds = all; break;
            case "maximized": form.WindowState = FormWindowState.Maximized; break;
            case "maximized-no-taskbar": form.MaximumSize = new Size(9000, 9000); form.Shown += (_, _) => { form.WindowState = FormWindowState.Maximized; SetWindowPos(form.Handle, IntPtr.Zero, all.X - 11, all.Y - 11, all.Width + 22, all.Height + 22, 0x14); }; break;
            case "normal": form.Bounds = new Rectangle(100, 100, 800, 600); break;
        }
        Application.Run(form);
    }

    private sealed class CoverForm : Form
    {
        private readonly string kind;
        public CoverForm(string kind) { this.kind = kind; }
        protected override CreateParams CreateParams { get { var p = base.CreateParams; if (kind == "overlay") p.ExStyle |= 0x08000080; return p; } }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string title);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, int flags);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    private static void FullScreen(MainForm f, Form own, Func<bool> openWarning)
    {
        var windows = new Dictionary<string, IntPtr>(); var programs = new List<Process>();
        foreach (string kind in new[] { "full", "overlay", "maximized", "maximized-no-taskbar", "normal" })
        {
            programs.Add(Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/cover " + kind) { UseShellExecute = false })!);
            var clock = Stopwatch.StartNew(); IntPtr h;
            while ((h = FindWindow(null, "cover " + kind)) == IntPtr.Zero && clock.ElapsedMilliseconds < 5000) Pump(20);
            windows[kind] = h;
        }
        Pump(300);
        var button = Get<Form>(f, "openButton");
        void Front(IntPtr h) { Call(f, "CheckFullScreen", h); Pump(20); }
        bool Shown() => f.Visible;
        var refresh = Get<System.Windows.Forms.Timer>(f, "refreshTimer");
        Call(f, "ResetPosition"); Settle(f);
        Rectangle place = f.Bounds;

        foreach (string kind in new[] { "maximized", "maximized-no-taskbar", "normal", "overlay" })
        {
            Front(windows[kind]);
            Check($"{kind} window: the bar stays", windows[kind] != IntPtr.Zero && Shown());
        }
        Front(windows["full"]);
        Check("full-screen window: the bar hides, drives are not read", !f.Visible && !button.Visible && !refresh.Enabled);
        Check("hidden: only one slow look per second", Get<System.Windows.Forms.Timer>(f, "lookTimer") is { Enabled: true, Interval: 1000 });
        Front(IntPtr.Zero); Front(own.Handle);
        Check("no or an own window in front: still hidden", !f.Visible);

        Check("the warning appears although the bar is hidden", openWarning() && !f.Visible);
        Call(f, "CancelPowerTimer"); Pump(50);
        SendMessage(f.Handle, 0x1A, (IntPtr)0x2F, IntPtr.Zero); Call(f, "UpdateDrives"); Pump(300);
        Check("taskbar change and drive update do not show the hidden bar", !f.Visible && !button.Visible);

        // a hidden bar still hears the installer, a second start and Windows
        PostMessage((IntPtr)0xffff, RegisterWindowMessage(Program.OpenMessageName), IntPtr.Zero, IntPtr.Zero); Pump(200); Settle(f);
        Check("second start (broadcast) opens the card over full screen", f.Visible && Get<bool>(f, "expanded"));
        Front(windows["full"]);
        Check("an open card is not hidden", f.Visible);
        Key(f, Keys.Escape); Settle(f); Front(windows["full"]);
        Check("closed again: hidden again", !f.Visible);

        Front(windows["normal"]);
        Check("switching to a normal window: the bar is back in its place", Shown() && f.Bounds == place && refresh.Enabled && f.Opacity > 0.9);
        Front(windows["full"]); ShowWindow(windows["full"], 6); Pump(300); Front(IntPtr.Zero);
        Check("full-screen program minimized: the bar is back", Shown());
        ShowWindow(windows["full"], 9); Pump(300); Front(windows["full"]); bool hid = !f.Visible;
        programs[0].Kill(); programs[0].WaitForExit(); Pump(100); Front(IntPtr.Zero);
        Check("full-screen program ended: the bar is back", hid && Shown());
        foreach (Process p in programs) { if (!p.HasExited) p.Kill(); p.Dispose(); }

        // switched off
        using var full = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/cover full") { UseShellExecute = false })!;
        var wait = Stopwatch.StartNew(); IntPtr again;
        while ((again = FindWindow(null, "cover full")) == IntPtr.Zero && wait.ElapsedMilliseconds < 5000) Pump(20);
        Pump(200); Front(again); hid = !f.Visible;
        Get<ToolStripMenuItem>(f, "hideItem").Checked = false; Front(again);
        Check("option off: the bar returns and stays", hid && Shown());
        Get<ToolStripMenuItem>(f, "hideItem").Checked = true;
        full.Kill(); full.WaitForExit(); Pump(100); Front(IntPtr.Zero);
        Check("the shortcut is off by default", !Get<ToolStripMenuItem>(f, "hotKeyItem").Checked && !Get<bool>(f, "hotKeyActive"));
    }

    // Hours of use in minutes: every window and state again and again, resources in regular samples.
    private static int Soak(int seconds)
    {
        long now = 5000000;
        using var f = new MainForm();
        Set(f, "powerActions", new RecordingActions()); Set(f, "powerTimer", new PowerTimer(() => now));
        Set(f, "warningIsSeen", new Func<Form, bool>(_ => true));
        f.Show(); Pump(1500);
        using var full = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/cover full") { UseShellExecute = false })!;
        IntPtr cover; while ((cover = FindWindow(null, "cover full")) == IntPtr.Zero) Pump(20);
        void Tick(int n) { for (int i = 0; i < n; i++) { now += 1000; Call(f, "OnPowerTimerTick", null, EventArgs.Empty); } }
        var me = Process.GetCurrentProcess(); var clock = Stopwatch.StartNew();
        int rounds = 0; double next = 0; (int gdi, int user, int handles, double mb) first = default, last = default;
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            ActivationTests.ShowButton(f); // open with the button, as the user does
            var button = Get<Form>(f, "openButton"); SendMessage(button.Handle, 0x201, (IntPtr)1, At(5, 5)); SendMessage(button.Handle, 0x202, IntPtr.Zero, At(5, 5));
            if (!Get<bool>(f, "expanded")) Check("the button opens the card in round " + rounds, false);
            var second = Get<ToolStripMenuItem>(f, "doubleItem"); second.Checked = !second.Checked;
            Pump(400); Key(f, Keys.Tab); Key(f, Keys.Enter); Pump(400); Key(f, Keys.Escape); Pump(400);
            Call(f, "StartPowerTimer", PowerAction.Shutdown, 1); Tick(31); Pump(20); Call(f, "CancelPowerTimer");
            Call(f, "Notify", "Test message"); Call(f, "ToggleInfoPopup"); Pump(20); Call(f, "ToggleInfoPopup");
            Call(f, "CheckFullScreen", cover); Pump(20); Call(f, "CheckFullScreen", f.Handle); Get<ToolStripMenuItem>(f, "hideItem").Checked = false; Call(f, "CheckFullScreen", IntPtr.Zero); Get<ToolStripMenuItem>(f, "hideItem").Checked = true;
            f.ContextMenuStrip!.Show(f, 5, 5); Pump(20); f.ContextMenuStrip.Close(); Pump(20);
            rounds++;
            if (clock.Elapsed.TotalSeconds < next) continue;
            next += seconds / 12.0;
            GC.Collect(); GC.WaitForPendingFinalizers(); me.Refresh();
            last = (GetGuiResources(me.Handle, 0), GetGuiResources(me.Handle, 1), me.HandleCount, me.PrivateMemorySize64 / 1048576.0);
            if (first == default && rounds > 5) first = last;
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:0} s  round {rounds,4}  GDI {last.gdi}  USER {last.user}  handles {last.handles}  private {last.mb:0.0} MB");
        }
        full.Kill();
        Check($"no growth over {rounds} rounds", last.gdi - first.gdi < 15 && last.user - first.user < 15 && last.handles - first.handles < 40 && last.mb - first.mb < 8);
        return Report();
    }

    [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);

    private static void Overlay(MainForm f, Form under, Func<int> clicks, Action<IntPtr, Point> click)
    {
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        void Pass(bool on) { Get<ToolStripMenuItem>(f, "passItem").Checked = on; Pump(30); }
        Call(f, "ResetPosition"); Settle(f);
        var button = Get<Form>(f, "openButton");
        Point Body() => new(f.Left + f.Width / 3, f.Top + f.Height / 2);
        IntPtr hit = WindowFromPoint(Body());
        Check("collapsed bar: Windows gives the click to the program underneath", hit == under.Handle);
        click(hit, Body());
        Check("the program underneath receives it", clicks() == 1);
        ActivationTests.Run(f, under, Check, Ui.Scale);
        Get<ToolStripMenuItem>(f, "fadeItem").Checked = false;
        Check("fading off: full bar", f.Opacity > 0.9);
        Get<ToolStripMenuItem>(f, "fadeItem").Checked = true;
        Call(f, "OpenByUser"); Settle(f);
        Get<ToolStripMenuItem>(f, "hideItem").Checked = false;
        Check("card open, hiding off: no timer, no mouse input", !Get<System.Windows.Forms.Timer>(f, "lookTimer").Enabled && !Get<RawMouse>(f, "mouse").Listening);
        Get<ToolStripMenuItem>(f, "hideItem").Checked = true;
        Key(f, Keys.Escape); Settle(f);

        // open, close, focus
        SetForegroundWindow(under.Handle); Pump(100);
        bool foregroundWorks = GetForegroundWindow() == under.Handle; // Windows has no foreground window on a hidden desktop
        ActivationTests.ShowButton(f); click(button.Handle, new Point(5, 5)); Settle(f);
        bool whole = true; // every part of the card, not only one point
        for (int y = f.Top + 8; y < f.Bottom - 8; y += 9)
            for (int x = f.Left + 8; x < f.Right - 8; x += 9) whole &= WindowFromPoint(new Point(x, y)) == f.Handle;
        Check("a click on the button opens the card, the card takes clicks", Get<bool>(f, "expanded") && whole && !button.Visible);
        Check("no fading while the card is open", Get<System.Windows.Forms.Timer>(f, "lookTimer").Interval == 1000 && f.Opacity > 0.9);
        Key(f, Keys.Escape); Settle(f);
        Check("Esc closes it, clicks pass through again", !Get<bool>(f, "expanded") && WindowFromPoint(Body()) == under.Handle && !button.Visible);
        if (foregroundWorks) Check("the keyboard goes back to the program underneath", GetForegroundWindow() == under.Handle);
        else Console.WriteLine("SKIP  keyboard return: no foreground window on this desktop, needs a manual check");
        SendMessage(f.Handle, 0x312, (IntPtr)1, IntPtr.Zero); Settle(f);
        bool opened = Get<bool>(f, "expanded");
        SendMessage(f.Handle, 0x312, (IntPtr)1, IntPtr.Zero); Settle(f);
        Check("the shortcut opens and closes", opened && !Get<bool>(f, "expanded"));
        SendMessage(f.Handle, RegisterWindowMessage(Program.OpenMessageName), IntPtr.Zero, IntPtr.Zero); Settle(f);
        Check("starting the app again opens the card", Get<bool>(f, "expanded"));

        // keyboard only: open the timer, choose Sleep and 45 minutes, start, cancel
        var timer = Get<PowerTimer>(f, "powerTimer");
        void Go(string stop) { for (int i = 0; i < 15 && (string?)Field(f, "focusedStop").GetValue(f) != stop; i++) Key(f, Keys.Tab); }
        Go("Power Timer"); Key(f, Keys.Enter); Settle(f);
        Go("Sleep"); Key(f, Keys.Space);
        Go("45 minutes"); Key(f, Keys.Enter);
        Go("Minutes"); bool typing = Get<TextBox>(f, "customMinutesBox") is { Visible: true, Text: "45" };
        Go("Start Timer"); Key(f, Keys.Enter);
        Check("a timer can be set with the keyboard alone", typing && timer.Active && timer.Action == PowerAction.Sleep && Math.Abs(timer.Remaining.TotalMinutes - 45) < 0.1);
        Pump(100); Go("Cancel Timer"); Key(f, Keys.Enter);
        Check("and cancelled", !timer.Active);
        Key(f, Keys.Escape); Pump(2200);
        Check("Esc closed the card", !Get<bool>(f, "expanded"));

        // position
        void Drop(int x, int y)
        {
            // the pointer cannot be moved on this desktop, so the screen comes from the current pointer (one monitor)
            f.Location = new Point(x, y); Set(f, "dragging", true); Call(f, "FinishDrag"); Pump(30);
        }
        Drop(area.Right - 60, area.Bottom - 10);
        Check("a bar dropped half outside is pulled back", area.Contains(f.Bounds));
        Rectangle home = f.Bounds;
        Call(f, "OpenByUser"); Settle(f);
        Check("the card opens inside the screen from the bottom corner", area.Contains(f.Bounds) && f.Height > 3 * home.Height);
        Key(f, Keys.Escape); Settle(f);
        Check("and the bar returns to its place", f.Bounds == home);
        using (var second = new MainForm())
        {
            second.Show(); Pump(900);
            Check("the place is remembered after a restart", second.Bounds == home);
            second.Close();
        }
        Set(f, "position", new BarPosition(@"\\.\DISPLAY99", 0.9, 0.9)); Call(f, "PlaceWindow");
        Check("missing monitor: top centre of the main monitor", f.Top == area.Top + Ui.Px(8) && Math.Abs(f.Left + f.Width / 2 - (area.Left + area.Width / 2)) <= 1);
        Call(f, "ResetPosition");
        using (var k = Registry.CurrentUser.OpenSubKey(Environment.GetEnvironmentVariable("DISKMONITOR_TEST_KEY") ?? @"Software\DgLogiQ\DiskMonitorPreview")) Check("Reset Position forgets the saved place", k?.GetValue("Position") == null);
        f.Location = new Point(-3000, -3000);
        SendMessage(f.Handle, 0x1A, (IntPtr)0x2F, IntPtr.Zero);
        Check("a taskbar change brings a lost bar back", area.Contains(f.Bounds));

        Call(f, "StartPowerTimer", PowerAction.Hibernate, 600); Settle(f);
        
        Call(f, "CancelPowerTimer"); Settle(f);

        Pass(false);
        Check("pass-through off: the bar takes clicks as in 1.0.7", WindowFromPoint(Body()) == f.Handle && !button.Visible);
        click(f.Handle, new Point(20, 10)); Settle(f);
        Check("and opens on a click", Get<bool>(f, "expanded"));
        Key(f, Keys.Escape); Settle(f);
        Pass(true);
        Call(f, "ToggleAlwaysOnTop"); bool follows = !ScreenState.IsOnTop(button) && !ScreenState.IsOnTop(f); Call(f, "ToggleAlwaysOnTop");
        Check("the button follows Always on Top", follows && ScreenState.IsOnTop(button) && ScreenState.IsOnTop(f));
    }

    // Draws every state at five display scales, and once in the light theme.
    private static void Pictures()
    {
        if (pictures == "") return;
        float own = Ui.Scale;
        foreach (int dpi in new[] { 96, 120, 144, 168, 192, 0 })
        {
            Ui.Scale = (dpi == 0 ? 144 : dpi) / 144f;
            string set = dpi == 0 ? "light" : dpi.ToString();
            Settings.Write("Theme", dpi == 0 ? Theme.AlwaysLight : Theme.AlwaysDark);
            foreach (string state in new[] { "bar", "card", "timer", "active", "countdown" })
            {
                using var f = new MainForm();
                AddDrives(f);
                if (state is "card" or "timer" or "active") Set(f, "expanded", true);
                if (state is "timer" or "active") Set(f, "powerTimerSectionExpanded", true);
                if (state is "active" or "countdown") { Set(f, "powerTimerSelectedMinutes", 45); Get<PowerTimer>(f, "powerTimer").Start(PowerAction.Shutdown, 45); }
                Call(f, "PlaceWindow");
                Save(f, $"{set}_{state}");
            }
            using var w = new WarningForm("Shutdown"); w.UpdateCountdown(24); Save(w, $"{set}_warning");
            using var n = new NoticeForm("The shutdown timer ended while this PC was asleep. Nothing was done."); Save(n, $"{set}_notice");
            using var a = new InfoPopup("DiskMonitor", "1.0.8", "DgLogiQ"); Save(a, $"{set}_about");
            using var q = (Form)Activator.CreateInstance(typeof(ConfirmForm), Any, null, new object[] { "Exit and cancel the timer?", "Shutdown is scheduled at 19:04.", "Keep it running", "Exit" }, null);
            Save(q, $"{set}_exit");
        }
        Settings.Write("Theme", null); Theme.Choose(Theme.SameAsWindows);
        Ui.Scale = own;
    }

    private static void AddDrives(MainForm f)
    {
        var list = Get<IList>(f, "drives");
        Type type = typeof(DriveStat);
        foreach (var (name, label, total, free) in new[] { ("C:", "Windows", 930L, 58L), ("D:", "Data", 1863L, 1200L) })
        {
            object d = Activator.CreateInstance(type)!;
            foreach (var (p, v) in new (string, object)[] { ("Name", name), ("Label", label), ("Total", total << 30), ("Free", free << 30), ("Used", (total - free) << 30), ("Percentage", (total - free) * 100.0 / total) })
                type.GetProperty(p)!.SetValue(d, v);
            list.Add(d);
        }
    }

    private static void Save(Form f, string name)
    {
        if (pictures == "") return;
        using var b = new Bitmap(f.Width, f.Height);
        using (var g = Graphics.FromImage(b)) f.GetType().GetMethod("OnPaint", Any)!.Invoke(f, new object[] { new PaintEventArgs(g, new Rectangle(Point.Empty, b.Size)) });
        b.Save(Path.Combine(pictures, name + ".png"));
    }
}
