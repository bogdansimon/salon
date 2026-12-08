using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using Salon.Core.Scheduling;
using Salon.Core.Storage;

namespace Salon.App.Services;

/// <summary>Fires when the next change is due (every day, 2 days, week or month at the chosen time, counted
/// from the last change), checks at launch and on wake, and retries with backoff after a failure.
/// Port of <c>Scheduler.swift</c>. Lives on the UI thread.</summary>
/// <remarks>Timers are non-repeating <see cref="DispatcherQueueTimer"/>s armed for at most
/// <see cref="MaximumInterval"/> at a time: a long interval is re-checked against the clock when it ends,
/// because timers drift (or stop) across sleep. Resume from sleep also triggers a check.</remarks>
public sealed partial class Scheduler : IDisposable
{
    /// <summary>The longest a timer is armed for before the target time is checked again.</summary>
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromMinutes(15);
    /// <summary>A timer this close to its target counts as on time.</summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(1);

    private readonly DispatcherQueue dispatcher;
    private readonly DispatcherQueueTimer timer;
    private readonly DispatcherQueueTimer retryTimer;
    private DateTimeOffset? timerTarget;
    private DateTimeOffset? retryTarget;
    private ChangeSchedule schedule = new(ChangeFrequency.Daily, new TimeOfDay(9, 0));
    /// <summary>The last change and the "not before" hold after a schedule edit.</summary>
    private Func<(DateTimeOffset? LastChange, DateTimeOffset? NotBefore)> anchors = () => (null, null);
    private bool listeningForWake;

    public Scheduler(DispatcherQueue dispatcher)
    {
        this.dispatcher = dispatcher;
        timer = dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) => MainTick();
        retryTimer = dispatcher.CreateTimer();
        retryTimer.IsRepeating = false;
        retryTimer.Tick += (_, _) => RetryTick();
    }

    /// <summary>Called when a change is due (on the UI thread).</summary>
    public Action? OnDue { get; set; }

    /// <summary>Raised when the retry timer is armed, fires or is cancelled (for <see cref="RetryMinutes"/>).</summary>
    public event EventHandler? RetryChanged;

    public void Start(ChangeSchedule schedule, Func<(DateTimeOffset? LastChange, DateTimeOffset? NotBefore)> anchors)
    {
        this.anchors = anchors;
        Update(schedule);
        if (!listeningForWake)
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            listeningForWake = true;
        }
        CheckAfterLaunchOrWake();
    }

    public void Update(ChangeSchedule schedule)
    {
        this.schedule = schedule;
        ScheduleNext();
    }

    /// <summary>After a failed fetch: try again later (15 min, 30 min, 1 h…).</summary>
    public void ScheduleRetry(int failures)
    {
        retryTarget = DateTimeOffset.Now + RetryBackoff.Delay(failures);
        Arm(retryTimer, retryTarget.Value);
        RetryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CancelRetry()
    {
        retryTimer.Stop();
        if (retryTarget is null) return;
        retryTarget = null;
        RetryChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Minutes until the next retry, for the error card ("try again in 15 minutes").</summary>
    public int? RetryMinutes => retryTarget is { } target
        ? Math.Max(1, (int)Math.Round((target - DateTimeOffset.Now).TotalMinutes, MidpointRounding.AwayFromZero))
        : null;

    /// <summary>Call after every change (automatic or by hand) and every schedule edit.</summary>
    public void ScheduleNext()
    {
        timer.Stop();
        timerTarget = null;
        var (lastChange, notBefore) = anchors();
        if (schedule.DueDate(lastChange, notBefore) is not { } instant) return; // paused
        // Already due: a change is in flight or failed (the retry timer covers it).
        // Check again at the next time of day rather than firing in a loop.
        var now = DateTimeOffset.Now;
        if (instant <= now) instant = schedule.NextTime(now);
        timerTarget = instant;
        Arm(timer, instant);
    }

    private void MainTick()
    {
        if (timerTarget is not { } target) return;
        // An interval capped at MaximumInterval ends early on purpose: re-arm for the rest.
        if (DateTimeOffset.Now + Tolerance < target)
        {
            Arm(timer, target);
            return;
        }
        TimerFired();
    }

    private void TimerFired()
    {
        var (lastChange, notBefore) = anchors();
        if (schedule.IsChangeDue(lastChange, DateTimeOffset.Now, notBefore)) OnDue?.Invoke();
        ScheduleNext();
    }

    private void RetryTick()
    {
        if (retryTarget is not { } target) return;
        if (DateTimeOffset.Now + Tolerance < target)
        {
            Arm(retryTimer, target);
            return;
        }
        retryTarget = null;
        RetryChanged?.Invoke(this, EventArgs.Empty);
        OnDue?.Invoke();
    }

    /// <summary>Catches up on a change missed while the PC was asleep or off.</summary>
    private void CheckAfterLaunchOrWake()
    {
        var (lastChange, notBefore) = anchors();
        // First run always hangs something, even when paused.
        if (lastChange is null || schedule.IsChangeDue(lastChange, DateTimeOffset.Now, notBefore)) OnDue?.Invoke();
        ScheduleNext();
        // The retry timer may have slept through its time too.
        if (retryTarget is { } retry) Arm(retryTimer, retry);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        dispatcher.TryEnqueue(CheckAfterLaunchOrWake);
    }

    private static void Arm(DispatcherQueueTimer timer, DateTimeOffset target)
    {
        var interval = target - DateTimeOffset.Now;
        if (interval < Tolerance) interval = Tolerance;
        if (interval > MaximumInterval) interval = MaximumInterval;
        timer.Stop();
        timer.Interval = interval;
        timer.Start();
    }

    public void Dispose()
    {
        if (listeningForWake)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            listeningForWake = false;
        }
        timer.Stop();
        retryTimer.Stop();
        OnDue = null;
    }
}
