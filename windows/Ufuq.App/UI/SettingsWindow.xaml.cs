using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.Prayer;
using Ufuq.Core.Settings;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class SettingsWindow : Window
{
    private readonly IslandController _controller;
    private readonly Action _onCheckUpdates;
    private bool _loading;

    public SettingsWindow(IslandController controller, Action onCheckUpdates)
    {
        _controller = controller;
        _onCheckUpdates = onCheckUpdates;

        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
        this.SetWindowSize(520, 740);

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
        AccentBox.SelectedItem = s.Accent.ToString();
        ShapeBox.SelectedItem = s.ShapeStyle.ToString();
        GlassSlider.Value = Math.Round(s.GlassAmount * 100);
        HoverSwitch.IsOn = s.HoverToOpen;
        LoginSwitch.IsOn = s.LaunchAtLogin;
        ReduceMotionSwitch.IsOn = s.ReduceMotion ?? !Win32Interop.AnimationsEnabled();
        AutoUpdateSwitch.IsOn = s.AutoCheckUpdates;
        BetaSwitch.IsOn = s.BetaUpdates;
        RenderClaudeList(s);
        _loading = false;
    }

    private void RenderClaudeList(DesktopSettings s)
    {
        ClaudeListPanel.Children.Clear();
        foreach (var dir in s.ClaudeDirs)
        {
            var row = new Grid();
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
}
