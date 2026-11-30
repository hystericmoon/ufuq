using System.Runtime.InteropServices;
using Ufuq.Core.HUD;
using Ufuq.Core.Notch;
using Ufuq.Core.Tray;

namespace Ufuq.App.Platform;

internal sealed class SystemHudMonitor : IDisposable
{
    private readonly HudStateTracker _tracker = new();
    private readonly CancellationTokenSource _cts = new();

    public event Action<HudReading>? HudTriggered;

    public void Start()
    {
        _ = Task.Run(() => LoopAsync(_cts.Token));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var (vol, muted) = AudioEndpointService.ReadSpeaker();
                if (vol is double v && muted is bool m)
                {
                    if (_tracker.Process(new HudSample(HudKind.Volume, v, m, DateTimeOffset.UtcNow)) is { } reading)
                    {
                        HudTriggered?.Invoke(reading);
                    }
                }
            }
            catch { }

            try { await Task.Delay(250, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    public void Dispose() => _cts.Cancel();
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
        _ = Task.Run(() => PollAsync(_cts.Token));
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

    public void Dispose() => _cts.Cancel();
}
