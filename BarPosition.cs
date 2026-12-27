using System;
using System.Drawing;
using System.Globalization;

namespace DiskMonitor;

// Where the user put the bar, stored as a share of one monitor's working area. A share stays
// sensible when the resolution, the scaling or the taskbar changes.
internal sealed class BarPosition
{
    public BarPosition(string screen, double centerX, double top) { Screen = screen; CenterX = centerX; Top = top; }

    public string Screen { get; }  // device name of the monitor
    public double CenterX { get; } // 0 = left edge, 1 = right edge
    public double Top { get; }     // 0 = top, 1 = bar at the bottom

    public static BarPosition From(string screen, Rectangle area, Rectangle window, int barHeight) => new(
        screen,
        Share(window.Left + window.Width / 2.0 - area.Left, area.Width),
        Share(window.Top - area.Top, area.Height - barHeight));

    // The window rectangle for this size, always completely inside the area (or at its top left when too large).
    public static Rectangle Place(BarPosition? saved, Rectangle area, Size size, int barHeight, int defaultGap)
    {
        double center = area.Left + (saved?.CenterX ?? 0.5) * area.Width;
        double top = saved == null ? area.Top + defaultGap : area.Top + saved.Top * Math.Max(0, area.Height - barHeight);
        int x = (int)Math.Round(center - size.Width / 2.0);
        int y = (int)Math.Round(top);
        x = Math.Max(area.Left, Math.Min(x, area.Right - size.Width));
        y = Math.Max(area.Top, Math.Min(y, area.Bottom - size.Height));
        return new Rectangle(new Point(x, y), size);
    }

    public override string ToString() =>
        string.Format(CultureInfo.InvariantCulture, "{0}|{1:0.#####}|{2:0.#####}", Screen, CenterX, Top);

    // Null for a missing or damaged value: the bar then uses the default position.
    public static BarPosition? Parse(string? text)
    {
        string[] part = (text ?? "").Split('|');
        if (part.Length != 3 || part[0].Length == 0) return null;
        if (!Number(part[1], out double x) || !Number(part[2], out double y)) return null;
        return new BarPosition(part[0], x, y);
    }

    private static bool Number(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= 0 && value <= 1;

    private static double Share(double part, double whole) => whole <= 0 ? 0 : Math.Max(0, Math.Min(1, part / whole));
}
