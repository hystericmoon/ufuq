using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.GitHub;
using Ufuq.Core.Notch;
using Ufuq.Core.Prayer;
using Ufuq.Core.Settings;
using Ufuq.Core.Usage;
using Windows.Devices.Geolocation;

namespace Ufuq.App.UI;

internal sealed partial class SettingsWindow : Window
{
    private readonly IslandController _controller;
    private readonly Action _onCheckUpdates;
    private readonly Action _onOpenOnboarding;
    private readonly DispatcherQueue _dispatcher;
    private bool _loading;
    private bool _closed;
    private int _widgetGridCols = 2;
    private string _activePane = "general";

    private static readonly int[] PreAdhanOptions = [0, 5, 10, 15, 20];

    public SettingsWindow(IslandController controller, Action onCheckUpdates, Action onOpenOnboarding)
    {
        _controller = controller;
        _onCheckUpdates = onCheckUpdates;
        _onOpenOnboarding = onOpenOnboarding;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        InitializeComponent();
        try
        {
            if (DesktopAcrylicController.IsSupported())
            {
                SystemBackdrop = new DesktopAcrylicBackdrop();
            }
            else
            {
                SystemBackdrop = new MicaBackdrop();
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("SettingsWindow.Backdrop", ex);
        }
        WindowHelpers.SizeAndClampToWorkArea(this, 840, 640);

        CityBox.ItemsSource = Cities.All.Select(c => c.Name).ToList();
        MethodBox.ItemsSource = new[] { "Kemenag (default)", "Muslim World League", "Umm al-Qura", "Custom angles" };
        AsrBox.ItemsSource = new[] { "Standard (Shafi'i, Maliki, Hanbali)", "Hanafi" };
        PreAdhanBox.ItemsSource = new[] { "Off", "5 minutes before", "10 minutes before", "15 minutes before", "20 minutes before" };
        ShapeBox.ItemsSource = Enum.GetNames<UfuqShapeStyle>();

        controller.StateChanged += OnControllerStateChanged;
        SizeChanged += OnWindowSizeChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _controller.StateChanged -= OnControllerStateChanged;
        };

        UpdateResponsiveLayout(Bounds.Width);
        LoadFromSettings(controller.Settings);
        SelectPane("general");
    }

    private void OnControllerStateChanged()
    {
        if (_closed) return;
        _dispatcher.TryEnqueue(() =>
        {
            if (_closed) return;
            _loading = true;
            try
            {
                var s = _controller.Settings;
                RefreshWidgetsPane(s);
                RefreshAppearancePreview(s);
                RenderAccentSwatches(s);
                RefreshNavHighlights(_activePane, s.Accent.ToHex());
            }
            catch (Exception ex)
            {
                App.LogCrash("SettingsWindow.RefreshWidgets", ex);
            }
            finally
            {
                _loading = false;
            }
        });
    }

    private void OnWindowSizeChanged(object sender, WindowSizeChangedEventArgs args)
    {
        if (_closed) return;
        UpdateResponsiveLayout(args.Size.Width);
    }

    private void UpdateResponsiveLayout(double width)
    {
        var w = width > 0 ? width : 840;
        if (w < 620)
        {
            SidebarColumn.Width = new GridLength(168);
            DetailScroll.Padding = new Thickness(16, 14, 16, 14);
        }
        else if (w < 860)
        {
            SidebarColumn.Width = new GridLength(200);
            DetailScroll.Padding = new Thickness(24, 20, 24, 20);
        }
        else
        {
            SidebarColumn.Width = new GridLength(212);
            DetailScroll.Padding = new Thickness(26, 20, 26, 20);
        }

        var nextCols = w < 640 ? 1 : (w < 920 ? 2 : 3);
        if (nextCols != _widgetGridCols)
        {
            _widgetGridCols = nextCols;
            if (!_loading && PaneWidgets.Visibility == Visibility.Visible)
            {
                _loading = true;
                try { RefreshWidgetsPane(_controller.Settings); }
                finally { _loading = false; }
            }
        }
    }

    private void OnNavClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            FeedbackEngine.Play(FeedbackKind.SoftClick, _controller.Settings.FeedbackSoundsEnabled);
            SelectPane(key);
        }
    }

    private void SelectPane(string key)
    {
        _activePane = key;
        PaneGeneral.Visibility = key == "general" ? Visibility.Visible : Visibility.Collapsed;
        PaneAppearance.Visibility = key == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        PaneWidgets.Visibility = key == "widgets" ? Visibility.Visible : Visibility.Collapsed;
        PanePrayer.Visibility = key == "prayer" ? Visibility.Visible : Visibility.Collapsed;
        PaneAi.Visibility = key == "ai" ? Visibility.Visible : Visibility.Collapsed;
        PaneUtilities.Visibility = key == "utilities" ? Visibility.Visible : Visibility.Collapsed;
        PaneMedia.Visibility = key == "media" ? Visibility.Visible : Visibility.Collapsed;
        PaneUpdates.Visibility = key == "updates" ? Visibility.Visible : Visibility.Collapsed;

        DetailContentGrid.MaxWidth = key == "widgets" ? 820 : 580;
        if (key == "widgets")
        {
            _loading = true;
            try { RefreshWidgetsPane(_controller.Settings); }
            finally { _loading = false; }
        }
        else if (key == "appearance")
        {
            RefreshAppearancePreview(_controller.Settings);
            RenderAccentSwatches(_controller.Settings);
        }

        (PaneHeaderTitle.Text, PaneHeaderSubtitle.Text) = key switch
        {
            "appearance" => ("Appearance", "Accent color, notch corner geometry, and Optical Glass depth"),
            "widgets" => ("Notch & Widgets", "Resize tiles from 1×1 to 4×2, reorder, or toggle visibility"),
            "prayer" => ("Prayer Times", "City presets, custom GPS coordinates, and astronomical method"),
            "ai" => ("AI & Agents", "Local Claude/Codex/Antigravity tracking and GitHub Actions"),
            "utilities" => ("Utilities & HUD", "Pomodoro cycles, Volume & Brightness HUDs, Downloads, Bluetooth, and sounds"),
            "media" => ("Meetings", "Calendar ICS feed and active mic/camera indicators"),
            "updates" => ("Updates", "Automatic GitHub release checks and channels"),
            _ => ("General", "Notch behavior, shortcuts, and local device sync"),
        };

        RefreshNavHighlights(key, _controller.Settings.Accent.ToHex());
    }

    private void RefreshNavHighlights(string key, uint accentHex)
    {
        var activeBg = DesignTokens.Brush(accentHex, 28);
        var activeBorder = DesignTokens.Brush(accentHex, 88);
        var transparent = DesignTokens.Brush(DesignTokens.NotchBg, 0);

        foreach (var btn in new[] { NavGeneral, NavAppearance, NavWidgets, NavPrayer, NavAi, NavUtilities, NavMedia, NavUpdates })
        {
            var selected = btn.Tag is string tag && tag == key;
            btn.Background = selected ? activeBg : transparent;
            btn.BorderBrush = selected ? activeBorder : transparent;
            btn.Foreground = DesignTokens.Brush(selected ? DesignTokens.TextPrimary : DesignTokens.TextSecondary);
        }
    }

    private void LoadFromSettings(DesktopSettings s)
    {
        _loading = true;
        CityBox.SelectedItem = s.CityName;
        CityBox.IsEnabled = !s.UseCustomLocation;
        CustomLocationSwitch.IsOn = s.UseCustomLocation;
        CustomLocationPanel.Visibility = s.UseCustomLocation ? Visibility.Visible : Visibility.Collapsed;
        CustomLocNameBox.Text = s.CustomLocationName;
        CustomLatBox.Value = s.CustomLatitude;
        CustomLonBox.Value = s.CustomLongitude;
        CustomElevBox.Value = s.CustomElevation;
        CustomTzBox.Text = string.IsNullOrWhiteSpace(s.CustomTimeZoneId) ? TimeZoneInfo.Local.Id : s.CustomTimeZoneId;

        MethodBox.SelectedIndex = s.Method switch
        {
            CalcMethod.Mwl => 1,
            CalcMethod.UmmAlQura => 2,
            CalcMethod.Custom => 3,
            _ => 0,
        };
        CustomAnglesPanel.Visibility = s.Method == CalcMethod.Custom ? Visibility.Visible : Visibility.Collapsed;
        CustomFajrBox.Value = s.CustomFajrAngle;
        CustomIshaBox.Value = s.CustomIshaAngle;
        AsrBox.SelectedIndex = s.Asr == AsrMethod.Hanafi ? 1 : 0;
        var preIdx = Array.IndexOf(PreAdhanOptions, s.PrayerPreAdhanMinutes);
        PreAdhanBox.SelectedIndex = preIdx >= 0 ? preIdx : 2;
        LoadPrayerOffsets(s.PrayerOffsets);

        SyncSwitch.IsOn = s.SyncEnabled;
        AutoClipSwitch.IsOn = s.AutoSyncClipboard;
        var peers = _controller.Sync.Peers.Peers;
        LinkedPeersSummaryText.Text = peers.Count == 0
            ? "No linked computers yet."
            : $"Linked computers: {string.Join(", ", peers.Select(p => p.DisplayName))}";

        MeetingsSwitch.IsOn = s.CalendarMeetingsEnabled;
        IcsUrlBox.Text = s.CalendarIcsUrl ?? string.Empty;
        AutoDndSwitch.IsOn = s.AutoDndEnabled;
        DndStatusText.Text = NativeWin32.IsDoNotDisturbActive() ? "Windows DND is currently On" : "Windows DND is Off";

        ClaudeLiveSwitch.IsOn = s.ClaudeLiveLimitsEnabled;
        RefreshClaudeLiveStatus(s);

        PomoFocusBox.Value = s.Pomodoro.FocusMinutes;
        PomoShortBox.Value = s.Pomodoro.ShortBreakMinutes;
        PomoLongBox.Value = s.Pomodoro.LongBreakMinutes;
        PomoCyclesBox.Value = s.Pomodoro.CyclesBeforeLong;
        HudSwitch.IsOn = s.HudEnabled;
        BrightnessHudSwitch.IsOn = s.BrightnessHudEnabled;
        DownloadsSwitch.IsOn = s.DownloadsMonitorEnabled;
        BluetoothSwitch.IsOn = s.BluetoothMonitorEnabled;
        FeedbackSoundsSwitch.IsOn = s.FeedbackSoundsEnabled;

        ShapeBox.SelectedItem = s.ShapeStyle.ToString();
        GlassSlider.Value = Math.Round(s.GlassAmount * 100);
        HoverSwitch.IsOn = s.HoverToOpen;
        LoginSwitch.IsOn = s.LaunchAtLogin;
        AllDisplaysSwitch.IsOn = s.ShowOnAllDisplays;
        ReduceMotionSwitch.IsOn = s.ReduceMotion ?? !NativeWin32.AnimationsEnabled();
        AutoUpdateSwitch.IsOn = s.AutoCheckUpdates;
        BetaSwitch.IsOn = s.BetaUpdates;

        RenderAccentSwatches(s);
        RefreshAppearancePreview(s);
        RenderClaudeList(s);
        RenderRepoList(s);
        RefreshWidgetsPane(s);
        RefreshHookButton();
        _loading = false;
    }

    private void RenderAccentSwatches(DesktopSettings s)
    {
        AccentSwatchesPanel.Children.Clear();
        foreach (var accent in Enum.GetValues<UfuqAccent>())
        {
            var selected = s.Accent == accent;
            var hex = accent.ToHex();
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = DesignTokens.Brush(hex),
                VerticalAlignment = VerticalAlignment.Center,
            });
            content.Children.Add(new TextBlock
            {
                Text = accent.ToString(),
                FontSize = 11.5,
                FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = DesignTokens.Brush(selected ? DesignTokens.TextPrimary : DesignTokens.TextSecondary),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var chip = new Button
            {
                Content = content,
                Padding = new Thickness(10, 5, 10, 5),
                CornerRadius = new CornerRadius(12),
                Background = selected ? DesignTokens.Brush(hex, 36) : DesignTokens.Brush(DesignTokens.TextPrimary, 12),
                BorderBrush = selected ? DesignTokens.Brush(hex, 180) : DesignTokens.Brush(DesignTokens.TextPrimary, 24),
                BorderThickness = new Thickness(1),
            };
            var captured = accent;
            chip.Click += (_, _) =>
            {
                FeedbackEngine.Play(FeedbackKind.SoftClick, _controller.Settings.FeedbackSoundsEnabled);
                _controller.UpdateSettings(_controller.Settings with { Accent = captured });
            };
            AccentSwatchesPanel.Children.Add(chip);
        }
    }

    private void RefreshAppearancePreview(DesktopSettings s)
    {
        var accentHex = s.Accent.ToHex();
        var glass = Math.Clamp(s.GlassAmount, 0.0, 1.0);
        var radius = s.ShapeStyle.PeekRadius();

        PreviewJellyPath.Data = JellyPathBuilder.Create(340, 260, 82, radius, NotchGeometry.EarRadius);
        PreviewJellyPath.Fill = glass <= 0.02
            ? DesignTokens.Brush(DesignTokens.NotchBg)
            : DesignTokens.MakeGlassSurfaceBrush(glass);
        PreviewJellyPath.Stroke = DesignTokens.MakeShellRimBrush(glass <= 0.02 ? 0.36 : Math.Max(0.48, glass));

        PreviewAccentDot.Fill = DesignTokens.Brush(accentHex);
        PreviewAccentPill.Background = DesignTokens.Brush(accentHex);
        PreviewAccentLabel.Text = s.Accent.ToString();
        PreviewMetaText.Text = $"{s.ShapeStyle} · {(glass <= 0.02 ? "Solid" : $"Glass {(int)Math.Round(glass * 100)}%")}";
    }

    private void RefreshWidgetsPane(DesktopSettings s)
    {
        var prefs = s.Widgets.Normalize();
        var activeCount = prefs.Order.Count(prefs.IsVisible);
        var accentHex = s.Accent.ToHex();
        WidgetsCountText.Text = $"{activeCount} of {prefs.Order.Count} active";
        WidgetsCountText.Foreground = DesignTokens.Brush(accentHex);

        WidgetsCardsGrid.Children.Clear();
        WidgetsCardsGrid.ColumnDefinitions.Clear();
        WidgetsCardsGrid.RowDefinitions.Clear();

        var cols = Math.Max(1, _widgetGridCols);
        for (var c = 0; c < cols; c++)
        {
            WidgetsCardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        var rows = (int)Math.Ceiling(prefs.Order.Count / (double)cols);
        for (var r = 0; r < rows; r++)
        {
            WidgetsCardsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        var spanLabels = BentoWidgetPreferences.AllSpans.Select(sp => sp.Label).ToList();
        var cardBg = DesignTokens.Brush(0x141418);
        var cardStroke = DesignTokens.Brush(DesignTokens.TextPrimary, 26);

        for (var i = 0; i < prefs.Order.Count; i++)
        {
            var id = prefs.Order[i];
            var idx = i;
            var visible = prefs.IsVisible(id);
            var span = prefs.SpanOf(id);

            var card = new Border
            {
                Background = cardBg,
                BorderBrush = visible ? DesignTokens.Brush(accentHex, 86) : cardStroke,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 12, 14, 12),
                Opacity = visible ? 1.0 : 0.60,
            };

            var stack = new StackPanel { Spacing = 10 };

            var top = new Grid { ColumnSpacing = 8 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            top.Children.Add(new FontIcon
            {
                Glyph = WidgetGlyph(id),
                FontSize = 14,
                Foreground = visible ? DesignTokens.Brush(accentHex) : DesignTokens.Brush(DesignTokens.TextSecondary),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var titleTb = new TextBlock
            {
                Text = id.DisplayName(),
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = DesignTokens.Brush(DesignTokens.TextPrimary),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(titleTb, 1);
            top.Children.Add(titleTb);

            var visBtn = new Button
            {
                Content = visible ? "Shown" : "Hidden",
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Padding = new Thickness(9, 3, 9, 3),
                CornerRadius = new CornerRadius(10),
                Background = visible ? DesignTokens.Brush(accentHex) : DesignTokens.Brush(DesignTokens.TextPrimary, 16),
                Foreground = visible ? DesignTokens.Brush(DesignTokens.NotchBg) : DesignTokens.Brush(DesignTokens.TextSecondary),
                BorderThickness = new Thickness(0),
            };
            visBtn.Click += (_, _) => _controller.ToggleWidgetHidden(id);
            Grid.SetColumn(visBtn, 2);
            top.Children.Add(visBtn);

            stack.Children.Add(top);

            var bottom = new Grid { ColumnSpacing = 6 };
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var spanCombo = new ComboBox
            {
                ItemsSource = spanLabels,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                FontSize = 12,
                IsEnabled = visible,
            };
            var curSpanIdx = -1;
            for (var sIdx = 0; sIdx < BentoWidgetPreferences.AllSpans.Count; sIdx++)
            {
                var c = BentoWidgetPreferences.AllSpans[sIdx];
                if (c.Cols == span.Cols && c.Rows == span.Rows)
                {
                    curSpanIdx = sIdx;
                    break;
                }
            }
            spanCombo.SelectedIndex = curSpanIdx >= 0 ? curSpanIdx : 0;
            spanCombo.SelectionChanged += (_, _) =>
            {
                if (_loading) return;
                if (spanCombo.SelectedIndex >= 0 && spanCombo.SelectedIndex < BentoWidgetPreferences.AllSpans.Count)
                {
                    _controller.SetWidgetSpan(id, BentoWidgetPreferences.AllSpans[spanCombo.SelectedIndex]);
                }
            };
            bottom.Children.Add(spanCombo);

            var moveLeft = new Button
            {
                Content = new FontIcon { Glyph = "\uE76B", FontSize = 10 },
                Padding = new Thickness(8, 6, 8, 6),
                CornerRadius = new CornerRadius(8),
                IsEnabled = idx > 0,
            };
            ToolTipService.SetToolTip(moveLeft, "Move earlier");
            moveLeft.Click += (_, _) => _controller.MoveWidgetInOrder(id, -1);
            Grid.SetColumn(moveLeft, 1);
            bottom.Children.Add(moveLeft);

            var moveRight = new Button
            {
                Content = new FontIcon { Glyph = "\uE76C", FontSize = 10 },
                Padding = new Thickness(8, 6, 8, 6),
                CornerRadius = new CornerRadius(8),
                IsEnabled = idx < prefs.Order.Count - 1,
            };
            ToolTipService.SetToolTip(moveRight, "Move later");
            moveRight.Click += (_, _) => _controller.MoveWidgetInOrder(id, 1);
            Grid.SetColumn(moveRight, 2);
            bottom.Children.Add(moveRight);

            stack.Children.Add(bottom);
            card.Child = stack;

            Grid.SetColumn(card, idx % cols);
            Grid.SetRow(card, idx / cols);
            WidgetsCardsGrid.Children.Add(card);
        }
    }

    private static string WidgetGlyph(BentoWidgetId id) => id switch
    {
        BentoWidgetId.Prayer => "\uE708",
        BentoWidgetId.Ai => "\uE99A",
        BentoWidgetId.Agents => "\uE9D9",
        BentoWidgetId.Actions => "\uE8F1",
        BentoWidgetId.Meetings => "\uE787",
        BentoWidgetId.Timer => "\uE916",
        BentoWidgetId.Transcribe => "\uE720",
        BentoWidgetId.System => "\uE9D9",
        BentoWidgetId.Battery => "\uE83F",
        BentoWidgetId.NowPlaying => "\uEC4F",
        BentoWidgetId.Clipboard => "\uE77F",
        _ => "\uF0E2",
    };

    private void OnShowAllWidgetsClicked(object sender, RoutedEventArgs e) => _controller.ShowAllWidgets();
    private void OnResetWidgetsClicked(object sender, RoutedEventArgs e) => _controller.ResetWidgets();

    private void RefreshHookButton()
    {
        var installed = ClaudeHookInstaller.IsInstalled(ClaudeHookInstaller.DefaultClaudeDir());
        HookButton.Content = installed ? "Claude Code live agent hook enabled ✓" : "Enable Claude Code live agent hook";
        HookButton.IsEnabled = !installed;
    }

    private void RenderClaudeList(DesktopSettings s)
    {
        ClaudeListPanel.Children.Clear();
        foreach (var dir in s.ClaudeDirs)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = dir, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var rem = new Button { Content = "Remove" };
            rem.Click += (_, _) =>
            {
                var next = _controller.Settings with { ClaudeDirs = _controller.Settings.ClaudeDirs.Where(d => d != dir).ToList() };
                _controller.UpdateSettings(next);
                RenderClaudeList(next);
            };
            Grid.SetColumn(rem, 1);
            row.Children.Add(rem);
            ClaudeListPanel.Children.Add(row);
        }
    }

    private void RenderRepoList(DesktopSettings s)
    {
        RepoListPanel.Children.Clear();
        foreach (var repo in s.GithubManualRepos)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = repo, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var rem = new Button { Content = "Remove" };
            rem.Click += (_, _) =>
            {
                var next = _controller.Settings with { GithubManualRepos = _controller.Settings.GithubManualRepos.Where(r => r != repo).ToList() };
                _controller.UpdateSettings(next);
                RenderRepoList(next);
            };
            Grid.SetColumn(rem, 1);
            row.Children.Add(rem);
            RepoListPanel.Children.Add(row);
        }
    }

    private void LoadPrayerOffsets(PrayerOffsets o)
    {
        OffsetFajrBox.Value = o.Fajr;
        OffsetSunriseBox.Value = o.Sunrise;
        OffsetDhuhrBox.Value = o.Dhuhr;
        OffsetAsrBox.Value = o.Asr;
        OffsetMaghribBox.Value = o.Maghrib;
        OffsetIshaBox.Value = o.Isha;
    }

    private void OnCityChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CityBox.SelectedItem is not string city) return;
        _controller.UpdateSettings(_controller.Settings with { CityName = city });
    }

    private void OnCustomLocationToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var enabled = CustomLocationSwitch.IsOn;
        CityBox.IsEnabled = !enabled;
        CustomLocationPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        _controller.UpdateSettings(_controller.Settings with { UseCustomLocation = enabled });
    }

    private void OnCustomLocationEdited(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        CommitCustomLocation();
    }

    private void OnCustomLocationNumChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        CommitCustomLocation();
    }

    private void CommitCustomLocation()
    {
        var name = string.IsNullOrWhiteSpace(CustomLocNameBox.Text) ? "Custom" : CustomLocNameBox.Text.Trim();
        var lat = double.IsNaN(CustomLatBox.Value) ? Cities.Default.Latitude : Math.Clamp(CustomLatBox.Value, -85.0, 85.0);
        var lon = double.IsNaN(CustomLonBox.Value) ? Cities.Default.Longitude : Math.Clamp(CustomLonBox.Value, -180.0, 180.0);
        var elev = double.IsNaN(CustomElevBox.Value) ? 0 : Math.Clamp((int)Math.Round(CustomElevBox.Value), 0, 9000);
        var tz = string.IsNullOrWhiteSpace(CustomTzBox.Text) ? TimeZoneInfo.Local.Id : CustomTzBox.Text.Trim();
        _controller.UpdateSettings(_controller.Settings with
        {
            CustomLocationName = name,
            CustomLatitude = lat,
            CustomLongitude = lon,
            CustomElevation = elev,
            CustomTimeZoneId = tz,
        });
    }

    private async void OnDetectLocationClicked(object sender, RoutedEventArgs e)
    {
        DetectLocationButton.IsEnabled = false;
        LocationStatusText.Text = "Detecting Windows location…";
        LocationStatusText.Visibility = Visibility.Visible;
        try
        {
            var access = await Geolocator.RequestAccessAsync();
            if (access != GeolocationAccessStatus.Allowed)
            {
                LocationStatusText.Text = "Enable Location Services in Windows Settings to auto-detect coordinates.";
                return;
            }
            var geo = new Geolocator { DesiredAccuracyInMeters = 1000 };
            var pos = await geo.GetGeopositionAsync();
            if (_closed) return;

            var lat = Math.Round(pos.Coordinate.Point.Position.Latitude, 4);
            var lon = Math.Round(pos.Coordinate.Point.Position.Longitude, 4);
            var elev = Math.Clamp((int)Math.Round(pos.Coordinate.Point.Position.Altitude), 0, 9000);
            var tz = TimeZoneInfo.Local.Id;

            _loading = true;
            CustomLatBox.Value = lat;
            CustomLonBox.Value = lon;
            CustomElevBox.Value = elev;
            CustomTzBox.Text = tz;
            if (string.IsNullOrWhiteSpace(CustomLocNameBox.Text) || CustomLocNameBox.Text == "Custom")
            {
                CustomLocNameBox.Text = "My Location";
            }
            _loading = false;

            CommitCustomLocation();
            LocationStatusText.Text = $"Detected {lat:F4}, {lon:F4} ({tz})";
        }
        catch
        {
            if (!_closed)
            {
                LocationStatusText.Text = "Could not read Windows location — you can enter coordinates manually above.";
            }
        }
        finally
        {
            if (!_closed) DetectLocationButton.IsEnabled = true;
        }
    }

    private void OnMethodChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var method = MethodBox.SelectedIndex switch
        {
            1 => CalcMethod.Mwl,
            2 => CalcMethod.UmmAlQura,
            3 => CalcMethod.Custom,
            _ => CalcMethod.Kemenag,
        };
        CustomAnglesPanel.Visibility = method == CalcMethod.Custom ? Visibility.Visible : Visibility.Collapsed;
        _controller.UpdateSettings(_controller.Settings with { Method = method });
    }

    private void OnCustomAnglesChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        var fajr = double.IsNaN(CustomFajrBox.Value) ? 20.0 : Math.Clamp(CustomFajrBox.Value, 10.0, 25.0);
        var isha = double.IsNaN(CustomIshaBox.Value) ? 18.0 : Math.Clamp(CustomIshaBox.Value, 10.0, 25.0);
        _controller.UpdateSettings(_controller.Settings with
        {
            CustomFajrAngle = fajr,
            CustomIshaAngle = isha,
        });
    }

    private void OnAsrChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var asr = AsrBox.SelectedIndex == 1 ? AsrMethod.Hanafi : AsrMethod.Standard;
        _controller.UpdateSettings(_controller.Settings with { Asr = asr });
    }

    private void OnPreAdhanChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PreAdhanBox.SelectedIndex < 0 || PreAdhanBox.SelectedIndex >= PreAdhanOptions.Length) return;
        var mins = PreAdhanOptions[PreAdhanBox.SelectedIndex];
        _controller.UpdateSettings(_controller.Settings with { PrayerPreAdhanMinutes = mins });
    }

    private void OnPrayerOffsetChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        static int ClampInt(NumberBox box) => double.IsNaN(box.Value) ? 0 : Math.Clamp((int)Math.Round(box.Value), -30, 30);
        var offsets = new PrayerOffsets(
            Fajr: ClampInt(OffsetFajrBox),
            Sunrise: ClampInt(OffsetSunriseBox),
            Dhuhr: ClampInt(OffsetDhuhrBox),
            Asr: ClampInt(OffsetAsrBox),
            Maghrib: ClampInt(OffsetMaghribBox),
            Isha: ClampInt(OffsetIshaBox));
        _controller.UpdateSettings(_controller.Settings with { PrayerOffsets = offsets });
    }

    private void OnResetOffsetsClicked(object sender, RoutedEventArgs e)
    {
        var zero = new PrayerOffsets();
        _loading = true;
        LoadPrayerOffsets(zero);
        _loading = false;
        _controller.UpdateSettings(_controller.Settings with { PrayerOffsets = zero });
    }

    private void OnPomodoroConfigChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        static int ClampInt(NumberBox box, int def, int min, int max) =>
            double.IsNaN(box.Value) ? def : Math.Clamp((int)Math.Round(box.Value), min, max);
        _controller.UpdateSettings(_controller.Settings with
        {
            PomodoroFocusMinutes = ClampInt(PomoFocusBox, 25, 5, 90),
            PomodoroShortBreakMinutes = ClampInt(PomoShortBox, 5, 1, 30),
            PomodoroLongBreakMinutes = ClampInt(PomoLongBox, 15, 5, 60),
            PomodoroCyclesBeforeLong = ClampInt(PomoCyclesBox, 4, 2, 8),
        });
    }

    private void OnSyncToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { SyncEnabled = SyncSwitch.IsOn });
    }

    private void OnAutoClipToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { AutoSyncClipboard = AutoClipSwitch.IsOn });
    }

    private void OnPairPhoneClicked(object sender, RoutedEventArgs e) => _controller.RequestOpenPairing();

    private void OnAddClaudeDirClicked(object sender, RoutedEventArgs e)
    {
        var dir = NewClaudeDirBox.Text.Trim();
        if (string.IsNullOrEmpty(dir)) return;
        var nextDirs = _controller.Settings.ClaudeDirs.Append(dir).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var next = _controller.Settings with { ClaudeDirs = nextDirs };
        _controller.UpdateSettings(next);
        NewClaudeDirBox.Text = string.Empty;
        RenderClaudeList(next);
    }

    private void OnInstallHookClicked(object sender, RoutedEventArgs e)
    {
        if (ClaudeHookInstaller.Install(ClaudeHookInstaller.DefaultClaudeDir()))
        {
            RefreshHookButton();
        }
    }

    private void RefreshClaudeLiveStatus(DesktopSettings s)
    {
        var hasToken = ClaudeLiveLimits.ReadSavedToken() is not null;
        if (!s.ClaudeLiveLimitsEnabled)
        {
            ClaudeLiveStatusText.Text = hasToken
                ? "Token saved · Turn on the switch above to fetch live 5h & weekly %."
                : "Off · Uses local Claude Code logs by default.";
        }
        else if (!string.IsNullOrWhiteSpace(_controller.ClaudeLiveStatus))
        {
            ClaudeLiveStatusText.Text = _controller.ClaudeLiveStatus;
        }
        else
        {
            ClaudeLiveStatusText.Text = hasToken
                ? "Connected · Live 5h & weekly % active."
                : "No token imported yet — click Import from Claude Code.";
        }
    }

    private void OnClaudeLiveToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var next = _controller.Settings with { ClaudeLiveLimitsEnabled = ClaudeLiveSwitch.IsOn };
        _controller.UpdateSettings(next);
        RefreshClaudeLiveStatus(next);
    }

    private void OnImportClaudeTokenClicked(object sender, RoutedEventArgs e)
    {
        var (ok, msg) = ClaudeLiveLimits.ImportTokenFromClaudeCredentials();
        ClaudeLiveStatusText.Text = msg;
        if (ok)
        {
            _loading = true;
            ClaudeLiveSwitch.IsOn = true;
            _loading = false;
            _controller.UpdateSettings(_controller.Settings with { ClaudeLiveLimitsEnabled = true });
            _controller.RequestRefreshUsage();
        }
    }

    private void OnClearClaudeTokenClicked(object sender, RoutedEventArgs e)
    {
        ClaudeLiveLimits.ClearToken();
        _loading = true;
        ClaudeLiveSwitch.IsOn = false;
        _loading = false;
        var next = _controller.Settings with { ClaudeLiveLimitsEnabled = false };
        _controller.UpdateSettings(next);
        ClaudeLiveStatusText.Text = "Saved Claude token removed.";
    }

    private void OnSaveGithubTokenClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var token = GithubTokenBox.Password.Trim();
            if (string.IsNullOrEmpty(token)) return;
            GitHubTokenStore.Default().SaveToken(token);
            GithubTokenBox.Password = string.Empty;
        }
        catch (Exception ex)
        {
            App.LogCrash("SettingsWindow.SaveGithubToken", ex);
        }
    }

    private void OnAddRepoClicked(object sender, RoutedEventArgs e)
    {
        var repo = NewRepoBox.Text.Trim();
        if (!repo.Contains('/')) return;
        var nextRepos = _controller.Settings.GithubManualRepos.Append(repo).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var next = _controller.Settings with { GithubManualRepos = nextRepos };
        _controller.UpdateSettings(next);
        NewRepoBox.Text = string.Empty;
        RenderRepoList(next);
    }

    private void OnMeetingsToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { CalendarMeetingsEnabled = MeetingsSwitch.IsOn });
    }

    private void OnIcsUrlLostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var val = string.IsNullOrWhiteSpace(IcsUrlBox.Text) ? null : IcsUrlBox.Text.Trim();
        _controller.UpdateSettings(_controller.Settings with { CalendarIcsUrl = val });
    }

    private void OnAutoDndToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { AutoDndEnabled = AutoDndSwitch.IsOn });
    }

    private void OnTestDndClicked(object sender, RoutedEventArgs e)
    {
        var nowOn = NativeWin32.ToggleDoNotDisturb();
        DndStatusText.Text = nowOn ? "Windows DND is currently On" : "Windows DND is Off";
    }

    private void OnHudToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { HudEnabled = HudSwitch.IsOn });
    }

    private void OnBrightnessHudToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { BrightnessHudEnabled = BrightnessHudSwitch.IsOn });
    }

    private void OnDownloadsToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { DownloadsMonitorEnabled = DownloadsSwitch.IsOn });
    }

    private void OnBluetoothToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { BluetoothMonitorEnabled = BluetoothSwitch.IsOn });
    }

    private void OnFeedbackSoundsToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var enabled = FeedbackSoundsSwitch.IsOn;
        _controller.UpdateSettings(_controller.Settings with { FeedbackSoundsEnabled = enabled });
        FeedbackEngine.Play(FeedbackKind.Toggle, enabled);
    }

    private void OnTestSoundClicked(object sender, RoutedEventArgs e) =>
        FeedbackEngine.Play(FeedbackKind.Chime, enabled: true);

    private void OnShapeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ShapeBox.SelectedItem is not string name || !Enum.TryParse<UfuqShapeStyle>(name, out var shape)) return;
        _controller.UpdateSettings(_controller.Settings with { ShapeStyle = shape });
    }

    private void OnGlassChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        _controller.UpdateSettings(_controller.Settings with { GlassAmount = e.NewValue / 100.0 });
    }

    private void OnHoverToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { HoverToOpen = HoverSwitch.IsOn });
    }

    private void OnLoginToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { LaunchAtLogin = LoginSwitch.IsOn });
    }

    private void OnAllDisplaysToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { ShowOnAllDisplays = AllDisplaysSwitch.IsOn });
    }

    private void OnReduceMotionToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { ReduceMotion = ReduceMotionSwitch.IsOn });
    }

    private void OnAutoUpdateToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { AutoCheckUpdates = AutoUpdateSwitch.IsOn });
    }

    private void OnBetaToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { BetaUpdates = BetaSwitch.IsOn });
    }

    private void OnCheckUpdatesClicked(object sender, RoutedEventArgs e) => _onCheckUpdates();
    private void OnOpenOnboardingClicked(object sender, RoutedEventArgs e) => _onOpenOnboarding();
}
