using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.Settings;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class OnboardingWindow : Window
{
    private readonly IslandController _controller;
    private bool _loading;

    public OnboardingWindow(IslandController controller)
    {
        _controller = controller;
        InitializeComponent();
        try
        {
            SystemBackdrop = new MicaBackdrop();
        }
        catch (Exception ex)
        {
            App.LogCrash("OnboardingWindow.Backdrop", ex);
        }
        WindowHelpers.SizeAndClampToWorkArea(this, 500, 560);

        try
        {
            var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Ufuq.ico");
            if (File.Exists(icoPath))
            {
                AppLogo.Source = new BitmapImage(new Uri(icoPath));
            }
        }
        catch (Exception ex)
        {
            App.LogCrash("OnboardingWindow.Logo", ex);
        }

        _loading = true;
        AccentBox.ItemsSource = Enum.GetNames<UfuqAccent>();
        AccentBox.SelectedItem = controller.Settings.Accent.ToString();
        GlassSlider.Value = Math.Round(controller.Settings.GlassAmount * 100);
        _loading = false;

        RefreshHookState();
    }

    private void RefreshHookState()
    {
        var installed = ClaudeHookInstaller.IsInstalled(ClaudeHookInstaller.DefaultClaudeDir());
        HookButton.Content = installed ? "Enabled ✓" : "Enable Hook";
        HookButton.IsEnabled = !installed;
    }

    private void OnInstallHookClicked(object sender, RoutedEventArgs e)
    {
        if (ClaudeHookInstaller.Install(ClaudeHookInstaller.DefaultClaudeDir()))
        {
            RefreshHookState();
        }
    }

    private void OnPairClicked(object sender, RoutedEventArgs e) => _controller.RequestOpenPairing();

    private void OnAccentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AccentBox.SelectedItem is not string name || !Enum.TryParse<UfuqAccent>(name, out var accent)) return;
        _controller.UpdateSettings(_controller.Settings with { Accent = accent });
    }

    private void OnGlassChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        _controller.UpdateSettings(_controller.Settings with { GlassAmount = e.NewValue / 100.0 });
    }

    private void OnStartClicked(object sender, RoutedEventArgs e)
    {
        _controller.UpdateSettings(_controller.Settings with { HasCompletedOnboarding = true });
        Close();
    }
}
