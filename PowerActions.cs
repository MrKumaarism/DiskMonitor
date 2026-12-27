using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace DiskMonitor;

internal interface IPowerActions
{
    // Why the action cannot be used on this PC, or null when it can.
    string? Unavailable(PowerAction action);

    // What went wrong, or null on success.
    string? Execute(PowerAction action);
}

internal sealed class WindowsPowerActions : IPowerActions
{
    private const int ShutdownAlreadyRunning = 1115;

    [DllImport("powrprof.dll")]
    private static extern byte GetPwrCapabilities([Out] byte[] capabilities);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern byte SetSuspendState(byte hibernate, byte force, byte disableWakeEvents);

    public string? Unavailable(PowerAction action)
    {
        if (action == PowerAction.Shutdown) return null;

        var caps = new byte[256]; // SYSTEM_POWER_CAPABILITIES is 76 bytes
        if (GetPwrCapabilities(caps) == 0) return null; // unknown: let Windows decide and report

        // SystemS1..S4 = 3..6, HiberFilePresent = 8, AoAc (Modern Standby) = 20
        bool sleep = caps[3] != 0 || caps[4] != 0 || caps[5] != 0 || caps[20] != 0;
        bool hibernate = caps[6] != 0 && caps[8] != 0;

        if (action == PowerAction.Sleep && !sleep) return "Sleep is not available on this PC.";
        if (action == PowerAction.Hibernate && !hibernate) return "Hibernate is turned off in Windows.";
        return null;
    }

    public string? Execute(PowerAction action)
    {
        try
        {
            if (action == PowerAction.Shutdown) return Shutdown();
            if (SetSuspendState((byte)(action == PowerAction.Hibernate ? 1 : 0), 0, 0) != 0) return null;
            return new Win32Exception(Marshal.GetLastWin32Error()).Message;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static string? Shutdown()
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
            Arguments = "/s /t 0", // not forced: programs may still ask to save
            CreateNoWindow = true,
            UseShellExecute = false
        });
        if (process == null) return "The Windows shutdown command did not start.";
        if (!process.WaitForExit(3000) || process.ExitCode == 0 || process.ExitCode == ShutdownAlreadyRunning) return null;
        return new Win32Exception(process.ExitCode).Message;
    }
}

#if PREVIEW
// Used by the preview build and by tests: reports, never acts.
internal sealed class SimulatedPowerActions : IPowerActions
{
    public string? Unavailable(PowerAction action) => null;
    public string? Execute(PowerAction action) => $"Preview only: {action} was simulated.";
}
#endif
