using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.Settings;
using Ufuq.Core.Tray;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using WinRT.Interop;
using WinUIEx;

namespace Ufuq.App.UI;

internal sealed partial class FloatingTrayWindow : Window
{
    private readonly IslandController _controller;
    private readonly DispatcherQueue _dispatcher;
    private readonly IntPtr _hwnd;
    private readonly DispatcherTimer _autoCloseTimer;
    private bool _hadItems;
    private bool _dragging;
    private NativeWin32.POINT _dragStartCursor;
    private PointInt32 _dragStartPos;
    private bool _closed;

    public FloatingTrayWindow(IslandController controller, int cursorX, int cursorY)
    {
        _controller = controller;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        InitializeComponent();

        RootCard.BorderBrush = DesignTokens.MakeShellRimBrush(0.76);
        var useAcrylic = false;
        try
        {
            if (DesktopAcrylicController.IsSupported())
            {
                SystemBackdrop = new DesktopAcrylicBackdrop();
                useAcrylic = true;
            }
            else
            {
                SystemBackdrop = new TransparentTintBackdrop();
            }
        }
        catch
        {
            try { SystemBackdrop = new TransparentTintBackdrop(); } catch { }
        }

        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = false;
            p.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;

        _hwnd = WindowNative.GetWindowHandle(this);
        if (useAcrylic)
        {
            NativeWin32.ConfigureRoundedDwm(_hwnd);
            RootCard.Background = DesignTokens.Brush(DesignTokens.ShellBg, 206);
        }
        else
        {
            NativeWin32.ConfigureBorderlessDwm(_hwnd);
            RootCard.Background = DesignTokens.Brush(DesignTokens.ShellBg, 240);
        }
        NativeWin32.ConfigureNotchToolWindow(_hwnd, focusable: true);

        var work = NativeWin32.MonitorWorkAreaAt(cursorX, cursorY);
        var dpi = NativeWin32.GetDpiForMonitorAt(cursorX, cursorY);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var workW = Math.Max(260, work.Right - work.Left);
        var workH = Math.Max(200, work.Bottom - work.Top);

        var pxW = Math.Min(workW, (int)Math.Ceiling(276 * scale));
        var pxH = Math.Min(workH, (int)Math.Ceiling(256 * scale));
        var pxX = Math.Clamp(cursorX - (pxW / 2), work.Left, Math.Max(work.Left, work.Right - pxW));
        var pxY = Math.Clamp(cursorY - (pxH / 2), work.Top, Math.Max(work.Top, work.Bottom - pxH));
        AppWindow.MoveAndResize(new RectInt32(pxX, pxY, pxW, pxH));

        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            if (!_closed && _controller.Current.TrayItems.Count == 0) Close();
        };

        _controller.StateChanged += OnStateChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _autoCloseTimer.Stop();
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
        var accent = snap.Settings.Accent.ToHex();
        ItemsGrid.Children.Clear();
        ItemsGrid.ColumnDefinitions.Clear();
        ItemsGrid.RowDefinitions.Clear();

        var count = snap.TrayItems.Count;
        ItemCountBadge.Text = count.ToString();
        ItemCountBadge.Foreground = DesignTokens.Brush(accent);
        ItemCountBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ZipButton.IsEnabled = count > 0;
        ClearButton.IsEnabled = count > 0;
        PdfButton.IsEnabled = snap.TrayItems.Any(i => i.Kind == TrayItemKind.File && TrayFileFormat.IsImage(i.Path));

        if (count == 0)
        {
            ItemsGrid.Children.Add(new TextBlock
            {
                Text = "Drop files here to stage, convert, OCR, or drag out",
                Foreground = DesignTokens.Brush(DesignTokens.TextMuted),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(8, 36, 8, 8),
            });
            if (_hadItems && !_autoCloseTimer.IsEnabled)
            {
                _autoCloseTimer.Start();
            }
            return;
        }

        _hadItems = true;
        _autoCloseTimer.Stop();

        ItemsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ItemsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = (int)Math.Ceiling(count / 2.0);
        for (var r = 0; r < rows; r++) ItemsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var i = 0; i < count; i++)
        {
            var captured = snap.TrayItems[i];
            var card = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Height = 82,
                Padding = new Thickness(7, 6, 7, 5),
                CornerRadius = new CornerRadius(12),
                Background = DesignTokens.Brush(DesignTokens.TextPrimary, 20),
                BorderBrush = DesignTokens.Brush(DesignTokens.TextPrimary, 24),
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
            var thumbBox = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(8),
                Background = DesignTokens.Brush(DesignTokens.TextPrimary, 14),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new FontIcon
                {
                    Glyph = ItemGlyph(captured),
                    FontSize = 16,
                    Foreground = DesignTokens.Brush(accent),
                },
            };
            if (captured.Kind == TrayItemKind.File)
            {
                var cached = TrayThumbnailCache.GetOrLoad(captured.Path, bmp =>
                {
                    if (!_closed) thumbBox.Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
                });
                if (cached is not null)
                {
                    thumbBox.Child = new Image { Source = cached, Stretch = Stretch.UniformToFill };
                }
            }
            sp.Children.Add(thumbBox);
            sp.Children.Add(new TextBlock
            {
                Text = captured.Name,
                Foreground = DesignTokens.Brush(DesignTokens.TextPrimary),
                FontSize = 10.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            var sizeStr = captured.Kind == TrayItemKind.Folder ? "Folder" : TrayFileFormat.FormatSize(captured.Size);
            if (!string.IsNullOrEmpty(sizeStr))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = sizeStr,
                    Foreground = DesignTokens.Brush(DesignTokens.TextMuted),
                    FontFamily = DesignTokens.MonoFont,
                    FontSize = 8.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
            }

            card.Content = sp;
            card.Click += (_, _) => _controller.OpenTrayItem(captured.Id);
            card.ContextFlyout = BuildItemMenu(captured);

            Grid.SetColumn(card, i % 2);
            Grid.SetRow(card, i / 2);
            ItemsGrid.Children.Add(card);
        }
    }

    private MenuFlyout BuildItemMenu(TrayItem item)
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
        menu.Items.Add(mOpen);
        menu.Items.Add(mRev);
        menu.Items.Add(mShare);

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
                var mResize = new MenuFlyoutItem { Text = "Compress & Resize" };
                mResize.Click += (_, _) => _ = _controller.ResizeCompressTrayImageAsync(item.Id);
                var mNoBg = new MenuFlyoutItem { Text = "Remove Background" };
                mNoBg.Click += (_, _) => _ = _controller.RemoveTrayImageBackgroundAsync(item.Id);
                menu.Items.Add(mOcr);
                menu.Items.Add(mPng);
                menu.Items.Add(mJpg);
                menu.Items.Add(mResize);
                menu.Items.Add(mNoBg);
            }
            else if (TrayFileFormat.IsVideo(item.Path))
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                var mVid = new MenuFlyoutItem { Text = "Compress Video (720p)" };
                mVid.Click += (_, _) => _ = _controller.CompressTrayVideoAsync(item.Id);
                menu.Items.Add(mVid);
            }
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        var mRem = new MenuFlyoutItem { Text = "Remove" };
        mRem.Click += (_, _) => _controller.RemoveTrayItem(item.Id);
        menu.Items.Add(mRem);
        return menu;
    }

    private static string ItemGlyph(TrayItem item)
    {
        if (item.Kind == TrayItemKind.Folder) return "\uE8B7";
        if (TrayFileFormat.IsImage(item.Path)) return "\uEB9F";
        if (TrayFileFormat.IsVideo(item.Path)) return "\uE714";
        if (TrayFileFormat.IsAudio(item.Path)) return "\uE8D6";
        if (TrayFileFormat.IsPdf(item.Path)) return "\uEA90";
        return "\uE8A5";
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

    private void OnHeaderPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _dragging = true;
        NativeWin32.GetCursorPos(out _dragStartCursor);
        _dragStartPos = AppWindow.Position;
        HeaderBar.CapturePointer(e.Pointer);
    }

    private void OnHeaderPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging || !NativeWin32.GetCursorPos(out var cur)) return;
        var work = NativeWin32.MonitorWorkAreaAt(cur.X, cur.Y);
        var size = AppWindow.Size;
        var clampedX = Math.Clamp(_dragStartPos.X + (cur.X - _dragStartCursor.X), work.Left, Math.Max(work.Left, work.Right - size.Width));
        var clampedY = Math.Clamp(_dragStartPos.Y + (cur.Y - _dragStartCursor.Y), work.Top, Math.Max(work.Top, work.Bottom - size.Height));
        AppWindow.Move(new PointInt32(clampedX, clampedY));
    }

    private void OnHeaderPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        try { HeaderBar.ReleasePointerCapture(e.Pointer); } catch { }
    }

    private void OnPdfClicked(object sender, RoutedEventArgs e) => _ = _controller.CombineTrayImagesToPdfAsync();
    private void OnZipClicked(object sender, RoutedEventArgs e) => _ = _controller.ZipTrayAsync();
    private void OnClearClicked(object sender, RoutedEventArgs e) => _controller.ClearTray();
    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();
}
