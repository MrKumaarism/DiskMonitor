using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace DiskMonitor;

// The program's icon in exactly the size that is needed. Icon.ExtractAssociatedIcon knows only 32 pixels,
// which looks blurred in the notification area.
internal static class AppIcon
{
    private const int FirstIcon = 32512; // the number the compiler gives <ApplicationIcon>
    private const int IMAGE_ICON = 1;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImage(IntPtr module, IntPtr name, int type, int width, int height, int flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);

    public static Icon? Load(int size)
    {
        IntPtr handle = LoadImage(GetModuleHandle(null), (IntPtr)FirstIcon, IMAGE_ICON, size, size, 0);
        if (handle == IntPtr.Zero) return null;
        using Icon loaded = Icon.FromHandle(handle);
        var own = (Icon)loaded.Clone();
        DestroyIcon(handle);
        return own;
    }
}
