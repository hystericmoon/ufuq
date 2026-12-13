using System.Runtime.InteropServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.Settings;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class TrayPopoverWindow : Window
{
    private readonly IslandController _controller;
    private readonly Action _onOpenUpdates;
    private readonly Action _onOpenOnboarding;
    private readonly Action _onQuit;
    private readonly DispatcherQueue _dispatcher;
    private readonly IntPtr _hwnd;
    private readonly NativeWin32.WndProcDelegate _wndProcDelegate;
    private readonly IntPtr _prevWndProc;
    private bool _syncingToggles;
    private bool _closed;

    public TrayPopoverWindow(
        IslandController controller,
        int anchorScreenX,
        int anchorScreenY,
        Action onOpenUpdates,
        Action onOpenOnboarding,
        Action onQuit)
    {
        _controller = controller;
        _onOpenUpdates = onOpenUpdates;
        _onOpenOnboarding = onOpenOnboarding;
        _onQuit = onQuit;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        InitializeComponent();
        VersionBadgeText.Text = $"v{BuildInfo.Version}";
        RootShell.BorderBrush = DesignTokens.MakeShellRimBrush(0.78);

        var useAcrylic = false;
        try
        {
            if (DesktopAcrylicController.IsSupported())
            {
                SystemBackdrop = new DesktopAcrylicBackdrop();
                useAcrylic = true;
            }
            else
            {
                SystemBackdrop = new TransparentTintBackdrop();
            }
        }
        catch
        {
            try { SystemBackdrop = new TransparentTintBackdrop(); } catch { }
        }

        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = false;
            p.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;

        _hwnd = WindowNative.GetWindowHandle(this);
        if (useAcrylic)
        {
            NativeWin32.ConfigureRoundedDwm(_hwnd);
            RootShell.Background = DesignTokens.Brush(DesignTokens.ShellBg, 206);
        }
        else
        {
            NativeWin32.ConfigureBorderlessDwm(_hwnd);
            RootShell.Background = DesignTokens.Brush(DesignTokens.ShellBg, 244);
        }
        NativeWin32.ConfigureNotchToolWindow(_hwnd, focusable: true);

        _wndProcDelegate = WndProc;
        _prevWndProc = NativeWin32.SetWindowLongPtr(
            _hwnd,
            NativeWin32.GWL_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));

        _controller.StateChanged += OnStateChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _controller.StateChanged -= OnStateChanged;
            if (_prevWndProc != IntPtr.Zero && _hwnd != IntPtr.Zero)
            {
                NativeWin32.SetWindowLongPtr(_hwnd, NativeWin32.GWL_WNDPROC, _prevWndProc);
            }
        };

        Refresh(_controller.Current);
        PositionNearAnchor(anchorScreenX, anchorScreenY);
    }

    public void RepositionAndShow(int anchorScreenX, int anchorScreenY)
    {
        if (_closed) return;
        Refresh(_controller.Current);
        PositionNearAnchor(anchorScreenX, anchorScreenY);
        Activate();
        NativeWin32.SetForegroundWindow(_hwnd);
    }

    private void PositionNearAnchor(int anchorX, int anchorY)
    {
        if (_closed) return;
        try
        {
            var dpi = NativeWin32.GetDpiForMonitorAt(anchorX, anchorY);
            if (dpi == 0) dpi = NativeWin32.GetDpiForWindow(_hwnd);
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var work = NativeWin32.MonitorWorkAreaAt(anchorX, anchorY);
            var workW = Math.Max(320, work.Right - work.Left);
            var workH = Math.Max(260, work.Bottom - work.Top);

            const double idealDipW = 316.0;
            RootShell.Measure(new Size(idealDipW, double.PositiveInfinity));
            var measuredDipH = Math.Max(420.0, Math.Ceiling(RootShell.DesiredSize.Height));
            var clampedDipH = Math.Min(measuredDipH, Math.Max(300.0, (workH / scale) - 24.0));

            var pxW = Math.Min(workW, (int)Math.Ceiling(idealDipW * scale));
            var pxH = Math.Min(workH, (int)Math.Ceiling(clampedDipH * scale));
            var margin = (int)Math.Ceiling(10 * scale);

            var rawX = anchorX - (pxW / 2);
            var rawY = anchorY - pxH - margin;
            if (rawY < work.Top + margin)
            {
                rawY = Math.Min(work.Bottom - pxH - margin, anchorY + margin);
            }

            var pxX = Math.Clamp(rawX, work.Left + margin, Math.Max(work.Left + margin, work.Right - pxW - margin));
            var pxY = Math.Clamp(rawY, work.Top + margin, Math.Max(work.Top + margin, work.Bottom - pxH - margin));

            AppWindow.MoveAndResize(new RectInt32(pxX, pxY, pxW, pxH));
        }
        catch (Exception ex)
        {
            App.LogCrash("TrayPopoverWindow.Position", ex);
        }
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (!_closed && msg == NativeWin32.WM_ACTIVATE && (wParam.ToInt64() & 0xFFFF) == NativeWin32.WA_INACTIVE)
            {
                _dispatcher.TryEnqueue(() =>
                {
                    if (!_closed) Close();
                });
            }
        }
        catch { }
        return _prevWndProc != IntPtr.Zero
            ? NativeWin32.CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam)
            : IntPtr.Zero;
    }

    private void OnStateChanged() => _dispatcher.TryEnqueue(() =>
    {
        if (!_closed) Refresh(_controller.Current);
    });

    private void Refresh(IslandViewSnapshot snap)
    {
        if (_closed) return;
        var accent = snap.Settings.Accent.ToHex();
        var hasLinked = snap.IsPhoneSyncRunning && (!string.IsNullOrWhiteSpace(snap.Settings.SyncConnectedPhone) || snap.LinkedPeers.Count > 0);

        BrandBadge.Background = DesignTokens.Brush(accent, 36);
        BrandBadge.BorderBrush = DesignTokens.Brush(accent, 72);
        BrandIcon.Foreground = DesignTokens.Brush(accent);
        StatusText.Text = hasLinked ? "Devices linked · Active" : "Ready in notch";

        LinkedBadge.Visibility = hasLinked ? Visibility.Visible : Visibility.Collapsed;
        LinkedBadge.Background = DesignTokens.Brush(accent, 36);
        LinkedBadgeText.Foreground = DesignTokens.Brush(accent);

        // Quick Action 1: Focus / Pomodoro
        var focusActive = snap.Timer.Running;
        ApplyQuickActionStyle(QaFocusBtn, QaFocusIconBox, QaFocusIcon, QaFocusDot, QaFocusSub, focusActive, accent);
        QaFocusTitle.Text = focusActive ? "Stop Focus" : $"Focus {snap.Settings.Pomodoro.FocusMinutes}m";
        QaFocusSub.Text = focusActive ? $"{snap.Timer.PhaseLabel} · {snap.Timer.Formatted}" : "Start Pomodoro";

        // Quick Action 2: Stay Awake
        ApplyQuickActionStyle(QaAwakeBtn, QaAwakeIconBox, QaAwakeIcon, QaAwakeDot, QaAwakeSub, snap.StayAwake, accent);
        QaAwakeSub.Text = snap.StayAwake ? "Screen kept on" : "Allow sleep";

        // Quick Action 3: Voice Note
        ApplyQuickActionStyle(QaVoiceBtn, QaVoiceIconBox, QaVoiceIcon, QaVoiceDot, QaVoiceSub, snap.TranscribeRecording, DesignTokens.StateCritical);
        QaVoiceTitle.Text = snap.TranscribeRecording ? "Stop Voice" : "Voice Note";
        QaVoiceSub.Text = snap.TranscribeRecording ? "Recording…" : "Transcribe audio";

        // File Tray count badge in commands card
        var hasTray = snap.TrayItems.Count > 0;
        TrayCountPill.Visibility = hasTray ? Visibility.Visible : Visibility.Collapsed;
        TrayCountPill.Background = DesignTokens.Brush(accent, 36);
        TrayCountPillText.Text = snap.TrayItems.Count.ToString();
        TrayCountPillText.Foreground = DesignTokens.Brush(accent);

        _syncingToggles = true;
        FloatingPlayerToggle.IsOn = snap.IsFloatingPlayerOpen;
        LaunchAtLoginToggle.IsOn = snap.Settings.LaunchAtLogin;
        _syncingToggles = false;
    }

    private static void ApplyQuickActionStyle(
        Microsoft.UI.Xaml.Controls.Button btn,
        Microsoft.UI.Xaml.Controls.Border iconBox,
        Microsoft.UI.Xaml.Controls.FontIcon icon,
        Microsoft.UI.Xaml.Shapes.Ellipse? dot,
        Microsoft.UI.Xaml.Controls.TextBlock sub,
        bool active,
        uint activeHex)
    {
        btn.Background = active ? DesignTokens.Brush(activeHex, 28) : DesignTokens.Brush(0x131317);
        btn.BorderBrush = active ? DesignTokens.Brush(activeHex, 108) : DesignTokens.Brush(DesignTokens.TextPrimary, 26);
        iconBox.Background = active ? DesignTokens.Brush(activeHex, 42) : DesignTokens.Brush(DesignTokens.TextPrimary, 20);
        iconBox.BorderBrush = active ? DesignTokens.Brush(activeHex, 90) : DesignTokens.Brush(DesignTokens.TextPrimary, 26);
        icon.Foreground = DesignTokens.Brush(active ? activeHex : DesignTokens.TextPrimary);
        if (dot is not null)
        {
            dot.Fill = DesignTokens.Brush(activeHex);
            dot.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }
        sub.Foreground = DesignTokens.Brush(active ? activeHex : DesignTokens.TextMuted);
    }

    private void PlayClick() => FeedbackEngine.Play(FeedbackKind.SoftClick, _controller.Settings.FeedbackSoundsEnabled);

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnOpenNotchClicked(object sender, RoutedEventArgs e)
    {
        PlayClick();
        Close();
        _controller.PillClicked();
    }

    private void OnFocusClicked(object sender, RoutedEventArgs e)
    {
        if (_controller.Current.Timer.Running) _controller.StopTimer();
        else _controller.StartPomodoroFocus();
    }

    private void OnAwakeClicked(object sender, RoutedEventArgs e) => _controller.ToggleStayAwake();

    private void OnVoiceClicked(object sender, RoutedEventArgs e)
    {
        PlayClick();
        _ = _controller.ToggleTranscribeAsync();
    }

    private void OnCaptureOcrClicked(object sender, RoutedEventArgs e)
    {
        PlayClick();
        Close();
        _ = _controller.CaptureScreenOcrAsync();
    }

    private void OnFileTrayClicked(object sender, RoutedEventArgs e)
    {
        Close();
        _controller.OpenExpandedWithTray();
    }

    private void OnFloatingPlayerToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingToggles) return;
        PlayClick();
        _controller.RequestToggleFloatingPlayer();
    }

    private void OnLaunchAtLoginToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingToggles) return;
        PlayClick();
        _controller.UpdateSettings(_controller.Settings with { LaunchAtLogin = LaunchAtLoginToggle.IsOn });
    }

    private void OnPairClicked(object sender, RoutedEventArgs e)
    {
        PlayClick();
        Close();
        _controller.RequestOpenPairing();
    }

    private void OnOnboardingClicked(object sender, RoutedEventArgs e)
    {
        PlayClick();
        Close();
        _onOpenOnboarding();
    }

    private void OnSettingsClicked(object sender, RoutedEventArgs e)
    {
        PlayClick();
        Close();
        _controller.RequestOpenSettings();
    }

    private void OnUpdatesClicked(object sender, RoutedEventArgs e)
    {
        PlayClick();
        Close();
        _onOpenUpdates();
    }

    private void OnQuitClicked(object sender, RoutedEventArgs e)
    {
        Close();
        _onQuit();
    }
}
