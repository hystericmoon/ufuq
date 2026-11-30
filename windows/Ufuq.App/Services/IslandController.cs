using System.Collections.Concurrent;
using Ufuq.App.Platform;
using Ufuq.Core.Notch;
using Ufuq.Core.Prayer;
using Ufuq.Core.Settings;
using Ufuq.Core.Usage;

namespace Ufuq.App.Services;

internal sealed record BatteryInfo(bool Present, int Percent, bool Charging, string StatusText);

internal sealed record TimerSnapshot(bool Running, TimeSpan Remaining, TimeSpan Duration)
{
    public string Formatted => $"{(int)Remaining.TotalMinutes}:{Remaining.Seconds:D2}";
}

internal sealed class IslandViewSnapshot
{
    public required NotchStateKind Mode { get; init; }
    public required ExpandOrigin? ExpandOrigin { get; init; }
    public required WingLayout Wings { get; init; }
    public required PeekEvent? Peek { get; init; }
    public required PrayerSnapshot? Prayer { get; init; }
    public required float PrayerProgress { get; init; }
    public required HijriDate Hijri { get; init; }
    public required IReadOnlyList<AiUsageSample> Usage { get; init; }
    public required DateTimeOffset? UsageUpdatedAt { get; init; }
    public required TimerSnapshot Timer { get; init; }
    public required NowPlayingInfo? NowPlaying { get; init; }
    public required double CpuPercent { get; init; }
    public required double RamPercent { get; init; }
    public required bool StayAwake { get; init; }
    public required BatteryInfo Battery { get; init; }
    public required IReadOnlyList<string> ClipboardItems { get; init; }
    public required BentoGridPlan BentoPlan { get; init; }
    public required DesktopSettings Settings { get; init; }
    public required bool IsEditMode { get; init; }
}

internal sealed class IslandController : IDisposable
{
    private readonly object _lock = new();
    private readonly SettingsStore _settingsStore;
    private readonly PrayerCalculator _prayerCalc = new();
    private readonly NotchStateMachine _machine = new();
    private readonly PeekQueue _peeks = new();
    private readonly ActivityArbiter _arbiter = new();
    private readonly MediaService _media = new();
    private readonly List<string> _clipboard = [];
    private readonly Dictionary<string, DateTimeOffset> _firedPrayerPeeks = [];

    private DesktopSettings _settings;
    private IReadOnlyList<AiUsageSample> _usage = [];
    private DateTimeOffset? _usageUpdatedAt;
    private bool _usageDue = true;
    private DateTimeOffset _lastUsageFetch = DateTimeOffset.MinValue;
    private NowPlayingInfo? _nowPlaying;
    private double _cpu;
    private double _ram;
    private ulong _prevIdle;
    private ulong _prevTotal;
    private bool _stayAwake;
    private BatteryInfo _battery = new(false, 100, false, "AC");
    private bool _editMode;

    // Timer state
    private TimeSpan _timerDuration = TimeSpan.FromMinutes(25);
    private TimeSpan _timerRemaining = TimeSpan.FromMinutes(25);
    private bool _timerRunning;
    private DateTimeOffset? _timerLastTick;

    private readonly CancellationTokenSource _cts = new();

    public IslandViewSnapshot Current { get; private set; }
    public event Action? StateChanged;
    public event Action? BeforeOpen;
    public event Action? AfterClose;
    public event Action? OpenSettingsRequested;

    public IslandController(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        _settings = settingsStore.Load();
        Current = BuildSnapshot(DateTimeOffset.Now);
    }

    public DesktopSettings Settings
    {
        get { lock (_lock) return _settings; }
    }

    public void UpdateSettings(DesktopSettings next)
    {
        bool loginChanged;
        lock (_lock)
        {
            loginChanged = next.LaunchAtLogin != _settings.LaunchAtLogin;
            _settings = next;
            _settingsStore.Save(next);
            _usageDue = true;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        if (loginChanged) LaunchAtLogin.Set(next.LaunchAtLogin);
        StateChanged?.Invoke();
    }

    public void ToggleWithHotkey()
    {
        bool opened;
        lock (_lock)
        {
            if (_machine.IsExpanded)
            {
                _machine.ToggleWithHotkey();
                _editMode = false;
                opened = false;
            }
            else
            {
                BeforeOpen?.Invoke();
                _machine.Open(ExpandOrigin.Hotkey);
                opened = true;
            }
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        if (!opened) AfterClose?.Invoke();
        StateChanged?.Invoke();
    }

    public void PillClicked()
    {
        lock (_lock)
        {
            if (_machine.IsExpanded) return;
            BeforeOpen?.Invoke();
            _machine.Open(ExpandOrigin.Click);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void HoverEntered()
    {
        lock (_lock)
        {
            if (!_settings.HoverToOpen || _machine.IsExpanded) return;
            BeforeOpen?.Invoke();
            _machine.MouseEntered(hoverEnabled: true);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void HoverExited()
    {
        lock (_lock)
        {
            if (!_machine.IsExpanded || _machine.Origin != ExpandOrigin.Hover || _editMode) return;
            _machine.MouseExited();
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void ClickedOutside()
    {
        lock (_lock)
        {
            if (!_machine.IsExpanded) return;
            _machine.Collapse();
            _editMode = false;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void Escape()
    {
        bool restore = false;
        lock (_lock)
        {
            if (_editMode)
            {
                _editMode = false;
                Current = BuildSnapshot(DateTimeOffset.Now);
                StateChanged?.Invoke();
                return;
            }
            var now = DateTimeOffset.Now;
            switch (_machine.Escape())
            {
                case EscapeResult.Collapsed:
                    restore = true;
                    break;
                case EscapeResult.DismissedPeek:
                    _peeks.DismissCurrent(now);
                    break;
            }
            Current = BuildSnapshot(now);
        }
        if (restore) AfterClose?.Invoke();
        StateChanged?.Invoke();
    }

    public void PeekDismiss()
    {
        lock (_lock)
        {
            var now = DateTimeOffset.Now;
            _peeks.DismissCurrent(now);
            Current = BuildSnapshot(now);
        }
        StateChanged?.Invoke();
    }

    public void PeekHold(bool hold)
    {
        lock (_lock) _peeks.SetHovering(hold, DateTimeOffset.Now);
    }

    public void SwipeCollapsed(int direction)
    {
        lock (_lock)
        {
            if (_machine.IsExpanded) return;
            _arbiter.AdvanceRotation();
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void ToggleEditMode()
    {
        lock (_lock)
        {
            _editMode = !_editMode;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void RequestOpenSettings() => OpenSettingsRequested?.Invoke();

    public void RequestRefreshUsage()
    {
        lock (_lock) _usageDue = true;
    }

    public void ToggleStayAwake()
    {
        lock (_lock)
        {
            _stayAwake = !_stayAwake;
            Win32Interop.SetStayAwake(_stayAwake);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void SetTimerPreset(TimeSpan duration)
    {
        lock (_lock)
        {
            _timerDuration = duration;
            _timerRemaining = duration;
            _timerRunning = false;
            _timerLastTick = null;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void ToggleTimer()
    {
        lock (_lock)
        {
            if (_timerRunning)
            {
                _timerRunning = false;
                _timerLastTick = null;
            }
            else
            {
                if (_timerRemaining <= TimeSpan.Zero) _timerRemaining = _timerDuration;
                _timerRunning = true;
                _timerLastTick = DateTimeOffset.Now;
            }
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void ResetTimer()
    {
        lock (_lock)
        {
            _timerRunning = false;
            _timerRemaining = _timerDuration;
            _timerLastTick = null;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void RecordClipboard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var normalized = text.Trim();
        if (normalized.Length > 400) normalized = normalized[..400];
        lock (_lock)
        {
            _clipboard.RemoveAll(s => s == normalized);
            _clipboard.Insert(0, normalized);
            if (_clipboard.Count > 10) _clipboard.RemoveRange(10, _clipboard.Count - 10);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public async Task ToggleMediaPlayPauseAsync()
    {
        await _media.TogglePlayPauseAsync();
        _nowPlaying = await _media.PollAsync();
        lock (_lock) Current = BuildSnapshot(DateTimeOffset.Now);
        StateChanged?.Invoke();
    }

    public async Task NextMediaAsync()
    {
        await _media.NextAsync();
        _nowPlaying = await _media.PollAsync();
        lock (_lock) Current = BuildSnapshot(DateTimeOffset.Now);
        StateChanged?.Invoke();
    }

    public async Task PrevMediaAsync()
    {
        await _media.PreviousAsync();
        _nowPlaying = await _media.PollAsync();
        lock (_lock) Current = BuildSnapshot(DateTimeOffset.Now);
        StateChanged?.Invoke();
    }

    public void StartLoop()
    {
        _ = Task.Run(() => LoopAsync(_cts.Token));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var tickCount = 0;
        while (!ct.IsCancellationRequested)
        {
            var now = DateTimeOffset.Now;

            bool due;
            DesktopSettings settingsSnapshot;
            lock (_lock)
            {
                due = _usageDue || (now - _lastUsageFetch) >= TimeSpan.FromMinutes(1);
                settingsSnapshot = _settings;
            }

            if (due)
            {
                _lastUsageFetch = now;
                var loaded = await Task.Run(() => LoadUsage(settingsSnapshot, now), ct);
                lock (_lock)
                {
                    EnqueueThresholdPeeks(_usage, loaded, now);
                    _usage = loaded;
                    _usageUpdatedAt = now;
                    _usageDue = false;
                }
            }

            if (tickCount % 2 == 0)
            {
                var media = await _media.PollAsync();
                var (cpu, ram) = Win32Interop.ReadSystemStats(ref _prevIdle, ref _prevTotal);
                var batt = ReadBattery();
                lock (_lock)
                {
                    _nowPlaying = media;
                    _cpu = cpu;
                    _ram = ram;
                    _battery = batt;
                }
            }

            lock (_lock)
            {
                AdvanceTimer(now);
                CheckPrayerPeeks(now);
                Current = BuildSnapshot(now);
            }
            StateChanged?.Invoke();

            tickCount++;
            try { await Task.Delay(1000, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private void AdvanceTimer(DateTimeOffset now)
    {
        if (!_timerRunning) return;
        var prev = _timerLastTick ?? now;
        var dt = now - prev;
        _timerLastTick = now;
        _timerRemaining -= dt;
        if (_timerRemaining <= TimeSpan.Zero)
        {
            _timerRemaining = TimeSpan.Zero;
            _timerRunning = false;
            _timerLastTick = null;
            _peeks.Enqueue(new PeekEvent(
                $"timer.done.{now.ToUnixTimeSeconds()}",
                "timer",
                "Timer finished",
                $"{(int)_timerDuration.TotalMinutes} min session complete",
                PeekPriority.Critical), now);
        }
    }

    private void CheckPrayerPeeks(DateTimeOffset now)
    {
        var snap = PrayerSnapshots.At(now, _settings.Location, _settings.Calculation, _prayerCalc);
        if (snap is null) return;
        var rem = snap.Next.Remaining(now);
        var zone = _settings.Location.TimeZone;
        if (rem > TimeSpan.Zero && rem <= TimeSpan.FromMinutes(10))
        {
            var preId = $"prayer.pre.{snap.Next.Prayer.Key()}.{snap.Date}";
            if (_firedPrayerPeeks.TryAdd(preId, now))
            {
                _peeks.Enqueue(new PeekEvent(
                    preId, "prayer", snap.Next.DisplayName,
                    $"in {PrayerFormat.Spoken(rem)}, at {PrayerFormat.Clock(snap.Next.Time, zone)}"), now);
            }
        }
        else if (rem == TimeSpan.Zero && (now - snap.Next.Time) <= TimeSpan.FromSeconds(60))
        {
            var adhanId = $"prayer.adhan.{snap.Next.Prayer.Key()}.{snap.Date}";
            if (_firedPrayerPeeks.TryAdd(adhanId, now))
            {
                _peeks.Enqueue(new PeekEvent(
                    adhanId, "prayer", snap.Next.DisplayName,
                    $"Time for {snap.Next.DisplayName}, {PrayerFormat.Clock(snap.Next.Time, zone)}",
                    PeekPriority.Critical), now);
            }
        }
    }

    private void EnqueueThresholdPeeks(IReadOnlyList<AiUsageSample> prev, IReadOnlyList<AiUsageSample> curr, DateTimeOffset now)
    {
        var before = prev.Where(s => !s.IsTokenCount).ToDictionary(s => $"{s.Provider}|{s.Window}");
        foreach (var s in curr.Where(x => !x.IsTokenCount))
        {
            if (!before.TryGetValue($"{s.Provider}|{s.Window}", out var old)) continue;
            var alert = UsageThresholds.Default.Alert(old.Fraction, old.ResetsIn is { } r1 ? now + r1 : null, s.Fraction, s.ResetsIn is { } r2 ? now + r2 : null);
            if (alert is null) continue;
            var pct = (int)(s.Fraction * 100);
            var label = string.IsNullOrEmpty(s.Window) ? s.Provider : $"{s.Provider} {s.Window}";
            var (title, msg, prio) = alert switch
            {
                UsageAlert.ReachedCritical => ($"{label} at {pct}%", "Usage passed 95 percent", PeekPriority.Critical),
                UsageAlert.ReachedWarning => ($"{label} at {pct}%", "Usage passed 80 percent", PeekPriority.Normal),
                _ => ($"{label} reset", "A new usage window started", PeekPriority.Normal),
            };
            _peeks.Enqueue(new PeekEvent($"ai.{label}.{alert}.{now.ToUnixTimeSeconds()}", "ai", title, msg, prio), now);
        }
    }

    private IslandViewSnapshot BuildSnapshot(DateTimeOffset now)
    {
        _peeks.Tick(now);
        _machine.SetPeek(_peeks.Current);

        var prayer = PrayerSnapshots.At(now, _settings.Location, _settings.Calculation, _prayerCalc);
        var progress = prayer is not null
            ? PrayerSnapshots.Progress(prayer, now, _prayerCalc, _settings.Location, _settings.Calculation)
            : 0f;
        var localDate = prayer?.Date ?? DateOnly.FromDateTime(now.LocalDateTime);
        var hijri = HijriCalendarHelper.Of(localDate);

        var activities = new List<LiveActivity>();
        if (prayer is not null)
        {
            var zone = _settings.Location.TimeZone;
            var rem = prayer.Next.Remaining(now);
            var text = rem < TimeSpan.FromMinutes(10)
                ? $"{prayer.Next.DisplayName} {PrayerFormat.Countdown(rem)}"
                : $"{prayer.Next.DisplayName} {PrayerFormat.Clock(prayer.Next.Time, zone)}";
            activities.Add(new LiveActivity(
                "prayer", "prayer", ActivitySource.Prayer, text,
                $"{prayer.Next.DisplayName} in {PrayerFormat.Spoken(rem)}",
                Deadline: prayer.Next.Time,
                IsAlert: rem <= TimeSpan.FromMinutes(10)));
        }

        var aiActivity = BuildAiActivity(_usage);
        if (aiActivity is not null) activities.Add(aiActivity);

        if (_timerRunning)
        {
            activities.Add(new LiveActivity(
                "timer", "timer", ActivitySource.Timer,
                $"Timer {new TimerSnapshot(true, _timerRemaining, _timerDuration).Formatted}",
                $"Timer {(int)_timerRemaining.TotalMinutes} minutes remaining"));
        }

        if (_nowPlaying is { IsPlaying: true } np)
        {
            activities.Add(new LiveActivity("nowPlaying", "nowPlaying", ActivitySource.NowPlaying, np.WingText, $"Playing {np.WingText}"));
        }

        var wings = _arbiter.Layout(activities, now);

        var items = new List<(BentoWidgetId, BentoWidgetSpan)>();
        var prefs = _settings.Widgets;
        foreach (var id in prefs.Order)
        {
            if (!_editMode && prefs.Hidden.Contains(id)) continue;
            if (!_editMode && id == BentoWidgetId.Battery && !_battery.Present) continue;
            if (!_editMode && id is BentoWidgetId.Agents or BentoWidgetId.Actions or BentoWidgetId.Meetings or BentoWidgetId.Transcribe) continue;
            items.Add((id, prefs.SpanOf(id)));
        }
        if (items.Count == 0)
        {
            items.Add((BentoWidgetId.Prayer, new BentoWidgetSpan(2, 2)));
            items.Add((BentoWidgetId.Ai, new BentoWidgetSpan(2, 2)));
        }
        var plan = BentoGridPlanner.Pack(items);

        return new IslandViewSnapshot
        {
            Mode = _machine.Kind,
            ExpandOrigin = _machine.Origin,
            Wings = wings,
            Peek = _peeks.Current,
            Prayer = prayer,
            PrayerProgress = progress,
            Hijri = hijri,
            Usage = _usage,
            UsageUpdatedAt = _usageUpdatedAt,
            Timer = new TimerSnapshot(_timerRunning, _timerRemaining, _timerDuration),
            NowPlaying = _nowPlaying,
            CpuPercent = _cpu,
            RamPercent = _ram,
            StayAwake = _stayAwake,
            Battery = _battery,
            ClipboardItems = _clipboard.ToList(),
            BentoPlan = plan,
            Settings = _settings,
            IsEditMode = _editMode,
        };
    }

    private static LiveActivity? BuildAiActivity(IReadOnlyList<AiUsageSample> samples)
    {
        var worstLimit = samples.Where(s => !s.IsTokenCount).OrderByDescending(s => s.Fraction).FirstOrDefault();
        if (worstLimit is not null)
        {
            var pct = (int)(worstLimit.Fraction * 100);
            var name = worstLimit.Provider.Split(' ')[0];
            return new LiveActivity(
                "ai.usage", "ai", ActivitySource.AiUsage, $"{name} {pct}%",
                $"{worstLimit.Provider} {pct} percent used",
                UsageFraction: worstLimit.Fraction,
                IsAlert: worstLimit.Fraction >= 0.8);
        }

        var topToken = samples.Where(s => s.IsTokenCount).OrderByDescending(s => s.Tokens ?? 0).FirstOrDefault();
        if (topToken is null) return null;
        var tok = topToken.Tokens ?? 0L;
        var shortName = topToken.Provider.Split(' ')[0];
        return new LiveActivity(
            "ai.usage", "ai", ActivitySource.AiUsage, $"{shortName} {TokenFormat.Compact(tok)}",
            $"{topToken.Provider} {TokenFormat.Spoken(tok)}");
    }

    private static List<AiUsageSample> LoadUsage(DesktopSettings settings, DateTimeOffset now)
    {
        var outList = new List<AiUsageSample>();
        var dirs = settings.ClaudeDirs.Count > 0 ? settings.ClaudeDirs : [ClaudeLogParser.DefaultConfigDir()];
        foreach (var dir in dirs)
        {
            var report = ClaudeLogParser.Parse(dir);
            if (report is null) continue;
            var block = report.CurrentBlock(now);
            var weekly = report.WeeklyTokens(now).Total;
            outList.Add(new AiUsageSample(
                ClaudeLogParser.AccountLabel(dir),
                UsageProvider.Claude,
                0.0,
                block is not null && block.End > now ? block.End - now : null,
                "5h",
                block?.Tokens.Total ?? 0L,
                weekly > 0 ? weekly : null));
        }

        var codex = CodexParser.Parse(now: now);
        if (codex is not null && codex.Readings.Count > 0)
        {
            var worst = codex.Readings.OrderByDescending(r => r.Snapshot.Fraction).First();
            var resetsIn = worst.Snapshot.ResetsAt is { } r && r > now ? r - now : (TimeSpan?)null;
            outList.Add(new AiUsageSample("Codex", UsageProvider.Codex, worst.Snapshot.Fraction, resetsIn, worst.Kind.ShortLabel));
        }

        var ag = AntigravityParser.Parse(now: now);
        if (ag is not null)
        {
            outList.Add(new AiUsageSample(
                "Antigravity",
                UsageProvider.Antigravity,
                0.0,
                null,
                "5h",
                ag.Tokens,
                ag.WeeklyTokens > 0 ? ag.WeeklyTokens : null,
                IsBetaSource: true));
        }

        return outList;
    }

    private static BatteryInfo ReadBattery()
    {
        if (!Win32Interop.GetSystemPowerStatus(out var st)) return new BatteryInfo(false, 100, false, "AC");
        var noBattery = (st.BatteryFlag & 128) != 0 || st.BatteryLifePercent == 255;
        if (noBattery) return new BatteryInfo(false, 100, true, "AC");
        var charging = st.ACLineStatus == 1;
        var pct = Math.Clamp((int)st.BatteryLifePercent, 0, 100);
        var text = charging ? $"{pct}% · Charging" : (st.BatteryLifeTime > 0 ? $"{pct}% · {st.BatteryLifeTime / 3600}h {(st.BatteryLifeTime % 3600) / 60}m" : $"{pct}%");
        return new BatteryInfo(true, pct, charging, text);
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (_stayAwake) Win32Interop.SetStayAwake(false);
    }
}
