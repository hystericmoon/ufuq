using Microsoft.UI.Dispatching;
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
    private static readonly SolidColorBrush EmptyTextBrush = new(Color.FromArgb(255, 161, 161, 166));
    private static readonly SolidColorBrush ItemTextBrush = new(Color.FromArgb(255, 255, 255, 255));
    private static readonly SolidColorBrush ItemBgBrush = new(Color.FromArgb(28, 255, 255, 255));

    private readonly IslandController _controller;
    private readonly DispatcherQueue _dispatcher;
    private readonly IntPtr _hwnd;
    private bool _closed;

    public FloatingTrayWindow(IslandController controller, int cursorX, int cursorY)
    {
        _controller = controller;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        InitializeComponent();

        try { SystemBackdrop = new TransparentTintBackdrop(); } catch { }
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

        var work = NativeWin32.MonitorWorkAreaAt(cursorX, cursorY);
        var dpi = NativeWin32.GetDpiForMonitorAt(cursorX, cursorY);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var workW = Math.Max(200, work.Right - work.Left);
        var workH = Math.Max(140, work.Bottom - work.Top);

        var pxW = Math.Min(workW, (int)Math.Ceiling(240 * scale));
        var pxH = Math.Min(workH, (int)Math.Ceiling(180 * scale));
        var pxX = Math.Clamp(cursorX - (pxW / 2), work.Left, Math.Max(work.Left, work.Right - pxW));
        var pxY = Math.Clamp(cursorY - (pxH / 2), work.Top, Math.Max(work.Top, work.Bottom - pxH));
        AppWindow.MoveAndResize(new RectInt32(pxX, pxY, pxW, pxH));

        _controller.StateChanged += OnStateChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _controller.StateChanged -= OnStateChanged;
        };
        Refresh(_controller.Current);
    }

    private void OnStateChanged() => _dispatcher.TryEnqueue(() =>
    {
        if (!_closed) Refresh(_controller.Current);
    });

    private void Refresh(IslandViewSnapshot snap)
    {
        if (_closed) return;
        ItemsHost.Children.Clear();
        if (snap.TrayItems.Count == 0)
        {
            ItemsHost.Children.Add(new TextBlock
            {
                Text = "Drop files here to hold them",
                Foreground = EmptyTextBrush,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            return;
        }

        foreach (var item in snap.TrayItems)
        {
            var btn = new Button
            {
                Content = new TextBlock
                {
                    Text = item.Name,
                    Foreground = ItemTextBrush,
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 4, 8, 4),
                Background = ItemBgBrush,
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
        try
        {
            if (_closed || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items.Select(i =>
            {
                try { return i.Path; }
                catch { return string.Empty; }
            }).Where(p => !string.IsNullOrWhiteSpace(p));
            _controller.AddTrayPaths(paths);
        }
        catch (Exception ex)
        {
            App.LogCrash("FloatingTrayWindow.OnDrop", ex);
        }
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();
}
