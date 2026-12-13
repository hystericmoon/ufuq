using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.Settings;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage.Streams;
using WinRT.Interop;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class FloatingNowPlayingWindow : Window
{
    private readonly IslandController _controller;
    private readonly DispatcherQueue _dispatcher;
    private readonly IntPtr _hwnd;
    private readonly NativeWin32.WndProcDelegate _wndProcDelegate;
    private readonly IntPtr _prevWndProc;
    private readonly DispatcherTimer _seekTimer;

    private string? _lastArtKey;
    private bool _dragging;
    private NativeWin32.POINT _dragStartCursor;
    private PointInt32 _dragStartPos;
    private double _currentDuration;
    private bool _closed;
    private bool _scrubbing;
    private double _pendingSeekSeconds;
    private bool? _usingAcrylicBackdrop;

    public FloatingNowPlayingWindow(IslandController controller)
    {
        _controller = controller;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        InitializeComponent();

        DesignTokens.ApplyTabular(ElapsedText);
        DesignTokens.ApplyTabular(DurationText);
        RootCard.BorderBrush = DesignTokens.MakeShellRimBrush(0.78);

        try
        {
            var wantGlass = controller.Settings.GlassAmount > 0.02 && DesktopAcrylicController.IsSupported();
            SystemBackdrop = wantGlass ? new DesktopAcrylicBackdrop() : new TransparentTintBackdrop();
            _usingAcrylicBackdrop = wantGlass;
        }
        catch
        {
            try { SystemBackdrop = new TransparentTintBackdrop(); } catch { }
            _usingAcrylicBackdrop = false;
        }
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = false;
            p.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;

        _hwnd = WindowNative.GetWindowHandle(this);
        if (_usingAcrylicBackdrop == true) NativeWin32.ConfigureRoundedDwm(_hwnd);
        else NativeWin32.ConfigureBorderlessDwm(_hwnd);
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
            if (_prevWndProc != IntPtr.Zero && _hwnd != IntPtr.Zero)
            {
                NativeWin32.SetWindowLongPtr(_hwnd, NativeWin32.GWL_WNDPROC, _prevWndProc);
            }
        };
        Refresh(_controller.Current);
    }

    private void PositionAndSizeToWorkArea(bool initialPlacement)
    {
        if (_closed) return;
        try
        {
            var dpi = NativeWin32.GetDpiForWindow(_hwnd);
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var work = NativeWin32.MonitorWorkAreaForWindow(_hwnd);
            var workW = Math.Max(320, work.Right - work.Left);
            var workH = Math.Max(200, work.Bottom - work.Top);

            var idealDipW = Math.Max(220.0, Math.Min(292.0, (workW / scale) - 24.0));
            RootCard.Measure(new Size(idealDipW, double.PositiveInfinity));
            var measuredDipH = Math.Max(126.0, Math.Ceiling(RootCard.DesiredSize.Height));
            var clampedDipH = Math.Min(measuredDipH, Math.Max(126.0, (workH / scale) - 24.0));

            var pxW = Math.Min(workW, (int)Math.Ceiling(idealDipW * scale));
            var pxH = Math.Min(workH, (int)Math.Ceiling(clampedDipH * scale));
            var margin = (int)Math.Ceiling(16 * scale);

            int pxX;
            int pxY;
            var settings = _controller.Settings;
            if (initialPlacement && settings.FloatingPlayerX is double savedX && settings.FloatingPlayerY is double savedY)
            {
                var savedWork = NativeWin32.MonitorWorkAreaAt((int)savedX, (int)savedY);
                pxX = Math.Clamp((int)savedX, savedWork.Left, Math.Max(savedWork.Left, savedWork.Right - pxW));
                pxY = Math.Clamp((int)savedY, savedWork.Top, Math.Max(savedWork.Top, savedWork.Bottom - pxH));
            }
            else if (initialPlacement)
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
        catch { }
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (!_closed && msg is NativeWin32.WM_DPICHANGED or NativeWin32.WM_DISPLAYCHANGE)
            {
                _dispatcher.TryEnqueue(() => PositionAndSizeToWorkArea(initialPlacement: false));
            }
        }
        catch { }
        return NativeWin32.CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam);
    }

    private void OnStateChanged() => _dispatcher.TryEnqueue(() =>
    {
        if (!_closed) Refresh(_controller.Current);
    });

    private async void Refresh(IslandViewSnapshot snap)
    {
        if (_closed) return;
        try
        {
            var accent = snap.Settings.Accent.ToHex();
            var radius = snap.Settings.ShapeStyle.FloatingRadius();
            RootCard.CornerRadius = new CornerRadius(radius);
            var glass = Math.Clamp(snap.Settings.GlassAmount, 0.0, 1.0);
            var wantAcrylic = glass > 0.02 && DesktopAcrylicController.IsSupported();
            if (_usingAcrylicBackdrop != wantAcrylic)
            {
                _usingAcrylicBackdrop = wantAcrylic;
                try
                {
                    SystemBackdrop = wantAcrylic ? new DesktopAcrylicBackdrop() : new TransparentTintBackdrop();
                    if (wantAcrylic) NativeWin32.ConfigureRoundedDwm(_hwnd);
                    else NativeWin32.ConfigureBorderlessDwm(_hwnd);
                }
                catch { }
            }
            var bgAlpha = glass <= 0.02
                ? (byte)255
                : (byte)Math.Clamp((wantAcrylic ? 216 : 242) - (glass * 54), wantAcrylic ? 156 : 192, 242);
            RootCard.Background = DesignTokens.Brush(glass <= 0.02 ? DesignTokens.NotchBg : DesignTokens.ShellBg, bgAlpha);
            RootCard.BorderBrush = DesignTokens.MakeShellRimBrush(glass <= 0.02 ? 0.35 : Math.Max(0.45, glass));
            SeekFillBar.Background = DesignTokens.Brush(accent);

            var np = snap.NowPlaying;
            if (np is null)
            {
                _seekTimer.Stop();
                _currentDuration = 0;
                TitleText.Text = "Nothing playing";
                ArtistText.Text = "Windows Media";
                PlayPauseIcon.Glyph = "\uE768";
                ArtImage.Source = null;
                ArtPlaceholder.Visibility = Visibility.Visible;
                UpdateSeekBar(0, 0);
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
                        if (_closed) return;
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
        catch (Exception ex)
        {
            App.LogCrash("FloatingNowPlayingWindow.Refresh", ex);
        }
    }

    private void UpdateElapsedOnly(NowPlayingInfo? npOverride = null)
    {
        if (_closed) return;
        var np = npOverride ?? _controller.Current.NowPlaying;
        if (np is null || _scrubbing) return;
        var dur = np.DurationSeconds ?? 0;
        var elapsed = np.CurrentElapsed(DateTimeOffset.Now);
        _currentDuration = dur;
        UpdateSeekBar(elapsed, dur);
    }

    private void UpdateSeekBar(double elapsed, double duration)
    {
        var frac = duration > 1 ? Math.Clamp(elapsed / duration, 0.0, 1.0) : 0.0;
        SeekFillCol.Width = new GridLength(frac > 0 ? frac : 0.0001, GridUnitType.Star);
        SeekEmptyCol.Width = new GridLength(frac < 1 ? 1.0 - frac : 0.0001, GridUnitType.Star);
        SeekFillBar.Visibility = frac > 0 ? Visibility.Visible : Visibility.Collapsed;
        ElapsedText.Text = Fmt(elapsed);
        DurationText.Text = Fmt(duration);
    }

    private static string Fmt(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}";
    }

    private void OnSeekTrackPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_currentDuration <= 1 || SeekTrackHost.ActualWidth <= 1) return;
        _scrubbing = true;
        SeekTrackHost.CapturePointer(e.Pointer);
        ApplyScrubFromPointer(e);
        e.Handled = true;
    }

    private void OnSeekTrackMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_scrubbing) return;
        ApplyScrubFromPointer(e);
        e.Handled = true;
    }

    private void OnSeekTrackReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_scrubbing) return;
        _scrubbing = false;
        ApplyScrubFromPointer(e);
        try { SeekTrackHost.ReleasePointerCapture(e.Pointer); } catch { }
        _ = _controller.SeekMediaAsync(_pendingSeekSeconds);
        e.Handled = true;
    }

    private void ApplyScrubFromPointer(PointerRoutedEventArgs e)
    {
        if (_currentDuration <= 1 || SeekTrackHost.ActualWidth <= 1) return;
        var pt = e.GetCurrentPoint(SeekTrackHost).Position;
        var ratio = Math.Clamp(pt.X / SeekTrackHost.ActualWidth, 0.0, 1.0);
        _pendingSeekSeconds = ratio * _currentDuration;
        UpdateSeekBar(_pendingSeekSeconds, _currentDuration);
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
        if (!_dragging) return;
        _dragging = false;
        RootCard.ReleasePointerCapture(e.Pointer);
        var pos = AppWindow.Position;
        _controller.UpdateSettings(_controller.Settings with
        {
            FloatingPlayerX = pos.X,
            FloatingPlayerY = pos.Y,
        });
    }
}
