using System;
using System.Drawing;

namespace DiskMonitor;

// Decides from left-button events whether a second click may follow. No Windows call, so it can be tested.
// A first click counts when it goes down and up on the bar, inside Windows' double-click area and time.
internal sealed class ClickPair
{
    private readonly int time;
    private readonly Size area;
    private Point first;
    private int firstTime;
    private bool pressed;

    public ClickPair(int time, Size area) { this.time = time; this.area = area; }

    public bool Armed { get; private set; }
    public int Deadline { get; private set; } // milliseconds, same clock as the events

    // Where the second press must land; the first press is in the middle.
    public Rectangle Area => new(first.X - area.Width / 2, first.Y - area.Height / 2, area.Width, area.Height);

    public void Reset() => pressed = Armed = false;

    public void Down(int now, Point p, bool onBar)
    {
        if (Armed && Area.Contains(p) && now - Deadline <= 0) return; // the second press: its window gets it
        Reset();
        if (!onBar) return;
        pressed = true;
        first = p;
        firstTime = now;
    }

    // True: prepare for the second click. False after a drag, a long press or a click elsewhere.
    public bool Up(int now, Point p)
    {
        if (!pressed) return false;
        pressed = false;
        Deadline = unchecked(firstTime + time);
        Armed = Area.Contains(p) && now - Deadline < 0;
        return Armed;
    }
}
