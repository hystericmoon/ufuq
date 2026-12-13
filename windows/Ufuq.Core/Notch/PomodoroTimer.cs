namespace Ufuq.Core.Notch;

public enum PomodoroMode
{
    Countdown,
    Pomodoro,
}

public enum PomodoroPhase
{
    Focus,
    ShortBreak,
    LongBreak,
}

public sealed record PomodoroConfig(
    int FocusMinutes = 25,
    int ShortBreakMinutes = 5,
    int LongBreakMinutes = 15,
    int CyclesBeforeLong = 4)
{
    public PomodoroConfig Normalized() => new(
        FocusMinutes: Math.Clamp(FocusMinutes, 5, 90),
        ShortBreakMinutes: Math.Clamp(ShortBreakMinutes, 1, 30),
        LongBreakMinutes: Math.Clamp(LongBreakMinutes, 5, 60),
        CyclesBeforeLong: Math.Clamp(CyclesBeforeLong, 2, 8));

    public TimeSpan DurationFor(PomodoroPhase phase)
    {
        var n = Normalized();
        return phase switch
        {
            PomodoroPhase.ShortBreak => TimeSpan.FromMinutes(n.ShortBreakMinutes),
            PomodoroPhase.LongBreak => TimeSpan.FromMinutes(n.LongBreakMinutes),
            _ => TimeSpan.FromMinutes(n.FocusMinutes),
        };
    }
}

public sealed record PomodoroSnapshot(
    PomodoroMode Mode,
    PomodoroPhase Phase,
    bool Running,
    TimeSpan Remaining,
    TimeSpan Duration,
    int CompletedCycles)
{
    public string Formatted
    {
        get
        {
            var clamped = Remaining > TimeSpan.Zero ? Remaining : TimeSpan.Zero;
            var totalSec = (int)Math.Ceiling(clamped.TotalSeconds);
            return $"{totalSec / 60}:{totalSec % 60:D2}";
        }
    }

    public bool IsPaused => !Running && Remaining < Duration && Remaining > TimeSpan.Zero;

    public string PhaseLabel => Mode == PomodoroMode.Countdown
        ? "Timer"
        : Phase switch
        {
            PomodoroPhase.ShortBreak => "Short Break",
            PomodoroPhase.LongBreak => "Long Break",
            _ => $"Focus #{CompletedCycles + 1}",
        };

    public string ShortWingLabel => Mode == PomodoroMode.Countdown
        ? $"Timer {Formatted}"
        : Phase switch
        {
            PomodoroPhase.ShortBreak => $"Break {Formatted}",
            PomodoroPhase.LongBreak => $"Long {Formatted}",
            _ => $"Focus {Formatted}",
        };

    public string StatusText
    {
        get
        {
            if (Mode == PomodoroMode.Pomodoro)
            {
                if (Running) return PhaseLabel;
                if (IsPaused) return $"{PhaseLabel} · Paused";
                return CompletedCycles > 0 ? $"{PhaseLabel} · {CompletedCycles} done" : $"{PhaseLabel} · {(int)Duration.TotalMinutes}m";
            }
            if (Running) return "Counting down";
            if (Remaining <= TimeSpan.Zero) return "Session complete";
            if (IsPaused) return "Paused";
            return $"{(int)Duration.TotalMinutes} min focus";
        }
    }
}

public sealed record PomodoroCompletion(
    PomodoroMode Mode,
    PomodoroPhase CompletedPhase,
    int CompletedCycles,
    PomodoroPhase NextPhase,
    TimeSpan NextDuration,
    TimeSpan CompletedDuration);

public sealed class PomodoroEngine
{
    private PomodoroMode _mode = PomodoroMode.Pomodoro;
    private PomodoroPhase _phase = PomodoroPhase.Focus;
    private TimeSpan _duration = TimeSpan.FromMinutes(25);
    private TimeSpan _remaining = TimeSpan.FromMinutes(25);
    private int _completedCycles;
    private bool _running;
    private DateTimeOffset? _lastTick;

    public PomodoroSnapshot Snapshot =>
        new(_mode, _phase, _running, _remaining, _duration, _completedCycles);

    public void ApplyConfigWhenIdle(PomodoroConfig config)
    {
        if (_running || _mode != PomodoroMode.Pomodoro || _remaining < _duration) return;
        var next = config.DurationFor(_phase);
        _duration = next;
        _remaining = next;
    }

    public void StartFocus(PomodoroConfig config, DateTimeOffset now)
    {
        var dur = config.DurationFor(PomodoroPhase.Focus);
        _mode = PomodoroMode.Pomodoro;
        _phase = PomodoroPhase.Focus;
        _duration = dur;
        _remaining = dur;
        _running = true;
        _lastTick = now;
    }

    public void SetCountdown(TimeSpan duration)
    {
        var safe = duration > TimeSpan.Zero ? duration : TimeSpan.FromMinutes(25);
        _mode = PomodoroMode.Countdown;
        _phase = PomodoroPhase.Focus;
        _duration = safe;
        _remaining = safe;
        _running = false;
        _lastTick = null;
    }

    public void Toggle(DateTimeOffset now)
    {
        if (_running)
        {
            _running = false;
            _lastTick = null;
            return;
        }
        if (_remaining <= TimeSpan.Zero) _remaining = _duration;
        _running = true;
        _lastTick = now;
    }

    public void Reset(PomodoroConfig config)
    {
        _running = false;
        _lastTick = null;
        if (_mode == PomodoroMode.Pomodoro)
        {
            _duration = config.DurationFor(_phase);
        }
        _remaining = _duration;
    }

    public void Stop(PomodoroConfig config)
    {
        _running = false;
        _lastTick = null;
        _completedCycles = 0;
        _mode = PomodoroMode.Pomodoro;
        _phase = PomodoroPhase.Focus;
        _duration = config.DurationFor(PomodoroPhase.Focus);
        _remaining = _duration;
    }

    public PomodoroCompletion SkipPhase(PomodoroConfig config, DateTimeOffset now)
    {
        var norm = config.Normalized();
        var completedPhase = _phase;
        var completedDuration = _duration;

        if (_mode != PomodoroMode.Pomodoro)
        {
            _mode = PomodoroMode.Pomodoro;
            _phase = PomodoroPhase.Focus;
            _duration = norm.DurationFor(PomodoroPhase.Focus);
            _remaining = _duration;
            _running = false;
            _lastTick = null;
            return new PomodoroCompletion(_mode, completedPhase, _completedCycles, _phase, _duration, completedDuration);
        }

        AdvancePhase(norm, autoStart: _running, now);
        return new PomodoroCompletion(_mode, completedPhase, _completedCycles, _phase, _duration, completedDuration);
    }

    public PomodoroCompletion? Tick(PomodoroConfig config, DateTimeOffset now)
    {
        if (!_running) return null;
        var prev = _lastTick ?? now;
        var dt = now - prev;
        _lastTick = now;
        if (dt > TimeSpan.Zero)
        {
            _remaining -= dt;
        }
        if (_remaining > TimeSpan.Zero) return null;

        var completedPhase = _phase;
        var completedDuration = _duration;
        var mode = _mode;

        if (_mode == PomodoroMode.Countdown)
        {
            _remaining = TimeSpan.Zero;
            _running = false;
            _lastTick = null;
            return new PomodoroCompletion(mode, completedPhase, _completedCycles, _phase, _duration, completedDuration);
        }

        var norm = config.Normalized();
        AdvancePhase(norm, autoStart: false, now);
        return new PomodoroCompletion(mode, completedPhase, _completedCycles, _phase, _duration, completedDuration);
    }

    private void AdvancePhase(PomodoroConfig norm, bool autoStart, DateTimeOffset now)
    {
        if (_phase == PomodoroPhase.Focus)
        {
            _completedCycles++;
            _phase = (_completedCycles % norm.CyclesBeforeLong == 0)
                ? PomodoroPhase.LongBreak
                : PomodoroPhase.ShortBreak;
        }
        else
        {
            _phase = PomodoroPhase.Focus;
        }

        _duration = norm.DurationFor(_phase);
        _remaining = _duration;
        _running = autoStart;
        _lastTick = autoStart ? now : null;
    }
}
