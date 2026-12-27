using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DiskMonitor;

// Answers two questions by asking Windows at that moment: is a full-screen program in front,
// and can the user really see our window? No hooks and nothing that has to be kept registered.
internal static class ScreenState
{
    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const int WS_THICKFRAME = 0x40000;
    private const int HelperStyles = 0x08000000 | 0x80 | 0x20; // NOACTIVATE, TOOLWINDOW, TRANSPARENT
    private const int DWMWA_CLOAKED = 14;
    private const int UserNotPresent = 1;       // locked, screen saver or another user is active
    private const int ExclusiveFullScreen = 3;  // a Direct3D game owns the screen, no other window shows
    private const int UOI_NAME = 2;

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(int flags, bool inherit, int access);
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(int thread);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr item, int index, StringBuilder text, int bytes, out int needed);
    [DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();
    [DllImport("kernel32.dll")] private static extern int GetCurrentProcessId();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    public static bool IsFullScreen(IntPtr window, Rectangle monitor)
    {
        // Nearly every window ends here, after one cheap call.
        if (window == IntPtr.Zero || !GetWindowRect(window, out Rect r)) return false;
        if (r.Left > monitor.Left || r.Top > monitor.Top || r.Right < monitor.Right || r.Bottom < monitor.Bottom) return false;

        if (!IsWindowVisible(window) || IsIconic(window) || IsCloaked(window)) return false;
        // Overlays of graphics drivers and capture tools always cover the screen.
        if ((GetWindowLong(window, GWL_EXSTYLE) & HelperStyles) != 0) return false;
        // Maximized with a hidden taskbar also covers the monitor. Full screen has no sizing frame.
        if (IsZoomed(window) && (GetWindowLong(window, GWL_STYLE) & WS_THICKFRAME) != 0) return false;
        return !IsWindowsShell(window);
    }

    public static bool IsOwn(IntPtr window)
    {
        GetWindowThreadProcessId(window, out int process);
        return process == GetCurrentProcessId();
    }

    // Desktop, taskbar, Task View, Start and Search.
    private static bool IsWindowsShell(IntPtr window)
    {
        GetWindowThreadProcessId(GetShellWindow(), out int shell);
        GetWindowThreadProcessId(window, out int process);
        if (shell != 0 && shell == process) return true;
        var name = new StringBuilder(64);
        GetClassName(window, name, name.Capacity);
        return name.ToString() == "Windows.UI.Core.CoreWindow";
    }

    // The taskbar and the window with the hidden icons.
    public static bool IsTaskbar(IntPtr window)
    {
        const int topmostToolWindow = 0x8 | 0x80;
        GetWindowThreadProcessId(GetShellWindow(), out int shell);
        GetWindowThreadProcessId(window, out int process);
        return shell != 0 && shell == process && (GetWindowLong(window, GWL_EXSTYLE) & topmostToolWindow) == topmostToolWindow;
    }

    private static bool IsCloaked(IntPtr window) =>
        DwmGetWindowAttribute(window, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    // False while the PC is locked, a screen saver or a Windows security prompt is shown,
    // or a game has taken over the whole screen.
    public static bool UserSeesDesktop()
    {
        if (SHQueryUserNotificationState(out int state) == 0 && state is UserNotPresent or ExclusiveFullScreen) return false;
        IntPtr shown = OpenInputDesktop(0, false, 1);
        if (shown == IntPtr.Zero) return false;
        try { return DesktopName(shown) == DesktopName(GetThreadDesktop(GetCurrentThreadId())); }
        finally { CloseDesktop(shown); }
    }

    // True when the window is on top at its centre and the user can see the desktop.
    public static bool UserSees(Form window)
    {
        if (!window.Visible || IsCloaked(window.Handle)) return false;
        var centre = new Point(window.Left + window.Width / 2, window.Top + window.Height / 2);
        return WindowFromPoint(centre) == window.Handle && UserSeesDesktop();
    }

    // Also when the button belongs to another program.
    public static bool MouseButtonDown => GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0 || GetAsyncKeyState(4) < 0;

    // Puts the window above others without taking the keyboard, unlike Form.BringToFront.
    public static void Raise(Form window)
    {
        SetWindowPos(window.Handle, IsOnTop(window) ? new IntPtr(-1) : IntPtr.Zero, 0, 0, 0, 0, NoSizeNoMoveNoActivate);
    }

    // Form.TopMost does the same but also activates the window, even a hidden one, and so takes the keyboard.
    public static void KeepOnTop(Form window, bool on) =>
        SetWindowPos(window.Handle, new IntPtr(on ? -1 : -2), 0, 0, 0, 0, NoSizeNoMoveNoActivate);

    public static bool IsOnTop(Form window) => (GetWindowLong(window.Handle, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;

    private const int NoSizeNoMoveNoActivate = 1 | 2 | 0x10, WS_EX_TOPMOST = 8;

    private static string DesktopName(IntPtr desktop)
    {
        var name = new StringBuilder(128);
        GetUserObjectInformation(desktop, UOI_NAME, name, name.Capacity * 2, out _);
        return name.ToString();
    }
}
