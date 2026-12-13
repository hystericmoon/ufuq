using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using QRCoder;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.App.Sync;
using Windows.Storage.Streams;
using Windows.UI;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class PairingWindow : Window
{
    private readonly IslandController _controller;
    private readonly SyncService _sync;
    private readonly DispatcherQueue _dispatcher;
    private string? _latestLink;
    private string? _renderedQrText;
    private bool _loading;
    private bool _closed;

    public PairingWindow(IslandController controller, SyncService sync)
    {
        _controller = controller;
        _sync = sync;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        InitializeComponent();
        try { SystemBackdrop = new MicaBackdrop(); } catch { }
        WindowHelpers.SizeAndClampToWorkArea(this, 480, 620);

        _sync.StateChanged += OnSyncStateChanged;
        _sync.Peers.PeersChanged += OnSyncStateChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _sync.StateChanged -= OnSyncStateChanged;
            _sync.Peers.PeersChanged -= OnSyncStateChanged;
        };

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

    private void OnSyncStateChanged() => _dispatcher.TryEnqueue(() =>
    {
        if (!_closed) RefreshUi();
    });

    private async void RefreshUi()
    {
        if (_closed) return;
        try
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
                if (_closed) return;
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

            RenderPeers();
        }
        catch (Exception ex)
        {
            App.LogCrash("PairingWindow.RefreshUi", ex);
        }
    }

    private void RenderPeers()
    {
        PeersPanel.Children.Clear();
        var peers = _sync.Peers.Peers;
        if (peers.Count == 0)
        {
            PeersPanel.Children.Add(new TextBlock
            {
                Text = "No linked computers yet.",
                Opacity = 0.65,
                FontSize = 12,
            });
            return;
        }

        foreach (var peer in peers)
        {
            var row = new Grid
            {
                Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                ColumnSpacing = 10,
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dotColor = peer.Status == PeerLinkStatus.Live
                ? Color.FromArgb(255, 79, 209, 165)
                : Color.FromArgb(255, 255, 179, 64);
            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = new SolidColorBrush(dotColor),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(dot, 0);
            row.Children.Add(dot);

            var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = peer.DisplayName,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var detail = peer.Status switch
            {
                PeerLinkStatus.Live => "Connected",
                PeerLinkStatus.Connecting => "Connecting…",
                PeerLinkStatus.PairAgain => "Pair again",
                _ => peer.StatusDetail ?? "Offline",
            };
            info.Children.Add(new TextBlock
            {
                Text = detail,
                FontSize = 11,
                Opacity = 0.7,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            Grid.SetColumn(info, 1);
            row.Children.Add(info);

            var disconnect = new Button { Content = "Disconnect" };
            var deviceId = peer.Id;
            disconnect.Click += (_, _) => _sync.Peers.DisconnectPeer(deviceId);
            Grid.SetColumn(disconnect, 2);
            row.Children.Add(disconnect);

            PeersPanel.Children.Add(row);
        }
    }

    private async void OnLinkPeerClicked(object sender, RoutedEventArgs e)
    {
        if (_closed) return;
        try
        {
            var raw = PeerLinkBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(raw)) return;

            LinkPeerButton.IsEnabled = false;
            LinkPeerButton.Content = "Linking…";
            PeerFeedbackText.Visibility = Visibility.Collapsed;

            if (!_controller.Settings.SyncEnabled)
            {
                _controller.UpdateSettings(_controller.Settings with { SyncEnabled = true });
            }

            var (ok, message, _) = await _sync.Peers.LinkComputerAsync(
                raw,
                _sync.EnsureDeviceId(),
                () => _sync.BuildPairingPayload());

            if (_closed) return;
            LinkPeerButton.IsEnabled = true;
            LinkPeerButton.Content = "Link";
            PeerFeedbackText.Text = message;
            PeerFeedbackText.Foreground = new SolidColorBrush(ok
                ? Color.FromArgb(255, 79, 209, 165)
                : Color.FromArgb(255, 255, 107, 94));
            PeerFeedbackText.Visibility = Visibility.Visible;

            if (ok)
            {
                PeerLinkBox.Text = string.Empty;
                RenderPeers();
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("PairingWindow.OnLinkPeerClicked", ex);
            if (!_closed)
            {
                LinkPeerButton.IsEnabled = true;
                LinkPeerButton.Content = "Link";
            }
        }
    }

    private async Task RenderQrAsync(string text)
    {
        if (string.Equals(_renderedQrText, text, StringComparison.Ordinal) && QrImage.Source is not null)
        {
            return;
        }
        try
        {
            var bytes = await Task.Run(() =>
            {
                using var gen = new QRCodeGenerator();
                using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
                using var png = new PngByteQRCode(data);
                return png.GetGraphic(16);
            });
            if (_closed) return;

            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(stream);
            if (_closed) return;
            _renderedQrText = text;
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
