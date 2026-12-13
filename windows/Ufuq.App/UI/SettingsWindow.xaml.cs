using Microsoft.UI.Dispatching;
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
using WinUIEx;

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
            SystemBackdrop = new MicaBackdrop();
        }
        catch (Exception ex)
        {
            App.LogCrash("SettingsWindow.Backdrop", ex);
        }
        WindowHelpers.SizeAndClampToWorkArea(this, 820, 620);

        CityBox.ItemsSource = Cities.All.Select(c => c.Name).ToList();
        MethodBox.ItemsSource = new[] { "Kemenag (default)", "Muslim World League", "Umm al-Qura", "Custom angles" };
        AsrBox.ItemsSource = new[] { "Standard (Shafi'i, Maliki, Hanbali)", "Hanafi" };
        PreAdhanBox.ItemsSource = new[] { "Off", "5 minutes before", "10 minutes before", "15 minutes before", "20 minutes before" };
        AccentBox.ItemsSource = Enum.GetNames<UfuqAccent>();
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
                RefreshWidgetsPane(_controller.Settings);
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
        var w = width > 0 ? width : 820;
        if (w < 620)
        {
            SidebarColumn.Width = new GridLength(164);
            DetailScroll.Padding = new Thickness(16, 14, 16, 14);
        }
        else if (w < 860)
        {
            SidebarColumn.Width = new GridLength(196);
            DetailScroll.Padding = new Thickness(24, 20, 24, 20);
        }
        else
        {
            SidebarColumn.Width = new GridLength(206);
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
            SelectPane(key);
        }
    }

    private void SelectPane(string key)
    {
        PaneGeneral.Visibility = key == "general" ? Visibility.Visible : Visibility.Collapsed;
        PaneAppearance.Visibility = key == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        PaneWidgets.Visibility = key == "widgets" ? Visibility.Visible : Visibility.Collapsed;
        PanePrayer.Visibility = key == "prayer" ? Visibility.Visible : Visibility.Collapsed;
        PaneAi.Visibility = key == "ai" ? Visibility.Visible : Visibility.Collapsed;
        PaneMedia.Visibility = key == "media" ? Visibility.Visible : Visibility.Collapsed;
        PaneUpdates.Visibility = key == "updates" ? Visibility.Visible : Visibility.Collapsed;

        DetailContentGrid.MaxWidth = key == "widgets" ? 820 : 560;
        if (key == "widgets")
        {
            _loading = true;
            try { RefreshWidgetsPane(_controller.Settings); }
            finally { _loading = false; }
        }

        (PaneHeaderTitle.Text, PaneHeaderSubtitle.Text) = key switch
        {
            "appearance" => ("Appearance", "Accent color, notch corner geometry, and surface depth"),
            "widgets" => ("Notch & Widgets", "Resize tiles from 1×1 to 4×2, reorder, or toggle visibility"),
            "prayer" => ("Prayer Times", "City location and offline astronomical calculation method"),
            "ai" => ("AI & Agents", "Local Claude/Codex/Antigravity tracking and GitHub Actions"),
            "media" => ("Meetings & HUD", "Calendar ICS feed, mic/camera indicators, and volume HUD"),
            "updates" => ("Updates", "Automatic GitHub release checks and channels"),
            _ => ("General", "Notch behavior, shortcuts, and local device sync"),
        };

        var activeBg = Application.Current.Resources.TryGetValue("SubtleFillColorSecondaryBrush", out var bgRes) && bgRes is Brush bg
            ? bg
            : DesignTokens.Brush(DesignTokens.TextPrimary, 18);
        var activeBorder = Application.Current.Resources.TryGetValue("CardStrokeColorDefaultBrush", out var brRes) && brRes is Brush br
            ? br
            : DesignTokens.Brush(DesignTokens.TextPrimary, 36);
        var transparent = DesignTokens.Brush(DesignTokens.NotchBg, 0);

        foreach (var btn in new[] { NavGeneral, NavAppearance, NavWidgets, NavPrayer, NavAi, NavMedia, NavUpdates })
        {
            var selected = btn.Tag is string tag && tag == key;
            btn.Background = selected ? activeBg : transparent;
            btn.BorderBrush = selected ? activeBorder : transparent;
        }
    }

    private void LoadFromSettings(DesktopSettings s)
    {
        _loading = true;
        CityBox.SelectedItem = s.CityName;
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
        HudSwitch.IsOn = s.HudEnabled;
        AccentBox.SelectedItem = s.Accent.ToString();
        ShapeBox.SelectedItem = s.ShapeStyle.ToString();
        GlassSlider.Value = Math.Round(s.GlassAmount * 100);
        HoverSwitch.IsOn = s.HoverToOpen;
        LoginSwitch.IsOn = s.LaunchAtLogin;
        ReduceMotionSwitch.IsOn = s.ReduceMotion ?? !NativeWin32.AnimationsEnabled();
        AutoUpdateSwitch.IsOn = s.AutoCheckUpdates;
        BetaSwitch.IsOn = s.BetaUpdates;
        RenderClaudeList(s);
        RenderRepoList(s);
        RefreshWidgetsPane(s);
        RefreshHookButton();
        _loading = false;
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
        var cardBg = Application.Current.Resources.TryGetValue("CardBackgroundFillColorDefaultBrush", out var cbRes) && cbRes is Brush cb
            ? cb
            : DesignTokens.Brush(DesignTokens.TextPrimary, 10);
        var cardStroke = Application.Current.Resources.TryGetValue("CardStrokeColorDefaultBrush", out var csRes) && csRes is Brush cs
            ? cs
            : DesignTokens.Brush(DesignTokens.TextPrimary, 24);

        for (var i = 0; i < prefs.Order.Count; i++)
        {
            var id = prefs.Order[i];
            var idx = i;
            var visible = prefs.IsVisible(id);
            var span = prefs.SpanOf(id);

            var card = new Border
            {
                Background = cardBg,
                BorderBrush = visible ? DesignTokens.Brush(accentHex, 72) : cardStroke,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 12, 14, 12),
                Opacity = visible ? 1.0 : 0.62,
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

    private void OnHudToggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _controller.UpdateSettings(_controller.Settings with { HudEnabled = HudSwitch.IsOn });
    }

    private void OnAccentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AccentBox.SelectedItem is not string name || !Enum.TryParse<UfuqAccent>(name, out var accent)) return;
        _controller.UpdateSettings(_controller.Settings with { Accent = accent });
    }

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
