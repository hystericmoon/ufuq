using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Ufuq.App.Platform;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class UpdateWindow : Window
{
    private readonly UpdateService _updater;
    private readonly Func<bool> _includeBeta;
    private readonly Action _exitApp;
    private readonly DispatcherQueue _dispatcher;
    private bool _closed;

    public UpdateWindow(UpdateService updater, Func<bool> includeBeta, Action exitApp)
    {
        _updater = updater;
        _includeBeta = includeBeta;
        _exitApp = exitApp;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        InitializeComponent();
        try { SystemBackdrop = new MicaBackdrop(); } catch { }
        WindowHelpers.SizeAndClampToWorkArea(this, 440, 260);
        VersionText.Text = $"Current version: {BuildInfo.Version}";

        _updater.StateChanged += OnStateChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _updater.StateChanged -= OnStateChanged;
        };
        Render(_updater.State);
    }

    private void OnStateChanged() => _dispatcher.TryEnqueue(() =>
    {
        if (!_closed) Render(_updater.State);
    });

    private void Render(UpdateUiState state)
    {
        DownloadProgress.Visibility = Visibility.Collapsed;
        PrimaryButton.IsEnabled = true;

        switch (state)
        {
            case UpdateUiState.Disabled:
                StatusText.Text = "Updates are off in development builds.";
                PrimaryButton.IsEnabled = false;
                break;
            case UpdateUiState.Idle:
                StatusText.Text = "Click below to check GitHub Releases for a newer version.";
                PrimaryButton.Content = "Check for updates";
                break;
            case UpdateUiState.Checking:
                StatusText.Text = "Checking GitHub Releases...";
                PrimaryButton.IsEnabled = false;
                break;
            case UpdateUiState.UpToDate(var v):
                StatusText.Text = $"You are on the latest version ({v}).";
                PrimaryButton.Content = "Check again";
                break;
            case UpdateUiState.Available(var upd):
                StatusText.Text = $"Ufuq {upd.Release.TagName} is available.";
                PrimaryButton.Content = "Download update";
                break;
            case UpdateUiState.Downloading(_, var p):
                StatusText.Text = $"Downloading installer ({(int)(p * 100)}%)...";
                DownloadProgress.Visibility = Visibility.Visible;
                DownloadProgress.Value = p * 100;
                PrimaryButton.IsEnabled = false;
                break;
            case UpdateUiState.Ready(var upd, _):
                StatusText.Text = $"Ufuq {upd.Release.TagName} is verified and ready to install.";
                PrimaryButton.Content = "Restart and install";
                break;
            case UpdateUiState.Failed(var msg):
                StatusText.Text = msg;
                PrimaryButton.Content = "Retry";
                break;
        }
    }

    private void OnPrimaryClicked(object sender, RoutedEventArgs e)
    {
        switch (_updater.State)
        {
            case UpdateUiState.Available:
                _ = _updater.DownloadAndVerifyAsync();
                break;
            case UpdateUiState.Ready:
                _updater.LaunchInstallerAndExit(_exitApp);
                break;
            default:
                _ = _updater.CheckAsync(_includeBeta());
                break;
        }
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();
}
