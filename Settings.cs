using System;
using Microsoft.Win32;

namespace DiskMonitor;

// Saved choices of the current user.
internal static class Settings
{
#if SETUPTEST
    private const string RegistryPath = @"Software\DgLogiQ\DiskMonitorSetupTestSettings";
#elif PREVIEW
    private static readonly string RegistryPath =
        Environment.GetEnvironmentVariable("DISKMONITOR_TEST_KEY") ?? @"Software\DgLogiQ\DiskMonitorPreview"; // tests run side by side
#else
    private const string RegistryPath =
        @"Software\DgLogiQ\DiskMonitor";
#endif

    public static object? Value(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
            return key?.GetValue(name);
        }
        catch { return null; } // the default applies
    }

    public static int Read(string name, int fallback) => Value(name) is int value ? value : fallback;

    // null removes the value. A setting that cannot be saved still applies until the program ends.
    public static void Write(string name, object? value)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
            if (value == null) key.DeleteValue(name, false);
            else key.SetValue(name, value);
        }
        catch { }
    }
}
