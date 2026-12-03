using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.GitHub;
using Ufuq.Core.Prayer;
using Ufuq.Core.Settings;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class SettingsWindow : Window
{
    private readonly IslandController _controller;
    private readonly Action _onCheckUpdates;
    private readonly Action _onOpenOnboarding;
    private bool _loading;

    public SettingsWindow(IslandController controller, Action onCheckUpdates, Action onOpenOnboarding)
    {
        _controller = controller;
        _onCheckUpdates = onCheckUpdates;
        _onOpenOnboarding = onOpenOnboarding;

        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
        WindowHelpers.SizeAndClampToWorkArea(this, 540, 780);

        CityBox.ItemsSource = Cities.All.Select(c => c.Name).ToList();
        MethodBox.ItemsSource = new[] { "Kemenag (default)", "Muslim World League", "Umm al-Qura" };
        AccentBox.ItemsSource = Enum.GetNames<UfuqAccent>();
        ShapeBox.ItemsSource = Enum.GetNames<UfuqShapeStyle>();

        LoadFromSettings(controller.Settings);
    }

    private void LoadFromSettings(DesktopSettings s)
    {
        _loading = true;
        CityBox.SelectedItem = s.CityName;
        MethodBox.SelectedIndex = s.Method switch
        {
            CalcMethod.Mwl => 1,
            CalcMethod.UmmAlQura => 2,
            _ => 0,
        };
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
        RefreshHookButton();
        _loading = false;
    }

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
            _ => CalcMethod.Kemenag,
        };
        _controller.UpdateSettings(_controller.Settings with { Method = method });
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
        var token = GithubTokenBox.Password.Trim();
        if (string.IsNullOrEmpty(token)) return;
        GitHubTokenStore.Default().SaveToken(token);
        GithubTokenBox.Password = string.Empty;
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
