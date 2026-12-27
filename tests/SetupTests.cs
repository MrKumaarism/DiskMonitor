using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace DiskMonitor.Tests;

// Drives the test installer (see run_setup_tests.ps1) like a user: finds its windows and presses its buttons.
internal static class SetupTests
{
    private const string Name = "DiskMonitorSetupTest";
    private const string Shared = @"Local\DiskMonitorSetupTest-4DDA3865-5FD4-47F2-AB90-4803BCE34DB1";
    private const string WindowsKey = @"Software\DgLogiQ\DiskMonitorSetupTest";
    private const string Settings = @"Software\DgLogiQ\DiskMonitorSetupTestSettings";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{7C1B0E52-3D0B-4B7E-9A5E-1F2D6C8A9B10}_is1";
    private const string RealKey = @"Software\Microsoft\Windows\CurrentVersion";

    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\DgLogiQ\";
    private static readonly string App = Local + Name + @"\" + Name + ".exe";
    private static readonly string Shortcut = Local + Name + @"_Startup\" + Name + ".lnk";

    private delegate bool EnumProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    private static string setup = "";

    public static void Run(string setupPath, string? real107, Action<string, bool> check)
    {
        setup = setupPath;
        string real = RealState();
        Cleanup();

        // 1. first installation, pressing the buttons
        Process p = Start("");
        bool done = PressThrough(p);
        check("clean install completes", done && File.Exists(App) && Read(UninstallKey, "DisplayName") != null);
        check("clean install registers one startup entry", Read(WindowsKey + @"\Run", Name) as string == "\"" + App + "\"");
        check("the app starts after the installation", WaitFor(Running));
        check("the running app uses the real display scale", WaitFor(BarHasDisplayScale));

        // 2. open setup and cancel it
        int id = AppId();
        p = Start("");
        Press(p, "Cancel"); Press(p, "Yes"); p.WaitForExit(15000);
        check("cancelled setup leaves the running app alone", p.HasExited && AppId() == id && id != 0);

        // 3. a running timer
        using (new Mutex(false, Shared + "-TimerActive"))
        {
            p = Start("");
            PressThrough(p, "No");
            check("setup asks about a running timer; No keeps app and timer", AppId() == id);
            Press(p, "Cancel"); Press(p, "Yes", 3000); p.WaitForExit(15000);
            check("silent update with a running timer changes nothing", Silent("/SUPPRESSMSGBOXES") != 0 && AppId() == id);
            check("silent uninstall with a running timer changes nothing", Uninstall() != 0 && AppId() == id && File.Exists(App));
            p = Start("");
            done = PressThrough(p, "Yes");
            check("Yes closes the app and installs", done && WaitFor(Running) && AppId() != id);
        }

        // 4. settings and startup choice over an update and a repair
        Write(Settings, "Position", @"\\.\DISPLAY1|0.25|0.5");
        Write(WindowsKey + @"\Explorer\StartupApproved\Run", Name, new byte[] { 3, 0, 0 });
        id = AppId();
        int code = Silent("");
        check("silent update: succeeds and starts the app again", code == 0 && WaitFor(Running) && AppId() != id);
        check("startup switched off in Task Manager stays off", Read(WindowsKey + @"\Run", Name) == null);
        check("settings survive the update", Read(Settings, "Position") as string == @"\\.\DISPLAY1|0.25|0.5");
        done = PressThrough(Start(""));
        check("repair with the pages: startup stays off", done && Read(WindowsKey + @"\Run", Name) == null);
        WaitFor(Running);
        Write(WindowsKey + @"\Run", Name, "\"" + App + "\"");
        done = PressThrough(Start(""));
        check("repair with the pages: startup stays on", done && Read(WindowsKey + @"\Run", Name) != null);
        WaitFor(Running);

        // 5. the installation fails after the app was closed
        id = AppId();
        using (new FileStream(App, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            code = Silent("/SUPPRESSMSGBOXES");
            check("failed update: the old app runs again", code != 0 && WaitFor(Running) && AppId() != id);
        }

        // 6. update from a version that does not report its timer and used three startup methods
        KillApp();
        File.Copy(System.Windows.Forms.Application.ExecutablePath, App, true);
        Directory.CreateDirectory(Path.GetDirectoryName(Shortcut)!);
        File.WriteAllText(Shortcut, "");
        Tool("schtasks", $"/create /tn {Name} /sc once /st 23:59 /f /tr \"{App}\"");
        Process.Start(new ProcessStartInfo(App, "/old") { UseShellExecute = false });
        check("old version stand-in runs", WaitFor(Running));
        id = AppId();
        check("old version: silent update asks first and stops", Silent("/SUPPRESSMSGBOXES") != 0 && AppId() == id);
        done = PressThrough(Start(""), "Yes");
        check("old version: replaced after Yes", done && WaitFor(Running) && AppId() != id && FileVersionInfo.GetVersionInfo(App).FileVersion == FileVersionInfo.GetVersionInfo(Path.Combine(Path.GetDirectoryName(setup)!, "DiskMonitorPreview.exe")).FileVersion);
        check("old version: shortcut and task removed, one entry left",
            !File.Exists(Shortcut) && Tool("schtasks", "/query /tn " + Name) != 0 && Read(WindowsKey + @"\Run", Name) != null);

        // 7. uninstall while the app runs
        code = Uninstall();
        check("uninstall closes the app and removes it", code == 0 && WaitFor(() => !Running() && !File.Exists(App)));
        check("uninstall removes startup entry, settings and registration",
            Read(WindowsKey + @"\Run", Name) == null && Read(Settings, "Position") == null && Read(UninstallKey, "DisplayName") == null);

        WithPortable(check);
        if (real107 != null) Upgrade107(real107, check);

        Cleanup();
        check("the real DiskMonitor and its startup entries are unchanged", real == RealState());
    }

    // One startup entry is shared by an installed and a portable copy. The portable one starts like at sign-in: by the entry's text.
    private static void WithPortable(Action<string, bool> check)
    {
        string folder = Path.Combine(Path.GetDirectoryName(setup)!, "portable"), copy = Path.Combine(folder, Name + ".exe"), moved = Path.Combine(folder, "moved to", Name + ".exe");
        string? Entry() => Read(WindowsKey + @"\Run", Name) as string;
        bool Starts(string path) => Entry() == "\"" + path + "\"";
        string Path0() => Process.GetProcessesByName(Name).FirstOrDefault()?.MainModule.FileName ?? "";
        void SignIn() => Process.Start(new ProcessStartInfo(Entry()!.Trim('"')) { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        string source = Path.Combine(Path.GetDirectoryName(setup)!, "DiskMonitorPreview.exe");
        File.Copy(source, copy);

        Process.Start(new ProcessStartInfo(copy) { UseShellExecute = false });
        bool ran = WaitFor(Running); Thread.Sleep(1500);
        check("portable: starts without an installation and registers nothing by itself", ran && Entry() == null);
        KillApp(); Write(WindowsKey + @"\Run", Name, "\"" + copy + "\"");
        SignIn(); ran = WaitFor(Running); int id = AppId(); SignIn(); Thread.Sleep(2000);
        check("portable: the startup entry starts it, and a second start gives no second bar", ran && AppId() == id && Process.GetProcessesByName(Name).Length == 1);
        KillApp(); File.Move(copy, moved);
        Process.Start(new ProcessStartInfo(moved) { UseShellExecute = false });
        check("portable: moved and started once, the entry follows", WaitFor(() => Starts(moved)));
        KillApp(); SignIn();
        check("portable: the corrected entry starts it", WaitFor(() => Running() && Path0().Equals(moved, StringComparison.OrdinalIgnoreCase)));

        bool done = PressThrough(Start(""), "Yes");
        check("installed over a portable copy: one entry, for the installed program", done && WaitFor(Running) && Starts(App) && File.Exists(moved));
        KillApp();
        string link = Directory.GetFiles(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + "*.lnk", SearchOption.AllDirectories).FirstOrDefault() ?? "";
        if (link != "") Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
        check("the Start menu shortcut starts the installed program", link != "" && WaitFor(() => Path0().Equals(App, StringComparison.OrdinalIgnoreCase)));

        // back to the portable copy, then remove the installed one
        KillApp(); Write(WindowsKey + @"\Run", Name, "\"" + moved + "\""); Write(Settings, "Theme", 1);
        SignIn(); WaitFor(Running); id = AppId();
        int code = Uninstall();
        check("removing the installed program leaves the running portable copy, its entry and settings",
            code == 0 && !File.Exists(App) && AppId() == id && Starts(moved) && Read(Settings, "Theme") is 1);
        KillApp(); Directory.Delete(folder, true);
        done = PressThrough(Start("")) && WaitFor(Running);
        check("portable copy deleted, then installed: the obsolete entry is replaced", done && Starts(App));
        Write(WindowsKey + @"\Run", Name, "\"" + moved + "\"");
        check("removal also clears an entry for a deleted copy", Uninstall() == 0 && WaitFor(() => !File.Exists(App)) && Entry() == null);
        Cleanup();
    }

    // The released 1.0.7 program and its own installer, built from git with the test names (build_real_107.ps1).
    private static void Upgrade107(string old, Action<string, bool> check)
    {
        string newSetup = setup;
        string Version() => FileVersionInfo.GetVersionInfo(App).FileVersion;
        bool Entry() => Read(WindowsKey + @"\Run", Name) as string == "\"" + App + "\"";
        bool OldEntries() => File.Exists(Shortcut) || Tool("schtasks", "/query /tn " + Name) == 0;

        bool Install107()
        {
            Cleanup();
            setup = old;
            bool ok = PressThrough(Start("")) && WaitFor(Running);
            setup = newSetup;
            return ok && WaitFor(() => File.Exists(Shortcut) && Tool("schtasks", "/query /tn " + Name) == 0) && Entry();
        }

        check("real 1.0.7: installs, runs and registers its three startup entries", Install107());
        string before = Version();
        Write(Settings, "AlwaysOnTop", 0); Write(Settings, "LastPowerAction", 2);
        int id = AppId();
        Process p = Start("");
        PressThrough(p, "No");
        check("real 1.0.7: setup asks, because it cannot know about a timer; No changes nothing", AppId() == id && Version() == before);
        Press(p, "Cancel"); Press(p, "Yes", 3000); p.WaitForExit(15000);

        bool done = PressThrough(Start(""), "Yes");
        check("real 1.0.7: updated through the pages, the new version runs", done && WaitFor(Running) && AppId() != id && Version() != before);
        check("real 1.0.7: one startup entry is left", WaitFor(() => Entry() && !OldEntries()));
        check("real 1.0.7: its settings are kept", Read(Settings, "AlwaysOnTop") is 0 && Read(Settings, "LastPowerAction") is 2);
        check("real 1.0.7: one entry in Installed apps, with the new version",
            (Read(UninstallKey, "DisplayVersion") as string) == FileVersionInfo.GetVersionInfo(App).ProductVersion);
        Rollback(check, Install107, Version);
        check("real 1.0.7: removal after the update leaves nothing",
            Uninstall() == 0 && WaitFor(() => !Running() && !File.Exists(App)) && !Entry() && !OldEntries());

        // The user switched startup off in Task Manager while 1.0.7 was installed.
        bool installed = Install107();
        KillApp(); // 1.0.7 switches itself on again at every start, so the choice is made while it is closed
        Write(WindowsKey + @"\Explorer\StartupApproved\Run", Name, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        done = PressThrough(Start(""));
        check("real 1.0.7 with startup switched off: stays off, old entries removed", installed && done && !Entry() && !OldEntries());
    }

    // The tool for the owner's PC (Internal/tools/Migration.ps1, not part of the repository): back to the genuine 1.0.7 and forward again.
    private static void Rollback(Action<string, bool> check, Func<bool> install107, Func<string> version)
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(setup)!, @"..\..")), tool = Path.Combine(root, @"Internal\tools\Migration.ps1");
        if (!File.Exists(tool)) { Console.WriteLine("SKIP  rollback tool not found"); return; }
        string folder = Path.Combine(Path.GetDirectoryName(setup)!, "rollback");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        string output = "";
        int Migrate(string action)
        {
            using var p = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{tool}\" {action} -Test -Yes -Folder \"{folder}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd(); p.WaitForExit();
            if (p.ExitCode != 0) Console.WriteLine("      " + action + ": " + output);
            return p.ExitCode;
        }
        bool OldEntries() => File.Exists(Shortcut) && Tool("schtasks", "/query /tn " + Name) == 0;

        check("rollback: genuine 1.0.7 installed again", install107());
        string before = version();
        Write(Settings, "AlwaysOnTop", 0); Write(Settings, "LastPowerAction", 2);
        Write(WindowsKey + @"\Explorer\StartupApproved\Run", Name, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        check("rollback: the backup is made while 1.0.7 runs, and never overwritten", Migrate("Backup") == 0 && Running() && Migrate("Backup") != 0);
        bool updated = PressThrough(Start(""), "Yes") && WaitFor(Running) && version() != before;
        Write(Settings, "Theme", 1); Write(Settings, "Position", "x|0.5|0.5");
        check("rollback: updated to 1.0.8, the check reports one startup entry", updated && WaitFor(() => !File.Exists(Shortcut)) && Migrate("Check") == 0 && output.Contains("exactly one startup entry: YES"));
        bool back = Migrate("Rollback") == 0;
        check("rollback: 1.0.7 is back with the same files, settings and three startup entries", back && !Running() && version() == before && OldEntries() && Read(Settings, "Theme") == null
            && Read(Settings, "AlwaysOnTop") is 0 && (Read(UninstallKey, "DisplayVersion") as string)!.StartsWith("1.0"));
        Process.Start(new ProcessStartInfo(App) { UseShellExecute = false });
        check("rollback: the restored 1.0.7 starts", WaitFor(Running));
        check("rollback: it can be updated again", PressThrough(Start(""), "Yes") && WaitFor(Running) && version() != before && WaitFor(() => !File.Exists(Shortcut)));
        Directory.Delete(folder, true);
    }

    // Stands in for 1.0.7: same mutex, a window, but no timer report.
    public static void OldApp()
    {
        using var mutex = new Mutex(true, Shared);
        System.Windows.Forms.Application.Run(new System.Windows.Forms.Form { Text = "old version" });
    }

    private static string RealState()
    {
        string exe = Local + @"DiskMonitor\DiskMonitor.exe";
        string file = File.Exists(exe) ? new FileInfo(exe).LastWriteTimeUtc.Ticks + "/" + new FileInfo(exe).Length : "none";
        string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup) + @"\DiskMonitor.lnk";
        return string.Join(";", file, Read(RealKey + @"\Run", "DiskMonitor"),
            BitConverter.ToString(Read(RealKey + @"\Explorer\StartupApproved\Run", "DiskMonitor") as byte[] ?? new byte[0]),
            File.Exists(startup), Tool("schtasks", "/query /tn DiskMonitor"),
            string.Join(",", Process.GetProcessesByName("DiskMonitor").Select(x => x.Id)));
    }

    private static void Cleanup()
    {
        KillApp();
        if (File.Exists(Path.GetDirectoryName(App) + @"\unins000.exe")) Uninstall();
        Tool("schtasks", $"/delete /tn {Name} /f");
        foreach (string dir in new[] { Path.GetDirectoryName(App)!, Path.GetDirectoryName(Shortcut)! })
            WaitFor(() => // the uninstaller deletes its own file a moment after it ended
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return true; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            });
        Registry.CurrentUser.DeleteSubKeyTree(WindowsKey, false);
        Registry.CurrentUser.DeleteSubKeyTree(Settings, false);
    }

    private static void KillApp()
    {
        foreach (Process x in Process.GetProcessesByName(Name)) { x.Kill(); x.WaitForExit(5000); }
    }

    private static bool Running() => AppId() != 0 && MutexExists(Shared);
    private static int AppId() => Process.GetProcessesByName(Name).FirstOrDefault()?.Id ?? 0;
    private static bool MutexExists(string name) { bool ok = Mutex.TryOpenExisting(name, out var m); m?.Dispose(); return ok; }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    private static bool BarHasDisplayScale()
    {
        bool found = false;
        int height;
        using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) height = (int)Math.Round(44 * g.DpiX / 144);
        EnumWindows((w, _) =>
        {
            if (IsWindowVisible(w) && Text(w) == "DiskMonitor Preview" && GetWindowRect(w, out Rect r)) found |= r.B - r.T == height;
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static bool WaitFor(Func<bool> test)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 10000) { if (test()) return true; Thread.Sleep(50); }
        return false;
    }

    private static object? Read(string key, string name) { using var k = Registry.CurrentUser.OpenSubKey(key); return k?.GetValue(name); }
    private static void Write(string key, string name, object value) { using var k = Registry.CurrentUser.CreateSubKey(key); k.SetValue(name, value); }

    private static int Tool(string exe, string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true })!;
        p.StandardOutput.ReadToEnd(); p.WaitForExit();
        return p.ExitCode;
    }

    private static Process Start(string arguments) => Process.Start(new ProcessStartInfo(setup, arguments) { UseShellExecute = false })!;

    private static int Silent(string extra) => Wait(Start("/VERYSILENT /NORESTART " + extra));
    private static int Uninstall() =>
        Wait(Process.Start(new ProcessStartInfo(Path.GetDirectoryName(App) + @"\unins000.exe", "/VERYSILENT /NORESTART /SUPPRESSMSGBOXES") { UseShellExecute = false })!);

    private static int Wait(Process p)
    {
        if (p.WaitForExit(30000)) return p.ExitCode;
        Dump(); p.Kill(); return -99;
    }

    // Presses Next, Install and Finish. The answer is for the question about the running app.
    private static bool PressThrough(Process p, string answer = "Yes")
    {
        var clock = Stopwatch.StartNew();
        while (!p.HasExited && clock.ElapsedMilliseconds < 30000)
        {
            if (Click("Yes") is var yes && yes != IntPtr.Zero)
            {
                Push(answer == "Yes" ? yes : Click(answer));
                Thread.Sleep(700);
                if (answer == "No") return false;
                continue;
            }
            IntPtr button = new[] { "Install", "Next", "Finish" }.Select(Click).FirstOrDefault(b => b != IntPtr.Zero);
            if (button != IntPtr.Zero) Push(button);
            Thread.Sleep(150);
        }
        if (!p.HasExited) Dump();
        return p.HasExited && p.ExitCode == 0;
    }

    private static void Press(Process p, string label, int wait = 10000)
    {
        var clock = Stopwatch.StartNew();
        while (!p.HasExited && clock.ElapsedMilliseconds < wait)
        {
            IntPtr button = Click(label);
            if (button != IntPtr.Zero) { Push(button); Thread.Sleep(300); return; }
            Thread.Sleep(50);
        }
    }

    private static string Text(IntPtr window) { var t = new StringBuilder(300); GetWindowText(window, t, 300); return t.ToString(); }

    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, int flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(int thread, int to, bool attach);
    [DllImport("user32.dll")] private static extern IntPtr SetActiveWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr window, IntPtr process);
    [DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();

    // Windows ignores BM_CLICK while the button's window is not the active one, so that window is activated first.
    private static void Push(IntPtr button)
    {
        IntPtr top = GetAncestor(button, 2);
        if (SendMessageTimeout(top, 0, IntPtr.Zero, IntPtr.Zero, 2, 2000, out _) == IntPtr.Zero) return; // still busy
        int other = GetWindowThreadProcessId(top, IntPtr.Zero), own = GetCurrentThreadId();
        bool attached = AttachThreadInput(own, other, true);
        SetForegroundWindow(top);
        SetActiveWindow(top);
        if (attached) AttachThreadInput(own, other, false);
        // Wait until the wizard has reacted, so that no second press reaches its next page.
        string label = Text(button);
        // The wizard's own buttons take their click notification directly (CN_COMMAND); BM_CLICK sometimes gets lost.
        bool wizard = Kind(button).StartsWith("[TNewButton");
        PostMessage(button, wizard ? 0xBC00 + 0x111 : 0xF5, IntPtr.Zero, wizard ? button : IntPtr.Zero);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 1000 && IsWindowVisible(button) && IsWindowEnabled(button) && IsWindowEnabled(top) && Text(button) == label) Thread.Sleep(20);
        Thread.Sleep(150);
    }

    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr w, IntPtr l, int flags, int ms, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    private static string Kind(IntPtr window) { var t = new StringBuilder(100); GetClassName(window, t, 100); return $"[{t}{(IsWindowEnabled(window) ? "" : ", disabled")}] {Text(window)}"; }

    // The visible, enabled button with this label in any window of this desktop.
    private static IntPtr Click(string label)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (!IsWindowVisible(top) || !IsWindowEnabled(top)) return true;
            EnumChildWindows(top, (child, _) =>
            {
                if (IsWindowVisible(child) && IsWindowEnabled(child) && Text(child).Replace("&", "") == label) found = child;
                return found == IntPtr.Zero;
            }, IntPtr.Zero);
            return found == IntPtr.Zero;
        }, IntPtr.Zero);
        return found;
    }

    private static void Dump() => EnumWindows((top, _) =>
    {
        if (!IsWindowVisible(top)) return true;
        Console.WriteLine("      window: " + Kind(top));
        EnumChildWindows(top, (child, _) => { if (IsWindowVisible(child) && Text(child) != "") Console.WriteLine("        " + Kind(child)); return true; }, IntPtr.Zero);
        return true;
    }, IntPtr.Zero);
}
