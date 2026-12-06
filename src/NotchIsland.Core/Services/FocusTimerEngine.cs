namespace NotchIsland.Core.Services;

public sealed class FocusTimerEngine
{
    public int WorkMinutes { get; private set; }
    public int BreakMinutes { get; private set; }
    public bool IsRunning { get; private set; }
    public bool IsBreakPhase { get; private set; }
    public TimeSpan Remaining { get; private set; }

    public event Action? StateChanged;
    public event Action<bool>? PhaseCompleted; // bool = completedWorkPhase

    public FocusTimerEngine(int workMinutes = 25, int breakMinutes = 5)
    {
        WorkMinutes = Math.Clamp(workMinutes, 5, 120);
        BreakMinutes = Math.Clamp(breakMinutes, 1, 60);
        Remaining = TimeSpan.FromMinutes(WorkMinutes);
    }

    public TimeSpan TotalCurrentPhase => TimeSpan.FromMinutes(IsBreakPhase ? BreakMinutes : WorkMinutes);

    public double ProgressFraction
    {
        get
        {
            var total = TotalCurrentPhase.TotalSeconds;
            if (total <= 0) return 0;
            return Math.Clamp(1.0 - (Remaining.TotalSeconds / total), 0, 1);
        }
    }

    public string FormattedRemaining => $"{(int)Remaining.TotalMinutes:00}:{Remaining.Seconds:00}";
    public string SubtitleLabel => $"{WorkMinutes} + {BreakMinutes} min";

    public void Configure(int workMinutes, int breakMinutes)
    {
        WorkMinutes = Math.Clamp(workMinutes, 5, 120);
        BreakMinutes = Math.Clamp(breakMinutes, 1, 60);
        if (!IsRunning)
        {
            IsBreakPhase = false;
            Remaining = TimeSpan.FromMinutes(WorkMinutes);
        }
        StateChanged?.Invoke();
    }

    public void AdjustWorkMinutes(int deltaMinutes)
    {
        WorkMinutes = Math.Clamp(WorkMinutes + deltaMinutes, 5, 120);
        if (!IsRunning && !IsBreakPhase)
            Remaining = TimeSpan.FromMinutes(WorkMinutes);
        StateChanged?.Invoke();
    }

    public void ToggleRun()
    {
        IsRunning = !IsRunning;
        StateChanged?.Invoke();
    }

    public void Reset()
    {
        IsRunning = false;
        IsBreakPhase = false;
        Remaining = TimeSpan.FromMinutes(WorkMinutes);
        StateChanged?.Invoke();
    }

    public void TickOneSecond()
    {
        if (!IsRunning) return;
        Remaining -= TimeSpan.FromSeconds(1);
        if (Remaining <= TimeSpan.Zero)
        {
            bool finishedWork = !IsBreakPhase;
            IsBreakPhase = !IsBreakPhase;
            Remaining = TimeSpan.FromMinutes(IsBreakPhase ? BreakMinutes : WorkMinutes);
            PhaseCompleted?.Invoke(finishedWork);
        }
        StateChanged?.Invoke();
    }
}
