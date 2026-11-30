using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.App.UI;
using Ufuq.Core.Agents;
using Ufuq.Core.Settings;

namespace Ufuq.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--hook")
        {
            try
            {
                var stdin = Console.In.ReadToEnd();
                AgentStateStore.Default().ProcessHookJson(stdin, DateTimeOffset.Now);
            }
            catch { }
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
    }
}

public partial class App : Application
{
    private IslandController? _controller;
    private UpdateService? _updater;
    private GlobalHotkey? _hotkey;
    private NotchWindow? _notchWindow;
    private SettingsWindow? _settingsWindow;
    private UpdateWindow? _updateWindow;
    private PairingWindow? _pairingWindow;
    private OnboardingWindow? _onboardingWindow;
    private FloatingNowPlayingWindow? _floatingPlayer;
    private FloatingTrayWindow? _floatingTray;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var store = SettingsStore.Default();
        _controller = new IslandController(store);
        _updater = new UpdateService();

        _controller.OpenSettingsRequested += OpenSettings;
        _controller.OpenPairingRequested += OpenPairing;
        _controller.ToggleFloatingPlayerRequested += ToggleFloatingPlayer;
        _controller.ShakeTrayRequested += (x, y) =>
            _notchWindow?.DispatcherQueue.TryEnqueue(() => OpenFloatingTray(x, y));

        _notchWindow = new NotchWindow(_controller, OpenUpdatesManual, OpenOnboarding, QuitApp);
        _notchWindow.Activate();

        _hotkey = new GlobalHotkey(() =>
            _notchWindow.DispatcherQueue.TryEnqueue(() => _controller.ToggleWithHotkey()));
        _hotkey.Start();

        _controller.StartLoop();

        if (!_controller.Settings.HasCompletedOnboarding)
        {
            OpenOnboarding();
        }

        if (_controller.Settings.AutoCheckUpdates && _updater.Enabled)
        {
            _ = AutoCheckUpdatesAsync();
        }
    }

    private async Task AutoCheckUpdatesAsync()
    {
        if (_controller is null || _updater is null) return;
        var last = _controller.Settings.LastUpdateCheckUnixMs;
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (last > 0 && (nowMs - last) < TimeSpan.FromDays(1).TotalMilliseconds) return;
        await _updater.CheckAsync(_controller.Settings.BetaUpdates);
        _controller.UpdateSettings(_controller.Settings with { LastUpdateCheckUnixMs = nowMs });
        if (_updater.State is UpdateUiState.Available)
        {
            _notchWindow?.DispatcherQueue.TryEnqueue(OpenUpdatesWindowOnly);
        }
    }

    private void OpenSettings()
    {
        if (_controller is null) return;
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_controller, OpenUpdatesManual, OpenOnboarding);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        _settingsWindow.Activate();
    }

    private void OpenPairing()
    {
        if (_controller is null) return;
        if (_pairingWindow is null)
        {
            _pairingWindow = new PairingWindow(_controller, _controller.Sync);
            _pairingWindow.Closed += (_, _) => _pairingWindow = null;
        }
        _pairingWindow.Activate();
    }

    private void OpenOnboarding()
    {
        if (_controller is null) return;
        if (_onboardingWindow is null)
        {
            _onboardingWindow = new OnboardingWindow(_controller);
            _onboardingWindow.Closed += (_, _) => _onboardingWindow = null;
        }
        _onboardingWindow.Activate();
    }

    private void ToggleFloatingPlayer()
    {
        if (_controller is null) return;
        if (_floatingPlayer is not null)
        {
            _floatingPlayer.Close();
            _floatingPlayer = null;
            return;
        }
        _floatingPlayer = new FloatingNowPlayingWindow(_controller);
        _floatingPlayer.Closed += (_, _) => _floatingPlayer = null;
        _floatingPlayer.Activate();
    }

    private void OpenFloatingTray(int x, int y)
    {
        if (_controller is null) return;
        if (_floatingTray is not null)
        {
            _floatingTray.Activate();
            return;
        }
        _floatingTray = new FloatingTrayWindow(_controller, x, y);
        _floatingTray.Closed += (_, _) => _floatingTray = null;
        _floatingTray.Activate();
    }

    private void OpenUpdatesManual()
    {
        OpenUpdatesWindowOnly();
        if (_updater is not null && _controller is not null)
        {
            _ = _updater.CheckAsync(_controller.Settings.BetaUpdates);
        }
    }

    private void OpenUpdatesWindowOnly()
    {
        if (_updater is null || _controller is null) return;
        if (_updateWindow is null)
        {
            _updateWindow = new UpdateWindow(_updater, () => _controller.Settings.BetaUpdates, QuitApp);
            _updateWindow.Closed += (_, _) => _updateWindow = null;
        }
        _updateWindow.Activate();
    }

    private void QuitApp()
    {
        _hotkey?.Dispose();
        _controller?.Dispose();
        _floatingPlayer?.Close();
        _floatingTray?.Close();
        _pairingWindow?.Close();
        _onboardingWindow?.Close();
        _settingsWindow?.Close();
        _updateWindow?.Close();
        _notchWindow?.Close();
        Exit();
    }
}
