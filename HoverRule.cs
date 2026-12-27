using System;
using System.Drawing;

namespace DiskMonitor;

// Decides when the opening button appears beside the bar and when it goes away. No Windows call, so it can be tested.
// It appears after the pointer has rested on the bar, once per visit. While it is there, bar and button both take the click.
// The pointer leaving, the wheel or two unused seconds end it.
internal sealed class HoverRule
{
    public const int UnusedMs = 2000; // shown but not used
    public const int GraceMs = 250;   // the pointer may leave the way to the button for a moment

    private readonly int tolerance, margin; // pixels; a hand is never perfectly still
    private int restSince, lastMove, lastLook, keepUntil;
    private bool quiet; // clicked, or the button was not used: nothing until the pointer has left the bar

    public HoverRule(int tolerance, int margin) { this.tolerance = tolerance; this.margin = margin; }

    public bool Shown { get; private set; }
    public Point RestPoint { get; private set; }

    // Nothing more until the pointer has left the bar.
    public void Hide() { Shown = false; quiet = true; }

    // Every reported movement: gives the exact time at which the pointer stopped.
    public void Moved(int now) => lastMove = now;

    // A click or a held button: the user works with the program below. While the button is shown, clicks on it and on the
    // bar are ours.
    public void Used(Point pointer, Rectangle bar, Rectangle button)
    {
        if (Shown && (button.Contains(pointer) || bar.Contains(pointer))) return;
        if (bar.Contains(pointer)) quiet = true;
        Shown = false;
    }

    // Milliseconds until the pointer has rested long enough; null when nothing is expected.
    public int? DueIn(int now, Point pointer, Rectangle bar, int delay) =>
        Shown || quiet || !bar.Contains(pointer) ? null : unchecked(restSince + delay - now);

    public void Look(int now, Point pointer, Rectangle bar, Rectangle button, int delay)
    {
        bool onBar = bar.Contains(pointer);
        if (Shown) LookWhileShown(now, pointer, onBar, bar, button);
        else if (onBar) LookOnBar(now, pointer, delay);
        else LeaveBar(now, pointer);
    }

    private void LeaveBar(int now, Point pointer)
    {
        quiet = false;
        RestPoint = pointer;
        restSince = lastLook = now;
    }

    private void LookOnBar(int now, Point pointer, int delay)
    {
        int far = Math.Max(Math.Abs(pointer.X - RestPoint.X), Math.Abs(pointer.Y - RestPoint.Y));
        if (far > tolerance)
        {
            RestPoint = pointer;
            // The pointer stopped at its last movement, not at this look; unless that movement was not reported.
            restSince = unchecked(lastMove - lastLook) > 0 ? lastMove : now;
        }
        lastLook = now;
        if (quiet || unchecked(now - restSince) < delay) return;
        Shown = true;
        keepUntil = unchecked(now + UnusedMs);
    }

    private void LookWhileShown(int now, Point pointer, bool onBar, Rectangle bar, Rectangle button)
    {
        if (button.Contains(pointer)) { keepUntil = unchecked(now + GraceMs); return; }
        Rectangle way = Rectangle.Union(button, bar);
        way.Inflate(margin, margin); // the hand may go a little too far
        if (!way.Contains(pointer) && unchecked(keepUntil - now) > GraceMs) keepUntil = unchecked(now + GraceMs);
        if (unchecked(now - keepUntil) < 0) return;
        Shown = false;
        if (onBar) quiet = true;
        else LeaveBar(now, pointer);
    }
}
