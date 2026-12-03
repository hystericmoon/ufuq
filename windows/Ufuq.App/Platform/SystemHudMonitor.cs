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
    private volatile bool _callbackRegistered;

    public event Action<HudReading>? HudTriggered;

    public void Start(bool enabled = true)
    {
        _enabled = enabled;
        if (enabled)
        {
            SeedAndSubscribe();
        }
        var task = Task.Run(() => LoopAsync(_cts.Token));
        task.ContinueWith(_ =>
        {
            _cts.Dispose();
            _wakeSignal.Dispose();
        }, TaskScheduler.Default);
    }

    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        if (!enabled)
        {
            _callbackRegistered = false;
            AudioEndpointService.SetSpeakerVolumeCallback(null);
        }
        else
        {
            SeedAndSubscribe();
        }
        try { _wakeSignal.Release(); } catch { }
    }

    private void SeedAndSubscribe()
    {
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
        }
        catch
        {
            _callbackRegistered = false;
        }
    }

    private void OnVolumeChanged(double volume, bool muted)
    {
        if (!_enabled) return;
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

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_enabled)
                {
                    await _wakeSignal.WaitAsync(ct);
                    continue;
                }

                if (_callbackRegistered)
                {
                    // Keep endpoint bound if default audio device changes, without polling volume 4x/sec.
                    _callbackRegistered = AudioEndpointService.EnsureSpeakerBound();
                    await _wakeSignal.WaitAsync(2000, ct);
                    continue;
                }

                var (vol, muted) = AudioEndpointService.ReadSpeaker();
                if (vol is double v && muted is bool m)
                {
                    OnVolumeChanged(v, m);
                }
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
        _enabled = false;
        AudioEndpointService.SetSpeakerVolumeCallback(null);
        AudioEndpointService.ReleaseAll();
        try { _cts.Cancel(); } catch { }
    }
}

internal sealed class TrayDragMonitor : IDisposable
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private const int VK_LBUTTON = 0x01;
    private readonly ShakeDetector _shake = new();
    private readonly CancellationTokenSource _cts = new();
    private bool _wasDown;

    public event Action<int, int>? ShakeDetected;

    public void Start()
    {
        var task = Task.Run(() => PollAsync(_cts.Token));
        task.ContinueWith(_ => _cts.Dispose(), TaskScheduler.Default);
    }

    private async Task PollAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var down = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
            if (down)
            {
                if (!_wasDown) _shake.Reset();
                _wasDown = true;
                if (NativeWin32.GetCursorPos(out var pt))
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
