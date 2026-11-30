using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class FloatingTrayWindow : Window
{
    private readonly IslandController _controller;
    private readonly IntPtr _hwnd;

    public FloatingTrayWindow(IslandController controller, int cursorX, int cursorY)
    {
        _controller = controller;
        InitializeComponent();

        SystemBackdrop = new TransparentTintBackdrop();
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = false;
            p.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;

        _hwnd = WindowNative.GetWindowHandle(this);
        NativeWin32.ConfigureBorderlessDwm(_hwnd);
        NativeWin32.ConfigureNotchToolWindow(_hwnd, focusable: false);

        var dpi = NativeWin32.GetDpiForWindow(_hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var pxW = (int)Math.Ceiling(240 * scale);
        var pxH = (int)Math.Ceiling(160 * scale);
        AppWindow.MoveAndResize(new RectInt32(cursorX - (pxW / 2), cursorY - (pxH / 2), pxW, pxH));

        _controller.StateChanged += OnStateChanged;
        Closed += (_, _) => _controller.StateChanged -= OnStateChanged;
        Refresh(_controller.Current);
    }

    private void OnStateChanged() => DispatcherQueue.TryEnqueue(() => Refresh(_controller.Current));

    private void Refresh(IslandViewSnapshot snap)
    {
        ItemsHost.Children.Clear();
        if (snap.TrayItems.Count == 0)
        {
            ItemsHost.Children.Add(new TextBlock
            {
                Text = "Drop files here to hold them",
                Foreground = new SolidColorBrush(Color.FromArgb(255, 161, 161, 166)),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            return;
        }

        foreach (var item in snap.TrayItems.Take(4))
        {
            var btn = new Button
            {
                Content = new TextBlock
                {
                    Text = item.Name,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 4, 8, 4),
                Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
                CornerRadius = new CornerRadius(8),
            };
            btn.Click += (_, _) => _controller.OpenTrayItem(item.Id);
            ItemsHost.Children.Add(btn);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        _controller.AddTrayPaths(items.Select(i => i.Path));
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();
}
