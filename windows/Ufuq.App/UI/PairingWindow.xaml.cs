using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.App.Sync;
using Windows.Storage.Streams;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class PairingWindow : Window
{
    private readonly IslandController _controller;
    private readonly SyncService _sync;
    private string? _latestLink;
    private bool _loading;

    public PairingWindow(IslandController controller, SyncService sync)
    {
        _controller = controller;
        _sync = sync;

        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
        this.SetWindowSize(480, 620);

        _sync.StateChanged += OnSyncStateChanged;
        Closed += (_, _) => _sync.StateChanged -= OnSyncStateChanged;

        if (!_controller.Settings.SyncEnabled)
        {
            _controller.UpdateSettings(_controller.Settings with { SyncEnabled = true });
        }
        else
        {
            _sync.Start();
        }

        RefreshUi();
    }

    private void OnSyncStateChanged() => DispatcherQueue.TryEnqueue(RefreshUi);

    private async void RefreshUi()
    {
        _loading = true;
        var s = _controller.Settings;
        ShareToggle.IsOn = s.SyncEnabled;
        _loading = false;

        if (!s.SyncEnabled)
        {
            QrCard.Visibility = Visibility.Collapsed;
            StatusText.Text = "LAN sharing is turned off.";
            EndpointText.Text = string.Empty;
            CopyLinkButton.IsEnabled = false;
            ForgetButton.IsEnabled = false;
            return;
        }

        QrCard.Visibility = Visibility.Visible;
        CopyLinkButton.IsEnabled = true;
        ForgetButton.IsEnabled = true;

        var payload = _sync.BuildPairingPayload();
        if (payload is not null)
        {
            _latestLink = payload.ToLink();
            EndpointText.Text = $"{payload.Host}:{payload.Port} · mDNS _ufuq._tcp";
            await RenderQrAsync(_latestLink);
        }

        if (s.SyncLastSeenUnixSec > 0)
        {
            var ago = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(s.SyncLastSeenUnixSec);
            var agoStr = ago.TotalMinutes < 1 ? "just now" :
                ago.TotalHours < 1 ? $"{(int)ago.TotalMinutes}m ago" :
                $"{(int)ago.TotalHours}h ago";
            StatusText.Text = $"Paired with {s.SyncConnectedPhone ?? "phone"} · seen {agoStr}";
        }
        else
        {
            StatusText.Text = "Waiting for phone to scan QR code";
        }
    }

    private async Task RenderQrAsync(string text)
    {
        try
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            using var png = new PngByteQRCode(data);
            var bytes = png.GetGraphic(16);

            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(stream);
            QrImage.Source = bmp;
        }
        catch { }
    }

    private void OnShareToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _controller.UpdateSettings(_controller.Settings with { SyncEnabled = ShareToggle.IsOn });
        RefreshUi();
    }

    private void OnCopyLinkClicked(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_latestLink)) return;
        NativeWin32.TryWriteClipboardText(_latestLink);
        CopyLinkButton.Content = "Copied!";
    }

    private void OnForgetClicked(object sender, RoutedEventArgs e)
    {
        _sync.ForgetPhone();
        RefreshUi();
    }
}
