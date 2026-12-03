using System.Runtime.InteropServices;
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
using Windows.Foundation;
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
    private readonly NativeWin32.WndProcDelegate _wndProcDelegate;
    private readonly IntPtr _prevWndProc;
    private readonly DispatcherTimer _seekTimer;

    private string? _lastArtKey;
    private uint? _lastAccentHex;
    private SolidColorBrush? _lastAccentBrush;
    private bool _dragging;
    private NativeWin32.POINT _dragStartCursor;
    private PointInt32 _dragStartPos;
    private bool _updatingSlider;
    private bool _closed;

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

        _wndProcDelegate = WndProc;
        _prevWndProc = NativeWin32.SetWindowLongPtr(
            _hwnd,
            NativeWin32.GWL_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));

        _seekTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _seekTimer.Tick += (_, _) => UpdateElapsedOnly();

        PositionAndSizeToWorkArea(initialPlacement: true);

        _controller.StateChanged += OnStateChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _seekTimer.Stop();
            _controller.StateChanged -= OnStateChanged;
            if (_prevWndProc != IntPtr.Zero)
            {
                NativeWin32.SetWindowLongPtr(_hwnd, NativeWin32.GWL_WNDPROC, _prevWndProc);
            }
        };
        Refresh(_controller.Current);
    }

    private void PositionAndSizeToWorkArea(bool initialPlacement)
    {
        if (_closed) return;
        var dpi = NativeWin32.GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var work = NativeWin32.MonitorWorkAreaForWindow(_hwnd);
        var workW = Math.Max(320, work.Right - work.Left);
        var workH = Math.Max(200, work.Bottom - work.Top);

        var idealDipW = Math.Min(300.0, (workW / scale) - 24.0);
        RootCard.Measure(new Size(idealDipW, double.PositiveInfinity));
        var measuredDipH = Math.Max(124.0, Math.Ceiling(RootCard.DesiredSize.Height));
        var clampedDipH = Math.Min(measuredDipH, Math.Max(124.0, (workH / scale) - 24.0));

        var pxW = Math.Min(workW, (int)Math.Ceiling(idealDipW * scale));
        var pxH = Math.Min(workH, (int)Math.Ceiling(clampedDipH * scale));
        var margin = (int)Math.Ceiling(16 * scale);

        int pxX;
        int pxY;
        if (initialPlacement)
        {
            pxX = Math.Max(work.Left, work.Right - pxW - margin);
            pxY = Math.Max(work.Top, work.Bottom - pxH - margin);
        }
        else
        {
            var cur = AppWindow.Position;
            pxX = Math.Clamp(cur.X, work.Left, Math.Max(work.Left, work.Right - pxW));
            pxY = Math.Clamp(cur.Y, work.Top, Math.Max(work.Top, work.Bottom - pxH));
        }

        AppWindow.MoveAndResize(new RectInt32(pxX, pxY, pxW, pxH));
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg is NativeWin32.WM_DPICHANGED or NativeWin32.WM_DISPLAYCHANGE)
        {
            DispatcherQueue.TryEnqueue(() => PositionAndSizeToWorkArea(initialPlacement: false));
        }
        return NativeWin32.CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam);
    }

    private void OnStateChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_closed) Refresh(_controller.Current);
    });

    private async void Refresh(IslandViewSnapshot snap)
    {
        if (_closed) return;
        var accent = snap.Settings.Accent.ToHex();
        if (_lastAccentHex != accent || _lastAccentBrush is null)
        {
            _lastAccentHex = accent;
            _lastAccentBrush = new SolidColorBrush(Color.FromArgb(255, (byte)((accent >> 16) & 0xFF), (byte)((accent >> 8) & 0xFF), (byte)(accent & 0xFF)));
            PlayPauseBtn.Background = _lastAccentBrush;
        }

        var np = snap.NowPlaying;
        if (np is null)
        {
            _seekTimer.Stop();
            TitleText.Text = "Nothing playing";
            ArtistText.Text = "Windows Media";
            PlayPauseIcon.Glyph = "\uE768";
            ArtImage.Source = null;
            ArtPlaceholder.Visibility = Visibility.Visible;
            _updatingSlider = true;
            SeekSlider.Value = 0;
            SeekSlider.IsEnabled = false;
            _updatingSlider = false;
            TimeText.Text = "0:00 / 0:00";
            return;
        }

        TitleText.Text = np.Title;
        ArtistText.Text = string.IsNullOrWhiteSpace(np.Artist) ? (np.Album ?? "Windows Media") : np.Artist;
        PlayPauseIcon.Glyph = np.IsPlaying ? "\uE769" : "\uE768";
        if (np.IsPlaying && !_seekTimer.IsEnabled) _seekTimer.Start();
        else if (!np.IsPlaying && _seekTimer.IsEnabled) _seekTimer.Stop();

        UpdateElapsedOnly(np);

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
                    if (_closed) return;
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

    private void UpdateElapsedOnly(NowPlayingInfo? npOverride = null)
    {
        if (_closed) return;
        var np = npOverride ?? _controller.Current.NowPlaying;
        if (np is null) return;
        var dur = np.DurationSeconds ?? 0;
        var elapsed = np.CurrentElapsed(DateTimeOffset.Now);
        _updatingSlider = true;
        SeekSlider.Maximum = dur > 1 ? dur : 100;
        SeekSlider.Value = dur > 1 ? Math.Clamp(elapsed, 0, dur) : 0;
        SeekSlider.IsEnabled = dur > 1;
        _updatingSlider = false;
        TimeText.Text = $"{Fmt(elapsed)} / {Fmt(dur)}";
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
        var work = NativeWin32.MonitorWorkAreaAt(cur.X, cur.Y);
        var size = AppWindow.Size;
        var rawX = _dragStartPos.X + (cur.X - _dragStartCursor.X);
        var rawY = _dragStartPos.Y + (cur.Y - _dragStartCursor.Y);
        var clampedX = Math.Clamp(rawX, work.Left, Math.Max(work.Left, work.Right - size.Width));
        var clampedY = Math.Clamp(rawY, work.Top, Math.Max(work.Top, work.Bottom - size.Height));
        AppWindow.Move(new PointInt32(clampedX, clampedY));
    }

    private void OnCardPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _dragging = false;
        RootCard.ReleasePointerCapture(e.Pointer);
    }
}
