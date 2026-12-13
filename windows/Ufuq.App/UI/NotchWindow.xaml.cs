using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.Agents;
using Ufuq.Core.GitHub;
using Ufuq.Core.Meetings;
using Ufuq.Core.Notch;
using Ufuq.Core.Prayer;
using Ufuq.Core.Settings;
using Ufuq.Core.Tray;
using Ufuq.Core.Usage;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;
using WinRT.Interop;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class NotchWindow : Window
{
    private const uint TrayIconId = 1001;
    private const uint CmdOpen = 2001;
    private const uint CmdPairPhone = 2002;
    private const uint CmdSetupGuide = 2003;
    private const uint CmdSettings = 2004;
    private const uint CmdUpdates = 2005;
    private const uint CmdLaunchAtLogin = 2006;
    private const uint CmdQuit = 2007;

    private readonly IslandController _controller;
    private readonly Action _onOpenUpdates;
    private readonly Action _onOpenOnboarding;
    private readonly Action<int, int> _onToggleTrayPopover;
    private readonly Action _onQuit;
    private readonly IntPtr _targetMonitorHandle;
    private readonly bool _isPrimary;
    private readonly Action? _onDisplayTopologyChanged;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherTimer _matrixTimer;
    private int _matrixStep;
    private string? _lastCriticalPeekId;
    private BentoWidgetId? _focusedWidget;
    private readonly IntPtr _hwnd;
    private readonly NativeWin32.WndProcDelegate _wndProcDelegate;
    private readonly IntPtr _prevWndProc;

    private IntPtr _prevForeground;
    private IntPtr _trayIconHandle;
    private bool _pointerInside;
    private bool _pointerPressed;
    private double _pointerRelX;
    private bool? _lastFocusable;
    private bool _wasExpanded;
    private bool _pickerOpen;
    private RectInt32 _lastWindowRect;
    private double _lastEnvelopeDipW;
    private double _lastEnvelopeDipH;
    private bool _renderingAttached;
    private PathGeometry? _jellyGeometry;
    private double _lastJellyCanvasW = -1;
    private double _lastJellyW = -1;
    private double _lastJellyH = -1;
    private double _lastJellyR = -1;
    private double _lastJellyLean = double.NaN;
    private double _lastClipW = -1;
    private double _lastClipH = -1;

    private string? _cachedArtKey;
    private BitmapImage? _cachedArtImage;
    private string? _selectedAiPeerId;
    private string? _selectedAgentsPeerId;
    private string? _lastExpandedKey;
    private BentoLiveRefs? _bentoRefs;
    private ProgressBarRefs? _hudBarRefs;

    private double _lastColWidth = BentoLayout.SmallWidth;
    private double _lastRowHeight = BentoLayout.RowHeight;
    private readonly Dictionary<BentoWidgetId, Border> _tileCards = [];
    private readonly Dictionary<BentoWidgetId, BentoGridPlacement> _tilePlacements = [];
    private BentoWidgetId? _draggedWidget;
    private BentoWidgetId? _dragHoverTarget;
    private Point _dragStartPoint;
    private double _dragCardStartLeft;
    private double _dragCardStartTop;
    private bool _dragMoved;
    private BentoWidgetId? _resizingWidget;
    private Point _resizeStartPoint;
    private double _resizeBaseW;
    private double _resizeBaseH;
    private BentoWidgetSpan? _resizePreviewSpan;
    private Border? _resizePreviewOverlay;
    private TextBlock? _resizePreviewLabel;

    private CancellationTokenSource? _hoverOpenCts;
    private CancellationTokenSource? _hoverCloseCts;
    private CancellationTokenSource? _hoverGuardCts;

    // Spring animation state (60fps)
    private SpringValue _animW = new(NotchGeometry.CollapsedWidth);
    private SpringValue _animH = new(NotchGeometry.CollapsedHeight);
    private SpringValue _animR = new(NotchGeometry.CollapsedRadius);
    private SpringValue _animLean = new(0);
    private SpringValue _animBulge = new(0);
    private double _targetW = NotchGeometry.CollapsedWidth;
    private double _targetH = NotchGeometry.CollapsedHeight;
    private double _targetR = NotchGeometry.CollapsedRadius;
    private double _targetLean;
    private double _safeBodyW = NotchGeometry.CollapsedWidth;
    private double _safeBodyH = NotchGeometry.CollapsedHeight;
    private DateTime _lastRender = DateTime.UtcNow;
    private DateTime _heightLagUntil = DateTime.MinValue;
    private DateTime _lastWheelSwipeAt = DateTime.MinValue;
    private bool _animating;

    private IslandViewSnapshot _latest;
    private bool _disposed;

    private sealed class CursorGrid : Grid
    {
        public void SetCursor(InputSystemCursorShape shape) =>
            ProtectedCursor = InputSystemCursor.Create(shape);
    }

    public NotchWindow(
        IslandController controller,
        Action onOpenUpdates,
        Action onOpenOnboarding,
        Action<int, int> onToggleTrayPopover,
        Action onQuit,
        IntPtr targetMonitorHandle = default,
        bool isPrimary = true,
        Action? onDisplayTopologyChanged = null)
    {
        _controller = controller;
        _onOpenUpdates = onOpenUpdates;
        _onOpenOnboarding = onOpenOnboarding;
        _onToggleTrayPopover = onToggleTrayPopover;
        _onQuit = onQuit;
        _targetMonitorHandle = targetMonitorHandle;
        _isPrimary = isPrimary;
        _onDisplayTopologyChanged = onDisplayTopologyChanged;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _matrixTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(330) };
        _matrixTimer.Tick += OnMatrixTimerTick;
        _latest = controller.Current;

        InitializeComponent();

        try
        {
            SystemBackdrop = new TransparentTintBackdrop();
        }
        catch (Exception ex)
        {
            App.LogCrash("NotchWindow.Backdrop", ex);
        }

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;

        _hwnd = WindowNative.GetWindowHandle(this);
        NativeWin32.ConfigureBorderlessDwm(_hwnd);
        NativeWin32.ConfigureNotchToolWindow(_hwnd, focusable: false);
        if (_isPrimary)
        {
            NativeWin32.AddClipboardFormatListener(_hwnd);
        }

        _wndProcDelegate = WndProc;
        _prevWndProc = NativeWin32.SetWindowLongPtr(
            _hwnd,
            NativeWin32.GWL_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));

        if (_isPrimary)
        {
            SetupTrayIcon();
        }

        controller.BeforeOpen += OnBeforeOpen;
        controller.AfterClose += OnAfterClose;
        controller.StateChanged += OnControllerStateChanged;

        Activated += (_, _) =>
        {
            if (!_disposed) NativeWin32.ConfigureBorderlessDwm(_hwnd);
        };
        RootGrid.PointerWheelChanged += OnRootPointerWheelChanged;
        Closed += (_, _) => Cleanup();

        ApplySnapshot(_latest, immediate: true);
    }

    private void EnsureRenderingAttached()
    {
        if (_renderingAttached || _disposed) return;
        _lastRender = DateTime.UtcNow;
        CompositionTarget.Rendering += OnCompositionRendering;
        _renderingAttached = true;
    }

    private void DetachRendering()
    {
        if (!_renderingAttached) return;
        CompositionTarget.Rendering -= OnCompositionRendering;
        _renderingAttached = false;
    }

    private void OnBeforeOpen()
    {
        var fg = NativeWin32.GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != _hwnd) _prevForeground = fg;
    }

    private void OnAfterClose()
    {
        if (_prevForeground != IntPtr.Zero && NativeWin32.IsWindow(_prevForeground))
        {
            NativeWin32.SetForegroundWindow(_prevForeground);
        }
        _prevForeground = IntPtr.Zero;
    }

    private void TryOnUi(Action action)
    {
        if (_disposed) return;
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed) return;
            try { action(); }
            catch (Exception ex) { App.LogCrash("NotchWindow.UI", ex); }
        });
    }

    private static void SafeCancelDispose(ref CancellationTokenSource? field)
    {
        var old = Interlocked.Exchange(ref field, null);
        if (old is null) return;
        try { old.Cancel(); } catch { }
        try { old.Dispose(); } catch { }
    }

    private void OnControllerStateChanged() =>
        TryOnUi(() => ApplySnapshot(_controller.Current, immediate: false));

    private void ApplySnapshot(IslandViewSnapshot snap, bool immediate)
    {
        if (_disposed) return;
        _latest = snap;

        var expanded = snap.Mode == NotchStateKind.Expanded;
        var justOpened = expanded && !_wasExpanded;
        _wasExpanded = expanded;

        if (_lastFocusable != expanded)
        {
            _lastFocusable = expanded;
            NativeWin32.ConfigureNotchToolWindow(_hwnd, focusable: expanded);
        }
        if (justOpened && snap.ExpandOrigin != ExpandOrigin.Hover)
        {
            NativeWin32.SetForegroundWindow(_hwnd);
        }

        UpdateHoverGuard(snap);
        UpdateSurfaceStyle(snap);

        CollapsedPanel.Visibility = snap.Mode == NotchStateKind.Collapsed ? Visibility.Visible : Visibility.Collapsed;
        PeekPanel.Visibility = snap.Mode == NotchStateKind.Peek ? Visibility.Visible : Visibility.Collapsed;
        HudPanel.Visibility = snap.Mode == NotchStateKind.Hud ? Visibility.Visible : Visibility.Collapsed;
        ExpandedPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;

        var (w, h, r, colW, rowH) = ComputeTargetSize(snap);
        var growing = w > _targetW || h > _targetH;
        _targetW = w;
        _targetH = h;
        _targetR = r;
        Volatile.Write(ref _safeBodyW, w);
        Volatile.Write(ref _safeBodyH, h);

        if (growing && !(snap.Settings.ReduceMotion ?? !NativeWin32.AnimationsEnabled()))
        {
            _heightLagUntil = DateTime.UtcNow.AddMilliseconds(40);
        }

        if (immediate || (snap.Settings.ReduceMotion ?? !NativeWin32.AnimationsEnabled()))
        {
            _animW = new SpringValue(w);
            _animH = new SpringValue(h);
            _animR = new SpringValue(r);
            _animLean = new SpringValue(0);
            _animBulge = new SpringValue(0);
            _animating = false;
            DetachRendering();
        }
        else
        {
            if (snap.Mode == NotchStateKind.Peek &&
                snap.Peek is { Priority: PeekPriority.Critical } crit &&
                !string.Equals(crit.Id, _lastCriticalPeekId, StringComparison.Ordinal))
            {
                _lastCriticalPeekId = crit.Id;
                _animLean.Velocity += 115.0;
            }
            _animating = true;
            EnsureRenderingAttached();
        }

        ResizeWindowToEnvelope(Math.Max(_animW.Value, w) + 28, Math.Max(_animH.Value, h) + 24);
        RenderJelly();

        switch (snap.Mode)
        {
            case NotchStateKind.Collapsed:
                RenderCollapsed(snap);
                break;
            case NotchStateKind.Peek:
                RenderPeek(snap);
                break;
            case NotchStateKind.Hud:
                RenderHud(snap);
                break;
            case NotchStateKind.Expanded:
                RenderExpanded(snap, w, h, colW, rowH);
                break;
        }
        SyncMatrixTimer(snap);
    }

    private void SyncMatrixTimer(IslandViewSnapshot snap)
    {
        var reduceMotion = snap.Settings.ReduceMotion ?? !NativeWin32.AnimationsEnabled();
        var shouldRun = !reduceMotion && snap.Mode == NotchStateKind.Expanded && (_bentoRefs?.MatrixDotGroups.Count ?? 0) > 0;
        if (shouldRun && !_matrixTimer.IsEnabled) _matrixTimer.Start();
        else if (!shouldRun && _matrixTimer.IsEnabled) _matrixTimer.Stop();
    }

    private void OnMatrixTimerTick(object? sender, object e)
    {
        if (_disposed || _bentoRefs is not { MatrixDotGroups.Count: > 0 } refs)
        {
            _matrixTimer.Stop();
            return;
        }
        _matrixStep = (_matrixStep + 1) % 4;
        var pattern = new[] { 1.0, 0.72, 0.34, 0.90 };
        foreach (var dots in refs.MatrixDotGroups)
        {
            for (var i = 0; i < dots.Length; i++)
            {
                dots[i].Opacity = pattern[(i + _matrixStep) % 4];
            }
        }
    }

    private (double MaxDipW, double MaxDipH, double Scale, NativeWin32.RECT Work) GetMonitorMetrics()
    {
        var work = _targetMonitorHandle != IntPtr.Zero
            ? NativeWin32.MonitorWorkAreaForHandle(_targetMonitorHandle)
            : NativeWin32.PrimaryMonitorWorkArea();
        var dpi = NativeWin32.GetDpiForMonitorAt((work.Left + work.Right) / 2, work.Top);
        if (dpi == 0) dpi = NativeWin32.GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var workDipW = Math.Max(340.0, (work.Right - work.Left) / scale);
        var workDipH = Math.Max(220.0, (work.Bottom - work.Top) / scale);
        return (Math.Max(300.0, workDipW - 28.0), Math.Max(180.0, workDipH - 16.0), scale, work);
    }

    private (double W, double H, double R, double ColWidth, double RowHeight) ComputeTargetSize(IslandViewSnapshot snap)
    {
        var (maxDipW, maxDipH, _, _) = GetMonitorMetrics();
        switch (snap.Mode)
        {
            case NotchStateKind.Peek:
                return (Math.Min(NotchGeometry.PeekWidth, maxDipW), Math.Min(NotchGeometry.PeekHeight, maxDipH), snap.Settings.ShapeStyle.PeekRadius(), BentoLayout.SmallWidth, BentoLayout.RowHeight);
            case NotchStateKind.Hud:
                return (Math.Min(NotchGeometry.HudWidth, maxDipW), Math.Min(NotchGeometry.HudHeight, maxDipH), snap.Settings.ShapeStyle.PeekRadius(), BentoLayout.SmallWidth, BentoLayout.RowHeight);
            case NotchStateKind.Expanded:
                var cols = Math.Max(1, snap.BentoPlan.TotalColumns);
                var colW = BentoLayout.EffectiveColumnWidth(cols, maxDipW, snap.IsEditMode);
                var idealW = BentoLayout.PanelWidth(cols, colW, snap.IsEditMode);
                var clampedW = Math.Min(idealW, maxDipW);
                var needHorizScroll = idealW > maxDipW + 1.0;
                var extraEditRow = (snap.IsEditMode && clampedW < 720.0) ? 32.0 : 0.0;
                var extraScrollBar = needHorizScroll ? 12.0 : 0.0;
                var maxGridH = Math.Max(180.0, maxDipH - extraEditRow - extraScrollBar);
                var rowH = BentoLayout.EffectiveRowHeight(NotchGeometry.CollapsedHeight, maxGridH, snap.IsEditMode, snap.IsTrayRowShown);
                var extraPinnedRow = (snap.IsTrayRowShown && snap.PinnedFolders.Count > 0) ? 30.0 : 0.0;
                var idealH = BentoLayout.PanelHeight(NotchGeometry.CollapsedHeight, rowH, snap.IsEditMode, snap.IsTrayRowShown)
                    + extraEditRow + extraScrollBar + extraPinnedRow;
                return (clampedW, Math.Min(idealH, maxDipH), snap.Settings.ShapeStyle.ExpandedRadius(), colW, rowH);
            default:
                var baseW = Math.Min(NotchGeometry.CollapsedWidth, maxDipW);
                var baseH = Math.Min(NotchGeometry.CollapsedHeight, maxDipH);
                var collapsedR = snap.Settings.ShapeStyle.CollapsedRadius();
                if (_pointerPressed) return (baseW * JellyTokens.PressWidth, baseH * JellyTokens.PressHeight, collapsedR, BentoLayout.SmallWidth, BentoLayout.RowHeight);
                if (_pointerInside) return (Math.Min(baseW * JellyTokens.HoverSwell, maxDipW), baseH, collapsedR, BentoLayout.SmallWidth, BentoLayout.RowHeight);
                return (baseW, baseH, collapsedR, BentoLayout.SmallWidth, BentoLayout.RowHeight);
        }
    }

    private void UpdateSurfaceStyle(IslandViewSnapshot snap)
    {
        var glass = Math.Clamp(snap.Settings.GlassAmount, 0.0, 1.0);
        var showGlass = snap.Mode == NotchStateKind.Expanded && glass > 0.02;

        if (!showGlass)
        {
            JellyPath.Fill = BrushFromHex(DesignTokens.NotchBg);
            if (snap.Mode == NotchStateKind.Peek || snap.Mode == NotchStateKind.Hud || snap.Mode == NotchStateKind.Expanded)
            {
                JellyPath.Stroke = DesignTokens.MakeShellRimBrush(0.42);
                JellyPath.StrokeThickness = 1;
            }
            else
            {
                JellyPath.Stroke = null;
                JellyPath.StrokeThickness = 0;
            }
        }
        else
        {
            JellyPath.Fill = DesignTokens.MakeGlassSurfaceBrush(glass);
            JellyPath.Stroke = DesignTokens.MakeShellRimBrush(Math.Max(0.48, glass));
            JellyPath.StrokeThickness = 1;
        }
    }

    private void ResizeWindowToEnvelope(double dipW, double dipH)
    {
        if (_disposed) return;
        try
        {
            var (_, _, scale, work) = GetMonitorMetrics();
            if (scale <= 0) scale = 1.0;
            var workW = Math.Max(320, work.Right - work.Left);
            var workH = Math.Max(200, work.Bottom - work.Top);
            var clampedDipW = Math.Min(dipW, workW / scale);
            var clampedDipH = Math.Min(dipH, workH / scale);
            var pxW = Math.Min(workW, (int)Math.Ceiling(clampedDipW * scale));
            var pxH = Math.Min(workH, (int)Math.Ceiling(clampedDipH * scale));
            var pxX = work.Left + Math.Max(0, (workW - pxW) / 2);
            var pxY = work.Top;
            var targetRect = new RectInt32(pxX, pxY, pxW, pxH);

            if (targetRect != _lastWindowRect)
            {
                _lastWindowRect = targetRect;
                AppWindow.MoveAndResize(targetRect);
            }
            if (Math.Abs(_lastEnvelopeDipW - clampedDipW) > 0.1)
            {
                _lastEnvelopeDipW = clampedDipW;
                RootGrid.Width = clampedDipW;
            }
            if (Math.Abs(_lastEnvelopeDipH - clampedDipH) > 0.1)
            {
                _lastEnvelopeDipH = clampedDipH;
                RootGrid.Height = clampedDipH;
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("NotchWindow.ResizeEnvelope", ex);
        }
    }

    private void OnCompositionRendering(object? sender, object e)
    {
        if (_disposed)
        {
            DetachRendering();
            return;
        }
        try
        {
            if (!_animating && Math.Abs(_targetLean - _animLean.Value) < 0.05 && Math.Abs(_animBulge.Value) < 0.05 && Math.Abs(_animBulge.Velocity) < 0.5)
            {
                DetachRendering();
                return;
            }
            var now = DateTime.UtcNow;
            var dt = (now - _lastRender).TotalSeconds;
            _lastRender = now;

            var isExpanded = _latest.Mode == NotchStateKind.Expanded;
            var response = isExpanded ? 0.42 : 0.32;
            var damping = isExpanded ? 0.72 : 0.64;

            var moving = _animW.Step(_targetW, dt, response, damping);
            if (now >= _heightLagUntil)
            {
                moving |= _animH.Step(_targetH, dt, response, damping);
            }
            else
            {
                moving = true;
            }
            moving |= _animR.Step(_targetR, dt, response, damping);
            moving |= _animLean.Step(_targetLean, dt, 0.28, 0.55);
            moving |= _animBulge.Step(0, dt, 0.34, 0.52);

            RenderJelly();
            if (!moving)
            {
                _animating = false;
                ResizeWindowToEnvelope(Math.Max(_targetW, _animW.Value) + 28, Math.Max(_targetH, _animH.Value) + 24);
                if (Math.Abs(_targetLean - _animLean.Value) < 0.05 && Math.Abs(_animBulge.Value) < 0.05)
                {
                    DetachRendering();
                }
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("NotchWindow.Render", ex);
            DetachRendering();
        }
    }

    private void RenderJelly()
    {
        var canvasW = RootGrid.Width > 0 ? RootGrid.Width : _targetW + 28;
        var canvasH = RootGrid.Height > 0 ? RootGrid.Height : _targetH + 16;

        var drawW = _animW.Value + (_animBulge.Value * 0.9);
        var drawH = _animH.Value + (_animBulge.Value * 0.75);

        if (Math.Abs(_lastJellyCanvasW - canvasW) < 0.01 &&
            Math.Abs(_lastJellyW - drawW) < 0.01 &&
            Math.Abs(_lastJellyH - drawH) < 0.01 &&
            Math.Abs(_lastJellyR - _animR.Value) < 0.01 &&
            Math.Abs(_lastJellyLean - _animLean.Value) < 0.01)
        {
            return;
        }

        _lastJellyCanvasW = canvasW;
        _lastJellyW = drawW;
        _lastJellyH = drawH;
        _lastJellyR = _animR.Value;
        _lastJellyLean = _animLean.Value;

        JellyPath.Width = canvasW;
        JellyPath.Height = canvasH;
        _jellyGeometry = JellyPathBuilder.UpdateOrCreate(
            _jellyGeometry,
            canvasW,
            drawW,
            drawH,
            _animR.Value,
            NotchGeometry.EarRadius,
            _animLean.Value);
        if (!ReferenceEquals(JellyPath.Data, _jellyGeometry))
        {
            JellyPath.Data = _jellyGeometry;
        }

        var clipW = Math.Max(100, _animW.Value);
        var clipH = Math.Max(24, _animH.Value);
        ContentHost.Width = clipW;
        ContentHost.Height = clipH;
        if (Math.Abs(_lastClipW - clipW) > 0.25 || Math.Abs(_lastClipH - clipH) > 0.25)
        {
            _lastClipW = clipW;
            _lastClipH = clipH;
            ContentHost.Clip = new RectangleGeometry { Rect = new Rect(0, 0, clipW, clipH) };
        }
    }

    private void RenderCollapsed(IslandViewSnapshot snap)
    {
        CollapsedLeftText.Text = snap.Wings.Left?.Text ?? "Ufuq";
        var right = snap.Wings.RightWingShown;
        CollapsedRightText.Text = right?.Text ?? string.Empty;
        CollapsedDot.Visibility = right?.IsAlert == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderPeek(IslandViewSnapshot snap)
    {
        if (snap.Peek is not { } peek) return;
        var critical = peek.Priority == PeekPriority.Critical;
        var tint = critical ? DesignTokens.StateCritical : snap.Settings.Accent.ToHex();
        PeekIcon.Glyph = critical ? "\uE7BA" : "\uEA8F";
        PeekIcon.Foreground = BrushFromHex(tint);
        PeekIconBadge.Background = BrushFromHex(tint, 36);
        PeekIconBadge.BorderBrush = BrushFromHex(tint, 72);
        PeekTitleText.Text = peek.Title;
        PeekAlertBadge.Visibility = critical ? Visibility.Visible : Visibility.Collapsed;
        PeekMessageText.Text = peek.Message;
        AutomationProperties.SetLiveSetting(PeekPanel, AutomationLiveSetting.Assertive);
        AutomationProperties.SetName(PeekPanel, peek.SpokenAnnouncement);

        if (!string.IsNullOrWhiteSpace(peek.ActionTitle) && !string.IsNullOrWhiteSpace(peek.ActionUrl))
        {
            PeekActionButton.Content = peek.ActionTitle;
            PeekActionButton.Background = BrushFromHex(DesignTokens.TextPrimary);
            PeekActionButton.Foreground = BrushFromHex(DesignTokens.NotchBg);
            PeekActionButton.Visibility = Visibility.Visible;
        }
        else
        {
            PeekActionButton.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderHud(IslandViewSnapshot snap)
    {
        if (snap.Hud is not { } hud) return;
        HudIcon.Glyph = hud.Symbol;
        HudValueText.Text = hud.Label;
        AutomationProperties.SetName(HudPanel, hud.AccessibilityLabel);
        var accentHex = snap.Settings.Accent.ToHex();
        if (_hudBarRefs is null)
        {
            var (bar, refs) = MakeProgressBarWithRefs((float)hud.Fraction, accentHex);
            _hudBarRefs = refs;
            HudBarHost.Children.Clear();
            HudBarHost.Children.Add(bar);
        }
        else
        {
            _hudBarRefs.Update((float)hud.Fraction, accentHex);
        }
    }

    private void RenderExpanded(IslandViewSnapshot snap, double targetWidth, double targetHeight, double colWidth, double rowHeight)
    {
        _lastColWidth = colWidth;
        _lastRowHeight = rowHeight;

        ExpandedPanel.Width = targetWidth;
        ExpandedRightWing.MaxWidth = targetWidth < 460.0 ? 96 : 160;
        ExpandedBodyScrollViewer.MaxHeight = Math.Max(80.0, targetHeight - NotchGeometry.CollapsedHeight);
        BentoGridScrollViewer.MaxWidth = targetWidth;
        ExpandedLeftWing.Text = snap.Wings.Left?.Text ?? "Ufuq";
        ExpandedRightWing.Text = snap.Wings.RightWingShown?.Text ?? string.Empty;

        var accentHex = snap.Settings.Accent.ToHex();
        PairIcon.Foreground = BrushFromHex(snap.IsPhoneSyncRunning ? accentHex : 0xA1A1A6u);
        if (snap.TrayItems.Count > 0)
        {
            TrayCountBadge.Text = snap.TrayItems.Count.ToString();
            TrayCountBadge.Foreground = BrushFromHex(accentHex);
            TrayCountBadge.Visibility = Visibility.Visible;
        }
        else
        {
            TrayCountBadge.Visibility = Visibility.Collapsed;
        }

        if (!snap.IsEditMode && (_draggedWidget is not null || _resizingWidget is not null))
        {
            ResetInteractionState();
        }
        else if (snap.IsEditMode && (_draggedWidget is not null || _resizingWidget is not null))
        {
            UpdateExpandedInPlace(snap, accentHex);
            return;
        }

        var structureKey = ComputeExpandedStructureKey(snap, colWidth, rowHeight, targetWidth);
        if (string.Equals(structureKey, _lastExpandedKey, StringComparison.Ordinal) && _bentoRefs is not null)
        {
            UpdateExpandedInPlace(snap, accentHex);
            return;
        }

        _lastExpandedKey = structureKey;
        var refs = new BentoLiveRefs();
        _bentoRefs = refs;

        BentoCanvas.Children.Clear();
        _tileCards.Clear();
        _tilePlacements.Clear();
        _resizePreviewOverlay = null;
        _resizePreviewLabel = null;

        var cols = Math.Max(1, snap.BentoPlan.TotalColumns);
        BentoCanvas.Width = Math.Max(1, BentoLayout.SpanWidth(cols, colWidth));
        BentoCanvas.Height = Math.Max(1, BentoLayout.SpanHeight(2, rowHeight));

        var tileRadius = Math.Max(12, snap.Settings.ShapeStyle.ExpandedRadius() - BentoLayout.Padding);

        foreach (var p in snap.BentoPlan.Placements)
        {
            var left = p.Col * (colWidth + BentoLayout.Gap);
            var top = p.Row * (rowHeight + BentoLayout.Gap);
            var cardW = BentoLayout.SpanWidth(p.Cols, colWidth);
            var cardH = BentoLayout.SpanHeight(p.Rows, rowHeight);

            var card = BuildTileCard(p, snap, colWidth, rowHeight, accentHex, tileRadius, refs);
            card.Width = cardW;
            card.Height = cardH;
            Canvas.SetLeft(card, left);
            Canvas.SetTop(card, top);
            Canvas.SetZIndex(card, 1);
            BentoCanvas.Children.Add(card);
            _tileCards[p.Widget] = card;
            _tilePlacements[p.Widget] = p;
            AutomationProperties.SetName(card, DescribeTileAccessibility(p.Widget, snap));
        }

        if (snap.IsEditMode) _focusedWidget = null;
        ApplyTileFocusVisuals(accentHex);

        TrayBar.Visibility = snap.IsTrayRowShown ? Visibility.Visible : Visibility.Collapsed;
        if (snap.IsTrayRowShown) RenderTrayRow(snap, accentHex);

        EditTrayBar.Visibility = snap.IsEditMode ? Visibility.Visible : Visibility.Collapsed;
        if (snap.IsEditMode) RenderEditBar(snap, targetWidth);
    }

    private void ResetInteractionState()
    {
        if (_draggedWidget is { } dragged && _tileCards.TryGetValue(dragged, out var dragCard))
        {
            dragCard.Opacity = 1.0;
            Canvas.SetZIndex(dragCard, 1);
            if (_tilePlacements.TryGetValue(dragged, out var p))
            {
                Canvas.SetLeft(dragCard, p.Col * (_lastColWidth + BentoLayout.Gap));
                Canvas.SetTop(dragCard, p.Row * (_lastRowHeight + BentoLayout.Gap));
            }
        }
        SetDragTargetHighlight(_dragHoverTarget, highlighted: false, _latest.Settings.Accent.ToHex());
        _draggedWidget = null;
        _dragHoverTarget = null;
        _dragMoved = false;

        if (_resizePreviewOverlay is not null)
        {
            BentoCanvas.Children.Remove(_resizePreviewOverlay);
            _resizePreviewOverlay = null;
            _resizePreviewLabel = null;
        }
        _resizingWidget = null;
        _resizePreviewSpan = null;
    }

    private void SetDragTargetHighlight(BentoWidgetId? targetId, bool highlighted, uint accentHex)
    {
        if (targetId is not { } id || !_tileCards.TryGetValue(id, out var card)) return;
        card.BorderBrush = highlighted ? BrushFromHex(accentHex, 240) : null;
        card.BorderThickness = new Thickness(highlighted ? 2 : 0);
    }

    private string ComputeExpandedStructureKey(IslandViewSnapshot snap, double colWidth, double rowHeight, double targetWidth)
    {
        var sb = new System.Text.StringBuilder(256);
        sb.Append(colWidth.ToString("F0")).Append('x').Append(rowHeight.ToString("F0")).Append('|')
          .Append(targetWidth < 720.0 ? 'N' : 'W').Append('|')
          .Append(snap.IsEditMode ? 'E' : 'V').Append('|')
          .Append(snap.IsTrayRowShown ? 'T' : '-').Append('|')
          .Append((int)snap.Settings.Accent).Append('|')
          .Append((int)snap.Settings.ShapeStyle).Append('|')
          .Append(snap.Prayer?.NextSlot.ToString() ?? "-").Append('|')
          .Append(snap.Prayer?.LocationName ?? "-").Append('|')
          .Append(snap.Prayer?.Date.ToString() ?? "-").Append('|')
          .Append(_selectedAiPeerId ?? "-").Append('|')
          .Append(_selectedAgentsPeerId ?? "-").Append('|')
          .Append(snap.StayAwake ? '1' : '0').Append('|')
          .Append((int)snap.Timer.Mode).Append(':').Append((int)snap.Timer.Phase).Append('|')
          .Append(snap.Battery.Present ? '1' : '0').Append('|');

        foreach (var p in snap.BentoPlan.Placements)
        {
            sb.Append((int)p.Widget).Append(':').Append(p.Col).Append(',').Append(p.Row).Append(',').Append(p.Cols).Append(',').Append(p.Rows).Append(';');
        }

        sb.Append('|');
        foreach (var peer in snap.LinkedPeers)
        {
            sb.Append(peer.DeviceId).Append(':').Append(peer.IsLive ? '1' : '0').Append(';');
        }

        var livePeers = snap.LinkedPeers.Where(p => p.IsLive).ToList();
        var aiPeer = _selectedAiPeerId is not null ? livePeers.FirstOrDefault(p => p.DeviceId == _selectedAiPeerId) : null;
        var usageSamples = aiPeer is not null ? aiPeer.Usage : snap.Usage;
        sb.Append('|');
        foreach (var u in usageSamples)
        {
            var resetMin = u.ResetsIn is { } r ? (int)Math.Ceiling(r.TotalMinutes) : -1;
            sb.Append(u.Provider).Append(':').Append(u.Window).Append(':').Append((int)(u.Fraction * 100)).Append(':').Append(u.Tokens ?? -1).Append(':').Append(resetMin).Append(';');
        }

        var agPeer = _selectedAgentsPeerId is not null ? livePeers.FirstOrDefault(p => p.DeviceId == _selectedAgentsPeerId) : null;
        var agents = agPeer is not null ? agPeer.Agents : snap.Agents;
        sb.Append('|');
        foreach (var a in agents)
        {
            sb.Append(a.Id).Append(':').Append((int)a.State).Append(':').Append(a.Title).Append(';');
        }

        sb.Append('|');
        foreach (var b in snap.Builds)
        {
            sb.Append(b.Id).Append(':').Append((int)b.State).Append(';');
        }

        sb.Append('|').Append(snap.NextMeeting?.Id ?? "-").Append(':')
          .Append(snap.NextMeeting is not null && snap.NextMeeting.CanJoin(DateTimeOffset.Now) ? '1' : '0').Append(':')
          .Append(snap.MediaDevices.IsMicInUse ? '1' : '0')
          .Append(snap.MediaDevices.IsCameraInUse ? '1' : '0')
          .Append(snap.MediaDevices.IsMicMuted ? '1' : '0')
          .Append(snap.MediaDevices.CanMuteMic ? '1' : '0');

        sb.Append('|').Append(snap.NowPlaying?.Title ?? "-").Append(':')
          .Append(snap.NowPlaying?.Artist ?? "-").Append(':')
          .Append(snap.NowPlaying?.ArtworkBytes?.Length ?? 0);

        sb.Append('|').Append(snap.ClipboardItems.Count);
        foreach (var c in snap.ClipboardItems) sb.Append(':').Append(c.Id).Append(':').Append(c.IsPinned ? '1' : '0');

        sb.Append('|').Append(snap.TrayItems.Count);
        foreach (var t in snap.TrayItems) sb.Append(':').Append(t.Id).Append(':').Append(t.Name);
        sb.Append("|P:").Append(snap.PinnedFolders.Count);
        foreach (var pf in snap.PinnedFolders) sb.Append(':').Append(pf);

        if (snap.IsEditMode)
        {
            sb.Append("|H:");
            foreach (var h in snap.Settings.Widgets.Hidden) sb.Append((int)h).Append(',');
        }

        return sb.ToString();
    }

    private Border BuildTileCard(
        BentoGridPlacement placement,
        IslandViewSnapshot snap,
        double colWidth,
        double rowHeight,
        uint accentHex,
        double radius,
        BentoLiveRefs refs)
    {
        var id = placement.Widget;
        uint? activeHighlightHex = id switch
        {
            BentoWidgetId.Transcribe when snap.TranscribeRecording => DesignTokens.StateCritical,
            BentoWidgetId.Agents when snap.Agents.Any(a => a.State == AgentSessionState.Waiting) => DesignTokens.StateWarning,
            _ => null,
        };

        Brush restingBorder = activeHighlightHex is uint ah
            ? BrushFromHex(ah, 120)
            : DesignTokens.MakeTileRimBrush(hovered: false);

        var border = new Border
        {
            Background = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillTileAlpha),
            BorderBrush = snap.IsEditMode ? null : restingBorder,
            BorderThickness = new Thickness(snap.IsEditMode ? 0 : 1),
            CornerRadius = new CornerRadius(radius),
            Padding = new Thickness(snap.IsEditMode ? 0 : BentoLayout.TilePadding),
        };

        if (!snap.IsEditMode)
        {
            border.PointerEntered += (_, _) =>
            {
                border.Background = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillTileHoverAlpha);
                if (activeHighlightHex is null)
                {
                    border.BorderBrush = DesignTokens.MakeTileRimBrush(hovered: true);
                }
            };
            border.PointerExited += (_, _) =>
            {
                border.Background = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillTileAlpha);
                border.BorderBrush = restingBorder;
            };
        }

        var body = id switch
        {
            BentoWidgetId.Prayer => BuildPrayerTile(snap, placement, colWidth, rowHeight, accentHex, refs),
            BentoWidgetId.Ai => BuildAiTile(snap, placement, colWidth, accentHex),
            BentoWidgetId.Agents => BuildAgentsTile(snap, placement, accentHex, refs),
            BentoWidgetId.Actions => BuildActionsTile(snap, placement, accentHex),
            BentoWidgetId.Meetings => BuildMeetingsTile(snap, placement, colWidth, accentHex),
            BentoWidgetId.Transcribe => BuildTranscribeTile(snap, placement, colWidth, accentHex, refs),
            BentoWidgetId.Timer => BuildTimerTile(snap, placement, colWidth, accentHex, refs),
            BentoWidgetId.NowPlaying => BuildNowPlayingTile(snap, placement, colWidth, rowHeight, accentHex, refs),
            BentoWidgetId.System => BuildSystemTile(snap, placement, colWidth, accentHex, refs),
            BentoWidgetId.Battery => BuildBatteryTile(snap, placement, colWidth, accentHex, refs),
            BentoWidgetId.Clipboard => BuildClipboardTile(snap, placement, accentHex),
            _ => BuildLabelTile(id.DisplayName(), "Ready"),
        };

        if (!snap.IsEditMode)
        {
            border.Child = body;
            return border;
        }

        body.IsHitTestVisible = false;
        var paddedBody = new Border
        {
            Padding = new Thickness(BentoLayout.TilePadding),
            Child = body,
        };

        var overlay = new CursorGrid
        {
            Background = BrushFromHex(0x000000, 0),
        };
        overlay.SetCursor(InputSystemCursorShape.SizeAll);
        overlay.Children.Add(paddedBody);

        var dashedOutline = new Rectangle
        {
            Stroke = BrushFromHex(accentHex, 155),
            StrokeThickness = 1.2,
            StrokeDashArray = [4, 3],
            RadiusX = radius,
            RadiusY = radius,
            IsHitTestVisible = false,
        };
        overlay.Children.Add(dashedOutline);

        var span = snap.Settings.Widgets.SpanOf(id);
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 3,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 8, 0),
        };

        var spanBtn = new Button
        {
            Content = span.Label,
            FontFamily = DesignTokens.MonoFont,
            FontSize = 9.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Padding = new Thickness(6, 2, 6, 2),
            MinWidth = 0,
            MinHeight = 0,
            CornerRadius = new CornerRadius(7),
            Background = BrushFromHex(0x16161B, 228),
            Foreground = BrushFromHex(DesignTokens.TextPrimary),
            BorderBrush = BrushFromHex(DesignTokens.TextPrimary, 36),
            BorderThickness = new Thickness(1),
        };
        ToolTipService.SetToolTip(spanBtn, "Click to cycle size · Right-click for all sizes");
        spanBtn.Click += (_, _) => _controller.CycleWidgetSpan(id);

        var flyout = new MenuFlyout();
        foreach (var choice in BentoWidgetPreferences.AllSpans)
        {
            var c = choice;
            var isCurrent = c.Cols == span.Cols && c.Rows == span.Rows;
            var item = new MenuFlyoutItem { Text = isCurrent ? $"✓ {c.Label}" : c.Label };
            item.Click += (_, _) => _controller.SetWidgetSpan(id, c);
            flyout.Items.Add(item);
        }
        flyout.Items.Add(new MenuFlyoutSeparator());
        var moveLeftItem = new MenuFlyoutItem { Text = "Move Left" };
        moveLeftItem.Click += (_, _) => _controller.MoveWidgetBy(id, -1);
        var moveRightItem = new MenuFlyoutItem { Text = "Move Right" };
        moveRightItem.Click += (_, _) => _controller.MoveWidgetBy(id, 1);
        var hideItem = new MenuFlyoutItem { Text = "Hide Widget" };
        hideItem.Click += (_, _) => _controller.ToggleWidgetHidden(id);
        flyout.Items.Add(moveLeftItem);
        flyout.Items.Add(moveRightItem);
        flyout.Items.Add(hideItem);
        spanBtn.ContextFlyout = flyout;
        overlay.ContextFlyout = flyout;

        var hideBtn = MakeMiniEditButton("\uE711", () => _controller.ToggleWidgetHidden(id), DesignTokens.StateCritical, compact: true);
        controls.Children.Add(spanBtn);
        controls.Children.Add(hideBtn);
        overlay.Children.Add(controls);

        var resizeGrip = new CursorGrid
        {
            Width = 26,
            Height = 26,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = BrushFromHex(0x000000, 0),
        };
        resizeGrip.SetCursor(InputSystemCursorShape.SizeNorthwestSoutheast);
        ToolTipService.SetToolTip(resizeGrip, "Drag corner to resize");

        var gripFig = new PathFigure { StartPoint = new Point(15, 7), IsClosed = false, IsFilled = false };
        gripFig.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(15, 15), Point2 = new Point(7, 15) });
        var gripGeom = new PathGeometry();
        gripGeom.Figures.Add(gripFig);
        resizeGrip.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = gripGeom,
            Stroke = BrushFromHex(DesignTokens.TextPrimary, 190),
            StrokeThickness = 1.8,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 18,
            Height = 18,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 5, 5),
        });

        resizeGrip.PointerPressed += (_, e) =>
        {
            var props = e.GetCurrentPoint(resizeGrip).Properties;
            if (!props.IsLeftButtonPressed) return;
            e.Handled = true;
            resizeGrip.CapturePointer(e.Pointer);

            _resizingWidget = id;
            _resizeStartPoint = e.GetCurrentPoint(BentoCanvas).Position;
            _resizeBaseW = BentoLayout.SpanWidth(placement.Cols, colWidth);
            _resizeBaseH = BentoLayout.SpanHeight(placement.Rows, rowHeight);
            _resizePreviewSpan = new BentoWidgetSpan(placement.Cols, placement.Rows);

            var lbl = new TextBlock
            {
                Text = _resizePreviewSpan.Value.Label,
                FontFamily = DesignTokens.DisplayFont,
                FontSize = 11.5,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = BrushFromHex(DesignTokens.NotchBg),
            };
            _resizePreviewLabel = lbl;

            var badge = new Border
            {
                Background = BrushFromHex(accentHex),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 4, 9, 4),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = lbl,
            };

            var preview = new Border
            {
                Width = _resizeBaseW,
                Height = _resizeBaseH,
                CornerRadius = new CornerRadius(radius),
                Background = BrushFromHex(accentHex, 28),
                BorderBrush = BrushFromHex(accentHex, 235),
                BorderThickness = new Thickness(2),
                IsHitTestVisible = false,
                Child = badge,
            };
            _resizePreviewOverlay = preview;
            Canvas.SetLeft(preview, placement.Col * (colWidth + BentoLayout.Gap));
            Canvas.SetTop(preview, placement.Row * (rowHeight + BentoLayout.Gap));
            Canvas.SetZIndex(preview, 100);
            BentoCanvas.Children.Add(preview);
        };

        resizeGrip.PointerMoved += (_, e) =>
        {
            if (_resizingWidget != id || _resizePreviewOverlay is null || _resizePreviewLabel is null) return;
            e.Handled = true;
            var cur = e.GetCurrentPoint(BentoCanvas).Position;
            var nextSpan = BentoLayout.SpanFromCornerDrag(
                _resizeBaseW,
                _resizeBaseH,
                cur.X - _resizeStartPoint.X,
                cur.Y - _resizeStartPoint.Y,
                _lastColWidth,
                _lastRowHeight);
            _resizePreviewSpan = nextSpan;

            var pw = BentoLayout.SpanWidth(nextSpan.Cols, _lastColWidth);
            var ph = BentoLayout.SpanHeight(nextSpan.Rows, _lastRowHeight);
            _resizePreviewOverlay.Width = pw;
            _resizePreviewOverlay.Height = ph;
            _resizePreviewLabel.Text = nextSpan.Label;
        };

        void FinishResize(PointerRoutedEventArgs e)
        {
            if (_resizingWidget != id) return;
            e.Handled = true;
            try { resizeGrip.ReleasePointerCapture(e.Pointer); } catch { }
            var chosen = _resizePreviewSpan;
            ResetInteractionState();
            if (chosen is { } next && (next.Cols != placement.Cols || next.Rows != placement.Rows))
            {
                _controller.SetWidgetSpan(id, next);
            }
            else
            {
                ApplySnapshot(_controller.Current, immediate: false);
            }
        }

        resizeGrip.PointerReleased += (_, e) => FinishResize(e);
        resizeGrip.PointerCaptureLost += (_, e) => FinishResize(e);
        overlay.Children.Add(resizeGrip);

        overlay.PointerPressed += (_, e) =>
        {
            if (_resizingWidget is not null) return;
            var props = e.GetCurrentPoint(overlay).Properties;
            if (!props.IsLeftButtonPressed) return;
            e.Handled = true;
            overlay.CapturePointer(e.Pointer);

            _draggedWidget = id;
            _dragHoverTarget = null;
            _dragMoved = false;
            _dragStartPoint = e.GetCurrentPoint(BentoCanvas).Position;
            _dragCardStartLeft = placement.Col * (colWidth + BentoLayout.Gap);
            _dragCardStartTop = placement.Row * (rowHeight + BentoLayout.Gap);
        };

        overlay.PointerMoved += (_, e) =>
        {
            if (_draggedWidget != id) return;
            e.Handled = true;
            var cur = e.GetCurrentPoint(BentoCanvas).Position;
            var dx = cur.X - _dragStartPoint.X;
            var dy = cur.Y - _dragStartPoint.Y;
            if (!_dragMoved)
            {
                if ((dx * dx) + (dy * dy) < 16.0) return;
                _dragMoved = true;
                border.Opacity = 0.86;
                Canvas.SetZIndex(border, 50);
            }

            Canvas.SetLeft(border, _dragCardStartLeft + dx);
            Canvas.SetTop(border, _dragCardStartTop + dy);

            BentoWidgetId? nextHover = null;
            foreach (var (otherId, otherP) in _tilePlacements)
            {
                if (otherId == id) continue;
                var ox = otherP.Col * (_lastColWidth + BentoLayout.Gap);
                var oy = otherP.Row * (_lastRowHeight + BentoLayout.Gap);
                var ow = BentoLayout.SpanWidth(otherP.Cols, _lastColWidth);
                var oh = BentoLayout.SpanHeight(otherP.Rows, _lastRowHeight);
                if (cur.X >= ox && cur.X <= ox + ow && cur.Y >= oy && cur.Y <= oy + oh)
                {
                    nextHover = otherId;
                    break;
                }
            }
            if (_dragHoverTarget != nextHover)
            {
                SetDragTargetHighlight(_dragHoverTarget, highlighted: false, accentHex);
                _dragHoverTarget = nextHover;
                SetDragTargetHighlight(_dragHoverTarget, highlighted: true, accentHex);
            }
        };

        void FinishDrag(PointerRoutedEventArgs e)
        {
            if (_draggedWidget != id) return;
            e.Handled = true;
            try { overlay.ReleasePointerCapture(e.Pointer); } catch { }
            var hovered = _dragHoverTarget;
            var moved = _dragMoved;
            ResetInteractionState();
            if (moved && hovered is { } target && target != id)
            {
                _controller.MoveWidgetTo(id, target);
            }
            else
            {
                ApplySnapshot(_controller.Current, immediate: false);
            }
        }

        overlay.PointerReleased += (_, e) => FinishDrag(e);
        overlay.PointerCaptureLost += (_, e) => FinishDrag(e);

        border.Child = overlay;
        return border;
    }

    private static Button MakeMiniEditButton(string glyph, Action onClick, uint fgHex = 0xFFFFFFu, bool compact = false)
    {
        var btn = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = compact ? 8 : 9, Foreground = BrushFromHex(fgHex) },
            Padding = compact ? new Thickness(3, 2, 3, 2) : new Thickness(5, 3, 5, 3),
            CornerRadius = new CornerRadius(6),
            Background = BrushFromHex(0x1C1C22, 210),
            BorderThickness = new Thickness(0),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private BitmapImage? GetCachedArtwork(NowPlayingInfo? np)
    {
        if (np?.ArtworkBytes is not { Length: > 0 } bytes) return null;
        var key = $"{np.Title}|{np.Artist}|{bytes.Length}";
        if (key == _cachedArtKey && _cachedArtImage is not null) return _cachedArtImage;

        _cachedArtKey = key;
        var bmp = new BitmapImage();
        _cachedArtImage = bmp;
        _ = LoadBitmapAsync(bmp, bytes);
        return bmp;
    }

    private static async Task LoadBitmapAsync(BitmapImage bmp, byte[] bytes)
    {
        try
        {
            using var ms = new InMemoryRandomAccessStream();
            await ms.WriteAsync(bytes.AsBuffer());
            ms.Seek(0);
            await bmp.SetSourceAsync(ms);
        }
        catch { }
    }

    private void RenderTrayRow(IslandViewSnapshot snap, uint accentHex)
    {
        TrayItemsPanel.Children.Clear();
        TrayZipButton.IsEnabled = snap.TrayItems.Count > 0;
        TrayClearButton.IsEnabled = snap.TrayItems.Count > 0;
        TrayPdfButton.IsEnabled = snap.TrayItems.Any(i => i.Kind == TrayItemKind.File && TrayFileFormat.IsImage(i.Path));

        if (snap.TrayItems.Count == 0)
        {
            TrayItemsPanel.Children.Add(new TextBlock
            {
                Text = "Drop files here or click Add to stage, OCR, convert, or drag out",
                Foreground = BrushFromHex(0x8E8E93),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else
        {
            foreach (var item in snap.TrayItems)
            {
                var captured = item;
                var card = new Button
                {
                    Width = 98,
                    Height = 76,
                    Padding = new Thickness(6, 5, 6, 4),
                    CornerRadius = new CornerRadius(12),
                    Background = BrushFromHex(0xFFFFFF, 22),
                    BorderBrush = BrushFromHex(0xFFFFFF, 24),
                    BorderThickness = new Thickness(1),
                    CanDrag = true,
                };
                card.DragStarting += async (_, args) =>
                {
                    var def = args.GetDeferral();
                    try
                    {
                        IStorageItem? st = captured.Kind == TrayItemKind.Folder && Directory.Exists(captured.Path)
                            ? await StorageFolder.GetFolderFromPathAsync(captured.Path)
                            : (File.Exists(captured.Path) ? await StorageFile.GetFileFromPathAsync(captured.Path) : null);
                        if (st is not null)
                        {
                            args.Data.RequestedOperation = DataPackageOperation.Copy | DataPackageOperation.Move;
                            args.Data.SetStorageItems([st]);
                        }
                    }
                    catch { }
                    finally { def.Complete(); }
                };

                var sp = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
                var previewHost = new Border
                {
                    Width = 34,
                    Height = 34,
                    CornerRadius = new CornerRadius(8),
                    Background = BrushFromHex(0xFFFFFF, 14),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new FontIcon
                    {
                        Glyph = TrayItemGlyph(captured),
                        FontSize = 17,
                        Foreground = BrushFromHex(accentHex),
                    },
                };

                if (captured.Kind == TrayItemKind.File)
                {
                    var cached = TrayThumbnailCache.GetOrLoad(captured.Path, bmp =>
                    {
                        if (!_disposed)
                        {
                            previewHost.Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
                        }
                    });
                    if (cached is not null)
                    {
                        previewHost.Child = new Image { Source = cached, Stretch = Stretch.UniformToFill };
                    }
                }

                sp.Children.Add(previewHost);
                sp.Children.Add(new TextBlock
                {
                    Text = captured.Name,
                    Foreground = BrushFromHex(0xFFFFFF),
                    FontSize = 10,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 84,
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
                var sizeText = captured.Kind == TrayItemKind.Folder ? "Folder" : TrayFileFormat.FormatSize(captured.Size);
                if (!string.IsNullOrEmpty(sizeText))
                {
                    sp.Children.Add(new TextBlock
                    {
                        Text = sizeText,
                        Foreground = BrushFromHex(DesignTokens.TextMuted),
                        FontFamily = DesignTokens.MonoFont,
                        FontSize = 8.5,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    });
                }

                card.Content = sp;
                ToolTipService.SetToolTip(card, $"{captured.Name}\nClick to open · Drag out to any app · Right-click for tools");
                card.Click += (_, _) => _controller.OpenTrayItem(captured.Id);
                card.ContextFlyout = BuildTrayItemMenu(captured, snap.PinnedFolders);
                TrayItemsPanel.Children.Add(card);
            }
        }

        // Pinned Folders strip
        PinnedFoldersPanel.Children.Clear();
        if (snap.PinnedFolders.Count > 0)
        {
            PinnedFoldersScroll.Visibility = Visibility.Visible;
            foreach (var folder in snap.PinnedFolders)
            {
                var capturedFolder = folder;
                var label = System.IO.Path.GetFileName(capturedFolder.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
                if (string.IsNullOrWhiteSpace(label)) label = capturedFolder;
                var chip = new Button
                {
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 5,
                        Children =
                        {
                            new FontIcon { Glyph = "\uE8B7", FontSize = 10.5, Foreground = BrushFromHex(accentHex) },
                            new TextBlock { Text = label, FontSize = 10, Foreground = BrushFromHex(DesignTokens.TextPrimary) },
                        },
                    },
                    Padding = new Thickness(8, 3, 8, 3),
                    CornerRadius = new CornerRadius(9),
                    Background = BrushFromHex(0xFFFFFF, 16),
                    BorderBrush = BrushFromHex(0xFFFFFF, 24),
                    BorderThickness = new Thickness(1),
                    AllowDrop = true,
                };
                chip.Click += (_, _) => TrayHookHelpers.OpenPath(capturedFolder);
                chip.DragOver += (_, e) =>
                {
                    if (e.DataView.Contains(StandardDataFormats.StorageItems)) e.AcceptedOperation = DataPackageOperation.Copy;
                };
                chip.Drop += async (_, e) =>
                {
                    try
                    {
                        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
                        var dropped = await e.DataView.GetStorageItemsAsync();
                        foreach (var di in dropped)
                        {
                            if (!string.IsNullOrWhiteSpace(di.Path) && File.Exists(di.Path))
                            {
                                TrayPowerTools.CopyOrMoveToFolder(di.Path, capturedFolder, move: false);
                            }
                        }
                    }
                    catch { }
                };
                var pfMenu = new MenuFlyout();
                var openPf = new MenuFlyoutItem { Text = "Open Folder" };
                openPf.Click += (_, _) => TrayHookHelpers.OpenPath(capturedFolder);
                var unpinPf = new MenuFlyoutItem { Text = "Unpin Folder" };
                unpinPf.Click += (_, _) => _controller.UnpinFolder(capturedFolder);
                pfMenu.Items.Add(openPf);
                pfMenu.Items.Add(unpinPf);
                chip.ContextFlyout = pfMenu;
                PinnedFoldersPanel.Children.Add(chip);
            }
        }
        else
        {
            PinnedFoldersScroll.Visibility = Visibility.Collapsed;
        }
    }

    private MenuFlyout BuildTrayItemMenu(TrayItem item, IReadOnlyList<string> pinnedFolders)
    {
        var menu = new MenuFlyout();
        var mOpen = new MenuFlyoutItem { Text = "Open" };
        mOpen.Click += (_, _) => _controller.OpenTrayItem(item.Id);
        var mRev = new MenuFlyoutItem { Text = "Reveal in Explorer" };
        mRev.Click += (_, _) => _controller.RevealTrayItem(item.Id);
        var mShare = new MenuFlyoutItem { Text = "Share (Windows Share)…" };
        mShare.Click += (_, _) =>
        {
            if (!TrayPowerTools.ShowWindowsShareSheet(_hwnd, [item.Path]))
            {
                _controller.RevealTrayItem(item.Id);
            }
        };
        var mRename = new MenuFlyoutItem { Text = "Rename…" };
        mRename.Click += (_, _) => _ = PromptRenameTrayItemAsync(item);

        menu.Items.Add(mOpen);
        menu.Items.Add(mRev);
        menu.Items.Add(mShare);
        menu.Items.Add(mRename);

        if (item.Kind == TrayItemKind.File)
        {
            var mBeam = new MenuFlyoutItem { Text = "Beam to Phone / Mac" };
            mBeam.Click += (_, _) => _controller.BeamTrayItemToPhone(item.Id);
            menu.Items.Add(mBeam);

            if (TrayFileFormat.IsImage(item.Path))
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                var mOcr = new MenuFlyoutItem { Text = "Copy Text (OCR)" };
                mOcr.Click += (_, _) => _ = _controller.OcrTrayItemAsync(item.Id);
                var mPng = new MenuFlyoutItem { Text = "Convert to PNG" };
                mPng.Click += (_, _) => _ = _controller.ConvertTrayImageAsync(item.Id, "png");
                var mJpg = new MenuFlyoutItem { Text = "Convert to JPEG" };
                mJpg.Click += (_, _) => _ = _controller.ConvertTrayImageAsync(item.Id, "jpg");
                var mBmp = new MenuFlyoutItem { Text = "Convert to BMP" };
                mBmp.Click += (_, _) => _ = _controller.ConvertTrayImageAsync(item.Id, "bmp");
                var mResize = new MenuFlyoutItem { Text = "Compress & Resize (Web)" };
                mResize.Click += (_, _) => _ = _controller.ResizeCompressTrayImageAsync(item.Id);
                var mNoBg = new MenuFlyoutItem { Text = "Remove Background (PNG)" };
                mNoBg.Click += (_, _) => _ = _controller.RemoveTrayImageBackgroundAsync(item.Id);
                menu.Items.Add(mOcr);
                menu.Items.Add(mPng);
                menu.Items.Add(mJpg);
                menu.Items.Add(mBmp);
                menu.Items.Add(mResize);
                menu.Items.Add(mNoBg);
            }
            else if (TrayFileFormat.IsVideo(item.Path))
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                var mVid = new MenuFlyoutItem { Text = "Compress Video (720p MP4)" };
                mVid.Click += (_, _) => _ = _controller.CompressTrayVideoAsync(item.Id);
                menu.Items.Add(mVid);
            }

            if (pinnedFolders.Count > 0)
            {
                var sub = new MenuFlyoutSubItem { Text = "Copy to Pinned Folder" };
                foreach (var pf in pinnedFolders)
                {
                    var folder = pf;
                    var fname = System.IO.Path.GetFileName(folder.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
                    var pfItem = new MenuFlyoutItem { Text = string.IsNullOrWhiteSpace(fname) ? folder : fname };
                    pfItem.Click += (_, _) => _controller.SendTrayItemToPinnedFolder(item.Id, folder, move: false);
                    sub.Items.Add(pfItem);
                }
                menu.Items.Add(sub);
            }
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        var mRem = new MenuFlyoutItem { Text = "Remove" };
        mRem.Click += (_, _) => _controller.RemoveTrayItem(item.Id);
        menu.Items.Add(mRem);
        return menu;
    }

    private async Task PromptRenameTrayItemAsync(TrayItem item)
    {
        if (Content?.XamlRoot is not { } xamlRoot) return;
        _pickerOpen = true;
        try
        {
            var box = new TextBox { Text = item.Name, SelectionStart = 0, SelectionLength = System.IO.Path.GetFileNameWithoutExtension(item.Name).Length };
            var dlg = new ContentDialog
            {
                Title = "Rename item",
                Content = box,
                PrimaryButtonText = "Rename",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = ElementTheme.Dark,
                XamlRoot = xamlRoot,
            };
            var res = await dlg.ShowAsync();
            if (res == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(box.Text))
            {
                _controller.RenameTrayItem(item.Id, box.Text);
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("NotchWindow.RenameTray", ex);
        }
        finally
        {
            _pickerOpen = false;
        }
    }

    private static string TrayItemGlyph(TrayItem item)
    {
        if (item.Kind == TrayItemKind.Folder) return "\uE8B7";
        if (TrayFileFormat.IsImage(item.Path)) return "\uEB9F";
        if (TrayFileFormat.IsVideo(item.Path)) return "\uE714";
        if (TrayFileFormat.IsAudio(item.Path)) return "\uE8D6";
        if (TrayFileFormat.IsPdf(item.Path)) return "\uEA90";
        return "\uE8A5";
    }

    private void RenderEditBar(IslandViewSnapshot snap, double targetWidth)
    {
        var narrow = targetWidth < 720.0;
        if (narrow)
        {
            Grid.SetRow(EditActionButtons, 1);
            Grid.SetColumn(EditActionButtons, 0);
            Grid.SetColumnSpan(EditActionButtons, 4);
            EditActionButtons.HorizontalAlignment = HorizontalAlignment.Right;
            EditActionButtons.Margin = new Thickness(0, 6, 0, 0);
        }
        else
        {
            Grid.SetRow(EditActionButtons, 0);
            Grid.SetColumn(EditActionButtons, 3);
            Grid.SetColumnSpan(EditActionButtons, 1);
            EditActionButtons.HorizontalAlignment = HorizontalAlignment.Left;
            EditActionButtons.Margin = new Thickness(0);
        }

        EditDoneButton.Background = BrushFromHex(DesignTokens.TextPrimary);
        EditDoneButton.Foreground = BrushFromHex(DesignTokens.NotchBg);

        AccentDotsPanel.Children.Clear();
        foreach (var accent in Enum.GetValues<UfuqAccent>())
        {
            var active = snap.Settings.Accent == accent;
            var btn = new Button
            {
                Width = 18,
                Height = 18,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(9),
                Background = BrushFromHex(accent.ToHex()),
                BorderBrush = BrushFromHex(0xFFFFFF, (byte)(active ? 255 : 0)),
                BorderThickness = new Thickness(active ? 2 : 0),
            };
            btn.Click += (_, _) => _controller.UpdateSettings(snap.Settings with { Accent = accent });
            AccentDotsPanel.Children.Add(btn);
        }

        ShapeChipsPanel.Children.Clear();
        foreach (var shape in Enum.GetValues<UfuqShapeStyle>())
        {
            var active = snap.Settings.ShapeStyle == shape;
            var btn = new Button
            {
                Content = shape.ToString(),
                FontSize = 10,
                Padding = new Thickness(7, 3, 7, 3),
                CornerRadius = new CornerRadius(6),
                Background = active ? BrushFromHex(snap.Settings.Accent.ToHex()) : BrushFromHex(0xFFFFFF, 25),
                Foreground = BrushFromHex(active ? 0x000000u : 0xFFFFFFu),
            };
            btn.Click += (_, _) => _controller.UpdateSettings(snap.Settings with { ShapeStyle = shape });
            ShapeChipsPanel.Children.Add(btn);
        }

        HiddenWidgetsPanel.Children.Clear();
        foreach (var hiddenId in snap.Settings.Widgets.Hidden)
        {
            var restore = new Button
            {
                Content = $"+ {hiddenId.DisplayName()}",
                FontSize = 10,
                Padding = new Thickness(7, 3, 7, 3),
                CornerRadius = new CornerRadius(6),
                Background = BrushFromHex(0xFFFFFF, 25),
                Foreground = BrushFromHex(0xFFFFFF),
            };
            restore.Click += (_, _) => _controller.ToggleWidgetHidden(hiddenId);
            HiddenWidgetsPanel.Children.Add(restore);
        }

        var hasHidden = snap.Settings.Widgets.Hidden.Count > 0;
        HiddenWidgetsScroll.Visibility = hasHidden ? Visibility.Visible : Visibility.Collapsed;
        EditHintText.Visibility = hasHidden ? Visibility.Collapsed : Visibility.Visible;
        EditShowAllButton.Visibility = hasHidden ? Visibility.Visible : Visibility.Collapsed;
    }

    // Pointer, Drag & Drop, Hover & Click-outside handling

    private void OnRootDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            if (_latest.Mode == NotchStateKind.Collapsed) _controller.PillClicked();
        }
    }

    private async void OnRootDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items.Select(i => i.Path).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            if (paths.Count > 0)
            {
                if (!(_latest.Settings.ReduceMotion ?? !NativeWin32.AnimationsEnabled()))
                {
                    _animBulge.Velocity += 140.0;
                    _animating = true;
                    EnsureRenderingAttached();
                }
                FeedbackEngine.Play(FeedbackKind.SoftClick, _latest.Settings.FeedbackSoundsEnabled);
                _controller.AddTrayPaths(paths);
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("NotchWindow.Drop", ex);
        }
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _pointerInside = true;
        SafeCancelDispose(ref _hoverCloseCts);
        if (_latest.Mode == NotchStateKind.Peek)
        {
            _controller.PeekHold(true);
            return;
        }
        if (_latest.Mode == NotchStateKind.Collapsed)
        {
            ApplySnapshot(_latest, immediate: false);
            if (_latest.Settings.HoverToOpen)
            {
                SafeCancelDispose(ref _hoverOpenCts);
                var cts = new CancellationTokenSource();
                var token = cts.Token;
                _hoverOpenCts = cts;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(JellyTokens.HoverOpenDelayMs, token);
                        TryOnUi(() => _controller.HoverEntered());
                    }
                    catch (OperationCanceledException) { }
                });
            }
        }
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_latest.Mode != NotchStateKind.Collapsed) return;
        var pt = e.GetCurrentPoint(RootGrid).Position;
        var mid = RootGrid.Width / 2.0;
        _pointerRelX = pt.X - mid;
        var unit = Math.Clamp(_pointerRelX / Math.Max(_targetW / 2.0, 1.0), -1.0, 1.0);
        _targetLean = (_latest.Settings.ReduceMotion ?? !NativeWin32.AnimationsEnabled()) ? 0 : unit * JellyTokens.MaxLean;
        if (Math.Abs(_targetLean - _animLean.Value) >= 0.05)
        {
            EnsureRenderingAttached();
        }
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerInside = false;
        _pointerPressed = false;
        _targetLean = 0;
        if (Math.Abs(_animLean.Value) >= 0.05)
        {
            EnsureRenderingAttached();
        }
        SafeCancelDispose(ref _hoverOpenCts);
        if (_latest.Mode == NotchStateKind.Peek)
        {
            _controller.PeekHold(false);
            return;
        }
        if (_latest.Mode == NotchStateKind.Expanded && _latest.ExpandOrigin == ExpandOrigin.Hover && !_latest.IsEditMode)
        {
            SafeCancelDispose(ref _hoverCloseCts);
            var cts = new CancellationTokenSource();
            var token = cts.Token;
            _hoverCloseCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(JellyTokens.HoverCloseDelayMs, token);
                    if (!IsCursorInsideActiveBody())
                    {
                        TryOnUi(() => _controller.HoverExited());
                    }
                }
                catch (OperationCanceledException) { }
            });
        }
        else if (_latest.Mode == NotchStateKind.Collapsed)
        {
            ApplySnapshot(_latest, immediate: false);
        }
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_latest.Mode == NotchStateKind.Collapsed)
        {
            _pointerPressed = true;
            ApplySnapshot(_latest, immediate: false);
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _pointerPressed = false;
        if (_latest.Mode == NotchStateKind.Collapsed) _controller.PillClicked();
        else if (_latest.Mode == NotchStateKind.Peek) _controller.PeekDismiss();
    }

    private void OnRootPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_latest.Mode != NotchStateKind.Collapsed) return;
        var props = e.GetCurrentPoint(RootGrid).Properties;
        var delta = props.MouseWheelDelta;
        if (delta == 0) return;

        if (!(_latest.Settings.ReduceMotion ?? !NativeWin32.AnimationsEnabled()))
        {
            _animLean.Velocity += Math.Sign(delta) * 95.0;
            _targetLean = 0;
            _animating = true;
            EnsureRenderingAttached();
        }

        var now = DateTime.UtcNow;
        if ((now - _lastWheelSwipeAt).TotalMilliseconds >= 260)
        {
            _lastWheelSwipeAt = now;
            _controller.SwipeCollapsed(delta > 0 ? 1 : -1);
        }
        e.Handled = true;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            _focusedWidget = null;
            _controller.Escape();
            e.Handled = true;
            return;
        }

        if (_latest.Mode != NotchStateKind.Expanded || _latest.IsEditMode) return;
        if (_latest.BentoPlan.Placements.Count == 0) return;

        switch (e.Key)
        {
            case VirtualKey.Right:
            case VirtualKey.Tab:
                MoveTileFocus(+1, vertical: false);
                e.Handled = true;
                break;
            case VirtualKey.Left:
                MoveTileFocus(-1, vertical: false);
                e.Handled = true;
                break;
            case VirtualKey.Down:
                MoveTileFocus(+1, vertical: true);
                e.Handled = true;
                break;
            case VirtualKey.Up:
                MoveTileFocus(-1, vertical: true);
                e.Handled = true;
                break;
            case VirtualKey.Enter:
            case VirtualKey.Space:
                if (_focusedWidget is { } focused)
                {
                    TriggerFocusedTileAction(focused);
                    e.Handled = true;
                }
                break;
        }
    }

    private void MoveTileFocus(int delta, bool vertical)
    {
        var ordered = _latest.BentoPlan.Placements
            .OrderBy(p => p.Row)
            .ThenBy(p => p.Col)
            .ToList();
        if (ordered.Count == 0) return;

        if (_focusedWidget is not { } current || ordered.All(p => p.Widget != current))
        {
            _focusedWidget = ordered[0].Widget;
        }
        else if (vertical)
        {
            var curP = ordered.First(p => p.Widget == current);
            var targetRow = curP.Row == 0 ? 1 : 0;
            var rowCandidate = ordered
                .Where(p => p.Row == targetRow)
                .OrderBy(p => Math.Abs(p.Col - curP.Col))
                .FirstOrDefault();
            _focusedWidget = rowCandidate is not null
                ? rowCandidate.Widget
                : ordered[(ordered.FindIndex(p => p.Widget == current) + delta + ordered.Count) % ordered.Count].Widget;
        }
        else
        {
            var idx = ordered.FindIndex(p => p.Widget == current);
            _focusedWidget = ordered[(idx + delta + ordered.Count) % ordered.Count].Widget;
        }

        FeedbackEngine.Play(FeedbackKind.SoftClick, _latest.Settings.FeedbackSoundsEnabled);
        ApplyTileFocusVisuals(_latest.Settings.Accent.ToHex());
    }

    private void ApplyTileFocusVisuals(uint accentHex)
    {
        if (_latest.IsEditMode) return;
        foreach (var (id, card) in _tileCards)
        {
            if (_focusedWidget == id)
            {
                card.BorderBrush = BrushFromHex(accentHex, 235);
                card.BorderThickness = new Thickness(2);
            }
            else
            {
                card.BorderBrush = DesignTokens.MakeTileRimBrush(hovered: false);
                card.BorderThickness = new Thickness(1);
            }
        }
    }

    private void TriggerFocusedTileAction(BentoWidgetId id)
    {
        switch (id)
        {
            case BentoWidgetId.Timer:
                _controller.ToggleTimer();
                break;
            case BentoWidgetId.NowPlaying:
                _ = _controller.ToggleMediaPlayPauseAsync();
                break;
            case BentoWidgetId.System:
                _controller.ToggleStayAwake();
                break;
            case BentoWidgetId.Transcribe:
                _ = _controller.ToggleTranscribeAsync();
                break;
            case BentoWidgetId.Meetings:
                if (_latest.NextMeeting is { } m && m.CanJoin(DateTimeOffset.Now) && !string.IsNullOrWhiteSpace(m.JoinUrl))
                {
                    TrayHookHelpers.OpenPath(m.JoinUrl);
                }
                else
                {
                    _controller.ToggleMicMute();
                }
                break;
            case BentoWidgetId.Clipboard:
                if (_latest.ClipboardItems.Count > 0)
                {
                    _controller.CopyClipboardEntry(_latest.ClipboardItems[0].Id);
                }
                break;
            case BentoWidgetId.Ai:
                _controller.RequestRefreshUsage();
                break;
        }
    }

    private static string DescribeTileAccessibility(BentoWidgetId id, IslandViewSnapshot snap) => id switch
    {
        BentoWidgetId.Prayer => snap.Prayer is { } p ? $"Prayer Times. Next {p.Next.DisplayName}." : "Prayer Times.",
        BentoWidgetId.Timer => $"Pomodoro Timer. {snap.Timer.PhaseLabel}, {snap.Timer.Formatted}. Press Enter to start or pause.",
        BentoWidgetId.NowPlaying => snap.NowPlaying is { } np ? $"Now Playing. {np.Title} by {np.Artist}. Press Enter to play or pause." : "Now Playing.",
        BentoWidgetId.System => $"System. CPU {(int)Math.Round(snap.CpuPercent)} percent, RAM {(int)Math.Round(snap.RamPercent)} percent. Press Enter to toggle Stay Awake.",
        BentoWidgetId.Battery => $"Battery. {snap.Battery.Percent} percent.",
        BentoWidgetId.Transcribe => $"Voice Notes. {(snap.TranscribeRecording ? "Recording" : "Ready")}. Press Enter to toggle.",
        BentoWidgetId.Meetings => snap.NextMeeting is { } m ? $"Meetings. {m.Title}." : "Meetings and microphone status.",
        BentoWidgetId.Clipboard => $"Clipboard. {snap.ClipboardItems.Count} saved items.",
        _ => id.DisplayName(),
    };

    private void OnPeekActionClicked(object sender, RoutedEventArgs e)
    {
        if (_latest.Peek?.ActionUrl is { } url) TrayHookHelpers.OpenPath(url);
        _controller.PeekDismiss();
    }

    private void OnTrayToggleClicked(object sender, RoutedEventArgs e) => _controller.ToggleTrayRow();
    private void OnPairClicked(object sender, RoutedEventArgs e) => _controller.RequestOpenPairing();
    private void OnEditClicked(object sender, RoutedEventArgs e) => _controller.ToggleEditMode();
    private void OnEditDoneClicked(object sender, RoutedEventArgs e) => _controller.ToggleEditMode();
    private void OnEditShowAllClicked(object sender, RoutedEventArgs e) => _controller.ShowAllWidgets();
    private void OnEditResetClicked(object sender, RoutedEventArgs e) => _controller.ResetWidgets();
    private void OnSettingsClicked(object sender, RoutedEventArgs e) => _controller.RequestOpenSettings();
    private void OnTrayZipClicked(object sender, RoutedEventArgs e) => _ = _controller.ZipTrayAsync();
    private void OnTrayPdfClicked(object sender, RoutedEventArgs e) => _ = _controller.CombineTrayImagesToPdfAsync();
    private void OnTrayScreenOcrClicked(object sender, RoutedEventArgs e)
    {
        _controller.ClickedOutside();
        _ = _controller.CaptureScreenOcrAsync();
    }
    private void OnTrayClearClicked(object sender, RoutedEventArgs e) => _controller.ClearTray();

    private async void OnTrayPinFolderClicked(object sender, RoutedEventArgs e)
    {
        _pickerOpen = true;
        try
        {
            var picker = new FolderPicker();
            InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeFilter.Add("*");
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null && !string.IsNullOrWhiteSpace(folder.Path))
            {
                _controller.PinFolder(folder.Path);
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("NotchWindow.PinFolder", ex);
        }
        finally
        {
            _pickerOpen = false;
        }
    }

    private async void OnTrayAddClicked(object sender, RoutedEventArgs e)
    {
        _pickerOpen = true;
        try
        {
            var picker = new FileOpenPicker();
            InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeFilter.Add("*");
            var files = await picker.PickMultipleFilesAsync();
            if (files is not null && files.Count > 0)
            {
                _controller.AddTrayPaths(files.Select(f => f.Path));
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("NotchWindow.TrayAdd", ex);
        }
        finally
        {
            _pickerOpen = false;
        }
    }

    private void UpdateHoverGuard(IslandViewSnapshot snap)
    {
        if (snap.Mode == NotchStateKind.Expanded && snap.ExpandOrigin == ExpandOrigin.Hover && !snap.IsEditMode)
        {
            if (_hoverGuardCts is not null) return;
            var cts = new CancellationTokenSource();
            var token = cts.Token;
            _hoverGuardCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    var outsideTicks = 0;
                    while (!token.IsCancellationRequested)
                    {
                        await Task.Delay(120, token);
                        if (!IsCursorInsideActiveBody())
                        {
                            outsideTicks++;
                            if (outsideTicks >= 2)
                            {
                                TryOnUi(() => _controller.HoverExited());
                                break;
                            }
                        }
                        else
                        {
                            outsideTicks = 0;
                        }
                    }
                }
                catch (OperationCanceledException) { }
            });
        }
        else
        {
            SafeCancelDispose(ref _hoverGuardCts);
        }
    }

    private bool IsCursorInsideActiveBody()
    {
        if (_disposed || !NativeWin32.GetCursorPos(out var pt) || !NativeWin32.GetWindowRect(_hwnd, out var rect)) return false;
        var dpi = NativeWin32.GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var safeW = Volatile.Read(ref _safeBodyW);
        var safeH = Volatile.Read(ref _safeBodyH);
        var bodyW = (int)Math.Ceiling(safeW * scale);
        var bodyH = (int)Math.Ceiling(safeH * scale);
        var midX = (rect.Left + rect.Right) / 2;
        var margin = (int)Math.Ceiling(6 * scale);
        return pt.X >= midX - (bodyW / 2) - margin
            && pt.X <= midX + (bodyW / 2) + margin
            && pt.Y >= rect.Top
            && pt.Y <= rect.Top + bodyH + margin;
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (!_disposed && hWnd == _hwnd)
        {
            try
            {
                switch (msg)
                {
                    case NativeWin32.WM_NCCALCSIZE:
                        if (wParam != IntPtr.Zero) return IntPtr.Zero;
                        break;
                    case NativeWin32.WM_ACTIVATE:
                        if ((wParam.ToInt64() & 0xFFFF) == NativeWin32.WA_INACTIVE)
                        {
                            TryOnUi(() =>
                            {
                                if (_latest.IsEditMode || _pickerOpen) return;
                                if (Content?.XamlRoot is { } xr && VisualTreeHelper.GetOpenPopupsForXamlRoot(xr).Count > 0) return;
                                _controller.ClickedOutside();
                            });
                        }
                        break;
                    case NativeWin32.WM_DPICHANGED:
                        TryOnUi(() => ApplySnapshot(_latest, immediate: true));
                        break;
                    case NativeWin32.WM_DISPLAYCHANGE:
                        TryOnUi(() =>
                        {
                            ApplySnapshot(_latest, immediate: true);
                            if (_isPrimary) _onDisplayTopologyChanged?.Invoke();
                        });
                        break;
                    case NativeWin32.WM_CLIPBOARDUPDATE:
                        if (!_isPrimary) break;
                        var clip = NativeWin32.TryReadClipboardText();
                        TryOnUi(() => _controller.RecordClipboard(clip));
                        break;
                    case NativeWin32.WM_TRAYICON:
                        var mouseMsg = lParam.ToInt64() & 0xFFFF;
                        if (mouseMsg is NativeWin32.WM_LBUTTONUP or NativeWin32.WM_RBUTTONUP)
                        {
                            NativeWin32.GetCursorPos(out var pt);
                            TryOnUi(() =>
                            {
                                try { _onToggleTrayPopover(pt.X, pt.Y); }
                                catch { ShowTrayMenu(); }
                            });
                        }
                        break;
                    case NativeWin32.WM_COMMAND:
                        var cmd = (uint)(wParam.ToInt64() & 0xFFFF);
                        switch (cmd)
                        {
                            case CmdOpen: TryOnUi(() => _controller.PillClicked()); break;
                            case CmdPairPhone: TryOnUi(() => _controller.RequestOpenPairing()); break;
                            case CmdSetupGuide: TryOnUi(() => _onOpenOnboarding()); break;
                            case CmdSettings: TryOnUi(() => _controller.RequestOpenSettings()); break;
                            case CmdUpdates: TryOnUi(() => _onOpenUpdates()); break;
                            case CmdLaunchAtLogin:
                                TryOnUi(() =>
                                    _controller.UpdateSettings(_latest.Settings with { LaunchAtLogin = !_latest.Settings.LaunchAtLogin }));
                                break;
                            case CmdQuit: TryOnUi(() => _onQuit()); break;
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                App.LogCrash("NotchWindow.WndProc", ex);
            }
        }
        return _prevWndProc != IntPtr.Zero
            ? NativeWin32.CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam)
            : IntPtr.Zero;
    }

    private void SetupTrayIcon()
    {
        _trayIconHandle = NativeWin32.LoadAppIcon(16);
        var nid = new NativeWin32.NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeWin32.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = 0x07, // NIF_MESSAGE | NIF_ICON | NIF_TIP
            uCallbackMessage = NativeWin32.WM_TRAYICON,
            hIcon = _trayIconHandle,
            szTip = "Ufuq",
        };
        NativeWin32.Shell_NotifyIconW(0, ref nid);
    }

    private void ShowTrayMenu()
    {
        var menu = NativeWin32.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        const uint MF_STRING = 0x0000;
        const uint MF_CHECKED = 0x0008;
        const uint MF_SEPARATOR = 0x0800;
        NativeWin32.AppendMenuW(menu, MF_STRING, new UIntPtr(CmdOpen), "Open (Win+Alt+Space)");
        NativeWin32.AppendMenuW(menu, MF_STRING, new UIntPtr(CmdPairPhone), "Pair phone...");
        NativeWin32.AppendMenuW(menu, MF_STRING, new UIntPtr(CmdSetupGuide), "Setup Guide...");
        NativeWin32.AppendMenuW(menu, MF_STRING, new UIntPtr(CmdSettings), "Settings");
        NativeWin32.AppendMenuW(menu, MF_STRING, new UIntPtr(CmdUpdates), "Check for updates...");
        NativeWin32.AppendMenuW(menu, MF_STRING | (_latest.Settings.LaunchAtLogin ? MF_CHECKED : 0u), new UIntPtr(CmdLaunchAtLogin), "Launch at login");
        NativeWin32.AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, string.Empty);
        NativeWin32.AppendMenuW(menu, MF_STRING, new UIntPtr(CmdQuit), "Quit");

        NativeWin32.GetCursorPos(out var pt);
        NativeWin32.SetForegroundWindow(_hwnd);
        NativeWin32.TrackPopupMenu(menu, 0x0100, pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
        NativeWin32.DestroyMenu(menu);
    }

    private void Cleanup()
    {
        if (_disposed) return;
        _disposed = true;
        _matrixTimer.Stop();
        DetachRendering();
        _controller.BeforeOpen -= OnBeforeOpen;
        _controller.AfterClose -= OnAfterClose;
        _controller.StateChanged -= OnControllerStateChanged;
        SafeCancelDispose(ref _hoverOpenCts);
        SafeCancelDispose(ref _hoverCloseCts);
        SafeCancelDispose(ref _hoverGuardCts);
        _tileCards.Clear();
        _tilePlacements.Clear();
        if (_prevWndProc != IntPtr.Zero)
        {
            NativeWin32.SetWindowLongPtr(_hwnd, NativeWin32.GWL_WNDPROC, _prevWndProc);
        }
        if (_isPrimary)
        {
            NativeWin32.RemoveClipboardFormatListener(_hwnd);
            var nid = new NativeWin32.NOTIFYICONDATA
            {
                cbSize = (uint)Marshal.SizeOf<NativeWin32.NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = TrayIconId,
            };
            NativeWin32.Shell_NotifyIconW(2, ref nid);
            if (_trayIconHandle != IntPtr.Zero)
            {
                NativeWin32.DestroyIcon(_trayIconHandle);
                _trayIconHandle = IntPtr.Zero;
            }
        }
    }

    private static TextBlock MakeTileTitle(string text) => new()
    {
        Text = text,
        FontFamily = DesignTokens.BodyFont,
        Foreground = BrushFromHex(DesignTokens.TextSecondary),
        FontSize = 11.5,
        FontWeight = Microsoft.UI.Text.FontWeights.Bold,
        CharacterSpacing = 65,
    };

    private static Grid MakeProgressBar(float fraction, uint fillHex) =>
        MakeProgressBarWithRefs(fraction, fillHex).Root;

    private static (Grid Root, ProgressBarRefs Refs) MakeProgressBarWithRefs(float fraction, uint fillHex)
    {
        var f = Math.Clamp(fraction, 0f, 1f);
        var track = new Grid { Height = 4 };
        track.Children.Add(new Border
        {
            Background = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillTrackAlpha),
            CornerRadius = new CornerRadius(2),
        });

        var fillGrid = new Grid();
        var fillCol = new ColumnDefinition { Width = new GridLength(f > 0f ? f : 0.0001, GridUnitType.Star) };
        var emptyCol = new ColumnDefinition { Width = new GridLength(f < 1f ? 1f - f : 0.0001, GridUnitType.Star) };
        fillGrid.ColumnDefinitions.Add(fillCol);
        fillGrid.ColumnDefinitions.Add(emptyCol);
        var fill = new Border
        {
            Background = BrushFromHex(fillHex),
            CornerRadius = new CornerRadius(2),
            Visibility = f > 0f ? Visibility.Visible : Visibility.Collapsed,
        };
        fillGrid.Children.Add(fill);
        track.Children.Add(fillGrid);
        return (track, new ProgressBarRefs(fillCol, emptyCol, fill));
    }

    private static Button MakeGlyphButton(string glyph, Action onClick, uint? tintHex = null, bool compact = false)
    {
        var btn = new Button
        {
            Content = new FontIcon
            {
                Glyph = glyph,
                FontSize = compact ? 10 : 11,
                Foreground = BrushFromHex(tintHex is not null ? DesignTokens.NotchBg : DesignTokens.TextPrimary),
            },
            Padding = compact ? new Thickness(6, 3, 6, 3) : new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(8),
            Background = tintHex is uint h ? BrushFromHex(h) : BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillPillAlpha),
            BorderBrush = tintHex is not null ? null : BrushFromHex(DesignTokens.TextPrimary, DesignTokens.HairlineAlpha),
            BorderThickness = new Thickness(tintHex is not null ? 0 : 1),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static SolidColorBrush BrushFromHex(uint hex, byte alpha = 255) => DesignTokens.Brush(hex, alpha);

    private static Color ColorFromHex(uint hex, byte alpha = 255) => DesignTokens.ColorFromHex(hex, alpha);
}
