using Microsoft.UI.Xaml;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.App.UI;
using Ufuq.Core.Settings;

namespace Ufuq.App;

public partial class App : Application
{
    private IslandController? _controller;
    private UpdateService? _updater;
    private GlobalHotkey? _hotkey;
    private NotchWindow? _notchWindow;
    private SettingsWindow? _settingsWindow;
    private UpdateWindow? _updateWindow;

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

        _notchWindow = new NotchWindow(_controller, OpenUpdatesManual, QuitApp);
        _notchWindow.Activate();

        _hotkey = new GlobalHotkey(() =>
            _notchWindow.DispatcherQueue.TryEnqueue(() => _controller.ToggleWithHotkey()));
        _hotkey.Start();

        _controller.StartLoop();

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
            _settingsWindow = new SettingsWindow(_controller, OpenUpdatesManual);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        _settingsWindow.Activate();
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
        _settingsWindow?.Close();
        _updateWindow?.Close();
        _notchWindow?.Close();
        Exit();
    }
}
