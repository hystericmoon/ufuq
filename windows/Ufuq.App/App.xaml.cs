using System.Text;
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

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) App.LogCrash("AppDomain.UnhandledException", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            App.LogCrash("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
    }
}

public partial class App : Application
{
    private IslandController? _controller;
    private UpdateService? _updater;
    private GlobalHotkey? _hotkey;
    private DispatcherQueue? _uiDispatcher;
    private NotchWindow? _notchWindow;
    private readonly List<NotchWindow> _secondaryNotches = [];
    private SettingsWindow? _settingsWindow;
    private UpdateWindow? _updateWindow;
    private PairingWindow? _pairingWindow;
    private OnboardingWindow? _onboardingWindow;
    private FloatingNowPlayingWindow? _floatingPlayer;
    private FloatingTrayWindow? _floatingTray;
    private TrayPopoverWindow? _trayPopover;
    private bool _exiting;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnAppUnhandledException;
    }

    internal static void LogCrash(string source, Exception ex)
    {
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var dir = string.IsNullOrWhiteSpace(appData)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "ufuq")
                : Path.Combine(appData, "Ufuq");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "crash.log");
            if (File.Exists(logPath) && new FileInfo(logPath).Length > 128 * 1024)
            {
                File.WriteAllText(logPath, string.Empty);
            }
            var entry = new StringBuilder()
                .Append('[')
                .Append(DateTimeOffset.Now.ToString("O"))
                .Append("] ")
                .AppendLine(source)
                .AppendLine(ex.ToString())
                .AppendLine("---")
                .ToString();
            File.AppendAllText(logPath, entry);
        }
        catch { }
    }

    private void OnAppUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogCrash("Application.UnhandledException", e.Exception);
        // Keep the background notch running on recoverable UI/layout exceptions instead of silent force-close.
        if (!_exiting)
        {
            e.Handled = true;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _uiDispatcher = DispatcherQueue.GetForCurrentThread();
        var store = SettingsStore.Default();
        _controller = new IslandController(store);
        _updater = new UpdateService();

        _controller.OpenSettingsRequested += OpenSettings;
        _controller.OpenPairingRequested += OpenPairing;
        _controller.ToggleFloatingPlayerRequested += ToggleFloatingPlayer;
        _controller.DisplaysPreferenceChanged += () =>
            _uiDispatcher?.TryEnqueue(() =>
            {
                if (!_exiting) ReconcileSecondaryNotches();
            });
        _controller.ShakeTrayRequested += (x, y) =>
            _uiDispatcher?.TryEnqueue(() =>
            {
                if (!_exiting) OpenFloatingTray(x, y);
            });

        _notchWindow = new NotchWindow(
            _controller,
            OpenUpdatesManual,
            OpenOnboarding,
            ToggleTrayPopover,
            QuitApp,
            targetMonitorHandle: IntPtr.Zero,
            isPrimary: true,
            onDisplayTopologyChanged: () =>
            {
                if (!_exiting) ReconcileSecondaryNotches();
            });
        _notchWindow.Activate();
        ReconcileSecondaryNotches();

        _hotkey = new GlobalHotkey(() =>
            _uiDispatcher?.TryEnqueue(() =>
            {
                if (!_exiting) _controller.ToggleWithHotkey();
            }));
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
        try
        {
            if (_controller is null || _updater is null) return;
            var last = _controller.Settings.LastUpdateCheckUnixMs;
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (last > 0 && (nowMs - last) < TimeSpan.FromDays(1).TotalMilliseconds) return;
            await _updater.CheckAsync(_controller.Settings.BetaUpdates);
            _controller.UpdateSettings(_controller.Settings with { LastUpdateCheckUnixMs = nowMs });
            if (_updater.State is UpdateUiState.Available)
            {
                _uiDispatcher?.TryEnqueue(() =>
                {
                    if (!_exiting) OpenUpdatesWindowOnly();
                });
            }
        }
        catch (Exception ex)
        {
            LogCrash("AutoCheckUpdatesAsync", ex);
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

    private void ToggleTrayPopover(int screenX, int screenY)
    {
        if (_controller is null || _exiting) return;
        if (_trayPopover is not null)
        {
            _trayPopover.Close();
            _trayPopover = null;
            return;
        }
        _trayPopover = new TrayPopoverWindow(_controller, screenX, screenY, OpenUpdatesManual, OpenOnboarding, QuitApp);
        _trayPopover.Closed += (_, _) => _trayPopover = null;
        _trayPopover.Activate();
    }

    private void ToggleFloatingPlayer()
    {
        if (_controller is null) return;
        if (_floatingPlayer is not null)
        {
            _floatingPlayer.Close();
            _floatingPlayer = null;
            _controller.SetFloatingPlayerOpen(false);
            return;
        }
        _floatingPlayer = new FloatingNowPlayingWindow(_controller);
        _floatingPlayer.Closed += (_, _) =>
        {
            _floatingPlayer = null;
            _controller?.SetFloatingPlayerOpen(false);
        };
        _controller.SetFloatingPlayerOpen(true);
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

    private void ReconcileSecondaryNotches()
    {
        if (_controller is null || _exiting) return;
        foreach (var sec in _secondaryNotches)
        {
            try { sec.Close(); } catch { }
        }
        _secondaryNotches.Clear();

        if (!_controller.Settings.ShowOnAllDisplays) return;
        var monitors = NativeWin32.EnumerateMonitors();
        foreach (var mon in monitors)
        {
            if (mon.IsPrimary) continue;
            try
            {
                var win = new NotchWindow(
                    _controller,
                    OpenUpdatesManual,
                    OpenOnboarding,
                    ToggleTrayPopover,
                    QuitApp,
                    targetMonitorHandle: mon.Handle,
                    isPrimary: false,
                    onDisplayTopologyChanged: null);
                _secondaryNotches.Add(win);
                win.Activate();
            }
            catch (Exception ex)
            {
                LogCrash("App.SpawnSecondaryNotch", ex);
            }
        }
    }

    private void QuitApp()
    {
        _exiting = true;
        _hotkey?.Dispose();
        _controller?.Dispose();
        _floatingPlayer?.Close();
        _floatingTray?.Close();
        _trayPopover?.Close();
        _pairingWindow?.Close();
        _onboardingWindow?.Close();
        _settingsWindow?.Close();
        _updateWindow?.Close();
        foreach (var sec in _secondaryNotches)
        {
            try { sec.Close(); } catch { }
        }
        _secondaryNotches.Clear();
        _notchWindow?.Close();
        Exit();
    }
}
