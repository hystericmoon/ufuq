using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.Settings;
using Windows.Graphics;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class FloatingNowPlayingWindow : Window
{
    private readonly IslandController _controller;
    private readonly IntPtr _hwnd;
    private string? _lastArtKey;
    private bool _dragging;
    private NativeWin32.POINT _dragStartCursor;
    private PointInt32 _dragStartPos;
    private bool _updatingSlider;

    public FloatingNowPlayingWindow(IslandController controller)
    {
        _controller = controller;
        InitializeComponent();

        SystemBackdrop = new TransparentTintBackdrop();
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = false;
            p.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;

        _hwnd = WindowNative.GetWindowHandle(this);
        NativeWin32.ConfigureBorderlessDwm(_hwnd);
        NativeWin32.ConfigureNotchToolWindow(_hwnd, focusable: true);

        var dpi = NativeWin32.GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var mon = NativeWin32.PrimaryMonitorBounds();
        var pxW = (int)Math.Ceiling(300 * scale);
        var pxH = (int)Math.Ceiling(124 * scale);
        var margin = (int)Math.Ceiling(24 * scale);
        AppWindow.MoveAndResize(new RectInt32(mon.Right - pxW - margin, mon.Bottom - pxH - margin - 48, pxW, pxH));

        _controller.StateChanged += OnStateChanged;
        Closed += (_, _) => _controller.StateChanged -= OnStateChanged;
        Refresh(_controller.Current);
    }

    private void OnStateChanged() => DispatcherQueue.TryEnqueue(() => Refresh(_controller.Current));

    private async void Refresh(IslandViewSnapshot snap)
    {
        var accent = snap.Settings.Accent.ToHex();
        PlayPauseBtn.Background = new SolidColorBrush(Color.FromArgb(255, (byte)((accent >> 16) & 0xFF), (byte)((accent >> 8) & 0xFF), (byte)(accent & 0xFF)));

        var np = snap.NowPlaying;
        if (np is null)
        {
            TitleText.Text = "Nothing playing";
            ArtistText.Text = "Windows Media";
            PlayPauseIcon.Glyph = "\uE768";
            ArtImage.Source = null;
            ArtPlaceholder.Visibility = Visibility.Visible;
            TimeText.Text = "0:00 / 0:00";
            return;
        }

        TitleText.Text = np.Title;
        ArtistText.Text = string.IsNullOrWhiteSpace(np.Artist) ? (np.Album ?? "Windows Media") : np.Artist;
        PlayPauseIcon.Glyph = np.IsPlaying ? "\uE769" : "\uE768";

        var dur = np.DurationSeconds ?? 0;
        var elapsed = np.CurrentElapsed(DateTimeOffset.Now);
        _updatingSlider = true;
        SeekSlider.Maximum = dur > 1 ? dur : 100;
        SeekSlider.Value = dur > 1 ? Math.Clamp(elapsed, 0, dur) : 0;
        SeekSlider.IsEnabled = dur > 1;
        _updatingSlider = false;
        TimeText.Text = $"{Fmt(elapsed)} / {Fmt(dur)}";

        var artKey = $"{np.Title}|{np.Artist}|{np.ArtworkBytes?.Length ?? 0}";
        if (artKey != _lastArtKey)
        {
            _lastArtKey = artKey;
            if (np.ArtworkBytes is { Length: > 0 } bytes)
            {
                try
                {
                    using var ms = new InMemoryRandomAccessStream();
                    await ms.WriteAsync(bytes.AsBuffer());
                    ms.Seek(0);
                    var bmp = new BitmapImage();
                    await bmp.SetSourceAsync(ms);
                    ArtImage.Source = bmp;
                    ArtPlaceholder.Visibility = Visibility.Collapsed;
                }
                catch
                {
                    ArtImage.Source = null;
                    ArtPlaceholder.Visibility = Visibility.Visible;
                }
            }
            else
            {
                ArtImage.Source = null;
                ArtPlaceholder.Visibility = Visibility.Visible;
            }
        }
    }

    private static string Fmt(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}";
    }

    private void OnSeekChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updatingSlider) return;
        _ = _controller.SeekMediaAsync(e.NewValue);
    }

    private void OnPrevClicked(object sender, RoutedEventArgs e) => _ = _controller.PrevMediaAsync();
    private void OnPlayPauseClicked(object sender, RoutedEventArgs e) => _ = _controller.ToggleMediaPlayPauseAsync();
    private void OnNextClicked(object sender, RoutedEventArgs e) => _ = _controller.NextMediaAsync();
    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnCardPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _dragging = true;
        NativeWin32.GetCursorPos(out _dragStartCursor);
        _dragStartPos = AppWindow.Position;
        RootCard.CapturePointer(e.Pointer);
    }

    private void OnCardPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        if (!NativeWin32.GetCursorPos(out var cur)) return;
        AppWindow.Move(new PointInt32(_dragStartPos.X + (cur.X - _dragStartCursor.X), _dragStartPos.Y + (cur.Y - _dragStartCursor.Y)));
    }

    private void OnCardPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _dragging = false;
        RootCard.ReleasePointerCapture(e.Pointer);
    }
}
