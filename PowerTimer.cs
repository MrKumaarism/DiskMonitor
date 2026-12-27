using System;

namespace DiskMonitor;

internal enum PowerAction { Shutdown = 0, Sleep = 1, Hibernate = 2 }

internal enum TimerEvent
{
    None,
    WarningStarted, // show the warning; the action waits for the full warning time
    Due,            // the full warning was given; perform the action
    Missed,         // the PC was asleep or frozen past the end; nothing may happen
    Unseen          // the user could not see the warning for too long; nothing may happen
}

// The power timer without any window or Windows call, so every timing case can be tested.
// Rules: an action is only due after 30 uninterrupted seconds of warning, and a timer whose
// last 30 seconds touch a sleep is over: nobody expects an action just after waking the PC.
// Only time in which the user can see the warning counts. A short interruption (Ctrl+Alt+Del, a
// security prompt) starts the 30 seconds again; after two minutes without a view the timer is over.
internal sealed class PowerTimer
{
    public const int WarningSeconds = 30;

    private const long WarningMs = WarningSeconds * 1000;
    private const long FreezeMs = 3000;  // a longer gap between ticks: the warning was not reliably visible
    private const long SleepMs = 60000;  // a gap this long is a sleep, even when Windows did not announce it

    private const long UnseenMs = 120000;

    private enum Phase { Idle, Counting, Warning }

    private readonly Func<long> clock; // milliseconds, not affected by changes of the system time
    private Phase phase;
    private long end;
    private long lastTick;
    private bool slept;
    private long lastSeen;

    public PowerTimer(Func<long> clock) { this.clock = clock; }

    public PowerAction Action { get; private set; }
    public bool Active => phase != Phase.Idle;

    public TimeSpan Remaining =>
        TimeSpan.FromMilliseconds(Active ? Math.Max(0, end - clock()) : 0);

    public void Start(PowerAction action, int minutes)
    {
        if (minutes <= 0) throw new ArgumentOutOfRangeException(nameof(minutes));
        Action = action;
        lastTick = clock();
        end = lastTick + minutes * 60000L;
        slept = false;
        phase = Phase.Counting;
    }

    // Windows announced that the PC goes to sleep or woke up.
    public void NoteSleep() => slept = true;

    public void Cancel() => phase = Phase.Idle;

    // "Proceed now" is only possible while the warning is open.
    public bool Proceed()
    {
        if (phase != Phase.Warning) return false;
        phase = Phase.Idle;
        return true;
    }

    public TimerEvent Tick(bool warningSeen = true)
    {
        if (!Active) return TimerEvent.None;

        long now = clock();
        long pause = now - lastTick;
        lastTick = now;
        bool afterSleep = slept || pause > SleepMs;
        slept = false;

        if (afterSleep && end - now <= WarningMs)
        {
            phase = Phase.Idle;
            return TimerEvent.Missed;
        }

        if (phase == Phase.Counting)
        {
            if (end - now > WarningMs) return TimerEvent.None;
            phase = Phase.Warning;
            end = now + WarningMs;
            lastSeen = now;
            return TimerEvent.WarningStarted;
        }

        if (!warningSeen && now - lastSeen >= UnseenMs)
        {
            phase = Phase.Idle;
            return TimerEvent.Unseen;
        }
        if (warningSeen) lastSeen = now;
        if (!warningSeen || pause > FreezeMs)
        {
            end = now + WarningMs; // nobody could see the warning: give it again in full
            return TimerEvent.None;
        }

        if (now < end) return TimerEvent.None;
        phase = Phase.Idle;
        return TimerEvent.Due;
    }
}
