using System;
using System.Drawing;

namespace DiskMonitor;

// The layout was drawn for a 150% display (144 dpi). Everything is laid out in those units
// and scaled as one picture, so text and boxes always keep the same proportions.
internal static class Ui
{
    private const float ReferenceDpi = 144f;

    public static float Scale = SystemDpi() / ReferenceDpi;

    public static int Px(float units) => (int)Math.Round(units * Scale);

    public static PointF Units(Point pixels) => new(pixels.X / Scale, pixels.Y / Scale);

    // Points at the reference dpi: 1 pt = 2 units.
    public static Font Font(string family, float points, FontStyle style) =>
        new(family, points * 2f, style, GraphicsUnit.Pixel);

    private static float SystemDpi()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return g.DpiX;
    }
}
