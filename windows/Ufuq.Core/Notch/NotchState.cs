namespace Ufuq.Core.Notch;

public enum NotchStateKind { Collapsed, Peek, Hud, Expanded }

public enum ExpandOrigin { Hotkey, Click, Hover }

public enum EscapeResult { Ignored, Collapsed, DismissedPeek }

public sealed record PeekEvent(
    string Id,
    string ModuleId,
    string Title,
    string Message,
    PeekPriority Priority = PeekPriority.Normal,
    string? Announcement = null,
    TimeSpan? Duration = null,
    string? ActionTitle = null,
    string? ActionUrl = null
)
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(6);
    public string SpokenAnnouncement => Announcement ?? $"{Title}. {Message}";
    public TimeSpan EffectiveDuration => Duration ?? DefaultDuration;
}

public enum PeekPriority { Normal = 0, Critical = 1 }

public sealed class NotchStateMachine
{
    public bool IsExpanded { get; private set; }
    public ExpandOrigin? Origin { get; private set; }
    public PeekEvent? CurrentPeek { get; private set; }
    public HudReading? CurrentHud { get; private set; }

    public NotchStateKind Kind =>
        IsExpanded ? NotchStateKind.Expanded :
        CurrentPeek is not null ? NotchStateKind.Peek :
        CurrentHud is not null ? NotchStateKind.Hud :
        NotchStateKind.Collapsed;

    public void SetPeek(PeekEvent? peek) => CurrentPeek = peek;
    public void SetHud(HudReading? hud) => CurrentHud = hud;

    public void Open(ExpandOrigin origin)
    {
        IsExpanded = true;
        Origin = origin;
    }

    public void Collapse()
    {
        IsExpanded = false;
        Origin = null;
    }

    public void ToggleWithHotkey()
    {
        if (IsExpanded) Collapse();
        else Open(ExpandOrigin.Hotkey);
    }

    public EscapeResult Escape()
    {
        if (IsExpanded)
        {
            Collapse();
            return EscapeResult.Collapsed;
        }
        if (CurrentPeek is not null)
        {
            CurrentPeek = null;
            return EscapeResult.DismissedPeek;
        }
        return EscapeResult.Ignored;
    }

    public void MouseEntered(bool hoverEnabled)
    {
        if (!hoverEnabled || IsExpanded) return;
        Open(ExpandOrigin.Hover);
    }

    public void MouseExited()
    {
        if (!IsExpanded || Origin != ExpandOrigin.Hover) return;
        Collapse();
    }
}

public sealed record HudReading(string Label, double Fraction, string Symbol, string AccessibilityLabel);

public sealed class PeekQueue
{
    private readonly List<PeekEvent> _waiting = [];
    private DateTimeOffset? _shownUntil;
    private TimeSpan _remainingOnHold;
    private bool _hovering;

    public PeekEvent? Current { get; private set; }

    public void Enqueue(PeekEvent ev, DateTimeOffset now)
    {
        _waiting.RemoveAll(e => e.Id == ev.Id);
        if (Current?.Id == ev.Id)
        {
            Current = ev;
            _shownUntil = _hovering ? null : now + ev.EffectiveDuration;
            _remainingOnHold = ev.EffectiveDuration;
            return;
        }

        if (Current is null)
        {
            Show(ev, now);
            return;
        }

        if (ev.Priority > Current.Priority)
        {
            _waiting.Insert(0, Current);
            Show(ev, now);
            return;
        }

        if (ev.Priority == PeekPriority.Critical)
        {
            var idx = _waiting.FindIndex(w => w.Priority != PeekPriority.Critical);
            if (idx >= 0) _waiting.Insert(idx, ev);
            else _waiting.Add(ev);
        }
        else
        {
            _waiting.Add(ev);
        }
    }

    public void Tick(DateTimeOffset now)
    {
        if (Current is null || _hovering) return;
        if (_shownUntil is DateTimeOffset until && now >= until)
        {
            Advance(now);
        }
    }

    public void DismissCurrent(DateTimeOffset now)
    {
        if (Current is null) return;
        Advance(now);
    }

    public void SetHovering(bool hovering, DateTimeOffset now)
    {
        if (_hovering == hovering) return;
        _hovering = hovering;
        if (Current is null) return;
        if (hovering)
        {
            _remainingOnHold = _shownUntil is DateTimeOffset until && until > now
                ? until - now
                : TimeSpan.FromSeconds(1);
            _shownUntil = null;
        }
        else
        {
            _shownUntil = now + _remainingOnHold;
        }
    }

    private void Show(PeekEvent ev, DateTimeOffset now)
    {
        Current = ev;
        _remainingOnHold = ev.EffectiveDuration;
        _shownUntil = _hovering ? null : now + ev.EffectiveDuration;
    }

    private void Advance(DateTimeOffset now)
    {
        if (_waiting.Count > 0)
        {
            var next = _waiting[0];
            _waiting.RemoveAt(0);
            Show(next, now);
        }
        else
        {
            Current = null;
            _shownUntil = null;
        }
    }
}

public enum ActivitySource { Prayer, AiUsage, Agent, NowPlaying, Timer, System, Other, Downloads, AudioAccessory }

public sealed record LiveActivity(
    string Id,
    string ModuleId,
    ActivitySource Source,
    string Text,
    string AccessibilityLabel,
    DateTimeOffset? Deadline = null,
    double? UsageFraction = null,
    bool IsAlert = false
);

public sealed record WingLayout(LiveActivity? Left, LiveActivity? Right, LiveActivity? Rotating)
{
    public LiveActivity? RightWingShown => Rotating ?? Right;
}

public sealed class ActivityArbiter
{
    public static readonly TimeSpan RotationPeriod = TimeSpan.FromSeconds(8);
    private DateTimeOffset _phaseStart = DateTimeOffset.MinValue;
    private int _rotationIndex;

    public void AdvanceRotation() => _rotationIndex++;

    public WingLayout Layout(IReadOnlyList<LiveActivity> activities, DateTimeOffset now)
    {
        var left = activities.FirstOrDefault(a => a.Source == ActivitySource.Prayer);
        var ai = activities
            .Where(a => a.Source == ActivitySource.AiUsage)
            .OrderByDescending(a => a.IsAlert)
            .ThenByDescending(a => a.UsageFraction ?? -1.0)
            .FirstOrDefault();

        var others = activities
            .Where(a => a.Source is not ActivitySource.Prayer and not ActivitySource.AiUsage)
            .OrderByDescending(a => a.IsAlert)
            .ToList();

        LiveActivity? rotating = null;
        if (others.Count > 0)
        {
            if (_phaseStart == DateTimeOffset.MinValue) _phaseStart = now;
            var elapsed = now - _phaseStart;
            if (elapsed >= RotationPeriod)
            {
                var steps = (int)(elapsed.TotalSeconds / RotationPeriod.TotalSeconds);
                _rotationIndex += steps;
                _phaseStart = now;
            }
            var poolCount = ai is not null ? others.Count + 1 : others.Count;
            var slot = ((_rotationIndex % poolCount) + poolCount) % poolCount;
            if (ai is null) rotating = others[slot];
            else if (slot > 0) rotating = others[slot - 1];
        }

        return new WingLayout(left, ai, rotating);
    }
}
