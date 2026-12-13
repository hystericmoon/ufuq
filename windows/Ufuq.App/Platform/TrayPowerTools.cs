using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Ufuq.Core.Tray;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.MediaProperties;
using Windows.Media.Ocr;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using WinRT;

namespace Ufuq.App.Platform;

/// <summary>
/// Phase 2 Windows-native File Tray power tools (zero external NuGet dependencies):
/// - Windows built-in OCR (image file & full-screen capture)
/// - Multi-image Combine to PDF
/// - Image Convert (PNG / JPEG / BMP / TIFF), Resize/Compress, and Background Removal
/// - Video Compress to 720p MP4 (Windows MediaTranscoder)
/// - Native Windows Share Sheet (AirDrop equivalent)
/// - Safe inline file/folder rename
/// </summary>
internal static class TrayPowerTools
{
    private const int SRCCOPY = 0x00CC0020;
    private const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int width, int height, IntPtr hdcSrc, int xSrc, int ySrc, int rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);

    [ComImport]
    [Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow(IntPtr appWindow);
    }

    private static readonly Guid IidDataTransferManager = new("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");
    private static readonly object ShareLock = new();
    private static IReadOnlyList<string> _pendingSharePaths = [];
    private static DataTransferManager? _registeredDtm;
    private static IntPtr _registeredHwnd;

    public static async Task<string?> RecognizeImageTextAsync(string imagePath)
    {
        try
        {
            if (!File.Exists(imagePath)) return null;
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine is null) return null;

            using var stream = File.OpenRead(imagePath);
            var decoder = await BitmapDecoder.CreateAsync(stream.AsRandomAccessStream());
            using var raw = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            var res = await engine.RecognizeAsync(raw);
            var text = res?.Text?.Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> CaptureScreenOcrAsync()
    {
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine is null) return null;

            var bounds = NativeWin32.PrimaryMonitorBounds();
            var w = Math.Clamp(bounds.Right - bounds.Left, 1, 7680);
            var h = Math.Clamp(bounds.Bottom - bounds.Top, 1, 4320);

            var pixels = CaptureRegionBgra(bounds.Left, bounds.Top, w, h);
            if (pixels is null) return null;

            using var bmp = SoftwareBitmap.CreateCopyFromBuffer(
                pixels.AsBuffer(),
                BitmapPixelFormat.Bgra8,
                w,
                h,
                BitmapAlphaMode.Premultiplied);
            var res = await engine.RecognizeAsync(bmp);
            var text = res?.Text?.Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    private static byte[]? CaptureRegionBgra(int x, int y, int width, int height)
    {
        var screenDc = IntPtr.Zero;
        var memDc = IntPtr.Zero;
        var hBmp = IntPtr.Zero;
        var oldObj = IntPtr.Zero;
        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return null;
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return null;
            hBmp = CreateCompatibleBitmap(screenDc, width, height);
            if (hBmp == IntPtr.Zero) return null;
            oldObj = SelectObject(memDc, hBmp);
            if (!BitBlt(memDc, 0, 0, width, height, screenDc, x, y, SRCCOPY)) return null;

            var bi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0, // BI_RGB
                },
            };
            var buffer = new byte[width * height * 4];
            var lines = GetDIBits(memDc, hBmp, 0, (uint)height, buffer, ref bi, DIB_RGB_COLORS);
            return lines > 0 ? buffer : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldObj);
            if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static async Task<string?> CombineImagesToPdfAsync(IReadOnlyList<string> imagePaths)
    {
        try
        {
            var existing = imagePaths.Where(p => File.Exists(p) && TrayFileFormat.IsImage(p)).ToList();
            if (existing.Count == 0) return null;

            var pages = new List<PdfImagePage>(existing.Count);
            foreach (var imgPath in existing)
            {
                try
                {
                    using var fs = File.OpenRead(imgPath);
                    var decoder = await BitmapDecoder.CreateAsync(fs.AsRandomAccessStream());
                    using var bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                    using var mem = new InMemoryRandomAccessStream();
                    var props = new BitmapPropertySet
                    {
                        ["ImageQuality"] = new BitmapTypedValue(0.88f, PropertyType.Single),
                    };
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, mem, props);
                    encoder.SetSoftwareBitmap(bmp);
                    await encoder.FlushAsync();

                    var jpegBytes = new byte[mem.Size];
                    mem.Seek(0);
                    await mem.ReadAsync(jpegBytes.AsBuffer(), (uint)jpegBytes.Length, InputStreamOptions.None);
                    pages.Add(new PdfImagePage(jpegBytes, bmp.PixelWidth, bmp.PixelHeight));
                }
                catch { }
            }

            if (pages.Count == 0) return null;

            var dir = Path.GetDirectoryName(existing[0]) ?? Path.GetTempPath();
            var stem = existing.Count == 1 ? Path.GetFileNameWithoutExtension(existing[0]) : "Ufuq-Combined";
            var outPath = UniquePath(dir, stem, ".pdf");
            using (var outFs = File.Create(outPath))
            {
                SimplePdfBuilder.CombineJpegsToPdf(pages, outFs);
            }
            return outPath;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> ConvertImageFormatAsync(string sourcePath, string targetFormat)
    {
        try
        {
            if (!File.Exists(sourcePath)) return null;
            var (encoderId, ext) = targetFormat.ToLowerInvariant() switch
            {
                "png" => (BitmapEncoder.PngEncoderId, ".png"),
                "bmp" => (BitmapEncoder.BmpEncoderId, ".bmp"),
                "tif" or "tiff" => (BitmapEncoder.TiffEncoderId, ".tiff"),
                _ => (BitmapEncoder.JpegEncoderId, ".jpg"),
            };

            using var inStream = File.OpenRead(sourcePath);
            var decoder = await BitmapDecoder.CreateAsync(inStream.AsRandomAccessStream());
            using var softwareBitmap = await decoder.GetSoftwareBitmapAsync();

            var dir = Path.GetDirectoryName(sourcePath) ?? Path.GetTempPath();
            var stem = Path.GetFileNameWithoutExtension(sourcePath);
            var outPath = UniquePath(dir, stem, ext);

            using var outStream = File.Create(outPath);
            var encoder = await BitmapEncoder.CreateAsync(encoderId, outStream.AsRandomAccessStream());
            encoder.SetSoftwareBitmap(softwareBitmap);
            await encoder.FlushAsync();
            return outPath;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> ResizeCompressImageAsync(string sourcePath, uint maxDimension = 1600)
    {
        try
        {
            if (!File.Exists(sourcePath)) return null;
            using var inStream = File.OpenRead(sourcePath);
            var decoder = await BitmapDecoder.CreateAsync(inStream.AsRandomAccessStream());
            var origW = decoder.PixelWidth;
            var origH = decoder.PixelHeight;
            var maxSide = Math.Max(origW, origH);
            var scale = maxSide > maxDimension ? maxDimension / (double)maxSide : 1.0;
            var targetW = Math.Max(1u, (uint)Math.Round(origW * scale));
            var targetH = Math.Max(1u, (uint)Math.Round(origH * scale));

            using var softwareBitmap = await decoder.GetSoftwareBitmapAsync();
            var dir = Path.GetDirectoryName(sourcePath) ?? Path.GetTempPath();
            var stem = $"{Path.GetFileNameWithoutExtension(sourcePath)}-web";
            var outPath = UniquePath(dir, stem, ".jpg");

            using var outStream = File.Create(outPath);
            var props = new BitmapPropertySet
            {
                ["ImageQuality"] = new BitmapTypedValue(0.82f, PropertyType.Single),
            };
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, outStream.AsRandomAccessStream(), props);
            encoder.SetSoftwareBitmap(softwareBitmap);
            encoder.BitmapTransform.ScaledWidth = targetW;
            encoder.BitmapTransform.ScaledHeight = targetH;
            encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
            await encoder.FlushAsync();
            return outPath;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> RemoveBackgroundAsync(string sourcePath)
    {
        try
        {
            if (!File.Exists(sourcePath)) return null;
            using var inStream = File.OpenRead(sourcePath);
            var decoder = await BitmapDecoder.CreateAsync(inStream.AsRandomAccessStream());
            using var raw = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight);

            var w = raw.PixelWidth;
            var h = raw.PixelHeight;
            if (w <= 2 || h <= 2 || (long)w * h > 16_000_000) return null;

            var pixels = new byte[w * h * 4];
            raw.CopyToBuffer(pixels.AsBuffer());

            // Sample 4 corners to estimate solid backdrop color
            var corners = new[]
            {
                0,
                (w - 1) * 4,
                ((h - 1) * w) * 4,
                (((h - 1) * w) + (w - 1)) * 4,
            };
            var bgB = (int)corners.Average(o => pixels[o]);
            var bgG = (int)corners.Average(o => pixels[o + 1]);
            var bgR = (int)corners.Average(o => pixels[o + 2]);

            var visited = new bool[w * h];
            var queue = new Queue<int>(w * 2 + h * 2);

            void TrySeed(int px, int py)
            {
                var idx = (py * w) + px;
                if (visited[idx]) return;
                visited[idx] = true;
                queue.Enqueue(idx);
            }

            for (var x = 0; x < w; x++) { TrySeed(x, 0); TrySeed(x, h - 1); }
            for (var y = 0; y < h; y++) { TrySeed(0, y); TrySeed(w - 1, y); }

            const double hardDistSq = 36.0 * 36.0;
            const double featherDistSq = 58.0 * 58.0;

            while (queue.Count > 0)
            {
                var idx = queue.Dequeue();
                var o = idx * 4;
                var db = pixels[o] - bgB;
                var dg = pixels[o + 1] - bgG;
                var dr = pixels[o + 2] - bgR;
                var distSq = (dr * dr) + (dg * dg) + (db * db);

                if (distSq <= hardDistSq)
                {
                    pixels[o + 3] = 0;
                    var px = idx % w;
                    var py = idx / w;
                    if (px > 0) TrySeed(px - 1, py);
                    if (px + 1 < w) TrySeed(px + 1, py);
                    if (py > 0) TrySeed(px, py - 1);
                    if (py + 1 < h) TrySeed(px, py + 1);
                }
                else if (distSq <= featherDistSq)
                {
                    var frac = (Math.Sqrt(distSq) - 36.0) / 22.0;
                    pixels[o + 3] = (byte)Math.Clamp((int)Math.Round(pixels[o + 3] * frac), 0, 255);
                }
            }

            using var outBmp = SoftwareBitmap.CreateCopyFromBuffer(
                pixels.AsBuffer(),
                BitmapPixelFormat.Bgra8,
                w,
                h,
                BitmapAlphaMode.Straight);

            var dir = Path.GetDirectoryName(sourcePath) ?? Path.GetTempPath();
            var stem = $"{Path.GetFileNameWithoutExtension(sourcePath)}-nobg";
            var outPath = UniquePath(dir, stem, ".png");

            using var outStream = File.Create(outPath);
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outStream.AsRandomAccessStream());
            encoder.SetSoftwareBitmap(outBmp);
            await encoder.FlushAsync();
            return outPath;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> CompressVideoAsync(string sourcePath)
    {
        try
        {
            if (!File.Exists(sourcePath)) return null;
            var srcFile = await StorageFile.GetFileFromPathAsync(sourcePath);
            var dir = Path.GetDirectoryName(sourcePath) ?? Path.GetTempPath();
            var stem = $"{Path.GetFileNameWithoutExtension(sourcePath)}-720p";
            var outPath = UniquePath(dir, stem, ".mp4");
            File.Create(outPath).Dispose();
            var dstFile = await StorageFile.GetFileFromPathAsync(outPath);

            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
            var transcoder = new MediaTranscoder();
            var prep = await transcoder.PrepareFileTranscodeAsync(srcFile, dstFile, profile);
            if (!prep.CanTranscode)
            {
                try { File.Delete(outPath); } catch { }
                return null;
            }
            await prep.TranscodeAsync();
            return outPath;
        }
        catch
        {
            return null;
        }
    }

    public static bool ShowWindowsShareSheet(IntPtr hwnd, IReadOnlyList<string> paths)
    {
        if (hwnd == IntPtr.Zero || paths.Count == 0) return false;
        try
        {
            var existing = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (existing.Count == 0) return false;

            var interop = DataTransferManager.As<IDataTransferManagerInterop>();
            lock (ShareLock)
            {
                _pendingSharePaths = existing;
                if (_registeredDtm is null || _registeredHwnd != hwnd)
                {
                    var iid = IidDataTransferManager;
                    var ptr = interop.GetForWindow(hwnd, ref iid);
                    if (ptr == IntPtr.Zero) return false;
                    try
                    {
                        var dtm = MarshalInterface<DataTransferManager>.FromAbi(ptr);
                        dtm.DataRequested += OnShareDataRequested;
                        _registeredDtm = dtm;
                        _registeredHwnd = hwnd;
                    }
                    finally
                    {
                        Marshal.Release(ptr);
                    }
                }
            }
            interop.ShowShareUIForWindow(hwnd);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async void OnShareDataRequested(DataTransferManager sender, DataRequestedEventArgs args)
    {
        var deferral = args.Request.GetDeferral();
        try
        {
            IReadOnlyList<string> paths;
            lock (ShareLock) paths = _pendingSharePaths;

            var storageItems = new List<IStorageItem>();
            foreach (var p in paths)
            {
                try
                {
                    if (File.Exists(p)) storageItems.Add(await StorageFile.GetFileFromPathAsync(p));
                    else if (Directory.Exists(p)) storageItems.Add(await StorageFolder.GetFolderFromPathAsync(p));
                }
                catch { }
            }

            if (storageItems.Count > 0)
            {
                args.Request.Data.Properties.Title = storageItems.Count == 1
                    ? storageItems[0].Name
                    : $"{storageItems.Count} items from Ufuq";
                args.Request.Data.SetStorageItems(storageItems);
            }
            else
            {
                args.Request.FailWithDisplayText("Selected items could not be shared.");
            }
        }
        catch
        {
            args.Request.FailWithDisplayText("Could not prepare files for sharing.");
        }
        finally
        {
            deferral.Complete();
        }
    }

    public static string? RenameOnDisk(string oldPath, string newName)
    {
        var safe = TrayFileFormat.SanitizeFileName(newName);
        if (safe is null) return null;
        try
        {
            var full = Path.GetFullPath(oldPath);
            var parent = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(parent)) return null;
            var target = Path.Combine(parent, safe);
            if (string.Equals(full, target, StringComparison.OrdinalIgnoreCase)) return full;
            if (File.Exists(target) || Directory.Exists(target)) return null;

            if (File.Exists(full))
            {
                File.Move(full, target);
                return target;
            }
            if (Directory.Exists(full))
            {
                Directory.Move(full, target);
                return target;
            }
        }
        catch { }
        return null;
    }

    public static string? CopyOrMoveToFolder(string sourcePath, string targetFolder, bool move)
    {
        try
        {
            if (!Directory.Exists(targetFolder)) return null;
            if (File.Exists(sourcePath))
            {
                var stem = Path.GetFileNameWithoutExtension(sourcePath);
                var ext = Path.GetExtension(sourcePath);
                var dest = UniquePath(targetFolder, stem, ext);
                if (move) File.Move(sourcePath, dest);
                else File.Copy(sourcePath, dest);
                return dest;
            }
        }
        catch { }
        return null;
    }

    private static string UniquePath(string dir, string stem, string ext)
    {
        var candidate = Path.Combine(dir, $"{stem}{ext}");
        var idx = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(dir, $"{stem} ({idx++}){ext}");
        }
        return candidate;
    }
}

/// <summary>Bounded LRU thumbnail loader backed by Windows Shell StorageFile thumbnails.</summary>
internal static class TrayThumbnailCache
{
    private const int MaxEntries = 48;
    private static readonly Dictionary<string, BitmapImage> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static BitmapImage? GetOrLoad(string path, Action<BitmapImage> onReady)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        if (Cache.TryGetValue(path, out var existing)) return existing;

        _ = LoadAsync(path, onReady);
        return null;
    }

    private static async Task LoadAsync(string path, Action<BitmapImage> onReady)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 96, ThumbnailOptions.ResizeThumbnail);
            if (thumb is null || thumb.Size == 0) return;

            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(thumb);
            if (Cache.Count >= MaxEntries) Cache.Clear();
            Cache[path] = bmp;
            onReady(bmp);
        }
        catch { }
    }
}
