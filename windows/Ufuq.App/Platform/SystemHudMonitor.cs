using System.Runtime.InteropServices;
using Ufuq.Core.HUD;
using Ufuq.Core.Notch;
using Ufuq.Core.Tray;

namespace Ufuq.App.Platform;

internal sealed class SystemHudMonitor : IDisposable
{
    private readonly HudStateTracker _tracker = new();
    private readonly object _trackerLock = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private volatile bool _enabled = true;
    private volatile bool _brightnessEnabled = true;
    private volatile bool _brightnessSupported;
    private volatile bool _callbackRegistered;
    private volatile bool _disposed;

    public event Action<HudReading>? HudTriggered;

    public void Start(bool enabled = true, bool brightnessEnabled = true)
    {
        _enabled = enabled;
        _brightnessEnabled = brightnessEnabled;
        var task = Task.Run(() => LoopAsync(_cts.Token));
        task.ContinueWith(_ =>
        {
            try { _cts.Dispose(); } catch { }
            try { _wakeSignal.Dispose(); } catch { }
        }, TaskScheduler.Default);
    }

    public void SetEnabled(bool enabled, bool brightnessEnabled)
    {
        if (_disposed) return;
        var changed = _enabled != enabled || _brightnessEnabled != brightnessEnabled;
        if (!changed) return;
        var wasEnabled = _enabled;
        _enabled = enabled;
        _brightnessEnabled = brightnessEnabled;
        if (!enabled)
        {
            _callbackRegistered = false;
            _ = Task.Run(() => AudioEndpointService.SetSpeakerVolumeCallback(null));
        }
        else if (!wasEnabled)
        {
            _ = Task.Run(SeedAndSubscribe);
        }
        try { _wakeSignal.Release(); } catch { }
    }

    public void SetEnabled(bool enabled) => SetEnabled(enabled, _brightnessEnabled);

    private void SeedAndSubscribe()
    {
        if (_disposed || !_enabled) return;
        try
        {
            var (vol, muted) = AudioEndpointService.ReadSpeaker();
            if (vol is double v && muted is bool m)
            {
                lock (_trackerLock)
                {
                    _tracker.Process(new HudSample(HudKind.Volume, v, m, DateTimeOffset.UtcNow));
                }
            }
            _callbackRegistered = AudioEndpointService.SetSpeakerVolumeCallback(OnVolumeChanged);

            var bright = BrightnessService.ReadBrightness();
            if (bright is double b)
            {
                _brightnessSupported = true;
                lock (_trackerLock)
                {
                    _tracker.Process(new HudSample(HudKind.Brightness, b, false, DateTimeOffset.UtcNow));
                }
            }
            else
            {
                _brightnessSupported = false;
            }
        }
        catch
        {
            _callbackRegistered = false;
        }
    }

    private void OnVolumeChanged(double volume, bool muted)
    {
        if (_disposed || !_enabled) return;
        HudReading? reading;
        lock (_trackerLock)
        {
            reading = _tracker.Process(new HudSample(HudKind.Volume, volume, muted, DateTimeOffset.UtcNow));
        }
        if (reading is not null)
        {
            HudTriggered?.Invoke(reading);
        }
    }

    private void PollBrightnessOnce()
    {
        if (_disposed || !_enabled || !_brightnessEnabled || !_brightnessSupported) return;
        var bright = BrightnessService.ReadBrightness();
        if (bright is not double b)
        {
            _brightnessSupported = false;
            return;
        }
        HudReading? reading;
        lock (_trackerLock)
        {
            reading = _tracker.Process(new HudSample(HudKind.Brightness, b, false, DateTimeOffset.UtcNow));
        }
        if (reading is not null)
        {
            HudTriggered?.Invoke(reading);
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        if (_enabled)
        {
            SeedAndSubscribe();
        }
        var loops = 0;
        while (!ct.IsCancellationRequested && !_disposed)
        {
            try
            {
                if (!_enabled)
                {
                    await _wakeSignal.WaitAsync(ct);
                    continue;
                }

                PollBrightnessOnce();

                if (_callbackRegistered)
                {
                    // Rebind speaker endpoint every ~2s if audio device changed.
                    if (loops % 6 == 0)
                    {
                        _callbackRegistered = AudioEndpointService.EnsureSpeakerBound();
                    }
                    loops++;
                    var waitMs = (_brightnessEnabled && _brightnessSupported) ? 350 : 2000;
                    await _wakeSignal.WaitAsync(waitMs, ct);
                    continue;
                }

                var (vol, muted) = AudioEndpointService.ReadSpeaker();
                if (vol is double v && muted is bool m)
                {
                    OnVolumeChanged(v, m);
                }
                loops++;
                await _wakeSignal.WaitAsync(250, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch
            {
                try { await Task.Delay(500, ct); }
                catch { break; }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _enabled = false;
        AudioEndpointService.ReleaseAll();
        try { _cts.Cancel(); } catch { }
    }
}

internal sealed class TrayDragMonitor : IDisposable
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    private const int VK_LBUTTON = 0x01;
    private readonly ShakeDetector _shake = new();
    private readonly CancellationTokenSource _cts = new();
    private bool _wasDown;
    private bool _isFileDragCandidate;

    public event Action<int, int>? ShakeDetected;

    public void Start()
    {
        var task = Task.Run(() => PollAsync(_cts.Token));
        task.ContinueWith(_ => _cts.Dispose(), TaskScheduler.Default);
    }

    private static bool IsExplorerOrDesktopForeground()
    {
        try
        {
            var fg = NativeWin32.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            var sb = new System.Text.StringBuilder(64);
            var len = GetClassNameW(fg, sb, sb.Capacity);
            if (len <= 0) return false;
            var cls = sb.ToString();
            return cls.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase)
                || cls.Equals("ExploreWClass", StringComparison.OrdinalIgnoreCase)
                || cls.Equals("Progman", StringComparison.OrdinalIgnoreCase)
                || cls.Equals("WorkerW", StringComparison.OrdinalIgnoreCase)
                || cls.Equals("Shell_TrayWnd", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private async Task PollAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var down = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
            if (down)
            {
                if (!_wasDown)
                {
                    _shake.Reset();
                    _isFileDragCandidate = IsExplorerOrDesktopForeground();
                }
                _wasDown = true;
                if (_isFileDragCandidate && NativeWin32.GetCursorPos(out var pt))
                {
                    if (_shake.Update(pt.X, DateTimeOffset.UtcNow))
                    {
                        ShakeDetected?.Invoke(pt.X, pt.Y);
                    }
                }
                try { await Task.Delay(25, ct); } catch { break; }
            }
            else
            {
                if (_wasDown)
                {
                    _wasDown = false;
                    _isFileDragCandidate = false;
                    _shake.Reset();
                }
                try { await Task.Delay(75, ct); } catch { break; }
            }
        }
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
    }
}
