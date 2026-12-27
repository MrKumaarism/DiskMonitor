using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DiskMonitor;

static class Program
{
#if SETUPTEST
    private const string AppGuid = "DiskMonitorSetupTest-4DDA3865-5FD4-47F2-AB90-4803BCE34DB1";
#elif PREVIEW
    private static readonly string AppGuid = "DiskMonitorPreview-4DDA3865-5FD4-47F2-AB90-4803BCE34DB1"
        + Environment.GetEnvironmentVariable("DISKMONITOR_TEST_KEY")?.Replace('\\', '-');
#else
    private const string AppGuid = "DiskMonitor-4DDA3865-5FD4-47F2-AB90-4803BCE34DB1";
#endif

    // Shared with DiskMonitorSetup.iss.
    public static readonly string TimerActiveMutexName = @"Local\" + AppGuid + "-TimerActive";
    public static readonly string ReportsTimerMutexName = @"Local\" + AppGuid + "-ReportsTimer";
    public static readonly string CloseMessageName = AppGuid + "-Close";
    public static readonly string OpenMessageName = AppGuid + "-Open";

    private static readonly IntPtr AllWindows = new IntPtr(0xffff);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => LogCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);

        Mutex? mutex = null;
        bool createdNew = false;
        try { mutex = new Mutex(true, @"Local\" + AppGuid, out createdNew); }
        catch (UnauthorizedAccessException) { } // it already runs as administrator
        using var running = mutex;
        if (!createdNew)
        {
            // Already running: ask that instance to show its details.
            AllowSetForegroundWindow(-1);
            PostMessage(AllWindows, RegisterWindowMessage(OpenMessageName), IntPtr.Zero, IntPtr.Zero);
            return;
        }

        // Tells the installer that this version announces a running timer (1.0.7 and older do not).
        using var reports = new Mutex(false, ReportsTimerMutexName);

        SetProcessDPIAware();

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }

    private static void LogCrash(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DgLogiQ", "DiskMonitor");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { }
    }
}
