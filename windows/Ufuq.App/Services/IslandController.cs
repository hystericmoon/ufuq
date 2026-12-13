using Ufuq.App.Platform;
using Ufuq.App.Sync;
using Ufuq.Core.Agents;
using Ufuq.Core.Clipboard;
using Ufuq.Core.GitHub;
using Ufuq.Core.HUD;
using Ufuq.Core.Meetings;
using Ufuq.Core.Notch;
using Ufuq.Core.Prayer;
using Ufuq.Core.Settings;
using Ufuq.Core.Sync;
using Ufuq.Core.Tray;
using Ufuq.Core.Usage;

namespace Ufuq.App.Services;

internal sealed record BatteryInfo(bool Present, int Percent, bool Charging, string StatusText);

internal sealed record LinkedPeerView(
    string DeviceId,
    string DisplayName,
    bool IsLive,
    IReadOnlyList<AiUsageSample> Usage,
    IReadOnlyList<AgentSession> Agents);

internal sealed class IslandViewSnapshot
{
    public required NotchStateKind Mode { get; init; }
    public required ExpandOrigin? ExpandOrigin { get; init; }
    public required WingLayout Wings { get; init; }
    public required PeekEvent? Peek { get; init; }
    public required HudReading? Hud { get; init; }
    public required PrayerSnapshot? Prayer { get; init; }
    public required float PrayerProgress { get; init; }
    public required HijriDate Hijri { get; init; }
    public required IReadOnlyList<AiUsageSample> Usage { get; init; }
    public required DateTimeOffset? UsageUpdatedAt { get; init; }
    public required IReadOnlyList<AgentSession> Agents { get; init; }
    public required IReadOnlyList<GitHubBuild> Builds { get; init; }
    public required MeetingEvent? NextMeeting { get; init; }
    public required MediaDeviceSnapshot MediaDevices { get; init; }
    public required bool TranscribeRecording { get; init; }
    public required string Transcript { get; init; }
    public required string? TranscribeStatus { get; init; }
    public required PomodoroSnapshot Timer { get; init; }
    public required NowPlayingInfo? NowPlaying { get; init; }
    public required double CpuPercent { get; init; }
    public required double RamPercent { get; init; }
    public required IReadOnlyList<double> CpuHistory { get; init; }
    public required double NetRxBytesPerSec { get; init; }
    public required double NetTxBytesPerSec { get; init; }
    public required bool StayAwake { get; init; }
    public required BatteryInfo Battery { get; init; }
    public required string? ActiveDownloadName { get; init; }
    public required BluetoothAudioDevice? BluetoothAudio { get; init; }
    public required IReadOnlyList<ClipboardEntry> ClipboardItems { get; init; }
    public required IReadOnlyList<TrayItem> TrayItems { get; init; }
    public required IReadOnlyList<string> PinnedFolders { get; init; }
    public required bool IsTrayRowShown { get; init; }
    public required BentoGridPlan BentoPlan { get; init; }
    public required DesktopSettings Settings { get; init; }
    public required bool IsEditMode { get; init; }
    public required bool IsPhoneSyncRunning { get; init; }
    public required bool IsFloatingPlayerOpen { get; init; }
    public required IReadOnlyList<LinkedPeerView> LinkedPeers { get; init; }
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
    private readonly AgentStateStore _agentStore = AgentStateStore.Default();
    private readonly GitHubTokenStore _ghTokens = GitHubTokenStore.Default();
    private readonly GitHubActionsPoller _ghPoller;
    private readonly MeetingsService _meetings = new();
    private readonly SpeechService _speech = new();
    private readonly TrayStore _trayStore = TrayStore.Default();
    private readonly SystemHudMonitor _hudMonitor = new();
    private readonly TrayDragMonitor _dragMonitor = new();
    private readonly DownloadsMonitor _downloads = new();
    private readonly BluetoothAudioMonitor _bluetooth = new();
    private readonly PomodoroEngine _pomodoro = new();
    private readonly AutoDndTracker _autoDnd = new();

    private readonly ClipboardHistory _clipboard = new();
    private string? _lastRemoteClipboardText;
    private string? _suppressNextClipboardText;
    private readonly Dictionary<string, DateTimeOffset> _firedPrayerPeeks = [];
    private readonly Dictionary<string, AgentSessionState> _prevAgentStates = [];
    private readonly Dictionary<string, GitHubBuildState> _prevBuildStates = [];
    private readonly HashSet<string> _autoRepos = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _firedMeetingPeeks = [];

    private CancellationTokenSource? _saveDebounceCts;
    private DesktopSettings? _pendingSaveSettings;
    private byte[]? _cachedSyncArtBytes;
    private string? _cachedSyncArtBase64;
    private string? _lastCollapsedVisualKey;

    private DesktopSettings _settings;
    private TrayDocument _trayDoc;
    private bool _trayRevealed;

    private IReadOnlyList<AiUsageSample> _usage = [];
    private DateTimeOffset? _usageUpdatedAt;
    private bool _usageDue = true;
    private DateTimeOffset _lastUsageFetch = DateTimeOffset.MinValue;
    private IReadOnlyList<AiUsageSample>? _cachedClaudeLive;
    private DateTimeOffset _lastClaudeLiveFetch = DateTimeOffset.MinValue;
    private bool _claudeAuthExpired;
    public string? ClaudeLiveStatus { get; private set; }

    private IReadOnlyList<AgentSession> _agents = [];
    private IReadOnlyList<GitHubBuild> _builds = [];
    private MeetingEvent? _nextMeeting;
    private MediaDeviceSnapshot _mediaDevices = new(false, false, false, false);
    private NowPlayingInfo? _nowPlaying;
    private double _cpu;
    private double _ram;
    private readonly Queue<double> _cpuHistory = new(16);
    private ulong _prevIdle;
    private ulong _prevTotal;
    private long _prevNetRx;
    private long _prevNetTx;
    private DateTimeOffset _prevNetAt = DateTimeOffset.MinValue;
    private double _netRxPerSec;
    private double _netTxPerSec;
    private bool _stayAwake;
    private BatteryInfo _battery = new(false, 100, false, "AC");
    private string? _activeDownloadName;
    private BluetoothAudioDevice? _bluetoothAudio;
    private bool _editMode;
    private bool _floatingPlayerOpen;

    private HudReading? _activeHud;
    private DateTimeOffset _hudUntil = DateTimeOffset.MinValue;

    private readonly CancellationTokenSource _cts = new();

    public SyncService Sync { get; }
    public IslandViewSnapshot Current { get; private set; }

    public event Action? StateChanged;
    public event Action? BeforeOpen;
    public event Action? AfterClose;
    public event Action? OpenSettingsRequested;
    public event Action? OpenPairingRequested;
    public event Action? ToggleFloatingPlayerRequested;
    public event Action? DisplaysPreferenceChanged;
    public event Action<int, int>? ShakeTrayRequested;

    public IslandController(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        _settings = settingsStore.Load();
        _settings = _settings with { Widgets = _settings.Widgets.Normalize() };
        _trayDoc = _trayStore.Load();
        _ghPoller = new GitHubActionsPoller(_ghTokens);

        Sync = new SyncService(
            SyncKeyStore.Default(),
            () => Settings,
            UpdateSettings,
            BuildSyncSnapshotAsync,
            payload => HandleIncomingBeamAsync(payload, "Linked Device", fromPeerLoop: false),
            HandleRemoteCommandAsync);

        Sync.Peers.PeerBeamReceived += (payload, peerName) => HandleIncomingBeamAsync(payload, peerName, fromPeerLoop: true);
        Sync.Peers.PeerPeek += peek =>
        {
            lock (_lock)
            {
                _peeks.Enqueue(peek, DateTimeOffset.Now);
                Current = BuildSnapshot(DateTimeOffset.Now);
            }
            StateChanged?.Invoke();
        };
        Sync.Peers.PeersChanged += () =>
        {
            lock (_lock) Current = BuildSnapshot(DateTimeOffset.Now);
            StateChanged?.Invoke();
        };

        _speech.Changed += () =>
        {
            lock (_lock) Current = BuildSnapshot(DateTimeOffset.Now);
            StateChanged?.Invoke();
        };

        _hudMonitor.HudTriggered += reading =>
        {
            lock (_lock)
            {
                if (!_settings.HudEnabled) return;
                _activeHud = reading;
                _hudUntil = DateTimeOffset.Now + HudStateTracker.DisplayDuration;
                Current = BuildSnapshot(DateTimeOffset.Now);
            }
            StateChanged?.Invoke();
        };

        _dragMonitor.ShakeDetected += (x, y) => ShakeTrayRequested?.Invoke(x, y);

        _downloads.ActiveDownloadChanged += name =>
        {
            lock (_lock)
            {
                _activeDownloadName = name;
                Current = BuildSnapshot(DateTimeOffset.Now);
            }
            StateChanged?.Invoke();
        };
        _downloads.DownloadCompleted += (fullPath, fileName) =>
        {
            bool playSound;
            lock (_lock)
            {
                playSound = _settings.FeedbackSoundsEnabled;
                EmitPeekAndSync(new PeekEvent(
                    $"dl.done.{Guid.NewGuid():N}",
                    "downloads",
                    "Download ready",
                    fileName,
                    ActionTitle: "Open",
                    ActionUrl: fullPath), DateTimeOffset.Now);
                Current = BuildSnapshot(DateTimeOffset.Now);
            }
            FeedbackEngine.Play(FeedbackKind.Chime, playSound);
            StateChanged?.Invoke();
        };

        _pomodoro.ApplyConfigWhenIdle(_settings.Pomodoro);
        Current = BuildSnapshot(DateTimeOffset.Now);
    }

    public DesktopSettings Settings
    {
        get { lock (_lock) return _settings; }
    }

    public void UpdateSettings(DesktopSettings next)
    {
        bool loginChanged;
        bool syncChanged;
        bool hudChanged;
        bool downloadsChanged;
        bool displaysChanged;
        lock (_lock)
        {
            loginChanged = next.LaunchAtLogin != _settings.LaunchAtLogin;
            syncChanged = next.SyncEnabled != _settings.SyncEnabled;
            hudChanged = next.HudEnabled != _settings.HudEnabled || next.BrightnessHudEnabled != _settings.BrightnessHudEnabled;
            downloadsChanged = next.DownloadsMonitorEnabled != _settings.DownloadsMonitorEnabled;
            displaysChanged = next.ShowOnAllDisplays != _settings.ShowOnAllDisplays;
            if (next.ClaudeLiveLimitsEnabled && !_settings.ClaudeLiveLimitsEnabled)
            {
                _claudeAuthExpired = false;
                _lastClaudeLiveFetch = DateTimeOffset.MinValue;
            }
            if (!next.AutoDndEnabled && _autoDnd.IsManagedActive)
            {
                _autoDnd.Reset();
                NativeWin32.SetDoNotDisturb(false);
            }
            _settings = next;
            _pomodoro.ApplyConfigWhenIdle(next.Pomodoro);
            if (!next.BluetoothMonitorEnabled) _bluetoothAudio = null;
            _usageDue = true;
            ScheduleSettingsSaveLocked(next);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        if (loginChanged) LaunchAtLogin.Set(next.LaunchAtLogin);
        if (syncChanged) Sync.Apply();
        if (hudChanged) _hudMonitor.SetEnabled(next.HudEnabled, next.BrightnessHudEnabled);
        if (downloadsChanged) _downloads.SetEnabled(next.DownloadsMonitorEnabled);
        if (displaysChanged) DisplaysPreferenceChanged?.Invoke();
        StateChanged?.Invoke();
    }

    public void SetFloatingPlayerOpen(bool open)
    {
        lock (_lock)
        {
            if (_floatingPlayerOpen == open) return;
            _floatingPlayerOpen = open;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void OpenExpandedWithTray()
    {
        BeforeOpen?.Invoke();
        bool playSound;
        lock (_lock)
        {
            _trayRevealed = true;
            _machine.Open(ExpandOrigin.Click);
            playSound = _settings.FeedbackSoundsEnabled;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.SoftClick, playSound);
        StateChanged?.Invoke();
    }

    private void ScheduleSettingsSaveLocked(DesktopSettings next)
    {
        _pendingSaveSettings = next;
        _saveDebounceCts?.Cancel();
        _saveDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _saveDebounceCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(300, cts.Token);
                DesktopSettings? toSave;
                lock (_lock)
                {
                    if (cts.IsCancellationRequested) return;
                    toSave = _pendingSaveSettings;
                    _pendingSaveSettings = null;
                }
                if (toSave is not null) _settingsStore.Save(toSave);
            }
            catch (OperationCanceledException) { }
        });
    }

    public void ToggleWithHotkey()
    {
        bool opened;
        bool callBeforeOpen;
        lock (_lock)
        {
            callBeforeOpen = !_machine.IsExpanded;
        }
        if (callBeforeOpen) BeforeOpen?.Invoke();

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
        bool alreadyExpanded;
        lock (_lock) alreadyExpanded = _machine.IsExpanded;
        if (alreadyExpanded) return;
        BeforeOpen?.Invoke();

        lock (_lock)
        {
            if (_machine.IsExpanded) return;
            _machine.Open(ExpandOrigin.Click);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void HoverEntered()
    {
        bool canOpen;
        lock (_lock) canOpen = _settings.HoverToOpen && !_machine.IsExpanded;
        if (!canOpen) return;
        BeforeOpen?.Invoke();

        lock (_lock)
        {
            if (!_settings.HoverToOpen || _machine.IsExpanded) return;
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
        bool skipTrack;
        lock (_lock)
        {
            if (_machine.IsExpanded) return;
            skipTrack = _nowPlaying is { IsPlaying: true };
            if (!skipTrack)
            {
                _arbiter.AdvanceRotation();
                Current = BuildSnapshot(DateTimeOffset.Now);
            }
        }
        if (skipTrack)
        {
            _ = direction >= 0 ? NextMediaAsync() : PrevMediaAsync();
            return;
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

    public void ToggleTrayRow()
    {
        lock (_lock)
        {
            _trayRevealed = !_trayRevealed;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void AddTrayPaths(IEnumerable<string> paths)
    {
        var changed = false;
        lock (_lock)
        {
            var list = new List<TrayItem>(_trayDoc.Items);
            foreach (var raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var full = Path.GetFullPath(raw.Trim());
                var isDir = Directory.Exists(full);
                var isFile = File.Exists(full);
                if (!isDir && !isFile) continue;
                if (list.Any(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase))) continue;

                long? size = isFile ? new FileInfo(full).Length : null;
                var name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrWhiteSpace(name)) name = full;
                list.Insert(0, new TrayItem(Guid.NewGuid(), full, name, size, DateTimeOffset.Now, isDir ? TrayItemKind.Folder : TrayItemKind.File));
                changed = true;
            }
            if (changed)
            {
                _trayDoc = _trayDoc with { Items = list };
                _trayStore.Save(_trayDoc);
                _trayRevealed = true;
                Current = BuildSnapshot(DateTimeOffset.Now);
            }
        }
        if (changed) StateChanged?.Invoke();
    }

    public void OpenTrayItem(Guid id)
    {
        TrayItem? item;
        lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
        if (item is not null) TrayHookHelpers.OpenPath(item.Path);
    }

    public void RevealTrayItem(Guid id)
    {
        TrayItem? item;
        lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
        if (item is not null) TrayHookHelpers.RevealInExplorer(item.Path);
    }

    public void RemoveTrayItem(Guid id)
    {
        lock (_lock)
        {
            var next = _trayDoc.Items.Where(i => i.Id != id).ToList();
            _trayDoc = _trayDoc with { Items = next };
            _trayStore.Save(_trayDoc);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void ClearTray()
    {
        lock (_lock)
        {
            _trayDoc = _trayDoc with { Items = [] };
            _trayStore.Save(_trayDoc);
            _trayRevealed = false;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void PinFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return;
        var full = Path.GetFullPath(folderPath.Trim());
        var changed = false;
        lock (_lock)
        {
            var list = new List<string>(_trayDoc.PinnedFolders);
            if (!list.Any(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(full);
                _trayDoc = _trayDoc with { PinnedFolders = list };
                _trayStore.Save(_trayDoc);
                _trayRevealed = true;
                Current = BuildSnapshot(DateTimeOffset.Now);
                changed = true;
            }
        }
        if (changed) StateChanged?.Invoke();
    }

    public void UnpinFolder(string folderPath)
    {
        var changed = false;
        lock (_lock)
        {
            var next = _trayDoc.PinnedFolders.Where(p => !string.Equals(p, folderPath, StringComparison.OrdinalIgnoreCase)).ToList();
            if (next.Count != _trayDoc.PinnedFolders.Count)
            {
                _trayDoc = _trayDoc with { PinnedFolders = next };
                _trayStore.Save(_trayDoc);
                Current = BuildSnapshot(DateTimeOffset.Now);
                changed = true;
            }
        }
        if (changed) StateChanged?.Invoke();
    }

    public bool RenameTrayItem(Guid id, string newName)
    {
        TrayItem? item;
        lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return false;
        var renamedPath = TrayPowerTools.RenameOnDisk(item.Path, newName);
        if (renamedPath is null) return false;

        lock (_lock)
        {
            var list = _trayDoc.Items.Select(i =>
                i.Id == id
                    ? i with { Path = renamedPath, Name = Path.GetFileName(renamedPath) }
                    : i).ToList();
            _trayDoc = _trayDoc with { Items = list };
            _trayStore.Save(_trayDoc);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.SoftClick, _settings.FeedbackSoundsEnabled);
        StateChanged?.Invoke();
        return true;
    }

    public void SendTrayItemToPinnedFolder(Guid id, string targetFolder, bool move = false)
    {
        TrayItem? item;
        lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return;
        var dest = TrayPowerTools.CopyOrMoveToFolder(item.Path, targetFolder, move);
        if (dest is null) return;

        var folderName = Path.GetFileName(targetFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        lock (_lock)
        {
            if (move)
            {
                var list = _trayDoc.Items.Select(i => i.Id == id ? i with { Path = dest, Name = Path.GetFileName(dest) } : i).ToList();
                _trayDoc = _trayDoc with { Items = list };
                _trayStore.Save(_trayDoc);
            }
            _peeks.Enqueue(new PeekEvent($"tray.pin.{Guid.NewGuid():N}", "tray", move ? "Moved to folder" : "Copied to folder", $"{item.Name} → {folderName}", ActionTitle: "Open", ActionUrl: targetFolder), DateTimeOffset.Now);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.Chime, _settings.FeedbackSoundsEnabled);
        StateChanged?.Invoke();
    }

    public void ZipTray() => _ = ZipTrayAsync();

    public async Task ZipTrayAsync()
    {
        try
        {
            List<string> paths;
            lock (_lock) paths = _trayDoc.Items.Select(i => i.Path).ToList();
            var zip = await Task.Run(() => TrayArchiveHelper.ZipItems(paths));
            if (zip is not null)
            {
                AddTrayPaths([zip]);
                TrayHookHelpers.RevealInExplorer(zip);
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.ZipTrayAsync", ex);
        }
    }

    public async Task CombineTrayImagesToPdfAsync()
    {
        try
        {
            List<string> images;
            lock (_lock) images = _trayDoc.Items.Where(i => i.Kind == TrayItemKind.File && TrayFileFormat.IsImage(i.Path)).Select(i => i.Path).ToList();
            if (images.Count == 0) return;

            var pdf = await TrayPowerTools.CombineImagesToPdfAsync(images);
            if (pdf is not null)
            {
                AddTrayPaths([pdf]);
                lock (_lock)
                {
                    _peeks.Enqueue(new PeekEvent($"tray.pdf.{Guid.NewGuid():N}", "tray", "PDF created", Path.GetFileName(pdf), ActionTitle: "Open", ActionUrl: pdf), DateTimeOffset.Now);
                    Current = BuildSnapshot(DateTimeOffset.Now);
                }
                FeedbackEngine.Play(FeedbackKind.Chime, _settings.FeedbackSoundsEnabled);
                StateChanged?.Invoke();
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.CombineTrayImagesToPdfAsync", ex);
        }
    }

    public async Task OcrTrayItemAsync(Guid id)
    {
        try
        {
            TrayItem? item;
            lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            var text = await TrayPowerTools.RecognizeImageTextAsync(item.Path);
            if (!string.IsNullOrWhiteSpace(text))
            {
                NativeWin32.TryWriteClipboardText(text);
                RecordClipboard(text, fromRemote: false);
                var preview = text.Length > 72 ? text[..72].Replace('\r', ' ').Replace('\n', ' ') + "…" : text.Replace('\r', ' ').Replace('\n', ' ');
                lock (_lock)
                {
                    _peeks.Enqueue(new PeekEvent($"tray.ocr.{Guid.NewGuid():N}", "tray", "Text copied (OCR)", preview), DateTimeOffset.Now);
                    Current = BuildSnapshot(DateTimeOffset.Now);
                }
                FeedbackEngine.Play(FeedbackKind.Chime, _settings.FeedbackSoundsEnabled);
                StateChanged?.Invoke();
            }
            else
            {
                lock (_lock)
                {
                    _peeks.Enqueue(new PeekEvent($"tray.ocr.empty.{Guid.NewGuid():N}", "tray", "No text detected", item.Name), DateTimeOffset.Now);
                    Current = BuildSnapshot(DateTimeOffset.Now);
                }
                StateChanged?.Invoke();
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.OcrTrayItemAsync", ex);
        }
    }

    public async Task CaptureScreenOcrAsync()
    {
        try
        {
            // Small delay so any popover/notch collapses cleanly before grabbing pixels
            await Task.Delay(180);
            var text = await TrayPowerTools.CaptureScreenOcrAsync();
            if (!string.IsNullOrWhiteSpace(text))
            {
                NativeWin32.TryWriteClipboardText(text);
                RecordClipboard(text, fromRemote: false);
                var preview = text.Length > 72 ? text[..72].Replace('\r', ' ').Replace('\n', ' ') + "…" : text.Replace('\r', ' ').Replace('\n', ' ');
                lock (_lock)
                {
                    _peeks.Enqueue(new PeekEvent($"screen.ocr.{Guid.NewGuid():N}", "tray", "Screen text copied (OCR)", preview), DateTimeOffset.Now);
                    Current = BuildSnapshot(DateTimeOffset.Now);
                }
                FeedbackEngine.Play(FeedbackKind.Chime, _settings.FeedbackSoundsEnabled);
                StateChanged?.Invoke();
            }
            else
            {
                lock (_lock)
                {
                    _peeks.Enqueue(new PeekEvent($"screen.ocr.empty.{Guid.NewGuid():N}", "tray", "Screen OCR", "No readable text found"), DateTimeOffset.Now);
                    Current = BuildSnapshot(DateTimeOffset.Now);
                }
                StateChanged?.Invoke();
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.CaptureScreenOcrAsync", ex);
        }
    }

    public async Task ConvertTrayImageAsync(Guid id, string format)
    {
        try
        {
            TrayItem? item;
            lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            var outPath = await TrayPowerTools.ConvertImageFormatAsync(item.Path, format);
            if (outPath is not null)
            {
                AddTrayPaths([outPath]);
                FeedbackEngine.Play(FeedbackKind.Chime, _settings.FeedbackSoundsEnabled);
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.ConvertTrayImageAsync", ex);
        }
    }

    public Task ConvertTrayImageAsync(Guid id, bool toPng) => ConvertTrayImageAsync(id, toPng ? "png" : "jpg");

    public async Task ResizeCompressTrayImageAsync(Guid id)
    {
        try
        {
            TrayItem? item;
            lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            var outPath = await TrayPowerTools.ResizeCompressImageAsync(item.Path);
            if (outPath is not null)
            {
                AddTrayPaths([outPath]);
                FeedbackEngine.Play(FeedbackKind.Chime, _settings.FeedbackSoundsEnabled);
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.ResizeCompressTrayImageAsync", ex);
        }
    }

    public async Task RemoveTrayImageBackgroundAsync(Guid id)
    {
        try
        {
            TrayItem? item;
            lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            var outPath = await TrayPowerTools.RemoveBackgroundAsync(item.Path);
            if (outPath is not null)
            {
                AddTrayPaths([outPath]);
                FeedbackEngine.Play(FeedbackKind.Chime, _settings.FeedbackSoundsEnabled);
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.RemoveTrayImageBackgroundAsync", ex);
        }
    }

    public async Task CompressTrayVideoAsync(Guid id)
    {
        try
        {
            TrayItem? item;
            lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            lock (_lock)
            {
                _peeks.Enqueue(new PeekEvent($"tray.vid.start.{id:N}", "tray", "Compressing video…", item.Name), DateTimeOffset.Now);
                Current = BuildSnapshot(DateTimeOffset.Now);
            }
            StateChanged?.Invoke();

            var outPath = await TrayPowerTools.CompressVideoAsync(item.Path);
            if (outPath is not null)
            {
                AddTrayPaths([outPath]);
                lock (_lock)
                {
                    _peeks.Enqueue(new PeekEvent($"tray.vid.done.{Guid.NewGuid():N}", "tray", "Video compressed (720p)", Path.GetFileName(outPath), ActionTitle: "Open", ActionUrl: outPath), DateTimeOffset.Now);
                    Current = BuildSnapshot(DateTimeOffset.Now);
                }
                FeedbackEngine.Play(FeedbackKind.Chime, _settings.FeedbackSoundsEnabled);
                StateChanged?.Invoke();
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.CompressTrayVideoAsync", ex);
        }
    }

    public void BeamTrayItemToPhone(Guid id)
    {
        TrayItem? item;
        lock (_lock) item = _trayDoc.Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return;
        if (!_settings.SyncEnabled)
        {
            OpenPairingRequested?.Invoke();
            return;
        }
        Sync.AddOutgoingFile(item.Path);
        lock (_lock)
        {
            _peeks.Enqueue(new PeekEvent($"beam.out.{Guid.NewGuid():N}", "beam", "Sent to devices", item.Name), DateTimeOffset.Now);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public void ToggleWidgetHidden(BentoWidgetId id)
    {
        UpdateSettings(_settings with { Widgets = _settings.Widgets.ToggleHidden(id) });
    }

    public void CycleWidgetSpan(BentoWidgetId id)
    {
        UpdateSettings(_settings with { Widgets = _settings.Widgets.CycleSpan(id) });
    }

    public void SetWidgetSpan(BentoWidgetId id, BentoWidgetSpan span)
    {
        UpdateSettings(_settings with { Widgets = _settings.Widgets.SetSpan(id, span) });
    }

    public void MoveWidgetTo(BentoWidgetId source, BentoWidgetId target)
    {
        UpdateSettings(_settings with { Widgets = _settings.Widgets.MoveTo(source, target) });
    }

    public void MoveWidgetInOrder(BentoWidgetId id, int delta)
    {
        UpdateSettings(_settings with { Widgets = _settings.Widgets.MoveInOrder(id, delta) });
    }

    public void MoveWidgetBy(BentoWidgetId id, int delta)
    {
        var visible = Current.BentoPlan.Placements.Select(p => p.Widget).ToList();
        UpdateSettings(_settings with { Widgets = _settings.Widgets.MoveBy(id, delta, visible) });
    }

    public void ShowAllWidgets() => UpdateSettings(_settings with { Widgets = _settings.Widgets.ShowAll() });
    public void ResetWidgets() => UpdateSettings(_settings with { Widgets = new BentoWidgetPreferences() });

    public void RequestOpenSettings() => OpenSettingsRequested?.Invoke();
    public void RequestOpenPairing() => OpenPairingRequested?.Invoke();
    public void RequestToggleFloatingPlayer() => ToggleFloatingPlayerRequested?.Invoke();
    public void RequestRefreshUsage()
    {
        lock (_lock)
        {
            _claudeAuthExpired = false;
            _lastClaudeLiveFetch = DateTimeOffset.MinValue;
            _usageDue = true;
        }
    }

    public void ToggleMicMute() => _ = ToggleMicMuteAsync();

    public async Task ToggleMicMuteAsync()
    {
        try
        {
            await Task.Run(() => _meetings.ToggleMicMute());
            var devices = await Task.Run(() => _meetings.ReadDevices());
            lock (_lock)
            {
                _mediaDevices = devices;
                Current = BuildSnapshot(DateTimeOffset.Now);
            }
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.ToggleMicMuteAsync", ex);
        }
    }

    public Task ToggleTranscribeAsync() => _speech.ToggleRecordingAsync();
    public void CopyTranscript() => _speech.CopyTranscript();
    public void ClearTranscribe() => _speech.Clear();

    public void ToggleStayAwake()
    {
        bool playSound;
        lock (_lock)
        {
            _stayAwake = !_stayAwake;
            NativeWin32.SetStayAwake(_stayAwake);
            playSound = _settings.FeedbackSoundsEnabled;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.Toggle, playSound);
        StateChanged?.Invoke();
    }

    public void StartPomodoroFocus()
    {
        bool playSound;
        lock (_lock)
        {
            _pomodoro.StartFocus(_settings.Pomodoro, DateTimeOffset.Now);
            playSound = _settings.FeedbackSoundsEnabled;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.Toggle, playSound);
        StateChanged?.Invoke();
    }

    public void SetTimerPreset(TimeSpan duration)
    {
        bool playSound;
        lock (_lock)
        {
            _pomodoro.SetCountdown(duration);
            playSound = _settings.FeedbackSoundsEnabled;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.SoftClick, playSound);
        StateChanged?.Invoke();
    }

    public void ToggleTimer()
    {
        bool playSound;
        lock (_lock)
        {
            _pomodoro.Toggle(DateTimeOffset.Now);
            playSound = _settings.FeedbackSoundsEnabled;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.Toggle, playSound);
        StateChanged?.Invoke();
    }

    public void SkipPomodoroPhase()
    {
        bool playSound;
        lock (_lock)
        {
            _pomodoro.SkipPhase(_settings.Pomodoro, DateTimeOffset.Now);
            playSound = _settings.FeedbackSoundsEnabled;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.SoftClick, playSound);
        StateChanged?.Invoke();
    }

    public void StopTimer()
    {
        bool playSound;
        lock (_lock)
        {
            _pomodoro.Stop(_settings.Pomodoro);
            playSound = _settings.FeedbackSoundsEnabled;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.SoftClick, playSound);
        StateChanged?.Invoke();
    }

    public void ResetTimer()
    {
        bool playSound;
        lock (_lock)
        {
            _pomodoro.Reset(_settings.Pomodoro);
            playSound = _settings.FeedbackSoundsEnabled;
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        FeedbackEngine.Play(FeedbackKind.SoftClick, playSound);
        StateChanged?.Invoke();
    }

    public void RecordClipboard(string? text, bool fromRemote = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var raw = text;
        if (!fromRemote && string.Equals(raw, _suppressNextClipboardText, StringComparison.Ordinal))
        {
            _suppressNextClipboardText = null;
            return;
        }

        var shouldBeam = false;
        var recorded = false;
        lock (_lock)
        {
            recorded = _clipboard.Record(raw, DateTimeOffset.Now);
            if (!recorded) return;

            if (!fromRemote && _settings.SyncEnabled && _settings.AutoSyncClipboard && Sync.IsRunning)
            {
                if (string.Equals(raw, _lastRemoteClipboardText, StringComparison.Ordinal))
                {
                    _lastRemoteClipboardText = null;
                }
                else if (System.Text.Encoding.UTF8.GetByteCount(raw) <= 65_536)
                {
                    shouldBeam = true;
                }
            }
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        if (shouldBeam) Sync.AddOutgoingClipboard(raw, autoSynced: true);
        StateChanged?.Invoke();
    }

    public void CopyClipboardEntry(Guid id)
    {
        ClipboardEntry? entry;
        lock (_lock) entry = _clipboard.Find(id);
        if (entry is null) return;
        _suppressNextClipboardText = entry.Text;
        NativeWin32.TryWriteClipboardText(entry.Text);
    }

    public void ToggleClipboardPin(Guid id)
    {
        var changed = false;
        lock (_lock)
        {
            changed = _clipboard.TogglePin(id);
            if (changed) Current = BuildSnapshot(DateTimeOffset.Now);
        }
        if (changed) StateChanged?.Invoke();
    }

    public void RemoveClipboardEntry(Guid id)
    {
        var changed = false;
        lock (_lock)
        {
            changed = _clipboard.Remove(id);
            if (changed) Current = BuildSnapshot(DateTimeOffset.Now);
        }
        if (changed) StateChanged?.Invoke();
    }

    public void ClearUnpinnedClipboard()
    {
        var removed = 0;
        lock (_lock)
        {
            removed = _clipboard.ClearUnpinned();
            if (removed > 0) Current = BuildSnapshot(DateTimeOffset.Now);
        }
        if (removed > 0) StateChanged?.Invoke();
    }

    public void BeamClipboardEntry(Guid id)
    {
        ClipboardEntry? entry;
        lock (_lock) entry = _clipboard.Find(id);
        if (entry is null) return;
        if (!_settings.SyncEnabled)
        {
            OpenPairingRequested?.Invoke();
            return;
        }
        Sync.AddOutgoingClipboard(entry.Text, autoSynced: false);
        lock (_lock)
        {
            _peeks.Enqueue(new PeekEvent($"beam.clip.{Guid.NewGuid():N}", "beam", "Sent to devices", entry.Preview), DateTimeOffset.Now);
            Current = BuildSnapshot(DateTimeOffset.Now);
        }
        StateChanged?.Invoke();
    }

    public async Task ToggleMediaPlayPauseAsync()
    {
        try
        {
            await _media.TogglePlayPauseAsync();
            _nowPlaying = await _media.PollAsync();
            lock (_lock) Current = BuildSnapshot(DateTimeOffset.Now);
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.ToggleMediaPlayPauseAsync", ex);
        }
    }

    public async Task NextMediaAsync()
    {
        try
        {
            await _media.NextAsync();
            _nowPlaying = await _media.PollAsync();
            lock (_lock) Current = BuildSnapshot(DateTimeOffset.Now);
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.NextMediaAsync", ex);
        }
    }

    public async Task PrevMediaAsync()
    {
        try
        {
            await _media.PreviousAsync();
            _nowPlaying = await _media.PollAsync();
            lock (_lock) Current = BuildSnapshot(DateTimeOffset.Now);
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.PrevMediaAsync", ex);
        }
    }

    public async Task SeekMediaAsync(double seconds)
    {
        try
        {
            await _media.SeekAsync(seconds);
            _nowPlaying = await _media.PollAsync();
            lock (_lock) Current = BuildSnapshot(DateTimeOffset.Now);
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            App.LogCrash("IslandController.SeekMediaAsync", ex);
        }
    }

    public void StartLoop()
    {
        Sync.Apply();
        _hudMonitor.Start(_settings.HudEnabled, _settings.BrightnessHudEnabled);
        _downloads.Start(_settings.DownloadsMonitorEnabled);
        _dragMonitor.Start();
        _ = Task.Run(() => LoopAsync(_cts.Token));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var tickCount = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var now = DateTimeOffset.Now;

                bool due;
                DesktopSettings settingsSnapshot;
                bool expanded;
                lock (_lock)
                {
                    due = _usageDue || (now - _lastUsageFetch) >= TimeSpan.FromMinutes(1);
                    settingsSnapshot = _settings;
                    expanded = _machine.IsExpanded;
                }

                if (due)
                {
                    _lastUsageFetch = now;
                    var loaded = await LoadUsageAsync(settingsSnapshot, now, ct);
                    lock (_lock)
                    {
                        EnqueueThresholdPeeks(_usage, loaded, now);
                        _usage = loaded;
                        _usageUpdatedAt = now;
                        _usageDue = false;
                    }
                }

                var activeAgents = await Task.Run(() => _agentStore.LoadActive(now), ct);
                foreach (var a in activeAgents)
                {
                    if (!string.IsNullOrWhiteSpace(a.Cwd) && TrayHookHelpers.ResolveGitHubRepo(a.Cwd) is { } repo)
                    {
                        lock (_lock) _autoRepos.Add(repo);
                    }
                }

                if (_ghPoller.ShouldPoll(now))
                {
                    List<string> repos;
                    lock (_lock) repos = settingsSnapshot.GithubManualRepos.Concat(_autoRepos).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var builds = await _ghPoller.PollAsync(repos, now, ct);
                    lock (_lock)
                    {
                        CheckBuildPeeks(builds, now);
                        _builds = builds;
                    }
                }

                if (settingsSnapshot.CalendarMeetingsEnabled)
                {
                    await _meetings.RefreshCalendarAsync(settingsSnapshot.CalendarIcsUrl, now);
                }

                if (expanded || tickCount % 5 == 0)
                {
                    var devices = await Task.Run(() => _meetings.ReadDevices(), ct);
                    lock (_lock) _mediaDevices = devices;
                }

                if (tickCount % 2 == 0)
                {
                    var media = await _media.PollAsync();
                    var (cpu, ram) = NativeWin32.ReadSystemStats(ref _prevIdle, ref _prevTotal);
                    var (netRx, netTx) = NativeWin32.ReadNetworkTotals();
                    var batt = ReadBattery();
                    lock (_lock)
                    {
                        _nowPlaying = media;
                        _cpu = cpu;
                        _ram = ram;
                        _cpuHistory.Enqueue(cpu);
                        while (_cpuHistory.Count > 14) _cpuHistory.Dequeue();

                        if (_prevNetAt != DateTimeOffset.MinValue)
                        {
                            var sec = Math.Max(0.25, (now - _prevNetAt).TotalSeconds);
                            _netRxPerSec = netRx >= _prevNetRx ? (netRx - _prevNetRx) / sec : 0;
                            _netTxPerSec = netTx >= _prevNetTx ? (netTx - _prevNetTx) / sec : 0;
                        }
                        _prevNetRx = netRx;
                        _prevNetTx = netTx;
                        _prevNetAt = now;
                        _battery = batt;
                    }
                }

                if (settingsSnapshot.BluetoothMonitorEnabled && tickCount % 10 == 0)
                {
                    var (btDev, justConnected) = await _bluetooth.PollAsync(ct);
                    lock (_lock)
                    {
                        _bluetoothAudio = btDev;
                        if (justConnected && btDev is not null)
                        {
                            var detail = btDev.BatteryPercent is int pct ? $"{btDev.Name} · {pct}%" : btDev.Name;
                            EmitPeekAndSync(new PeekEvent($"bt.conn.{btDev.Id}.{now.ToUnixTimeSeconds()}", "audio", "Headphones connected", detail), now);
                        }
                    }
                }

                IslandViewSnapshot snap;
                bool shouldNotify;
                lock (_lock)
                {
                    CheckAgentPeeks(activeAgents, now);
                    _agents = activeAgents;
                    _nextMeeting = settingsSnapshot.CalendarMeetingsEnabled ? _meetings.NextMeeting(now) : null;
                    CheckMeetingPeeks(_nextMeeting, now);
                    var ongoingMeeting = _nextMeeting is { } om && om.StartDate <= now && om.EndDate > now ? om : null;
                    var dndTransition = _autoDnd.Update(settingsSnapshot.AutoDndEnabled, ongoingMeeting, requireVideoLink: true);
                    if (dndTransition.Kind == AutoDndTransitionKind.Enable)
                    {
                        NativeWin32.SetDoNotDisturb(true);
                        EmitPeekAndSync(new PeekEvent($"dnd.on.{now.ToUnixTimeSeconds()}", "meetings", "Do Not Disturb on", $"In {dndTransition.Meeting?.Title ?? "meeting"}"), now);
                    }
                    else if (dndTransition.Kind == AutoDndTransitionKind.Disable)
                    {
                        NativeWin32.SetDoNotDisturb(false);
                        EmitPeekAndSync(new PeekEvent($"dnd.off.{now.ToUnixTimeSeconds()}", "meetings", "Do Not Disturb off", "Meeting ended"), now);
                    }
                    AdvanceTimer(now);
                    CheckPrayerPeeks(now);
                    if (tickCount > 0 && tickCount % 300 == 0)
                    {
                        PruneTransientCachesLocked(now);
                    }
                    snap = BuildSnapshot(now);
                    Current = snap;

                    var visualKey = ComputeCollapsedVisualKey(snap);
                    shouldNotify = snap.Mode == NotchStateKind.Expanded || !string.Equals(visualKey, _lastCollapsedVisualKey, StringComparison.Ordinal);
                    _lastCollapsedVisualKey = visualKey;
                }
                if (shouldNotify)
                {
                    StateChanged?.Invoke();
                }

                tickCount++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                App.LogCrash("IslandController.LoopAsync", ex);
            }

            try { await Task.Delay(1000, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static string ComputeCollapsedVisualKey(IslandViewSnapshot snap)
    {
        var right = snap.Wings.RightWingShown;
        return string.Concat(
            ((int)snap.Mode).ToString(), "|",
            snap.Wings.Left?.Text ?? string.Empty, "|",
            right?.Text ?? string.Empty, "|",
            right?.IsAlert == true ? "1" : "0", "|",
            snap.Peek?.Id ?? string.Empty, "|",
            snap.Peek?.Message ?? string.Empty, "|",
            snap.Hud?.Label ?? string.Empty, "|",
            snap.Hud?.Fraction.ToString("F2") ?? string.Empty, "|",
            snap.NowPlaying?.Title ?? string.Empty, "|",
            snap.NowPlaying?.IsPlaying == true ? "1" : "0", "|",
            snap.TrayItems.Count.ToString(), "|",
            ((int)snap.Settings.Accent).ToString(), "|",
            ((int)snap.Settings.ShapeStyle).ToString(), "|",
            snap.Settings.GlassAmount.ToString("F2"));
    }

    private void PruneTransientCachesLocked(DateTimeOffset now)
    {
        var prayerCutoff = now - TimeSpan.FromHours(36);
        foreach (var k in _firedPrayerPeeks.Where(kv => kv.Value < prayerCutoff).Select(kv => kv.Key).ToList())
        {
            _firedPrayerPeeks.Remove(k);
        }

        var meetingCutoff = now - TimeSpan.FromHours(24);
        foreach (var k in _firedMeetingPeeks.Where(kv => kv.Value < meetingCutoff).Select(kv => kv.Key).ToList())
        {
            _firedMeetingPeeks.Remove(k);
        }

        if (_prevBuildStates.Count > 64)
        {
            var activeBuildIds = _builds.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var k in _prevBuildStates.Keys.Where(id => !activeBuildIds.Contains(id)).ToList())
            {
                _prevBuildStates.Remove(k);
            }
        }
    }

    private void CheckAgentPeeks(IReadOnlyList<AgentSession> curr, DateTimeOffset now)
    {
        foreach (var a in curr)
        {
            _prevAgentStates.TryGetValue(a.Id, out var prevState);
            if (a.State == AgentSessionState.Waiting && prevState != AgentSessionState.Waiting)
            {
                EmitPeekAndSync(new PeekEvent($"agent.wait.{a.Id}.{now.ToUnixTimeSeconds()}", "agents", "Claude needs input", a.Title, PeekPriority.Critical), now);
            }
            else if (a.State == AgentSessionState.Done && prevState == AgentSessionState.Running)
            {
                var dur = a.RunningSince is { } rs ? now - rs : TimeSpan.Zero;
                if (dur >= AgentStateMachine.DonePeekThreshold)
                {
                    EmitPeekAndSync(new PeekEvent($"agent.done.{a.Id}.{now.ToUnixTimeSeconds()}", "agents", "Task done", a.Title), now);
                }
            }
            _prevAgentStates[a.Id] = a.State;
        }

        if (_prevAgentStates.Count > curr.Count)
        {
            var activeIds = curr.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var stale in _prevAgentStates.Keys.Where(id => !activeIds.Contains(id)).ToList())
            {
                _prevAgentStates.Remove(stale);
            }
        }
    }

    private void CheckBuildPeeks(IReadOnlyList<GitHubBuild> builds, DateTimeOffset now)
    {
        foreach (var b in builds)
        {
            if (_prevBuildStates.TryGetValue(b.Id, out var prev) && prev != b.State)
            {
                if (b.State == GitHubBuildState.Failed)
                {
                    EmitPeekAndSync(new PeekEvent($"ci.fail.{b.Id}", "actions", "CI failed", $"{b.RepoName} · {b.Branch}", PeekPriority.Critical, ActionUrl: b.Url), now);
                }
                else if (b.State == GitHubBuildState.Passed && b.IsMine && (now - b.StartedAt) >= TimeSpan.FromSeconds(60))
                {
                    EmitPeekAndSync(new PeekEvent($"ci.pass.{b.Id}", "actions", "CI passed", $"{b.RepoName} · {b.Branch}", ActionUrl: b.Url), now);
                }
            }
            _prevBuildStates[b.Id] = b.State;
        }
    }

    private void CheckMeetingPeeks(MeetingEvent? meeting, DateTimeOffset now)
    {
        if (meeting is null || string.IsNullOrWhiteSpace(meeting.JoinUrl)) return;
        var rem = meeting.StartDate - now;
        if (rem <= TimeSpan.FromMinutes(5) && rem > TimeSpan.Zero && _firedMeetingPeeks.TryAdd(meeting.Id, now))
        {
            EmitPeekAndSync(new PeekEvent(
                $"meeting.{meeting.Id}", "meetings", meeting.Title,
                $"Starts in {Math.Max(1, (int)Math.Ceiling(rem.TotalMinutes))}m",
                Duration: TimeSpan.FromSeconds(8),
                ActionTitle: "Join",
                ActionUrl: meeting.JoinUrl), now);
        }
    }

    private void EmitPeekAndSync(PeekEvent ev, DateTimeOffset now)
    {
        _peeks.Enqueue(ev, now);
        Sync.EventLog.Append(ev.Id, ev.ModuleId, ev.Title, ev.Message, ev.Priority == PeekPriority.Critical ? "critical" : "normal", now);
    }

    private Task<SyncSnapshot> BuildSyncSnapshotAsync()
    {
        IslandViewSnapshot snap;
        lock (_lock) snap = Current;
        var now = DateTimeOffset.UtcNow;

        var readings = new List<SyncUsageReading>();
        foreach (var u in snap.Usage)
        {
            var (kind, group) = u.Window switch
            {
                "Week" => ("weekly", (string?)null),
                null or "" or "5-hour" => ("session5h", (string?)null),
                var custom => ("modelGroup", custom),
            };
            readings.Add(new SyncUsageReading
            {
                AccountId = u.Provider.ToLowerInvariant().Replace(' ', '-'),
                AccountName = u.Provider,
                CapturedAt = snap.UsageUpdatedAt ?? now,
                Fraction = u.IsTokenCount ? Math.Min(1.0, (u.Tokens ?? 0) / 100_000.0) : Math.Clamp(u.Fraction, 0, 1),
                Group = group,
                IsEstimated = u.IsBetaSource || u.IsTokenCount,
                Kind = kind,
                Provider = u.Kind switch
                {
                    UsageProvider.Claude => "claude",
                    UsageProvider.Codex => "codex",
                    _ => "antigravity",
                },
                ResetsAt = u.ResetsIn is { } r ? now + r : null,
            });
        }

        var agents = snap.Agents.Select(a => new SyncAgentStatus
        {
            Id = a.Id,
            Title = a.Title,
            ProjectName = Path.GetFileName(a.Cwd),
            State = a.State switch
            {
                AgentSessionState.Waiting => "waiting",
                AgentSessionState.Done => "done",
                _ => "running",
            },
            UpdatedAt = a.UpdatedAt,
        }).ToList();

        return Task.FromResult(new SyncSnapshot
        {
            GeneratedAt = now,
            Readings = readings,
            Agents = agents,
            Mac = BuildSyncMacStatus(snap, now),
        });
    }

    private SyncMacStatus BuildSyncMacStatus(IslandViewSnapshot snap, DateTimeOffset now)
    {
        var (vol, muted) = AudioEndpointService.ReadSpeaker();
        string? artworkB64 = null;
        if (snap.NowPlaying?.ArtworkBytes is { Length: > 0 } b)
        {
            lock (_lock)
            {
                if (!ReferenceEquals(b, _cachedSyncArtBytes))
                {
                    _cachedSyncArtBytes = b;
                    _cachedSyncArtBase64 = Convert.ToBase64String(b);
                }
                artworkB64 = _cachedSyncArtBase64;
            }
        }
        SyncNowPlaying? np = snap.NowPlaying is { } p
            ? new SyncNowPlaying
            {
                Title = p.Title,
                Artist = string.IsNullOrWhiteSpace(p.Artist) ? null : p.Artist,
                Album = p.Album,
                AppName = p.AppName,
                ArtworkBase64 = artworkB64,
                DurationSeconds = p.DurationSeconds,
                ElapsedSeconds = p.CurrentElapsed(now),
                IsPlaying = p.IsPlaying,
                Timestamp = p.Timestamp ?? now,
            }
            : null;

        var timerStatus = snap.Timer.Running ? "running" : (snap.Timer.IsPaused ? "paused" : "idle");
        var timerMode = snap.Timer.Mode == PomodoroMode.Pomodoro
            ? snap.Timer.Phase switch
            {
                PomodoroPhase.ShortBreak => "shortBreak",
                PomodoroPhase.LongBreak => "longBreak",
                _ => "focus",
            }
            : "countdown";

        return new SyncMacStatus
        {
            Volume = vol,
            IsMuted = muted,
            HasDndShortcut = true,
            IsDndActive = NativeWin32.IsDoNotDisturbActive(),
            NowPlaying = np,
            Timer = new SyncTimerStatus
            {
                Mode = timerMode,
                CycleCount = snap.Timer.CompletedCycles,
                Status = timerStatus,
                RemainingSeconds = snap.Timer.Remaining.TotalSeconds,
                TotalSeconds = snap.Timer.Duration.TotalSeconds,
                TargetDate = snap.Timer.Running ? now + snap.Timer.Remaining : null,
            },
        };
    }

    private Task HandleIncomingBeamAsync(SyncBeamPayload payload, string sourceLabel = "Linked Device", bool fromPeerLoop = false)
    {
        if (!fromPeerLoop)
        {
            Sync.Peers.MarkInboundBeamSeen(payload.Id);
        }
        var now = DateTimeOffset.Now;
        if (payload.Kind == "file" && !string.IsNullOrWhiteSpace(payload.FileBase64))
        {
            try
            {
                var bytes = Convert.FromBase64String(payload.FileBase64);
                var docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Ufuq", "Beamed");
                Directory.CreateDirectory(docs);
                var safeName = string.Join("_", payload.Title.Split(Path.GetInvalidFileNameChars()));
                if (string.IsNullOrWhiteSpace(safeName)) safeName = $"beamed-{payload.Id}";
                var path = UniqueDestinationPath(docs, safeName);
                File.WriteAllBytes(path, bytes);
                AddTrayPaths([path]);
                lock (_lock) _peeks.Enqueue(new PeekEvent($"beam.in.{payload.Id}", "beam", $"Beamed from {sourceLabel}", Path.GetFileName(path)), now);
            }
            catch { }
        }
        else if (!string.IsNullOrWhiteSpace(payload.Text))
        {
            _lastRemoteClipboardText = payload.Text;
            NativeWin32.TryWriteClipboardText(payload.Text);
            RecordClipboard(payload.Text, fromRemote: true);
            if (payload.Kind == "link" && Uri.TryCreate(payload.Text, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
            {
                TrayHookHelpers.OpenPath(u.ToString());
            }
            lock (_lock) _peeks.Enqueue(new PeekEvent($"beam.in.{payload.Id}", "beam", $"Beamed from {sourceLabel}", payload.Title), now);
        }
        StateChanged?.Invoke();
        return Task.CompletedTask;
    }

    private static string UniqueDestinationPath(string dir, string filename)
    {
        var candidate = Path.Combine(dir, filename);
        if (!File.Exists(candidate)) return candidate;
        var stem = Path.GetFileNameWithoutExtension(filename);
        var ext = Path.GetExtension(filename);
        for (var i = 2; i <= 999; i++)
        {
            candidate = Path.Combine(dir, $"{stem} {i}{ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{Guid.NewGuid():N}-{filename}");
    }

    private async Task<SyncCommandAck> HandleRemoteCommandAsync(SyncCommand cmd)
    {
        var now = DateTimeOffset.UtcNow;
        var ok = true;
        string? msg = null;

        switch (cmd.Kind)
        {
            case "setVolume" when cmd.Value is double v:
                ok = AudioEndpointService.SetSpeakerVolume(v);
                msg = ok ? "Volume updated" : "Audio device unavailable";
                break;
            case "toggleMute":
                ok = AudioEndpointService.ToggleSpeakerMute();
                msg = ok ? "Mute toggled" : "Audio device unavailable";
                break;
            case "mediaPlayPause":
                await ToggleMediaPlayPauseAsync();
                msg = "Playback toggled";
                break;
            case "mediaNext":
                await NextMediaAsync();
                msg = "Skipped next";
                break;
            case "mediaPrevious":
                await PrevMediaAsync();
                msg = "Skipped previous";
                break;
            case "mediaSeek" when cmd.Value is double sec:
                await SeekMediaAsync(sec);
                msg = "Seeked";
                break;
            case "timerToggle":
                ToggleTimer();
                msg = "Timer toggled";
                break;
            case "timerReset":
                ResetTimer();
                msg = "Timer reset";
                break;
            case "timerStartFocus":
                StartPomodoroFocus();
                msg = "Focus session started";
                break;
            case "timerSkip":
                SkipPomodoroPhase();
                msg = "Skipped phase";
                break;
            case "timerStop":
                StopTimer();
                msg = "Timer stopped";
                break;
            case "lockScreen":
                ok = NativeWin32.LockWorkStation();
                msg = ok ? "Locked PC" : "Lock failed";
                break;
            case "sleepDisplay":
                NativeWin32.SleepDisplay();
                msg = "Display sleeping";
                break;
            case "toggleDnd":
                var dndOn = NativeWin32.ToggleDoNotDisturb();
                msg = dndOn ? "Do Not Disturb on" : "Do Not Disturb off";
                break;
            default:
                ok = false;
                msg = $"Unsupported on Windows: {cmd.Kind}";
                break;
        }

        IslandViewSnapshot snap;
        lock (_lock) snap = Current;
        return new SyncCommandAck
        {
            GeneratedAt = now,
            Ok = ok,
            Message = msg,
            Mac = BuildSyncMacStatus(snap, now),
        };
    }

    private void AdvanceTimer(DateTimeOffset now)
    {
        var done = _pomodoro.Tick(_settings.Pomodoro, now);
        if (done is null) return;

        FeedbackEngine.Play(FeedbackKind.Chime, _settings.FeedbackSoundsEnabled);
        if (done.Mode == PomodoroMode.Pomodoro)
        {
            var title = done.CompletedPhase == PomodoroPhase.Focus
                ? $"Focus #{done.CompletedCycles} complete"
                : "Break over";
            var nextDesc = done.NextPhase switch
            {
                PomodoroPhase.LongBreak => $"Take a {(int)done.NextDuration.TotalMinutes}m long break",
                PomodoroPhase.ShortBreak => $"Take a {(int)done.NextDuration.TotalMinutes}m break",
                _ => $"Ready for Focus #{done.CompletedCycles + 1}",
            };
            EmitPeekAndSync(new PeekEvent(
                $"timer.done.{now.ToUnixTimeSeconds()}",
                "timer",
                title,
                nextDesc,
                PeekPriority.Critical), now);
        }
        else
        {
            EmitPeekAndSync(new PeekEvent(
                $"timer.done.{now.ToUnixTimeSeconds()}",
                "timer",
                "Timer finished",
                $"{(int)done.CompletedDuration.TotalMinutes} min session complete",
                PeekPriority.Critical), now);
        }
    }

    private void CheckPrayerPeeks(DateTimeOffset now)
    {
        var snap = PrayerSnapshots.At(now, _settings.Location, _settings.Calculation, _prayerCalc);
        if (snap is null) return;
        var rem = snap.Next.Remaining(now);
        var zone = _settings.Location.TimeZone;
        var lead = TimeSpan.FromMinutes(Math.Clamp(_settings.PrayerPreAdhanMinutes, 0, 60));
        if (lead > TimeSpan.Zero && rem > TimeSpan.Zero && rem <= lead)
        {
            var preId = $"prayer.pre.{snap.Next.Prayer.Key()}.{snap.Date}";
            if (_firedPrayerPeeks.TryAdd(preId, now))
            {
                EmitPeekAndSync(new PeekEvent(
                    preId, "prayer", snap.Next.DisplayName,
                    $"in {PrayerFormat.Spoken(rem)}, at {PrayerFormat.Clock(snap.Next.Time, zone)}"), now);
            }
        }
        else if (rem == TimeSpan.Zero && (now - snap.Next.Time) <= TimeSpan.FromSeconds(60))
        {
            var adhanId = $"prayer.adhan.{snap.Next.Prayer.Key()}.{snap.Date}";
            if (_firedPrayerPeeks.TryAdd(adhanId, now))
            {
                EmitPeekAndSync(new PeekEvent(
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
            EmitPeekAndSync(new PeekEvent($"ai.{label}.{alert}.{now.ToUnixTimeSeconds()}", "ai", title, msg, prio), now);
        }
    }

    private IslandViewSnapshot BuildSnapshot(DateTimeOffset now)
    {
        _peeks.Tick(now);
        _machine.SetPeek(_peeks.Current);

        if (_activeHud is not null && now >= _hudUntil) _activeHud = null;
        _machine.SetHud(_activeHud);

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
            var leadMin = Math.Clamp(_settings.PrayerPreAdhanMinutes, 0, 60);
            var wingLead = TimeSpan.FromMinutes(leadMin > 0 ? leadMin : 10);
            var text = rem < wingLead
                ? $"{prayer.Next.DisplayName} {PrayerFormat.Countdown(rem)}"
                : $"{prayer.Next.DisplayName} {PrayerFormat.Clock(prayer.Next.Time, zone)}";
            activities.Add(new LiveActivity(
                "prayer", "prayer", ActivitySource.Prayer, text,
                $"{prayer.Next.DisplayName} in {PrayerFormat.Spoken(rem)}",
                Deadline: prayer.Next.Time,
                IsAlert: leadMin > 0 && rem <= wingLead));
        }

        var aiActivity = BuildAiActivity(_usage);
        if (aiActivity is not null) activities.Add(aiActivity);

        if (BuildAgentActivity(_agents, now) is { } agAct) activities.Add(agAct);
        if (BuildActionsActivity(_builds, now) is { } ghAct) activities.Add(ghAct);
        if (BuildMeetingActivity(_nextMeeting, now) is { } mtAct) activities.Add(mtAct);

        var timerSnap = _pomodoro.Snapshot;
        if (timerSnap.Running)
        {
            activities.Add(new LiveActivity(
                "timer", "timer", ActivitySource.Timer,
                timerSnap.ShortWingLabel,
                $"{timerSnap.PhaseLabel} {(int)timerSnap.Remaining.TotalMinutes} minutes remaining"));
        }

        if (_settings.DownloadsMonitorEnabled && !string.IsNullOrWhiteSpace(_activeDownloadName))
        {
            var shortDl = _activeDownloadName.Length > 14 ? _activeDownloadName[..13] + "…" : _activeDownloadName;
            activities.Add(new LiveActivity("downloads", "downloads", ActivitySource.Downloads, $"↓ {shortDl}", $"Downloading {_activeDownloadName}"));
        }

        if (_settings.BluetoothMonitorEnabled && _bluetoothAudio is { } bt)
        {
            activities.Add(new LiveActivity("bluetooth", "audio", ActivitySource.AudioAccessory, bt.WingText, $"Connected to {bt.Name}"));
        }

        if (_nowPlaying is { IsPlaying: true } np)
        {
            activities.Add(new LiveActivity("nowPlaying", "nowPlaying", ActivitySource.NowPlaying, np.WingText, $"Playing {np.WingText}"));
        }

        var wings = _arbiter.Layout(activities, now);

        var showAgents = _agents.Count > 0;
        var showActions = _builds.Count > 0;
        var showMeetings = _nextMeeting is not null || _mediaDevices.IsMicInUse || _mediaDevices.IsCameraInUse;
        var showTranscribe = _speech.IsRecording || !string.IsNullOrWhiteSpace(_speech.Transcript);

        var items = new List<(BentoWidgetId, BentoWidgetSpan)>();
        var prefs = _settings.Widgets;
        foreach (var id in prefs.Order)
        {
            if (!_editMode && prefs.Hidden.Contains(id)) continue;
            if (!_editMode && id == BentoWidgetId.Battery && !_battery.Present) continue;
            if (!_editMode && id == BentoWidgetId.Agents && !showAgents) continue;
            if (!_editMode && id == BentoWidgetId.Actions && !showActions) continue;
            if (!_editMode && id == BentoWidgetId.Meetings && !showMeetings) continue;
            if (!_editMode && id == BentoWidgetId.Transcribe && !showTranscribe) continue;
            items.Add((id, prefs.SpanOf(id)));
        }
        if (items.Count == 0)
        {
            items.Add((BentoWidgetId.Prayer, new BentoWidgetSpan(2, 2)));
            items.Add((BentoWidgetId.Ai, new BentoWidgetSpan(2, 2)));
        }
        var plan = BentoGridPlanner.Pack(items);
        var trayShown = _trayDoc.Items.Count > 0 || _trayRevealed;

        return new IslandViewSnapshot
        {
            Mode = _machine.Kind,
            ExpandOrigin = _machine.Origin,
            Wings = wings,
            Peek = _peeks.Current,
            Hud = _activeHud,
            Prayer = prayer,
            PrayerProgress = progress,
            Hijri = hijri,
            Usage = _usage,
            UsageUpdatedAt = _usageUpdatedAt,
            Agents = _agents,
            Builds = _builds,
            NextMeeting = _nextMeeting,
            MediaDevices = _mediaDevices,
            TranscribeRecording = _speech.IsRecording,
            Transcript = _speech.Transcript,
            TranscribeStatus = _speech.StatusMessage,
            Timer = timerSnap,
            NowPlaying = _nowPlaying,
            CpuPercent = _cpu,
            RamPercent = _ram,
            CpuHistory = _cpuHistory.ToList(),
            NetRxBytesPerSec = _netRxPerSec,
            NetTxBytesPerSec = _netTxPerSec,
            StayAwake = _stayAwake,
            Battery = _battery,
            ActiveDownloadName = _activeDownloadName,
            BluetoothAudio = _bluetoothAudio,
            ClipboardItems = _clipboard.Items.ToList(),
            TrayItems = _trayDoc.Items.ToList(),
            PinnedFolders = _trayDoc.PinnedFolders.ToList(),
            IsTrayRowShown = trayShown,
            BentoPlan = plan,
            Settings = _settings,
            IsEditMode = _editMode,
            IsPhoneSyncRunning = Sync.IsRunning,
            IsFloatingPlayerOpen = _floatingPlayerOpen,
            LinkedPeers = Sync.Peers.Peers.Select(p => new LinkedPeerView(
                p.Id,
                p.DisplayName,
                p.Status == PeerLinkStatus.Live,
                SyncPeerManager.MapUsageSamples(p.Snapshot, now),
                SyncPeerManager.MapAgentSessions(p.Snapshot))).ToList(),
        };
    }

    private static LiveActivity? BuildAgentActivity(IReadOnlyList<AgentSession> agents, DateTimeOffset now)
    {
        var waiting = agents.Where(a => a.State == AgentSessionState.Waiting).ToList();
        if (waiting.Count > 0)
        {
            var text = waiting.Count == 1 ? $"{waiting[0].Title} · Needs input" : $"{waiting.Count} need input";
            return new LiveActivity("agents", "agents", ActivitySource.Agent, text, text, IsAlert: true);
        }
        var running = agents.Where(a => a.State == AgentSessionState.Running).ToList();
        if (running.Count > 0)
        {
            var text = running.Count == 1 ? running[0].Title : $"{running.Count} agents running";
            return new LiveActivity("agents", "agents", ActivitySource.Agent, text, text);
        }
        var done = agents.FirstOrDefault(a => a.State == AgentSessionState.Done && (now - (a.FinishedAt ?? a.UpdatedAt)) <= AgentStateMachine.DoneWingWindow);
        return done is not null ? new LiveActivity("agents", "agents", ActivitySource.Agent, $"{done.Title} · Done", "Agent task done") : null;
    }

    private static LiveActivity? BuildActionsActivity(IReadOnlyList<GitHubBuild> builds, DateTimeOffset now)
    {
        var running = builds.FirstOrDefault(b => b.State == GitHubBuildState.Running);
        if (running is not null) return new LiveActivity("actions", "actions", ActivitySource.Other, $"{running.RepoName} · CI", "CI running");
        var failed = builds.FirstOrDefault(b => b.State == GitHubBuildState.Failed && (now - b.UpdatedAt) <= TimeSpan.FromMinutes(10));
        if (failed is not null) return new LiveActivity("actions", "actions", ActivitySource.Other, $"{failed.RepoName} · Failed", "CI failed", IsAlert: true);
        var passed = builds.FirstOrDefault(b => b.State == GitHubBuildState.Passed && b.IsMine && (now - b.UpdatedAt) <= TimeSpan.FromMinutes(5));
        return passed is not null ? new LiveActivity("actions", "actions", ActivitySource.Other, $"{passed.RepoName} · Passed", "CI passed") : null;
    }

    private static LiveActivity? BuildMeetingActivity(MeetingEvent? m, DateTimeOffset now)
    {
        if (m is null) return null;
        if (m.StartDate <= now && m.EndDate > now)
        {
            var prov = m.Provider?.DisplayName() ?? "Meeting";
            return new LiveActivity("meetings", "meetings", ActivitySource.Other, $"In {prov}", $"In {m.Title}");
        }
        var rem = m.StartDate - now;
        if (rem <= TimeSpan.FromMinutes(15) && rem > TimeSpan.Zero)
        {
            var mins = Math.Max(1, (int)Math.Ceiling(rem.TotalMinutes));
            var alert = rem <= TimeSpan.FromMinutes(5) && !string.IsNullOrWhiteSpace(m.JoinUrl);
            var text = alert ? $"Join · {mins}m" : $"{m.Title} · {mins}m";
            return new LiveActivity("meetings", "meetings", ActivitySource.Other, text, text, IsAlert: alert);
        }
        return null;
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

    private async Task<List<AiUsageSample>> LoadUsageAsync(DesktopSettings settings, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<AiUsageSample>? liveClaude = null;
        if (settings.ClaudeLiveLimitsEnabled && !_claudeAuthExpired)
        {
            if (_cachedClaudeLive is not null && (now - _lastClaudeLiveFetch) < TimeSpan.FromMinutes(2))
            {
                liveClaude = _cachedClaudeLive;
            }
            else
            {
                _lastClaudeLiveFetch = now;
                var (fetched, expired) = await ClaudeLiveLimits.FetchLiveAsync(now, ct: ct);
                if (expired)
                {
                    _claudeAuthExpired = true;
                    _cachedClaudeLive = null;
                    ClaudeLiveStatus = "Session expired — click Import in Settings";
                }
                else if (fetched is { Count: > 0 })
                {
                    _cachedClaudeLive = fetched;
                    liveClaude = fetched;
                    ClaudeLiveStatus = "Live % active";
                }
            }
        }
        else if (!settings.ClaudeLiveLimitsEnabled)
        {
            _cachedClaudeLive = null;
            ClaudeLiveStatus = null;
        }

        return await Task.Run(() => LoadUsage(settings, now, liveClaude), ct);
    }

    private static List<AiUsageSample> LoadUsage(DesktopSettings settings, DateTimeOffset now, IReadOnlyList<AiUsageSample>? liveClaude = null)
    {
        var outList = new List<AiUsageSample>();
        if (liveClaude is { Count: > 0 })
        {
            outList.AddRange(liveClaude);
        }
        else
        {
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
        if (!NativeWin32.GetSystemPowerStatus(out var st)) return new BatteryInfo(false, 100, false, "AC");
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
        DesktopSettings? pending;
        lock (_lock)
        {
            _saveDebounceCts?.Cancel();
            _saveDebounceCts?.Dispose();
            _saveDebounceCts = null;
            pending = _pendingSaveSettings;
            _pendingSaveSettings = null;
        }
        if (pending is not null) _settingsStore.Save(pending);
        Sync.Dispose();
        _hudMonitor.Dispose();
        _downloads.Dispose();
        _dragMonitor.Dispose();
        _speech.Dispose();
        _meetings.Dispose();
        _ghPoller.Dispose();
        if (_autoDnd.IsManagedActive) NativeWin32.SetDoNotDisturb(false);
        if (_stayAwake) NativeWin32.SetStayAwake(false);
    }
}
