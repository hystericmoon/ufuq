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

    private IntPtr _prevForeground;
    private IntPtr _trayIconHandle;
    private bool _pointerInside;
    private bool _pointerPressed;
    private double _pointerRelX;

    private string? _cachedArtKey;
    private BitmapImage? _cachedArtImage;
    private string? _selectedAiPeerId;
    private string? _selectedAgentsPeerId;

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

        CompositionTarget.Rendering += OnCompositionRendering;
        Activated += (_, _) => NativeWin32.ConfigureBorderlessDwm(_hwnd);
        Closed += (_, _) => Cleanup();

        ApplySnapshot(_latest, immediate: true);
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
        _latest = snap;

        var expanded = snap.Mode == NotchStateKind.Expanded;
        NativeWin32.ConfigureNotchToolWindow(_hwnd, focusable: expanded);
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

        var (w, h, r) = ComputeTargetSize(snap);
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
        }
        else
        {
            _animating = true;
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
                RenderExpanded(snap, w);
                break;
        }
    }

    private (double W, double H, double R) ComputeTargetSize(IslandViewSnapshot snap)
    {
        switch (snap.Mode)
        {
            case NotchStateKind.Peek:
                return (NotchGeometry.PeekWidth, NotchGeometry.PeekHeight, NotchGeometry.PeekRadius);
            case NotchStateKind.Hud:
                return (NotchGeometry.HudWidth, NotchGeometry.HudHeight, NotchGeometry.PeekRadius);
            case NotchStateKind.Expanded:
                var cols = Math.Max(4, snap.BentoPlan.TotalColumns);
                var w = BentoLayout.PanelWidth(cols, snap.IsEditMode);
                var h = BentoLayout.PanelHeight(NotchGeometry.CollapsedHeight, snap.IsEditMode, snap.IsTrayRowShown);
                return (w, h, snap.Settings.ShapeStyle.ExpandedRadius());
            default:
                var baseW = NotchGeometry.CollapsedWidth;
                var baseH = NotchGeometry.CollapsedHeight;
                if (_pointerPressed) return (baseW * JellyTokens.PressWidth, baseH * JellyTokens.PressHeight, NotchGeometry.CollapsedRadius);
                if (_pointerInside) return (baseW * JellyTokens.HoverSwell, baseH, NotchGeometry.CollapsedRadius);
                return (baseW, baseH, NotchGeometry.CollapsedRadius);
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
            JellyPath.Fill = new SolidColorBrush(Color.FromArgb(255, 0, 0, 0));
        }
        else
        {
            var alpha = (byte)Math.Clamp(235 - (glass * 55), 170, 238);
            JellyPath.Fill = new SolidColorBrush(Color.FromArgb(alpha, 10, 10, 13));
        }
    }

    private void ResizeWindowToEnvelope(double dipW, double dipH)
    {
        var dpi = NativeWin32.GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var mon = NativeWin32.PrimaryMonitorBounds();
        var monW = mon.Right - mon.Left;
        var pxW = (int)Math.Ceiling(dipW * scale);
        var pxH = (int)Math.Ceiling(dipH * scale);
        var pxX = mon.Left + ((monW - pxW) / 2);
        var pxY = mon.Top;
        AppWindow.MoveAndResize(new RectInt32(pxX, pxY, pxW, pxH));
        RootGrid.Width = dipW;
        RootGrid.Height = dipH;
    }

    private void OnCompositionRendering(object? sender, object e)
    {
        if (!_animating && Math.Abs(_targetLean - _animLean.Value) < 0.05) return;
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
        }
    }

    private void RenderJelly()
    {
        var canvasW = RootGrid.Width > 0 ? RootGrid.Width : _targetW + 28;
        var canvasH = RootGrid.Height > 0 ? RootGrid.Height : _targetH + 16;
        JellyPath.Width = canvasW;
        JellyPath.Height = canvasH;
        JellyPath.Data = JellyPathBuilder.Create(
            canvasW,
            _animW.Value,
            _animH.Value,
            _animR.Value,
            NotchGeometry.EarRadius,
            _animLean.Value);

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
        HudBarHost.Children.Clear();
        HudBarHost.Children.Add(MakeProgressBar((float)hud.Fraction, snap.Settings.Accent.ToHex()));
    }

    private void RenderExpanded(IslandViewSnapshot snap, double targetWidth)
    {
        ExpandedPanel.Width = targetWidth;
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

        BentoGridContainer.Children.Clear();
        BentoGridContainer.ColumnDefinitions.Clear();
        BentoGridContainer.RowDefinitions.Clear();

        var cols = Math.Max(1, snap.BentoPlan.TotalColumns);
        for (var c = 0; c < cols; c++)
        {
            BentoGridContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BentoLayout.SmallWidth) });
        }
        BentoGridContainer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BentoLayout.RowHeight) });
        BentoGridContainer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BentoLayout.RowHeight) });

        var tileRadius = Math.Max(8, snap.Settings.ShapeStyle.ExpandedRadius() - BentoLayout.Padding);

        foreach (var p in snap.BentoPlan.Placements)
        {
            var card = BuildTileCard(p, snap, accentHex, tileRadius);
            Grid.SetColumn(card, p.Col);
            Grid.SetRow(card, p.Row);
            Grid.SetColumnSpan(card, p.Cols);
            Grid.SetRowSpan(card, p.Rows);
            BentoGridContainer.Children.Add(card);
        }

        TrayBar.Visibility = snap.IsTrayRowShown ? Visibility.Visible : Visibility.Collapsed;
        if (snap.IsTrayRowShown) RenderTrayRow(snap, accentHex);

        EditTrayBar.Visibility = snap.IsEditMode ? Visibility.Visible : Visibility.Collapsed;
        if (snap.IsEditMode) RenderEditBar(snap);
    }

    private Border BuildTileCard(BentoGridPlacement placement, IslandViewSnapshot snap, uint accentHex, double radius)
    {
        var id = placement.Widget;
        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(snap.IsEditMode
                ? ColorFromHex(accentHex, 140)
                : Color.FromArgb(18, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = new Thickness(12),
        };

        var body = id switch
        {
            BentoWidgetId.Prayer => BuildPrayerTile(snap, accentHex),
            BentoWidgetId.Ai => BuildAiTile(snap, accentHex),
            BentoWidgetId.Agents => BuildAgentsTile(snap, accentHex),
            BentoWidgetId.Actions => BuildActionsTile(snap, accentHex),
            BentoWidgetId.Meetings => BuildMeetingsTile(snap, accentHex),
            BentoWidgetId.Transcribe => BuildTranscribeTile(snap, accentHex),
            BentoWidgetId.Timer => BuildTimerTile(snap, accentHex),
            BentoWidgetId.NowPlaying => BuildNowPlayingTile(snap, placement, accentHex),
            BentoWidgetId.System => BuildSystemTile(snap, accentHex),
            BentoWidgetId.Battery => BuildBatteryTile(snap, accentHex),
            BentoWidgetId.Clipboard => BuildClipboardTile(snap, accentHex),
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
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 3,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
        };

        var leftBtn = MakeMiniEditButton("\uE76B", () => _controller.MoveWidgetBy(id, -1));
        var rightBtn = MakeMiniEditButton("\uE76C", () => _controller.MoveWidgetBy(id, 1));
        var spanBtn = new Button
        {
            Content = span.Label,
            FontSize = 10,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Padding = new Thickness(6, 2, 6, 2),
            CornerRadius = new CornerRadius(6),
            Background = BrushFromHex(accentHex),
            Foreground = BrushFromHex(0x000000),
            BorderThickness = new Thickness(0),
        };
        spanBtn.Click += (_, _) => _controller.CycleWidgetSpan(id);

        var hideBtn = MakeMiniEditButton("\uE711", () => _controller.ToggleWidgetHidden(id), 0xFF6B5Eu);
        controls.Children.Add(leftBtn);
        controls.Children.Add(rightBtn);
        controls.Children.Add(spanBtn);
        controls.Children.Add(hideBtn);

        overlay.Children.Add(controls);
        border.Child = overlay;
        return border;
    }

    private static Button MakeMiniEditButton(string glyph, Action onClick, uint fgHex = 0xFFFFFFu)
    {
        var btn = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 9, Foreground = BrushFromHex(fgHex) },
            Padding = new Thickness(5, 3, 5, 3),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(Color.FromArgb(180, 18, 18, 22)),
            BorderThickness = new Thickness(0),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static UIElement BuildPrayerTile(IslandViewSnapshot snap, uint accentHex)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid();
        header.Children.Add(MakeTileTitle("PRAYER"));
        header.Children.Add(new TextBlock
        {
            Text = snap.Prayer?.LocationName ?? "Jakarta",
            Foreground = BrushFromHex(0x8E8E93),
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        root.Children.Add(header);

        var now = DateTimeOffset.Now;
        var nextName = snap.Prayer?.Next.DisplayName ?? "Prayer";
        var rem = snap.Prayer?.Next.Remaining(now) ?? TimeSpan.Zero;
        var countdownPanel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 2, Margin = new Thickness(0, 6, 0, 6) };
        countdownPanel.Children.Add(new TextBlock
        {
            Text = PrayerFormat.Countdown(rem),
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = 32,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        countdownPanel.Children.Add(new TextBlock
        {
            Text = $"until {nextName} · {snap.Hijri.Formatted}",
            Foreground = BrushFromHex(0xA1A1A6),
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetRow(countdownPanel, 1);
        root.Children.Add(countdownPanel);

        var bar = MakeProgressBar(snap.PrayerProgress, accentHex);
        bar.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(bar, 2);
        root.Children.Add(bar);

        var list = new Grid { RowSpacing = 2 };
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
                    FontSize = 11,
                    FontWeight = isNext ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                });
                row.Children.Add(new TextBlock
                {
                    Text = PrayerFormat.Clock(slot.Time, zone),
                    Foreground = BrushFromHex(isNext ? accentHex : 0xFFFFFF),
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Right,
                });
                Grid.SetRow(row, i);
                list.Children.Add(row);
            }
        }
        Grid.SetRow(list, 3);
        root.Children.Add(list);
        return root;
    }

    private UIElement BuildAiTile(IslandViewSnapshot snap, uint accentHex)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var livePeers = snap.LinkedPeers.Where(p => p.IsLive).ToList();
        var activePeer = _selectedAiPeerId is not null
            ? livePeers.FirstOrDefault(p => p.DeviceId == _selectedAiPeerId)
            : null;
        if (activePeer is null) _selectedAiPeerId = null;

        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(MakeTileTitle("AI USAGE"));
        if (livePeers.Count > 0)
        {
            titleRow.Children.Add(BuildEnvironmentSwitcher(
                "This PC",
                livePeers,
                _selectedAiPeerId,
                accentHex,
                id =>
                {
                    _selectedAiPeerId = id;
                    ApplySnapshot(_latest, immediate: true);
                }));
        }
        header.Children.Add(titleRow);

        var refreshBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE72C", FontSize = 11, Foreground = BrushFromHex(0xA1A1A6) },
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        refreshBtn.Click += (_, _) => _controller.RequestRefreshUsage();
        header.Children.Add(refreshBtn);
        root.Children.Add(header);

        var usageSamples = activePeer is not null ? activePeer.Usage : snap.Usage;
        var rows = new StackPanel { Spacing = 10 };
        if (usageSamples.Count == 0)
        {
            rows.Children.Add(new TextBlock
            {
                Text = activePeer is not null
                    ? $"No AI usage reported from {activePeer.DisplayName}."
                    : "No Claude, Codex, or Antigravity logs found yet.",
                Foreground = BrushFromHex(0xA1A1A6),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        else
        {
            foreach (var sample in usageSamples)
            {
                rows.Children.Add(BuildAiRow(sample, accentHex));
            }
        }
        Grid.SetRow(rows, 1);
        root.Children.Add(rows);
        return root;
    }

    private static UIElement BuildAiRow(AiUsageSample sample, uint accentHex)
    {
        var dotColor = sample.Kind switch
        {
            UsageProvider.Claude => 0xD97757u,
            UsageProvider.Codex => 0xE5E5EAu,
            UsageProvider.Antigravity => 0x6E9BFFu,
            _ => accentHex,
        };

        var panel = new StackPanel { Spacing = 3 };
        var top = new Grid();
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = BrushFromHex(dotColor) });
        left.Children.Add(new TextBlock { Text = sample.Provider, Foreground = BrushFromHex(0xFFFFFF), FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        top.Children.Add(left);

        var rightText = sample.IsTokenCount
            ? TokenFormat.Compact(sample.Tokens ?? 0)
            : $"{(int)(sample.Fraction * 100)}%";
        top.Children.Add(new TextBlock
        {
            Text = rightText,
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        panel.Children.Add(top);

        var barColor = sample.IsTokenCount
            ? dotColor
            : (sample.Fraction >= 0.95 ? 0xFF6B5Eu : sample.Fraction >= 0.80 ? 0xFFB340u : dotColor);
        var barFrac = sample.IsTokenCount ? (sample.Tokens > 0 ? 0.35 : 0.0) : sample.Fraction;
        panel.Children.Add(MakeProgressBar((float)barFrac, barColor));

        var detail = sample.IsTokenCount
            ? (sample.WeeklyTokens is { } wk ? $"5h local · Week {TokenFormat.Compact(wk)}" : "5h local tokens")
            : (sample.ResetsIn is { } r ? $"{sample.Window} · resets in {TokenFormat.HoursMinutes(r)}" : sample.Window ?? string.Empty);
        panel.Children.Add(new TextBlock { Text = detail, Foreground = BrushFromHex(0x8E8E93), FontSize = 10 });
        return panel;
    }

    private UIElement BuildAgentsTile(IslandViewSnapshot snap, uint accentHex)
    {
        var livePeers = snap.LinkedPeers.Where(p => p.IsLive).ToList();
        var activePeer = _selectedAgentsPeerId is not null
            ? livePeers.FirstOrDefault(p => p.DeviceId == _selectedAgentsPeerId)
            : null;
        if (activePeer is null) _selectedAgentsPeerId = null;

        var panel = new StackPanel { Spacing = 5 };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(MakeTileTitle("AGENTS"));
        if (livePeers.Count > 0)
        {
            header.Children.Add(BuildEnvironmentSwitcher(
                "This PC",
                livePeers,
                _selectedAgentsPeerId,
                accentHex,
                id =>
                {
                    _selectedAgentsPeerId = id;
                    ApplySnapshot(_latest, immediate: true);
                }));
        }
        panel.Children.Add(header);

        var agents = activePeer is not null ? activePeer.Agents : snap.Agents;
        if (agents.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "No active sessions", Foreground = BrushFromHex(0x8E8E93), FontSize = 11 });
            return panel;
        }
        var now = DateTimeOffset.Now;
        foreach (var a in agents.Take(3))
        {
            var dot = a.State switch
            {
                AgentSessionState.Waiting => 0xFFB340u,
                AgentSessionState.Running => accentHex,
                _ => 0x8E8E93u,
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            row.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = BrushFromHex(dot), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock
            {
                Text = $"{a.Title} · {AgentStateMachine.FormatStateWord(a, now)}",
                Foreground = BrushFromHex(0xFFFFFF),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            panel.Children.Add(row);
        }
        return panel;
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
                    ? new SolidColorBrush(Color.FromArgb(72, (byte)(accentHex >> 16), (byte)(accentHex >> 8), (byte)accentHex))
                    : new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
            };
            btn.Click += (_, _) => onSelect(peerId);
            row.Children.Add(btn);
        }
        AddPill(localTitle, null);
        foreach (var peer in peers) AddPill(peer.DisplayName, peer.DeviceId);
        return row;
    }

    private static UIElement BuildActionsTile(IslandViewSnapshot snap, uint accentHex)
    {
        var panel = new StackPanel { Spacing = 5 };
        panel.Children.Add(MakeTileTitle("GITHUB ACTIONS"));
        if (snap.Builds.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "No recent workflows", Foreground = BrushFromHex(0x8E8E93), FontSize = 11 });
            return panel;
        }
        foreach (var b in snap.Builds.Take(3))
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
                Padding = new Thickness(4, 2, 4, 2),
                Background = new SolidColorBrush(Colors.Transparent),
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
        return panel;
    }

    private UIElement BuildMeetingsTile(IslandViewSnapshot snap, uint accentHex)
    {
        var panel = new StackPanel { Spacing = 5 };
        panel.Children.Add(MakeTileTitle("MEETINGS"));
        var now = DateTimeOffset.Now;
        var m = snap.NextMeeting;
        if (m is not null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = m.Title,
                Foreground = BrushFromHex(0xFFFFFF),
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var sub = m.StartDate <= now ? "In progress" : $"at {m.StartDate:HH:mm}";
            panel.Children.Add(new TextBlock { Text = sub, Foreground = BrushFromHex(0x8E8E93), FontSize = 10 });
        }
        else
        {
            var devText = snap.MediaDevices.IsCameraInUse ? "Camera active" :
                snap.MediaDevices.IsMicInUse ? "Mic active" : "No upcoming calls";
            panel.Children.Add(new TextBlock { Text = devText, Foreground = BrushFromHex(0xA1A1A6), FontSize = 11 });
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var micMuted = snap.MediaDevices.IsMicMuted;
        var micBtn = MakeGlyphButton(
            micMuted ? "\uF781" : "\uE720",
            () => _controller.ToggleMicMute(),
            micMuted ? 0xFF6B5Eu : null);
        micBtn.IsEnabled = snap.MediaDevices.CanMuteMic;
        row.Children.Add(micBtn);

        if (m is not null && m.CanJoin(now) && !string.IsNullOrWhiteSpace(m.JoinUrl))
        {
            var join = new Button
            {
                Content = "Join",
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Padding = new Thickness(10, 3, 10, 3),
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

    private UIElement BuildTranscribeTile(IslandViewSnapshot snap, uint accentHex)
    {
        var panel = new StackPanel { Spacing = 5 };
        var header = new Grid();
        header.Children.Add(MakeTileTitle("VOICE"));
        header.Children.Add(new TextBlock
        {
            Text = snap.TranscribeRecording ? "REC" : "READY",
            Foreground = BrushFromHex(snap.TranscribeRecording ? 0xFF6B5Eu : accentHex),
            FontSize = 10,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        panel.Children.Add(header);

        panel.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(snap.Transcript)
                ? (snap.TranscribeStatus ?? "Press Record to transcribe")
                : snap.Transcript,
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = 11,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var rec = new Button
        {
            Content = snap.TranscribeRecording ? "Stop" : "Record",
            FontSize = 10,
            Padding = new Thickness(7, 3, 7, 3),
            Background = BrushFromHex(snap.TranscribeRecording ? 0xFF6B5Eu : accentHex),
            Foreground = BrushFromHex(0x000000),
            CornerRadius = new CornerRadius(6),
        };
        rec.Click += (_, _) => _ = _controller.ToggleTranscribeAsync();
        var copy = MakeGlyphButton("\uE8C8", () => _controller.CopyTranscript());
        var clr = MakeGlyphButton("\uE711", () => _controller.ClearTranscribe());
        btns.Children.Add(rec);
        btns.Children.Add(copy);
        btns.Children.Add(clr);
        panel.Children.Add(btns);
        return panel;
    }

    private UIElement BuildTimerTile(IslandViewSnapshot snap, uint accentHex)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(MakeTileTitle("TIMER"));
        panel.Children.Add(new TextBlock
        {
            Text = snap.Timer.Formatted,
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = 22,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var toggle = new Button
        {
            Content = snap.Timer.Running ? "Pause" : "Start",
            FontSize = 11,
            Padding = new Thickness(8, 3, 8, 3),
            Background = BrushFromHex(accentHex),
            Foreground = BrushFromHex(0x000000),
            CornerRadius = new CornerRadius(6),
        };
        toggle.Click += (_, _) => _controller.ToggleTimer();
        var reset = new Button
        {
            Content = "Reset",
            FontSize = 11,
            Padding = new Thickness(8, 3, 8, 3),
            Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            Foreground = BrushFromHex(0xFFFFFF),
            CornerRadius = new CornerRadius(6),
        };
        reset.Click += (_, _) => _controller.ResetTimer();
        btns.Children.Add(toggle);
        btns.Children.Add(reset);
        panel.Children.Add(btns);
        return panel;
    }

    private UIElement BuildNowPlayingTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex)
    {
        var panel = new StackPanel { Spacing = 4 };
        var header = new Grid();
        header.Children.Add(MakeTileTitle("NOW PLAYING"));
        var floatBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uEE49", FontSize = 10, Foreground = BrushFromHex(0xA1A1A6) },
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        ToolTipService.SetToolTip(floatBtn, "Float mini player");
        floatBtn.Click += (_, _) => _controller.RequestToggleFloatingPlayer();
        header.Children.Add(floatBtn);
        panel.Children.Add(header);

        var np = snap.NowPlaying;
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var artSize = placement.Cols >= 2 ? 44.0 : 30.0;
        var artBox = new Border
        {
            Width = artSize,
            Height = artSize,
            CornerRadius = new CornerRadius(7),
            Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
        };
        var artImg = GetCachedArtwork(np);
        if (artImg is not null)
        {
            artBox.Child = new Image { Source = artImg, Stretch = Stretch.UniformToFill };
        }
        else
        {
            artBox.Child = new FontIcon { Glyph = "\uEC4F", FontSize = 13, Foreground = BrushFromHex(0x8E8E93) };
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

        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        controls.Children.Add(MakeGlyphButton("\uE892", () => _ = _controller.PrevMediaAsync()));
        controls.Children.Add(MakeGlyphButton(np?.IsPlaying == true ? "\uE769" : "\uE768", () => _ = _controller.ToggleMediaPlayPauseAsync(), accentHex));
        controls.Children.Add(MakeGlyphButton("\uE893", () => _ = _controller.NextMediaAsync()));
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

    private UIElement BuildSystemTile(IslandViewSnapshot snap, uint accentHex)
    {
        var panel = new StackPanel { Spacing = 5 };
        panel.Children.Add(MakeTileTitle("SYSTEM"));
        panel.Children.Add(new TextBlock
        {
            Text = $"CPU {(int)snap.CpuPercent}% · RAM {(int)snap.RamPercent}%",
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        panel.Children.Add(MakeProgressBar((float)(snap.CpuPercent / 100.0), accentHex));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 2, 0, 0) };
        var awake = new Button
        {
            Content = snap.StayAwake ? "Awake" : "Keep Awake",
            FontSize = 10,
            Padding = new Thickness(6, 3, 6, 3),
            Background = snap.StayAwake ? BrushFromHex(accentHex) : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            Foreground = BrushFromHex(snap.StayAwake ? 0x000000u : 0xFFFFFFu),
            CornerRadius = new CornerRadius(6),
        };
        awake.Click += (_, _) => _controller.ToggleStayAwake();
        var voice = MakeGlyphButton("\uE720", () => _ = _controller.ToggleTranscribeAsync(), snap.TranscribeRecording ? 0xFF6B5Eu : null);
        row.Children.Add(awake);
        row.Children.Add(voice);
        panel.Children.Add(row);
        return panel;
    }

    private static UIElement BuildBatteryTile(IslandViewSnapshot snap, uint accentHex)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(MakeTileTitle("BATTERY"));
        panel.Children.Add(new TextBlock
        {
            Text = $"{snap.Battery.Percent}%",
            Foreground = BrushFromHex(0xFFFFFF),
            FontSize = 22,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        panel.Children.Add(MakeProgressBar(snap.Battery.Percent / 100f, snap.Battery.Percent <= 20 ? 0xFF6B5Eu : accentHex));
        panel.Children.Add(new TextBlock
        {
            Text = snap.Battery.StatusText,
            Foreground = BrushFromHex(0x8E8E93),
            FontSize = 10,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        return panel;
    }

    private static UIElement BuildClipboardTile(IslandViewSnapshot snap, uint accentHex)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(MakeTileTitle("CLIPBOARD"));
        if (snap.ClipboardItems.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "Copy text to save", Foreground = BrushFromHex(0x8E8E93), FontSize = 11 });
            return panel;
        }
        foreach (var item in snap.ClipboardItems.Take(2))
        {
            var btn = new Button
            {
                Content = new TextBlock { Text = item, FontSize = 10, Foreground = BrushFromHex(0xFFFFFF), TextTrimming = TextTrimming.CharacterEllipsis },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(6, 3, 6, 3),
                Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
                CornerRadius = new CornerRadius(6),
            };
            btn.Click += (_, _) => NativeWin32.TryWriteClipboardText(item);
            panel.Children.Add(btn);
        }
        return panel;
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
                Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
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

    private void RenderEditBar(IslandViewSnapshot snap)
    {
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
                BorderBrush = new SolidColorBrush(active ? Colors.White : Colors.Transparent),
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
                Background = active ? BrushFromHex(snap.Settings.Accent.ToHex()) : new SolidColorBrush(Color.FromArgb(25, 255, 255, 255)),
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
                Background = new SolidColorBrush(Color.FromArgb(25, 255, 255, 255)),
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
                _hoverOpenCts?.Cancel();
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
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerInside = false;
        _pointerPressed = false;
        _targetLean = 0;
        _hoverOpenCts?.Cancel();
        if (_latest.Mode == NotchStateKind.Peek)
        {
            _controller.PeekHold(false);
            return;
        }
        if (_latest.Mode == NotchStateKind.Expanded && _latest.ExpandOrigin == ExpandOrigin.Hover && !_latest.IsEditMode)
        {
            _hoverCloseCts?.Cancel();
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
    private void OnTrayZipClicked(object sender, RoutedEventArgs e) => _controller.ZipTray();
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
                var outsideTicks = 0;
                while (!cts.IsCancellationRequested)
                {
                    try { await Task.Delay(120, cts.Token); }
                    catch (OperationCanceledException) { break; }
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
            });
        }
        else
        {
            _hoverGuardCts?.Cancel();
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
        _hoverOpenCts?.Cancel();
        _hoverCloseCts?.Cancel();
        _hoverGuardCts?.Cancel();
        NativeWin32.RemoveClipboardFormatListener(_hwnd);
        var nid = new NativeWin32.NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeWin32.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = TrayIconId,
        };
        NativeWin32.Shell_NotifyIconW(2, ref nid);
    }

    private static TextBlock MakeTileTitle(string text) => new()
    {
        Text = text,
        Foreground = BrushFromHex(0x8E8E93),
        FontSize = 11,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
    };

    private static Grid MakeProgressBar(float fraction, uint fillHex)
    {
        var f = Math.Clamp(fraction, 0f, 1f);
        var track = new Grid { Height = 4 };
        track.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), CornerRadius = new CornerRadius(2) });
        if (f > 0f)
        {
            var fillGrid = new Grid();
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(f, GridUnitType.Star) });
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f - f, GridUnitType.Star) });
            var fill = new Border { Background = BrushFromHex(fillHex), CornerRadius = new CornerRadius(2) };
            fillGrid.Children.Add(fill);
            track.Children.Add(fillGrid);
        }
        return track;
    }

    private static Button MakeGlyphButton(string glyph, Action onClick, uint? tintHex = null)
    {
        var btn = new Button
        {
            Content = new FontIcon
            {
                Glyph = glyph,
                FontSize = 11,
                Foreground = BrushFromHex(tintHex is not null ? 0x000000u : 0xFFFFFFu),
            },
            Padding = new Thickness(7, 4, 7, 4),
            CornerRadius = new CornerRadius(6),
            Background = tintHex is uint h ? BrushFromHex(h) : new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static SolidColorBrush BrushFromHex(uint hex, byte alpha = 255) => new(ColorFromHex(hex, alpha));

    private static Color ColorFromHex(uint hex, byte alpha = 255) => Color.FromArgb(
        alpha,
        (byte)((hex >> 16) & 0xFF),
        (byte)((hex >> 8) & 0xFF),
        (byte)(hex & 0xFF));
}
