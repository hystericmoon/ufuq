using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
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
    private readonly Action _onQuit;
    private readonly IntPtr _hwnd;
    private readonly NativeWin32.WndProcDelegate _wndProcDelegate;
    private readonly IntPtr _prevWndProc;

    private static readonly Dictionary<(uint Hex, byte Alpha), SolidColorBrush> BrushCache = new();

    private IntPtr _prevForeground;
    private IntPtr _trayIconHandle;
    private bool _pointerInside;
    private bool _pointerPressed;
    private double _pointerRelX;
    private bool? _lastFocusable;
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

    private string? _cachedArtKey;
    private BitmapImage? _cachedArtImage;
    private string? _selectedAiPeerId;
    private string? _selectedAgentsPeerId;
    private string? _lastExpandedKey;
    private BentoLiveRefs? _bentoRefs;
    private ProgressBarRefs? _hudBarRefs;

    private CancellationTokenSource? _hoverOpenCts;
    private CancellationTokenSource? _hoverCloseCts;
    private CancellationTokenSource? _hoverGuardCts;

    // Spring animation state (60fps)
    private SpringValue _animW = new(NotchGeometry.CollapsedWidth);
    private SpringValue _animH = new(NotchGeometry.CollapsedHeight);
    private SpringValue _animR = new(NotchGeometry.CollapsedRadius);
    private SpringValue _animLean = new(0);
    private double _targetW = NotchGeometry.CollapsedWidth;
    private double _targetH = NotchGeometry.CollapsedHeight;
    private double _targetR = NotchGeometry.CollapsedRadius;
    private double _targetLean;
    private DateTime _lastRender = DateTime.UtcNow;
    private DateTime _heightLagUntil = DateTime.MinValue;
    private bool _animating;

    private IslandViewSnapshot _latest;
    private bool _disposed;

    private sealed class ProgressBarRefs(ColumnDefinition fillCol, ColumnDefinition emptyCol, Border fillBorder)
    {
        public void Update(float fraction, uint fillHex)
        {
            var f = Math.Clamp(fraction, 0f, 1f);
            fillCol.Width = new GridLength(f > 0f ? f : 0.0001, GridUnitType.Star);
            emptyCol.Width = new GridLength(f < 1f ? 1f - f : 0.0001, GridUnitType.Star);
            fillBorder.Background = BrushFromHex(fillHex);
            fillBorder.Visibility = f > 0f ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private sealed class BentoLiveRefs
    {
        public TextBlock? PrayerCountdown;
        public TextBlock? PrayerSubtitle;
        public ProgressBarRefs? PrayerBar;
        public bool PrayerCompactSubtitle;
        public TextBlock? TimerValue;
        public Button? TimerToggleBtn;
        public TextBlock? SystemStatsText;
        public ProgressBarRefs? SystemBar;
        public Button? SystemAwakeBtn;
        public bool SystemCompact;
        public TextBlock? BatteryPercentText;
        public ProgressBarRefs? BatteryBar;
        public TextBlock? BatteryStatusText;
        public TextBlock? TranscribeBadge;
        public TextBlock? TranscribeText;
        public Button? TranscribeRecBtn;
        public FontIcon? NowPlayingPlayIcon;
        public List<(AgentSession Session, TextBlock Label)> AgentLabels = [];
    }

    public NotchWindow(
        IslandController controller,
        Action onOpenUpdates,
        Action onOpenOnboarding,
        Action onQuit)
    {
        _controller = controller;
        _onOpenUpdates = onOpenUpdates;
        _onOpenOnboarding = onOpenOnboarding;
        _onQuit = onQuit;
        _latest = controller.Current;

        InitializeComponent();

        SystemBackdrop = new TransparentTintBackdrop();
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
        NativeWin32.AddClipboardFormatListener(_hwnd);

        _wndProcDelegate = WndProc;
        _prevWndProc = NativeWin32.SetWindowLongPtr(
            _hwnd,
            NativeWin32.GWL_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(_wndProcDelegate));

        SetupTrayIcon();

        controller.BeforeOpen += OnBeforeOpen;
        controller.AfterClose += OnAfterClose;
        controller.StateChanged += OnControllerStateChanged;

        Activated += (_, _) => NativeWin32.ConfigureBorderlessDwm(_hwnd);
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

    private void OnControllerStateChanged()
    {
        DispatcherQueue.TryEnqueue(() => ApplySnapshot(_controller.Current, immediate: false));
    }

    private void ApplySnapshot(IslandViewSnapshot snap, bool immediate)
    {
        if (_disposed) return;
        _latest = snap;

        var expanded = snap.Mode == NotchStateKind.Expanded;
        if (_lastFocusable != expanded)
        {
            _lastFocusable = expanded;
            NativeWin32.ConfigureNotchToolWindow(_hwnd, focusable: expanded);
        }
        if (expanded && snap.ExpandOrigin != ExpandOrigin.Hover)
        {
            NativeWin32.SetForegroundWindow(_hwnd);
        }

        UpdateHoverGuard(snap);
        UpdateSurfaceStyle(snap);

        CollapsedPanel.Visibility = snap.Mode == NotchStateKind.Collapsed ? Visibility.Visible : Visibility.Collapsed;
        PeekPanel.Visibility = snap.Mode == NotchStateKind.Peek ? Visibility.Visible : Visibility.Collapsed;
        HudPanel.Visibility = snap.Mode == NotchStateKind.Hud ? Visibility.Visible : Visibility.Collapsed;
        ExpandedPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;

        var (w, h, r, colW) = ComputeTargetSize(snap);
        var growing = w > _targetW || h > _targetH;
        _targetW = w;
        _targetH = h;
        _targetR = r;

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
            _animating = false;
            DetachRendering();
        }
        else
        {
            _animating = true;
            EnsureRenderingAttached();
        }

        ResizeWindowToEnvelope(Math.Max(_animW.Value, w) + 28, Math.Max(_animH.Value, h) + 16);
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
                RenderExpanded(snap, w, h, colW);
                break;
        }
    }

    private (double MaxDipW, double MaxDipH, double Scale, NativeWin32.RECT Work) GetMonitorMetrics()
    {
        var work = NativeWin32.PrimaryMonitorWorkArea();
        var dpi = NativeWin32.GetDpiForWindow(_hwnd);
        if (dpi == 0)
        {
            dpi = NativeWin32.GetDpiForMonitorAt((work.Left + work.Right) / 2, work.Top);
        }
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var workDipW = Math.Max(340.0, (work.Right - work.Left) / scale);
        var workDipH = Math.Max(220.0, (work.Bottom - work.Top) / scale);
        return (Math.Max(300.0, workDipW - 28.0), Math.Max(180.0, workDipH - 16.0), scale, work);
    }

    private (double W, double H, double R, double ColWidth) ComputeTargetSize(IslandViewSnapshot snap)
    {
        var (maxDipW, maxDipH, _, _) = GetMonitorMetrics();
        switch (snap.Mode)
        {
            case NotchStateKind.Peek:
                return (Math.Min(NotchGeometry.PeekWidth, maxDipW), Math.Min(NotchGeometry.PeekHeight, maxDipH), NotchGeometry.PeekRadius, BentoLayout.SmallWidth);
            case NotchStateKind.Hud:
                return (Math.Min(NotchGeometry.HudWidth, maxDipW), Math.Min(NotchGeometry.HudHeight, maxDipH), NotchGeometry.PeekRadius, BentoLayout.SmallWidth);
            case NotchStateKind.Expanded:
                var cols = Math.Max(4, snap.BentoPlan.TotalColumns);
                var colW = BentoLayout.EffectiveColumnWidth(cols, maxDipW, snap.IsEditMode);
                var idealW = BentoLayout.PanelWidth(cols, colW, snap.IsEditMode);
                var clampedW = Math.Min(idealW, maxDipW);
                var extraEditRow = (snap.IsEditMode && clampedW < 520.0) ? 32.0 : 0.0;
                var idealH = BentoLayout.PanelHeight(NotchGeometry.CollapsedHeight, snap.IsEditMode, snap.IsTrayRowShown) + extraEditRow;
                return (clampedW, Math.Min(idealH, maxDipH), snap.Settings.ShapeStyle.ExpandedRadius(), colW);
            default:
                var baseW = Math.Min(NotchGeometry.CollapsedWidth, maxDipW);
                var baseH = Math.Min(NotchGeometry.CollapsedHeight, maxDipH);
                if (_pointerPressed) return (baseW * JellyTokens.PressWidth, baseH * JellyTokens.PressHeight, NotchGeometry.CollapsedRadius, BentoLayout.SmallWidth);
                if (_pointerInside) return (Math.Min(baseW * JellyTokens.HoverSwell, maxDipW), baseH, NotchGeometry.CollapsedRadius, BentoLayout.SmallWidth);
                return (baseW, baseH, NotchGeometry.CollapsedRadius, BentoLayout.SmallWidth);
        }
    }

    private void UpdateSurfaceStyle(IslandViewSnapshot snap)
    {
        var glass = snap.Settings.GlassAmount;
        var showGlass = snap.Mode == NotchStateKind.Expanded && glass > 0.02;
        JellyPath.Stroke = null;
        JellyPath.StrokeThickness = 0;

        if (!showGlass)
        {
            JellyPath.Fill = BrushFromHex(0x000000);
        }
        else
        {
            var alpha = (byte)Math.Clamp(235 - (glass * 55), 170, 238);
            JellyPath.Fill = BrushFromHex(0x0A0A0D, alpha);
        }
    }

    private void ResizeWindowToEnvelope(double dipW, double dipH)
    {
        var (_, _, scale, work) = GetMonitorMetrics();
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

    private void OnCompositionRendering(object? sender, object e)
    {
        if (!_animating && Math.Abs(_targetLean - _animLean.Value) < 0.05)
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

        RenderJelly();
        if (!moving)
        {
            _animating = false;
            ResizeWindowToEnvelope(Math.Max(_targetW, _animW.Value) + 28, Math.Max(_targetH, _animH.Value) + 16);
            if (Math.Abs(_targetLean - _animLean.Value) < 0.05)
            {
                DetachRendering();
            }
        }
    }

    private void RenderJelly()
    {
        var canvasW = RootGrid.Width > 0 ? RootGrid.Width : _targetW + 28;
        var canvasH = RootGrid.Height > 0 ? RootGrid.Height : _targetH + 16;

        if (Math.Abs(_lastJellyCanvasW - canvasW) < 0.01 &&
            Math.Abs(_lastJellyW - _animW.Value) < 0.01 &&
            Math.Abs(_lastJellyH - _animH.Value) < 0.01 &&
            Math.Abs(_lastJellyR - _animR.Value) < 0.01 &&
            Math.Abs(_lastJellyLean - _animLean.Value) < 0.01)
        {
            return;
        }

        _lastJellyCanvasW = canvasW;
        _lastJellyW = _animW.Value;
        _lastJellyH = _animH.Value;
        _lastJellyR = _animR.Value;
        _lastJellyLean = _animLean.Value;

        JellyPath.Width = canvasW;
        JellyPath.Height = canvasH;
        _jellyGeometry = JellyPathBuilder.UpdateOrCreate(
            _jellyGeometry,
            canvasW,
            _animW.Value,
            _animH.Value,
            _animR.Value,
            NotchGeometry.EarRadius,
            _animLean.Value);
        if (!ReferenceEquals(JellyPath.Data, _jellyGeometry))
        {
            JellyPath.Data = _jellyGeometry;
        }

        ContentHost.Width = Math.Max(100, _animW.Value);
        ContentHost.Height = Math.Max(24, _animH.Value);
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
        PeekIcon.Glyph = critical ? "\uE7BA" : "\uEA8F";
        PeekIcon.Foreground = BrushFromHex(critical ? 0xFF6B5E : snap.Settings.Accent.ToHex());
        PeekTitleText.Text = peek.Title;
        PeekAlertBadge.Visibility = critical ? Visibility.Visible : Visibility.Collapsed;
        PeekMessageText.Text = peek.Message;

        if (!string.IsNullOrWhiteSpace(peek.ActionTitle) && !string.IsNullOrWhiteSpace(peek.ActionUrl))
        {
            PeekActionButton.Content = peek.ActionTitle;
            PeekActionButton.Background = BrushFromHex(snap.Settings.Accent.ToHex());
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

    private void RenderExpanded(IslandViewSnapshot snap, double targetWidth, double targetHeight, double colWidth)
    {
        ExpandedPanel.Width = targetWidth;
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

        var structureKey = ComputeExpandedStructureKey(snap, colWidth, targetWidth);
        if (string.Equals(structureKey, _lastExpandedKey, StringComparison.Ordinal) && _bentoRefs is not null)
        {
            UpdateExpandedInPlace(snap, accentHex);
            return;
        }

        _lastExpandedKey = structureKey;
        var refs = new BentoLiveRefs();
        _bentoRefs = refs;

        BentoGridContainer.Children.Clear();
        BentoGridContainer.ColumnDefinitions.Clear();
        BentoGridContainer.RowDefinitions.Clear();

        var cols = Math.Max(1, snap.BentoPlan.TotalColumns);
        for (var c = 0; c < cols; c++)
        {
            BentoGridContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(colWidth) });
        }
        BentoGridContainer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BentoLayout.RowHeight) });
        BentoGridContainer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BentoLayout.RowHeight) });

        var tileRadius = Math.Max(8, snap.Settings.ShapeStyle.ExpandedRadius() - BentoLayout.Padding);

        foreach (var p in snap.BentoPlan.Placements)
        {
            var card = BuildTileCard(p, snap, colWidth, accentHex, tileRadius, refs);
            Grid.SetColumn(card, p.Col);
            Grid.SetRow(card, p.Row);
            Grid.SetColumnSpan(card, p.Cols);
            Grid.SetRowSpan(card, p.Rows);
            BentoGridContainer.Children.Add(card);
        }

        TrayBar.Visibility = snap.IsTrayRowShown ? Visibility.Visible : Visibility.Collapsed;
        if (snap.IsTrayRowShown) RenderTrayRow(snap, accentHex);

        EditTrayBar.Visibility = snap.IsEditMode ? Visibility.Visible : Visibility.Collapsed;
        if (snap.IsEditMode) RenderEditBar(snap, targetWidth);
    }

    private string ComputeExpandedStructureKey(IslandViewSnapshot snap, double colWidth, double targetWidth)
    {
        var sb = new System.Text.StringBuilder(256);
        sb.Append(colWidth.ToString("F0")).Append('|')
          .Append(targetWidth < 520.0 ? 'N' : 'W').Append('|')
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
        foreach (var c in snap.ClipboardItems) sb.Append(':').Append(c);

        sb.Append('|').Append(snap.TrayItems.Count);
        foreach (var t in snap.TrayItems) sb.Append(':').Append(t.Id).Append(':').Append(t.Name);

        if (snap.IsEditMode)
        {
            sb.Append("|H:");
            foreach (var h in snap.Settings.Widgets.Hidden) sb.Append((int)h).Append(',');
        }

        return sb.ToString();
    }

    private void UpdateExpandedInPlace(IslandViewSnapshot snap, uint accentHex)
    {
        if (_bentoRefs is not { } refs) return;
        var now = DateTimeOffset.Now;

        if (refs.PrayerCountdown is not null)
        {
            var rem = snap.Prayer?.Next.Remaining(now) ?? TimeSpan.Zero;
            refs.PrayerCountdown.Text = PrayerFormat.Countdown(rem);
        }
        if (refs.PrayerSubtitle is not null)
        {
            var nextName = snap.Prayer?.Next.DisplayName ?? "Prayer";
            refs.PrayerSubtitle.Text = refs.PrayerCompactSubtitle
                ? $"until {nextName}"
                : $"until {nextName} · {snap.Hijri.Formatted}";
        }
        refs.PrayerBar?.Update(snap.PrayerProgress, accentHex);

        if (refs.TimerValue is not null)
        {
            refs.TimerValue.Text = snap.Timer.Formatted;
        }
        if (refs.TimerToggleBtn is not null)
        {
            refs.TimerToggleBtn.Content = snap.Timer.Running ? "Pause" : "Start";
        }

        if (refs.SystemStatsText is not null)
        {
            refs.SystemStatsText.Text = $"CPU {(int)snap.CpuPercent}% · RAM {(int)snap.RamPercent}%";
        }
        refs.SystemBar?.Update((float)(snap.CpuPercent / 100.0), accentHex);
        if (refs.SystemAwakeBtn is not null)
        {
            refs.SystemAwakeBtn.Content = snap.StayAwake ? "Awake" : (refs.SystemCompact ? "Keep" : "Keep Awake");
            refs.SystemAwakeBtn.Background = snap.StayAwake ? BrushFromHex(accentHex) : BrushFromHex(0xFFFFFF, 30);
            refs.SystemAwakeBtn.Foreground = BrushFromHex(snap.StayAwake ? 0x000000u : 0xFFFFFFu);
        }

        if (refs.BatteryPercentText is not null)
        {
            refs.BatteryPercentText.Text = $"{snap.Battery.Percent}%";
        }
        refs.BatteryBar?.Update(snap.Battery.Percent / 100f, snap.Battery.Percent <= 20 ? 0xFF6B5Eu : accentHex);
        if (refs.BatteryStatusText is not null)
        {
            refs.BatteryStatusText.Text = snap.Battery.StatusText;
        }

        if (refs.TranscribeBadge is not null)
        {
            refs.TranscribeBadge.Text = snap.TranscribeRecording ? "REC" : "READY";
            refs.TranscribeBadge.Foreground = BrushFromHex(snap.TranscribeRecording ? 0xFF6B5Eu : accentHex);
        }
        if (refs.TranscribeText is not null)
        {
            refs.TranscribeText.Text = string.IsNullOrWhiteSpace(snap.Transcript)
                ? (snap.TranscribeStatus ?? "Press Record to transcribe")
                : snap.Transcript;
        }
        if (refs.TranscribeRecBtn is not null)
        {
            refs.TranscribeRecBtn.Content = snap.TranscribeRecording ? "Stop" : "Record";
            refs.TranscribeRecBtn.Background = BrushFromHex(snap.TranscribeRecording ? 0xFF6B5Eu : accentHex);
        }

        if (refs.NowPlayingPlayIcon is not null)
        {
            refs.NowPlayingPlayIcon.Glyph = snap.NowPlaying?.IsPlaying == true ? "\uE769" : "\uE768";
        }

        foreach (var (session, label) in refs.AgentLabels)
        {
            label.Text = $"{session.Title} · {AgentStateMachine.FormatStateWord(session, now)}";
        }
    }

    private Border BuildTileCard(
        BentoGridPlacement placement,
        IslandViewSnapshot snap,
        double colWidth,
        uint accentHex,
        double radius,
        BentoLiveRefs refs)
    {
        var id = placement.Widget;
        var border = new Border
        {
            Background = BrushFromHex(0xFFFFFF, 20),
            BorderBrush = snap.IsEditMode
                ? BrushFromHex(accentHex, 140)
                : BrushFromHex(0xFFFFFF, 18),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = new Thickness(12),
        };

        var body = id switch
        {
            BentoWidgetId.Prayer => BuildPrayerTile(snap, placement, colWidth, accentHex, refs),
            BentoWidgetId.Ai => BuildAiTile(snap, placement, accentHex),
            BentoWidgetId.Agents => BuildAgentsTile(snap, placement, accentHex, refs),
            BentoWidgetId.Actions => BuildActionsTile(snap, placement, accentHex),
            BentoWidgetId.Meetings => BuildMeetingsTile(snap, placement, accentHex),
            BentoWidgetId.Transcribe => BuildTranscribeTile(snap, placement, accentHex, refs),
            BentoWidgetId.Timer => BuildTimerTile(snap, placement, accentHex, refs),
            BentoWidgetId.NowPlaying => BuildNowPlayingTile(snap, placement, accentHex, refs),
            BentoWidgetId.System => BuildSystemTile(snap, placement, colWidth, accentHex, refs),
            BentoWidgetId.Battery => BuildBatteryTile(snap, placement, accentHex, refs),
            BentoWidgetId.Clipboard => BuildClipboardTile(snap, placement),
            _ => BuildLabelTile(id.DisplayName(), "Ready"),
        };

        if (!snap.IsEditMode)
        {
            border.Child = body;
            return border;
        }

        var overlay = new Grid();
        overlay.Children.Add(body);

        var span = snap.Settings.Widgets.SpanOf(id);
        var compactEdit = placement.Cols == 1;
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = compactEdit ? 2 : 3,
        };

        var leftBtn = MakeMiniEditButton("\uE76B", () => _controller.MoveWidgetBy(id, -1), compact: compactEdit);
        var rightBtn = MakeMiniEditButton("\uE76C", () => _controller.MoveWidgetBy(id, 1), compact: compactEdit);
        var spanBtn = new Button
        {
            Content = span.Label,
            FontSize = compactEdit ? 9 : 10,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Padding = compactEdit ? new Thickness(4, 2, 4, 2) : new Thickness(6, 2, 6, 2),
            CornerRadius = new CornerRadius(6),
            Background = BrushFromHex(accentHex),
            Foreground = BrushFromHex(0x000000),
            BorderThickness = new Thickness(0),
        };
        spanBtn.Click += (_, _) => _controller.CycleWidgetSpan(id);

        var hideBtn = MakeMiniEditButton("\uE711", () => _controller.ToggleWidgetHidden(id), 0xFF6B5Eu, compactEdit);
        controls.Children.Add(leftBtn);
        controls.Children.Add(rightBtn);
        controls.Children.Add(spanBtn);
        controls.Children.Add(hideBtn);

        var pill = new Border
        {
            Background = BrushFromHex(0x0E0E12, 225),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(3, 2, 3, 2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Child = controls,
        };

        overlay.Children.Add(pill);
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

    private static UIElement BuildPrayerTile(
        IslandViewSnapshot snap,
        BentoGridPlacement placement,
        double colWidth,
        uint accentHex,
        BentoLiveRefs refs)
    {
        var compactRow = placement.Rows == 1;
        var narrow = placement.Cols == 1;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (!compactRow)
        {
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }

        var header = new Grid();
        header.Children.Add(MakeTileTitle("PRAYER"));
        if (!snap.IsEditMode && !narrow)
        {
            header.Children.Add(new TextBlock
            {
                Text = snap.Prayer?.LocationName ?? "Jakarta",
                Foreground = BrushFromHex(0x8E8E93),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        root.Children.Add(header);

        var now = DateTimeOffset.Now;
        var nextName = snap.Prayer?.Next.DisplayName ?? "Prayer";
        var rem = snap.Prayer?.Next.Remaining(now) ?? TimeSpan.Zero;
        var countdownFont = compactRow
            ? (narrow ? 20.0 : 22.0)
            : (narrow ? 24.0 : (colWidth < 130.0 ? 28.0 : 32.0));

        var countdownPanel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = compactRow ? 1 : 2,
            Margin = compactRow ? new Thickness(0, 3, 0, 4) : new Thickness(0, 6, 0, 6),
        };

        var countdownBlock = new TextBlock
        {
            Text = PrayerFormat.Countdown(rem),
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = countdownFont,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        };
        refs.PrayerCountdown = countdownBlock;
        countdownPanel.Children.Add(countdownBlock);

        var compactSub = narrow;
        refs.PrayerCompactSubtitle = compactSub;
        var subtitleBlock = new TextBlock
        {
            Text = compactSub ? $"until {nextName}" : $"until {nextName} · {snap.Hijri.Formatted}",
            Foreground = BrushFromHex(0xA1A1A6),
            FontSize = compactRow || narrow ? 10 : 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        refs.PrayerSubtitle = subtitleBlock;
        countdownPanel.Children.Add(subtitleBlock);
        Grid.SetRow(countdownPanel, 1);
        root.Children.Add(countdownPanel);

        var (bar, barRefs) = MakeProgressBarWithRefs(snap.PrayerProgress, accentHex);
        refs.PrayerBar = barRefs;
        bar.Margin = compactRow ? new Thickness(0) : new Thickness(0, 0, 0, 8);
        Grid.SetRow(bar, 2);
        root.Children.Add(bar);

        if (!compactRow)
        {
            var list = new Grid { RowSpacing = narrow ? 1 : 2 };
            if (snap.Prayer is { } p)
            {
                var zone = snap.Settings.Location.TimeZone;
                for (var i = 0; i < p.Today.Count; i++)
                {
                    list.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                    var slot = p.Today[i];
                    var isNext = p.NextSlot == slot.Slot;
                    var row = new Grid();
                    row.Children.Add(new TextBlock
                    {
                        Text = slot.Slot.DisplayName(),
                        Foreground = BrushFromHex(isNext ? accentHex : 0xA1A1A6),
                        FontSize = narrow ? 10 : 11,
                        FontWeight = isNext ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    });
                    row.Children.Add(new TextBlock
                    {
                        Text = PrayerFormat.Clock(slot.Time, zone),
                        Foreground = BrushFromHex(isNext ? accentHex : 0xFFFFFF),
                        FontSize = narrow ? 10 : 11,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Right,
                    });
                    Grid.SetRow(row, i);
                    list.Children.Add(row);
                }
            }
            Grid.SetRow(list, 3);
            root.Children.Add(list);
        }

        return root;
    }

    private UIElement BuildAiTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex)
    {
        var narrow = placement.Cols == 1;
        var compactRow = placement.Rows == 1;

        var livePeers = snap.LinkedPeers.Where(p => p.IsLive).ToList();
        var activePeer = _selectedAiPeerId is not null
            ? livePeers.FirstOrDefault(p => p.DeviceId == _selectedAiPeerId)
            : null;
        if (activePeer is null) _selectedAiPeerId = null;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (livePeers.Count > 0 && narrow)
        {
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { ColumnSpacing = 6, Margin = new Thickness(0, 0, 0, compactRow ? 4 : 6) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = MakeTileTitle("AI USAGE");
        Grid.SetColumn(title, 0);
        header.Children.Add(title);

        if (livePeers.Count > 0 && !narrow)
        {
            var switcherScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = BuildEnvironmentSwitcher(
                    "This PC",
                    livePeers,
                    _selectedAiPeerId,
                    accentHex,
                    id =>
                    {
                        _selectedAiPeerId = id;
                        ApplySnapshot(_latest, immediate: true);
                    }),
            };
            Grid.SetColumn(switcherScroll, 1);
            header.Children.Add(switcherScroll);
        }

        if (!snap.IsEditMode)
        {
            var refreshBtn = new Button
            {
                Content = new FontIcon { Glyph = "\uE72C", FontSize = 11, Foreground = BrushFromHex(0xA1A1A6) },
                Background = BrushFromHex(0x000000, 0),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4),
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            refreshBtn.Click += (_, _) => _controller.RequestRefreshUsage();
            Grid.SetColumn(refreshBtn, 2);
            header.Children.Add(refreshBtn);
        }
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var bodyRowIndex = 1;
        if (livePeers.Count > 0 && narrow)
        {
            var switcherScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 0, 0, 4),
                Content = BuildEnvironmentSwitcher(
                    "This PC",
                    livePeers,
                    _selectedAiPeerId,
                    accentHex,
                    id =>
                    {
                        _selectedAiPeerId = id;
                        ApplySnapshot(_latest, immediate: true);
                    }),
            };
            Grid.SetRow(switcherScroll, 1);
            root.Children.Add(switcherScroll);
            bodyRowIndex = 2;
        }

        var usageSamples = activePeer is not null ? activePeer.Usage : snap.Usage;
        var rows = new StackPanel { Spacing = compactRow || narrow ? 6 : 10 };
        if (usageSamples.Count == 0)
        {
            rows.Children.Add(new TextBlock
            {
                Text = activePeer is not null
                    ? $"No AI usage reported from {activePeer.DisplayName}."
                    : "No Claude, Codex, or Antigravity logs found yet.",
                Foreground = BrushFromHex(0xA1A1A6),
                FontSize = narrow ? 11 : 12,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        else
        {
            foreach (var sample in usageSamples)
            {
                rows.Children.Add(BuildAiRow(sample, accentHex, narrow));
            }
        }

        var rowsScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = rows,
        };
        Grid.SetRow(rowsScroll, bodyRowIndex);
        root.Children.Add(rowsScroll);
        return root;
    }

    private static UIElement BuildAiRow(AiUsageSample sample, uint accentHex, bool narrow)
    {
        var dotColor = sample.Kind switch
        {
            UsageProvider.Claude => 0xD97757u,
            UsageProvider.Codex => 0xE5E5EAu,
            UsageProvider.Antigravity => 0x6E9BFFu,
            _ => accentHex,
        };

        var panel = new StackPanel { Spacing = 3 };
        var top = new Grid { ColumnSpacing = 4 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new Grid { ColumnSpacing = 5, VerticalAlignment = VerticalAlignment.Center };
        left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        left.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = BrushFromHex(dotColor), VerticalAlignment = VerticalAlignment.Center });
        var nameBlock = new TextBlock
        {
            Text = sample.Provider,
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = narrow ? 11 : 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(nameBlock, 1);
        left.Children.Add(nameBlock);
        Grid.SetColumn(left, 0);
        top.Children.Add(left);

        var rightText = sample.IsTokenCount
            ? TokenFormat.Compact(sample.Tokens ?? 0)
            : $"{(int)(sample.Fraction * 100)}%";
        var valBlock = new TextBlock
        {
            Text = rightText,
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = narrow ? 11 : 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        Grid.SetColumn(valBlock, 1);
        top.Children.Add(valBlock);
        panel.Children.Add(top);

        var barColor = sample.IsTokenCount
            ? dotColor
            : (sample.Fraction >= 0.95 ? 0xFF6B5Eu : sample.Fraction >= 0.80 ? 0xFFB340u : dotColor);
        var barFrac = sample.IsTokenCount ? (sample.Tokens > 0 ? 0.35 : 0.0) : sample.Fraction;
        panel.Children.Add(MakeProgressBar((float)barFrac, barColor));

        var detail = sample.IsTokenCount
            ? (sample.WeeklyTokens is { } wk ? $"5h local · Week {TokenFormat.Compact(wk)}" : "5h local tokens")
            : (sample.ResetsIn is { } r ? $"{sample.Window} · resets in {TokenFormat.HoursMinutes(r)}" : sample.Window ?? string.Empty);
        panel.Children.Add(new TextBlock
        {
            Text = detail,
            Foreground = BrushFromHex(0x8E8E93),
            FontSize = 10,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        return panel;
    }

    private UIElement BuildAgentsTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex, BentoLiveRefs refs)
    {
        var narrow = placement.Cols == 1;
        var compactRow = placement.Rows == 1;

        var livePeers = snap.LinkedPeers.Where(p => p.IsLive).ToList();
        var activePeer = _selectedAgentsPeerId is not null
            ? livePeers.FirstOrDefault(p => p.DeviceId == _selectedAgentsPeerId)
            : null;
        if (activePeer is null) _selectedAgentsPeerId = null;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (livePeers.Count > 0 && narrow)
        {
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { ColumnSpacing = 6, Margin = new Thickness(0, 0, 0, compactRow ? 3 : 5) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var title = MakeTileTitle("AGENTS");
        header.Children.Add(title);

        if (livePeers.Count > 0 && !narrow)
        {
            var switcherScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = BuildEnvironmentSwitcher(
                    "This PC",
                    livePeers,
                    _selectedAgentsPeerId,
                    accentHex,
                    id =>
                    {
                        _selectedAgentsPeerId = id;
                        ApplySnapshot(_latest, immediate: true);
                    }),
            };
            Grid.SetColumn(switcherScroll, 1);
            header.Children.Add(switcherScroll);
        }
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var bodyRowIndex = 1;
        if (livePeers.Count > 0 && narrow)
        {
            var switcherScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 0, 0, 4),
                Content = BuildEnvironmentSwitcher(
                    "This PC",
                    livePeers,
                    _selectedAgentsPeerId,
                    accentHex,
                    id =>
                    {
                        _selectedAgentsPeerId = id;
                        ApplySnapshot(_latest, immediate: true);
                    }),
            };
            Grid.SetRow(switcherScroll, 1);
            root.Children.Add(switcherScroll);
            bodyRowIndex = 2;
        }

        var panel = new StackPanel { Spacing = compactRow ? 3 : 5 };
        var agents = activePeer is not null ? activePeer.Agents : snap.Agents;
        if (agents.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "No active sessions", Foreground = BrushFromHex(0x8E8E93), FontSize = 11 });
        }
        else
        {
            var now = DateTimeOffset.Now;
            var maxCount = compactRow ? (livePeers.Count > 0 && narrow ? 2 : 2) : 6;
            foreach (var a in agents.Take(maxCount))
            {
                var dot = a.State switch
                {
                    AgentSessionState.Waiting => 0xFFB340u,
                    AgentSessionState.Running => accentHex,
                    _ => 0x8E8E93u,
                };
                var row = new Grid { ColumnSpacing = 5 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = BrushFromHex(dot), VerticalAlignment = VerticalAlignment.Center });
                var label = new TextBlock
                {
                    Text = $"{a.Title} · {AgentStateMachine.FormatStateWord(a, now)}",
                    Foreground = BrushFromHex(0xFFFFFF),
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Grid.SetColumn(label, 1);
                row.Children.Add(label);
                refs.AgentLabels.Add((a, label));
                panel.Children.Add(row);
            }
        }

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel,
        };
        Grid.SetRow(scroll, bodyRowIndex);
        root.Children.Add(scroll);
        return root;
    }

    private static UIElement BuildEnvironmentSwitcher(
        string localTitle,
        IReadOnlyList<LinkedPeerView> peers,
        string? selectedPeerId,
        uint accentHex,
        Action<string?> onSelect)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        void AddPill(string title, string? peerId)
        {
            var selected = string.Equals(selectedPeerId, peerId, StringComparison.Ordinal);
            var btn = new Button
            {
                Content = new TextBlock
                {
                    Text = title,
                    FontSize = 10,
                    Foreground = BrushFromHex(selected ? 0xFFFFFFu : 0xA1A1A6u),
                    FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                },
                Padding = new Thickness(7, 2, 7, 2),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(0),
                Background = selected
                    ? BrushFromHex(accentHex, 72)
                    : BrushFromHex(0xFFFFFF, 24),
            };
            btn.Click += (_, _) => onSelect(peerId);
            row.Children.Add(btn);
        }
        AddPill(localTitle, null);
        foreach (var peer in peers) AddPill(peer.DisplayName, peer.DeviceId);
        return row;
    }

    private static UIElement BuildActionsTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex)
    {
        var compactRow = placement.Rows == 1;
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var title = MakeTileTitle("GITHUB ACTIONS");
        title.Margin = new Thickness(0, 0, 0, compactRow ? 3 : 5);
        root.Children.Add(title);

        var panel = new StackPanel { Spacing = compactRow ? 2 : 4 };
        if (snap.Builds.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "No recent workflows", Foreground = BrushFromHex(0x8E8E93), FontSize = 11 });
        }
        else
        {
            var limit = compactRow ? 2 : 6;
            foreach (var b in snap.Builds.Take(limit))
            {
                var color = b.State switch
                {
                    GitHubBuildState.Failed => 0xFF6B5Eu,
                    GitHubBuildState.Passed => accentHex,
                    _ => 0xFFB340u,
                };
                var btn = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = compactRow ? new Thickness(3, 1, 3, 1) : new Thickness(4, 2, 4, 2),
                    Background = BrushFromHex(0x000000, 0),
                    BorderThickness = new Thickness(0),
                    Content = new TextBlock
                    {
                        Text = $"{b.RepoName} · {b.State} ({b.Branch})",
                        Foreground = BrushFromHex(color),
                        FontSize = 11,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                };
                btn.Click += (_, _) => TrayHookHelpers.OpenPath(b.Url);
                panel.Children.Add(btn);
            }
        }

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel,
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        return root;
    }

    private UIElement BuildMeetingsTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex)
    {
        var compactRow = placement.Rows == 1;
        var narrow = placement.Cols == 1;

        var panel = new StackPanel { Spacing = compactRow ? 3 : 5 };
        panel.Children.Add(MakeTileTitle("MEETINGS"));
        var now = DateTimeOffset.Now;
        var m = snap.NextMeeting;
        if (m is not null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = m.Title,
                Foreground = BrushFromHex(0xFFFFFF),
                FontSize = narrow ? 11 : 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var sub = m.StartDate <= now ? "In progress" : $"at {m.StartDate:HH:mm}";
            panel.Children.Add(new TextBlock { Text = sub, Foreground = BrushFromHex(0x8E8E93), FontSize = 10 });
        }
        else
        {
            var devText = snap.MediaDevices.IsCameraInUse ? "Camera active" :
                snap.MediaDevices.IsMicInUse ? "Mic active" : "No upcoming calls";
            panel.Children.Add(new TextBlock
            {
                Text = devText,
                Foreground = BrushFromHex(0xA1A1A6),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = narrow ? 4 : 6 };
        var micMuted = snap.MediaDevices.IsMicMuted;
        var micBtn = MakeGlyphButton(
            micMuted ? "\uF781" : "\uE720",
            () => _controller.ToggleMicMute(),
            micMuted ? 0xFF6B5Eu : null,
            compact: narrow || compactRow);
        micBtn.IsEnabled = snap.MediaDevices.CanMuteMic;
        row.Children.Add(micBtn);

        if (m is not null && m.CanJoin(now) && !string.IsNullOrWhiteSpace(m.JoinUrl))
        {
            var join = new Button
            {
                Content = "Join",
                FontSize = narrow ? 10 : 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Padding = narrow ? new Thickness(8, 2, 8, 2) : new Thickness(10, 3, 10, 3),
                Background = BrushFromHex(accentHex),
                Foreground = BrushFromHex(0x000000),
                CornerRadius = new CornerRadius(6),
            };
            join.Click += (_, _) => TrayHookHelpers.OpenPath(m.JoinUrl);
            row.Children.Add(join);
        }
        panel.Children.Add(row);
        return panel;
    }

    private UIElement BuildTranscribeTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex, BentoLiveRefs refs)
    {
        var compactRow = placement.Rows == 1;
        var narrow = placement.Cols == 1;

        var panel = new StackPanel { Spacing = compactRow ? 3 : 5 };
        var header = new Grid();
        header.Children.Add(MakeTileTitle("VOICE"));
        if (!snap.IsEditMode)
        {
            var badge = new TextBlock
            {
                Text = snap.TranscribeRecording ? "REC" : "READY",
                Foreground = BrushFromHex(snap.TranscribeRecording ? 0xFF6B5Eu : accentHex),
                FontSize = 10,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            refs.TranscribeBadge = badge;
            header.Children.Add(badge);
        }
        panel.Children.Add(header);

        var transcriptText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(snap.Transcript)
                ? (snap.TranscribeStatus ?? "Press Record to transcribe")
                : snap.Transcript,
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = 11,
            MaxLines = compactRow ? 1 : (narrow ? 3 : 4),
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        refs.TranscribeText = transcriptText;
        panel.Children.Add(transcriptText);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = narrow ? 3 : 4 };
        var rec = new Button
        {
            Content = snap.TranscribeRecording ? "Stop" : "Record",
            FontSize = 10,
            Padding = narrow ? new Thickness(5, 2, 5, 2) : new Thickness(7, 3, 7, 3),
            Background = BrushFromHex(snap.TranscribeRecording ? 0xFF6B5Eu : accentHex),
            Foreground = BrushFromHex(0x000000),
            CornerRadius = new CornerRadius(6),
        };
        rec.Click += (_, _) => _ = _controller.ToggleTranscribeAsync();
        refs.TranscribeRecBtn = rec;
        var copy = MakeGlyphButton("\uE8C8", () => _controller.CopyTranscript(), compact: narrow || compactRow);
        var clr = MakeGlyphButton("\uE711", () => _controller.ClearTranscribe(), compact: narrow || compactRow);
        btns.Children.Add(rec);
        btns.Children.Add(copy);
        btns.Children.Add(clr);
        panel.Children.Add(btns);
        return panel;
    }

    private UIElement BuildTimerTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex, BentoLiveRefs refs)
    {
        var compactRow = placement.Rows == 1;
        var narrow = placement.Cols == 1;

        var panel = new StackPanel { Spacing = compactRow ? 4 : 6 };
        panel.Children.Add(MakeTileTitle("TIMER"));
        var timerVal = new TextBlock
        {
            Text = snap.Timer.Formatted,
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = compactRow && narrow ? 20 : (!compactRow ? 26 : 22),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        };
        refs.TimerValue = timerVal;
        panel.Children.Add(timerVal);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = narrow ? 4 : 6 };
        var toggle = new Button
        {
            Content = snap.Timer.Running ? "Pause" : "Start",
            FontSize = narrow ? 10 : 11,
            Padding = narrow ? new Thickness(6, 2, 6, 2) : new Thickness(8, 3, 8, 3),
            Background = BrushFromHex(accentHex),
            Foreground = BrushFromHex(0x000000),
            CornerRadius = new CornerRadius(6),
        };
        toggle.Click += (_, _) => _controller.ToggleTimer();
        refs.TimerToggleBtn = toggle;

        var reset = new Button
        {
            Content = "Reset",
            FontSize = narrow ? 10 : 11,
            Padding = narrow ? new Thickness(6, 2, 6, 2) : new Thickness(8, 3, 8, 3),
            Background = BrushFromHex(0xFFFFFF, 30),
            Foreground = BrushFromHex(0xFFFFFF),
            CornerRadius = new CornerRadius(6),
        };
        reset.Click += (_, _) => _controller.ResetTimer();
        btns.Children.Add(toggle);
        btns.Children.Add(reset);
        panel.Children.Add(btns);
        return panel;
    }

    private UIElement BuildNowPlayingTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex, BentoLiveRefs refs)
    {
        var compactRow = placement.Rows == 1;
        var narrow = placement.Cols == 1;

        var panel = new StackPanel { Spacing = compactRow ? 2 : 4 };
        var header = new Grid();
        header.Children.Add(MakeTileTitle("NOW PLAYING"));
        if (!snap.IsEditMode)
        {
            var floatBtn = new Button
            {
                Content = new FontIcon { Glyph = "\uEE49", FontSize = 10, Foreground = BrushFromHex(0xA1A1A6) },
                Background = BrushFromHex(0x000000, 0),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(3),
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            ToolTipService.SetToolTip(floatBtn, "Float mini player");
            floatBtn.Click += (_, _) => _controller.RequestToggleFloatingPlayer();
            header.Children.Add(floatBtn);
        }
        panel.Children.Add(header);

        var np = snap.NowPlaying;
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var artSize = (compactRow || narrow) ? 28.0 : 44.0;
        var artBox = new Border
        {
            Width = artSize,
            Height = artSize,
            CornerRadius = new CornerRadius(7),
            Background = BrushFromHex(0xFFFFFF, 24),
        };
        var artImg = GetCachedArtwork(np);
        if (artImg is not null)
        {
            artBox.Child = new Image { Source = artImg, Stretch = Stretch.UniformToFill };
        }
        else
        {
            artBox.Child = new FontIcon { Glyph = "\uEC4F", FontSize = compactRow ? 11 : 13, Foreground = BrushFromHex(0x8E8E93) };
        }
        row.Children.Add(artBox);

        var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        meta.Children.Add(new TextBlock
        {
            Text = np?.Title ?? "Nothing playing",
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        meta.Children.Add(new TextBlock
        {
            Text = np?.Artist ?? "Windows Media",
            Foreground = BrushFromHex(0x8E8E93),
            FontSize = 10,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(meta, 1);
        row.Children.Add(meta);
        panel.Children.Add(row);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = narrow ? 3 : 5 };
        controls.Children.Add(MakeGlyphButton("\uE892", () => _ = _controller.PrevMediaAsync(), compact: compactRow || narrow));
        var playBtn = MakeGlyphButton(np?.IsPlaying == true ? "\uE769" : "\uE768", () => _ = _controller.ToggleMediaPlayPauseAsync(), accentHex, compact: compactRow || narrow);
        refs.NowPlayingPlayIcon = playBtn.Content as FontIcon;
        controls.Children.Add(playBtn);
        controls.Children.Add(MakeGlyphButton("\uE893", () => _ = _controller.NextMediaAsync(), compact: compactRow || narrow));
        panel.Children.Add(controls);
        return panel;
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

    private UIElement BuildSystemTile(IslandViewSnapshot snap, BentoGridPlacement placement, double colWidth, uint accentHex, BentoLiveRefs refs)
    {
        var compactRow = placement.Rows == 1;
        var narrow = placement.Cols == 1;
        var veryNarrow = narrow && colWidth < 130.0;

        var panel = new StackPanel { Spacing = compactRow ? 4 : 6 };
        panel.Children.Add(MakeTileTitle("SYSTEM"));

        var statsText = new TextBlock
        {
            Text = $"CPU {(int)snap.CpuPercent}% · RAM {(int)snap.RamPercent}%",
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = narrow ? 11 : 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        refs.SystemStatsText = statsText;
        panel.Children.Add(statsText);

        var (bar, barRefs) = MakeProgressBarWithRefs((float)(snap.CpuPercent / 100.0), accentHex);
        refs.SystemBar = barRefs;
        panel.Children.Add(bar);

        refs.SystemCompact = veryNarrow;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, compactRow ? 0 : 2, 0, 0) };
        var awake = new Button
        {
            Content = snap.StayAwake ? "Awake" : (veryNarrow ? "Keep" : "Keep Awake"),
            FontSize = 10,
            Padding = narrow ? new Thickness(5, 2, 5, 2) : new Thickness(6, 3, 6, 3),
            Background = snap.StayAwake ? BrushFromHex(accentHex) : BrushFromHex(0xFFFFFF, 30),
            Foreground = BrushFromHex(snap.StayAwake ? 0x000000u : 0xFFFFFFu),
            CornerRadius = new CornerRadius(6),
        };
        awake.Click += (_, _) => _controller.ToggleStayAwake();
        refs.SystemAwakeBtn = awake;
        var voice = MakeGlyphButton("\uE720", () => _ = _controller.ToggleTranscribeAsync(), snap.TranscribeRecording ? 0xFF6B5Eu : null, compact: narrow || compactRow);
        row.Children.Add(awake);
        row.Children.Add(voice);
        panel.Children.Add(row);
        return panel;
    }

    private static UIElement BuildBatteryTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex, BentoLiveRefs refs)
    {
        var compactRow = placement.Rows == 1;
        var panel = new StackPanel { Spacing = compactRow ? 4 : 6 };
        panel.Children.Add(MakeTileTitle("BATTERY"));
        var pctBlock = new TextBlock
        {
            Text = $"{snap.Battery.Percent}%",
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = compactRow ? 20 : 24,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        };
        refs.BatteryPercentText = pctBlock;
        panel.Children.Add(pctBlock);

        var (bar, barRefs) = MakeProgressBarWithRefs(snap.Battery.Percent / 100f, snap.Battery.Percent <= 20 ? 0xFF6B5Eu : accentHex);
        refs.BatteryBar = barRefs;
        panel.Children.Add(bar);

        var statusBlock = new TextBlock
        {
            Text = snap.Battery.StatusText,
            Foreground = BrushFromHex(0x8E8E93),
            FontSize = 10,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        refs.BatteryStatusText = statusBlock;
        panel.Children.Add(statusBlock);
        return panel;
    }

    private static UIElement BuildClipboardTile(IslandViewSnapshot snap, BentoGridPlacement placement)
    {
        var compactRow = placement.Rows == 1;
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var title = MakeTileTitle("CLIPBOARD");
        title.Margin = new Thickness(0, 0, 0, compactRow ? 3 : 4);
        root.Children.Add(title);

        var panel = new StackPanel { Spacing = compactRow ? 3 : 4 };
        if (snap.ClipboardItems.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "Copy text to save", Foreground = BrushFromHex(0x8E8E93), FontSize = 11 });
        }
        else
        {
            var limit = compactRow ? 2 : 5;
            foreach (var item in snap.ClipboardItems.Take(limit))
            {
                var btn = new Button
                {
                    Content = new TextBlock { Text = item, FontSize = 10, Foreground = BrushFromHex(0xFFFFFF), TextTrimming = TextTrimming.CharacterEllipsis },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = compactRow ? new Thickness(6, 2, 6, 2) : new Thickness(6, 3, 6, 3),
                    Background = BrushFromHex(0xFFFFFF, 20),
                    CornerRadius = new CornerRadius(6),
                };
                btn.Click += (_, _) => NativeWin32.TryWriteClipboardText(item);
                panel.Children.Add(btn);
            }
        }

        if (compactRow)
        {
            Grid.SetRow(panel, 1);
            root.Children.Add(panel);
            return root;
        }

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel,
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        return root;
    }

    private static UIElement BuildLabelTile(string title, string detail)
    {
        var p = new StackPanel { Spacing = 4 };
        p.Children.Add(MakeTileTitle(title.ToUpperInvariant()));
        p.Children.Add(new TextBlock { Text = detail, Foreground = BrushFromHex(0xA1A1A6), FontSize = 12 });
        return p;
    }

    private void RenderTrayRow(IslandViewSnapshot snap, uint accentHex)
    {
        TrayItemsPanel.Children.Clear();
        TrayZipButton.IsEnabled = snap.TrayItems.Count > 0;
        TrayClearButton.IsEnabled = snap.TrayItems.Count > 0;

        if (snap.TrayItems.Count == 0)
        {
            TrayItemsPanel.Children.Add(new TextBlock
            {
                Text = "Drop files here or click Add to keep them handy",
                Foreground = BrushFromHex(0x8E8E93),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
            });
            return;
        }

        foreach (var item in snap.TrayItems)
        {
            var card = new Button
            {
                Width = 92,
                Height = 68,
                Padding = new Thickness(6),
                CornerRadius = new CornerRadius(10),
                Background = BrushFromHex(0xFFFFFF, 24),
                BorderThickness = new Thickness(0),
            };
            var sp = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new FontIcon
            {
                Glyph = item.Kind == TrayItemKind.Folder ? "\uE8B7" : "\uE8A5",
                FontSize = 18,
                Foreground = BrushFromHex(accentHex),
            });
            sp.Children.Add(new TextBlock
            {
                Text = item.Name,
                Foreground = BrushFromHex(0xFFFFFF),
                FontSize = 10,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            card.Content = sp;
            card.Click += (_, _) => _controller.OpenTrayItem(item.Id);

            var menu = new MenuFlyout();
            var mOpen = new MenuFlyoutItem { Text = "Open" };
            mOpen.Click += (_, _) => _controller.OpenTrayItem(item.Id);
            var mRev = new MenuFlyoutItem { Text = "Reveal in Explorer" };
            mRev.Click += (_, _) => _controller.RevealTrayItem(item.Id);
            var mBeam = new MenuFlyoutItem { Text = "Beam to devices" };
            mBeam.Click += (_, _) => _controller.BeamTrayItemToPhone(item.Id);
            var mPng = new MenuFlyoutItem { Text = "Convert to PNG" };
            mPng.Click += (_, _) => _ = _controller.ConvertTrayImageAsync(item.Id, toPng: true);
            var mJpg = new MenuFlyoutItem { Text = "Convert to JPEG" };
            mJpg.Click += (_, _) => _ = _controller.ConvertTrayImageAsync(item.Id, toPng: false);
            var mRem = new MenuFlyoutItem { Text = "Remove" };
            mRem.Click += (_, _) => _controller.RemoveTrayItem(item.Id);

            menu.Items.Add(mOpen);
            menu.Items.Add(mRev);
            if (item.Kind == TrayItemKind.File)
            {
                menu.Items.Add(mBeam);
                if (IsImageExt(item.Path))
                {
                    menu.Items.Add(mPng);
                    menu.Items.Add(mJpg);
                }
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(mRem);
            card.ContextFlyout = menu;

            TrayItemsPanel.Children.Add(card);
        }
    }

    private static bool IsImageExt(string path)
    {
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp";
    }

    private void RenderEditBar(IslandViewSnapshot snap, double targetWidth)
    {
        var narrow = targetWidth < 520.0;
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

        EditDoneButton.Background = BrushFromHex(snap.Settings.Accent.ToHex());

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
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        _controller.AddTrayPaths(items.Select(i => i.Path));
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _pointerInside = true;
        _hoverCloseCts?.Cancel();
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
                try { _hoverOpenCts?.Cancel(); } catch { }
                var cts = new CancellationTokenSource();
                _hoverOpenCts = cts;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(JellyTokens.HoverOpenDelayMs, cts.Token);
                        DispatcherQueue.TryEnqueue(() => _controller.HoverEntered());
                    }
                    catch (OperationCanceledException) { }
                    finally { cts.Dispose(); }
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
        try { _hoverOpenCts?.Cancel(); } catch { }
        if (_latest.Mode == NotchStateKind.Peek)
        {
            _controller.PeekHold(false);
            return;
        }
        if (_latest.Mode == NotchStateKind.Expanded && _latest.ExpandOrigin == ExpandOrigin.Hover && !_latest.IsEditMode)
        {
            try { _hoverCloseCts?.Cancel(); } catch { }
            var cts = new CancellationTokenSource();
            _hoverCloseCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(JellyTokens.HoverCloseDelayMs, cts.Token);
                    if (!IsCursorInsideActiveBody())
                    {
                        DispatcherQueue.TryEnqueue(() => _controller.HoverExited());
                    }
                }
                catch (OperationCanceledException) { }
                finally { cts.Dispose(); }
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

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            _controller.Escape();
            e.Handled = true;
        }
    }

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
    private void OnTrayClearClicked(object sender, RoutedEventArgs e) => _controller.ClearTray();

    private async void OnTrayAddClicked(object sender, RoutedEventArgs e)
    {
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
        catch { }
    }

    private void UpdateHoverGuard(IslandViewSnapshot snap)
    {
        if (snap.Mode == NotchStateKind.Expanded && snap.ExpandOrigin == ExpandOrigin.Hover && !snap.IsEditMode)
        {
            if (_hoverGuardCts is not null) return;
            var cts = new CancellationTokenSource();
            _hoverGuardCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    var outsideTicks = 0;
                    while (!cts.IsCancellationRequested)
                    {
                        await Task.Delay(120, cts.Token);
                        if (!IsCursorInsideActiveBody())
                        {
                            outsideTicks++;
                            if (outsideTicks >= 2)
                            {
                                DispatcherQueue.TryEnqueue(() => _controller.HoverExited());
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
                finally { cts.Dispose(); }
            });
        }
        else
        {
            try { _hoverGuardCts?.Cancel(); } catch { }
            _hoverGuardCts = null;
        }
    }

    private bool IsCursorInsideActiveBody()
    {
        if (!NativeWin32.GetCursorPos(out var pt) || !NativeWin32.GetWindowRect(_hwnd, out var rect)) return false;
        var dpi = NativeWin32.GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var bodyW = (int)Math.Ceiling(_targetW * scale);
        var bodyH = (int)Math.Ceiling(_targetH * scale);
        var midX = (rect.Left + rect.Right) / 2;
        var margin = (int)Math.Ceiling(6 * scale);
        return pt.X >= midX - (bodyW / 2) - margin
            && pt.X <= midX + (bodyW / 2) + margin
            && pt.Y >= rect.Top
            && pt.Y <= rect.Top + bodyH + margin;
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeWin32.WM_NCCALCSIZE:
                if (wParam != IntPtr.Zero) return IntPtr.Zero;
                break;
            case NativeWin32.WM_ACTIVATE:
                if ((wParam.ToInt64() & 0xFFFF) == NativeWin32.WA_INACTIVE)
                {
                    DispatcherQueue.TryEnqueue(() => _controller.ClickedOutside());
                }
                break;
            case NativeWin32.WM_DPICHANGED:
            case NativeWin32.WM_DISPLAYCHANGE:
                DispatcherQueue.TryEnqueue(() => ApplySnapshot(_latest, immediate: true));
                break;
            case NativeWin32.WM_CLIPBOARDUPDATE:
                var clip = NativeWin32.TryReadClipboardText();
                DispatcherQueue.TryEnqueue(() => _controller.RecordClipboard(clip));
                break;
            case NativeWin32.WM_TRAYICON:
                var mouseMsg = lParam.ToInt64() & 0xFFFF;
                if (mouseMsg == NativeWin32.WM_LBUTTONUP)
                {
                    DispatcherQueue.TryEnqueue(() => _controller.PillClicked());
                }
                else if (mouseMsg == NativeWin32.WM_RBUTTONUP)
                {
                    ShowTrayMenu();
                }
                break;
            case NativeWin32.WM_COMMAND:
                var cmd = (uint)(wParam.ToInt64() & 0xFFFF);
                switch (cmd)
                {
                    case CmdOpen: DispatcherQueue.TryEnqueue(() => _controller.PillClicked()); break;
                    case CmdPairPhone: DispatcherQueue.TryEnqueue(() => _controller.RequestOpenPairing()); break;
                    case CmdSetupGuide: DispatcherQueue.TryEnqueue(() => _onOpenOnboarding()); break;
                    case CmdSettings: DispatcherQueue.TryEnqueue(() => _controller.RequestOpenSettings()); break;
                    case CmdUpdates: DispatcherQueue.TryEnqueue(() => _onOpenUpdates()); break;
                    case CmdLaunchAtLogin:
                        DispatcherQueue.TryEnqueue(() =>
                            _controller.UpdateSettings(_latest.Settings with { LaunchAtLogin = !_latest.Settings.LaunchAtLogin }));
                        break;
                    case CmdQuit: DispatcherQueue.TryEnqueue(() => _onQuit()); break;
                }
                break;
        }
        return NativeWin32.CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam);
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
        DetachRendering();
        _controller.BeforeOpen -= OnBeforeOpen;
        _controller.AfterClose -= OnAfterClose;
        _controller.StateChanged -= OnControllerStateChanged;
        try { _hoverOpenCts?.Cancel(); } catch { }
        try { _hoverCloseCts?.Cancel(); } catch { }
        try { _hoverGuardCts?.Cancel(); } catch { }
        _hoverOpenCts = null;
        _hoverCloseCts = null;
        _hoverGuardCts = null;
        if (_prevWndProc != IntPtr.Zero)
        {
            NativeWin32.SetWindowLongPtr(_hwnd, NativeWin32.GWL_WNDPROC, _prevWndProc);
        }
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

    private static TextBlock MakeTileTitle(string text) => new()
    {
        Text = text,
        Foreground = BrushFromHex(0x8E8E93),
        FontSize = 11,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
    };

    private static Grid MakeProgressBar(float fraction, uint fillHex) =>
        MakeProgressBarWithRefs(fraction, fillHex).Root;

    private static (Grid Root, ProgressBarRefs Refs) MakeProgressBarWithRefs(float fraction, uint fillHex)
    {
        var f = Math.Clamp(fraction, 0f, 1f);
        var track = new Grid { Height = 4 };
        track.Children.Add(new Border { Background = BrushFromHex(0xFFFFFF, 40), CornerRadius = new CornerRadius(2) });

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
                Foreground = BrushFromHex(tintHex is not null ? 0x000000u : 0xFFFFFFu),
            },
            Padding = compact ? new Thickness(5, 3, 5, 3) : new Thickness(7, 4, 7, 4),
            CornerRadius = new CornerRadius(6),
            Background = tintHex is uint h ? BrushFromHex(h) : BrushFromHex(0xFFFFFF, 28),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static SolidColorBrush BrushFromHex(uint hex, byte alpha = 255)
    {
        var key = (hex, alpha);
        if (BrushCache.TryGetValue(key, out var brush)) return brush;
        if (BrushCache.Count > 128) BrushCache.Clear();
        brush = new SolidColorBrush(ColorFromHex(hex, alpha));
        BrushCache[key] = brush;
        return brush;
    }

    private static Color ColorFromHex(uint hex, byte alpha = 255) => Color.FromArgb(
        alpha,
        (byte)((hex >> 16) & 0xFF),
        (byte)((hex >> 8) & 0xFF),
        (byte)(hex & 0xFF));
}
