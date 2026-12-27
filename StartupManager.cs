using System;
using System.IO;
using Microsoft.Win32;

namespace DiskMonitor;

// "Start with Windows" uses one mechanism: the per-user Run key. It needs no elevated rights
// and Task Manager can switch it off. Versions 1.0.4 to 1.0.7 also made a Startup shortcut and
// a scheduled task; the task ignored Task Manager. MigrateLegacy removes both.
internal class StartupManager
{
#if SETUPTEST
    public const string EntryName = "DiskMonitorSetupTest";
    private const string WindowsKey = @"Software\DgLogiQ\DiskMonitorSetupTest";
    public static string DefaultShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"DgLogiQ\DiskMonitorSetupTest_Startup\DiskMonitorSetupTest.lnk");
#else
    public const string EntryName = "DiskMonitor";
    private const string WindowsKey = @"Software\Microsoft\Windows\CurrentVersion";
    public static string DefaultShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "DiskMonitor.lnk");
#endif
    private const string ExeName = EntryName + ".exe", ShortcutName = EntryName + ".lnk";

    private readonly string runPath;
    private readonly string approvedRunPath;
    private readonly string approvedFolderPath;
    private readonly string exePath;
    private readonly string shortcutPath;

    public StartupManager(string exePath, string shortcutPath, string keyRoot = WindowsKey)
    {
        this.exePath = exePath;
        this.shortcutPath = shortcutPath;
        runPath = keyRoot + @"\Run";
        approvedRunPath = keyRoot + @"\Explorer\StartupApproved\Run";
        approvedFolderPath = keyRoot + @"\Explorer\StartupApproved\StartupFolder";
    }

    // For example when it was started from inside a ZIP file. Windows empties such folders.
    public bool InTemporaryFolder => exePath.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase);

    // The portable file was moved or renamed: the entry follows to the copy that runs now. An entry for another copy that
    // still exists, or on a drive that is not connected, stays. "Disabled" in Task Manager stays, too.
    public void RepairPath()
    {
        try
        {
            string? target = RunTarget();
            if (target == null || InTemporaryFolder || File.Exists(target)) return;
            string? root = Path.GetPathRoot(target);
            if (string.IsNullOrEmpty(root) || Directory.Exists(root)) WriteRun(exePath);
        }
        catch { } // the menu shows the real state
    }

    // True only when Windows will start this copy.
    public bool IsEnabled()
    {
        try
        {
            string? target = RunTarget();
            return target != null && !DisabledByUser(approvedRunPath, EntryName) &&
                   string.Equals(target, exePath, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // An explicit choice in the menu. Returns false when Windows did not accept it.
    public bool SetEnabled(bool enable)
    {
        try
        {
            if (enable)
            {
                WriteRun(exePath);
                DeleteValue(approvedRunPath, EntryName); // the user just asked for it: lift an earlier "Disabled"
            }
            else
            {
                DeleteValue(runPath, EntryName);
                DeleteValue(approvedRunPath, EntryName);
            }
            bool clean = RemoveLegacy();
            return IsEnabled() == enable && clean;
        }
        catch { return false; }
    }

    // Moves an old installation to the single mechanism and never turns a "no" into a "yes".
    public void MigrateLegacy()
    {
        try
        {
            bool? task = LegacyTaskEnabled(); // null = no task of ours
            bool shortcut = File.Exists(shortcutPath);
            if (task == null && !shortcut) return;

            bool refused = task == false ||
                           DisabledByUser(approvedRunPath, EntryName) ||
                           DisabledByUser(approvedFolderPath, ShortcutName);
            if (refused)
            {
                DeleteValue(runPath, EntryName);
                DeleteValue(approvedRunPath, EntryName);
            }
            else
            {
                string? target = RunTarget();
                WriteRun(target != null && File.Exists(target) ? target : exePath);
            }
            RemoveLegacy();
        }
        catch { } // nothing was promised to the user here; the menu shows the real state
    }

    private bool RemoveLegacy()
    {
        bool taskGone = LegacyTaskEnabled() == null || DeleteLegacyTask();
        if (File.Exists(shortcutPath)) File.Delete(shortcutPath);
        DeleteValue(approvedFolderPath, ShortcutName);
        return taskGone;
    }

    private string? RunTarget()
    {
        using var key = Registry.CurrentUser.OpenSubKey(runPath);
        string? value = (key?.GetValue(EntryName) as string)?.Trim().Trim('"');
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private void WriteRun(string path)
    {
        using var key = Registry.CurrentUser.CreateSubKey(runPath);
        key.SetValue(EntryName, "\"" + path + "\"", RegistryValueKind.String);
    }

    private static void DeleteValue(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path, true);
        key?.DeleteValue(name, false);
    }

    // Task Manager stores its switch here: an odd first byte means disabled.
    private static bool DisabledByUser(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name) is byte[] data && data.Length > 0 && (data[0] & 1) == 1;
    }

    // null: there is no task, or a task with our name that starts another program.
    protected virtual bool? LegacyTaskEnabled()
    {
        try
        {
            dynamic? folder = TaskFolder();
            if (folder == null) return null;
            dynamic task = folder.GetTask(EntryName);
            string path = (string)task.Definition.Actions[1].Path;
            if (!string.Equals(Path.GetFileName(path.Trim('"')), ExeName, StringComparison.OrdinalIgnoreCase)) return null;
            return (bool)task.Enabled;
        }
        catch { return null; }
    }

    protected virtual bool DeleteLegacyTask()
    {
        try
        {
            dynamic? folder = TaskFolder();
            folder?.DeleteTask(EntryName, 0);
            return true;
        }
        catch { return false; }
    }

    private static dynamic? TaskFolder()
    {
        Type? type = Type.GetTypeFromProgID("Schedule.Service");
        if (type == null) return null;
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service.GetFolder(@"\");
    }
}
