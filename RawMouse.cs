using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DiskMonitor;

// Tells about mouse events after Windows has delivered them to the program below. Cannot delay or change them.
// Registered only while it is needed.
internal sealed class RawMouse : NativeWindow, IDisposable
{
    private const int WM_INPUT = 0xFF;
    private const uint RID_INPUT = 0x10000003;
    private const int RIDEV_REMOVE = 1, RIDEV_INPUTSINK = 0x100;
    private const int LeftDown = 1, LeftUp = 2, RightDown = 4, RightUp = 8, AnyDownOrWheel = 0x4 | 0x10 | 0x40 | 0x100 | 0x400 | 0x800;
    private const int SM_SWAPBUTTON = 23;
    private static readonly IntPtr MessageOnly = new(-3);

    [StructLayout(LayoutKind.Sequential)] private struct Device { public ushort Page, Usage; public int Flags; public IntPtr Target; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(ref Device device, int count, int size);
    [DllImport("user32.dll")] private static extern int GetRawInputData(IntPtr input, uint command, byte[]? data, ref int size, int headerSize);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern int GetMessageTime();

    private static readonly int HeaderSize = 8 + 2 * IntPtr.Size;
    private readonly byte[] data = new byte[64];

    public event Action? Moved;
    public event Action<int>? Pressed, Released; // left button (the main button), with the event time
    public event Action? Other;                  // another button or the wheel
    public bool Listening { get; private set; }
    public int Events { get; private set; }

    public RawMouse() => CreateHandle(new CreateParams { Parent = MessageOnly });

    public void Listen(bool on)
    {
        if (Listening == on) return;
        var mouse = new Device { Page = 1, Usage = 2, Flags = on ? RIDEV_INPUTSINK : RIDEV_REMOVE, Target = on ? Handle : IntPtr.Zero };
        bool done = RegisterRawInputDevices(ref mouse, 1, Marshal.SizeOf(typeof(Device)));
        Listening = on && done;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT) Read(m.LParam);
        base.WndProc(ref m); // required: Windows frees the data there
    }

    private void Read(IntPtr input)
    {
        int size = data.Length;
        if (GetRawInputData(input, RID_INPUT, data, ref size, HeaderSize) <= 0) return;
        Events++;
        int flags = BitConverter.ToUInt16(data, HeaderSize + 4);
        if (flags == 0) { Moved?.Invoke(); return; }

        // Raw events name the physical button.
        bool swapped = GetSystemMetrics(SM_SWAPBUTTON) != 0;
        int down = swapped ? RightDown : LeftDown, up = swapped ? RightUp : LeftUp, otherDown = swapped ? LeftDown : RightDown;
        if ((flags & down) != 0) Pressed?.Invoke(GetMessageTime());
        else if ((flags & up) != 0) Released?.Invoke(GetMessageTime());
        else if ((flags & (otherDown | (AnyDownOrWheel & ~RightDown))) != 0) Other?.Invoke();
    }

    public void Dispose()
    {
        Listen(false);
        DestroyHandle();
    }
}
