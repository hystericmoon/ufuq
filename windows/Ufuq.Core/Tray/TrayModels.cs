using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ufuq.Core.Tray;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TrayItemKind { File, Folder }

public sealed record TrayItem(
    Guid Id,
    string Path,
    string Name,
    long? Size,
    DateTimeOffset AddedAt,
    TrayItemKind Kind);

public sealed record TrayDocument
{
    public int Version { get; init; } = 1;
    public List<TrayItem> Items { get; init; } = [];
    public List<string> PinnedFolders { get; init; } = [];
}

public sealed class TrayStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _filePath;
    private bool _saveBlocked;

    public TrayStore(string filePath)
    {
        _filePath = filePath;
    }

    public static TrayStore Default()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "ufuq")
            : Path.Combine(appData, "Ufuq");
        return new TrayStore(Path.Combine(dir, "tray.json"));
    }

    public TrayDocument Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return new TrayDocument();
            var doc = JsonSerializer.Deserialize<TrayDocument>(File.ReadAllText(_filePath), JsonOptions);
            if (doc is null || doc.Version > 1)
            {
                _saveBlocked = true;
                return new TrayDocument();
            }
            return doc;
        }
        catch
        {
            _saveBlocked = true;
            return new TrayDocument();
        }
    }

    public void Save(TrayDocument doc)
    {
        if (_saveBlocked) return;
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(doc, JsonOptions));
        }
        catch { }
    }
}

/// <summary>Detects quick horizontal drag-shake (3 direction reversals >= 24px within 0.5s).</summary>
public sealed class ShakeDetector
{
    private const double MinMove = 24.0;
    private const int RequiredReversals = 3;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(0.5);

    private double? _anchorX;
    private int _lastDir;
    private readonly List<DateTimeOffset> _reversals = [];

    public void Reset()
    {
        _anchorX = null;
        _lastDir = 0;
        _reversals.Clear();
    }

    public bool Update(double x, DateTimeOffset now)
    {
        if (_anchorX is not double anchor)
        {
            _anchorX = x;
            return false;
        }

        var dx = x - anchor;
        if (Math.Abs(dx) < MinMove) return false;

        var dir = dx > 0 ? 1 : -1;
        _anchorX = x;
        if (_lastDir != 0 && dir != _lastDir)
        {
            _reversals.Add(now);
            _reversals.RemoveAll(t => (now - t) > Window);
            if (_reversals.Count >= RequiredReversals)
            {
                Reset();
                return true;
            }
        }
        _lastDir = dir;
        return false;
    }
}

public static class TrayArchiveHelper
{
    public static string? ZipItems(IReadOnlyList<string> paths)
    {
        var existing = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (existing.Count == 0) return null;

        var first = existing[0];
        var parent = Path.GetDirectoryName(first) ?? Path.GetTempPath();
        var baseName = existing.Count == 1
            ? Path.GetFileNameWithoutExtension(first)
            : "Ufuq-Tray";
        var zipPath = Path.Combine(parent, $"{baseName}.zip");
        var idx = 1;
        while (File.Exists(zipPath))
        {
            zipPath = Path.Combine(parent, $"{baseName} ({idx++}).zip");
        }

        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var path in existing)
        {
            if (File.Exists(path))
            {
                archive.CreateEntryFromFile(path, Path.GetFileName(path));
            }
            else if (Directory.Exists(path))
            {
                var rootName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(path, file);
                    archive.CreateEntryFromFile(file, Path.Combine(rootName, rel));
                }
            }
        }
        return zipPath;
    }
}

public static class TrayFileFormat
{
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".tif", ".tiff", ".heic", ".heif",
    };

    private static readonly HashSet<string> VideoExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".mkv", ".webm", ".avi", ".m4v", ".wmv",
    };

    private static readonly HashSet<string> AudioExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".m4a", ".flac", ".ogg", ".aac", ".wma",
    };

    public static bool IsImage(string? path) =>
        !string.IsNullOrWhiteSpace(path) && ImageExts.Contains(Path.GetExtension(path));

    public static bool IsVideo(string? path) =>
        !string.IsNullOrWhiteSpace(path) && VideoExts.Contains(Path.GetExtension(path));

    public static bool IsAudio(string? path) =>
        !string.IsNullOrWhiteSpace(path) && AudioExts.Contains(Path.GetExtension(path));

    public static bool IsPdf(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    public static string FormatSize(long? bytes)
    {
        if (bytes is not long b || b < 0) return string.Empty;
        if (b < 1024) return $"{b} B";
        if (b < 1024 * 1024) return $"{(b / 1024.0):F1} KB";
        if (b < 1024L * 1024L * 1024L) return $"{(b / (1024.0 * 1024.0)):F1} MB";
        return $"{(b / (1024.0 * 1024.0 * 1024.0)):F2} GB";
    }

    public static string? SanitizeFileName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (trimmed is "." or "..") return null;
        var invalid = Path.GetInvalidFileNameChars();
        if (trimmed.IndexOfAny(invalid) >= 0) return null;
        if (trimmed.Contains('/') || trimmed.Contains('\\')) return null;
        return trimmed;
    }
}

public sealed record PdfImagePage(byte[] JpegBytes, int WidthPx, int HeightPx);

/// <summary>
/// Zero-dependency PDF 1.4 builder that embeds JPEG image streams (/DCTDecode) into a clean
/// multi-page PDF document (one image per page, scaled to fit US Letter / A4 aspect cleanly).
/// </summary>
public static class SimplePdfBuilder
{
    public static void CombineJpegsToPdf(IReadOnlyList<PdfImagePage> pages, Stream output)
    {
        if (pages.Count == 0) throw new ArgumentException("At least one page is required.", nameof(pages));

        // Object layout:
        // 1: Catalog
        // 2: Pages
        // For each page i (0..N-1):
        //   pageObj = 3 + i*3
        //   imgObj  = 4 + i*3
        //   cntObj  = 5 + i*3
        var totalObjects = 2 + (pages.Count * 3);
        var offsets = new long[totalObjects + 1];

        void WriteAscii(string s)
        {
            var bytes = Encoding.ASCII.GetBytes(s);
            output.Write(bytes, 0, bytes.Length);
        }

        WriteAscii("%PDF-1.4\n");
        output.Write([0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]);

        // 1: Catalog
        offsets[1] = output.Position;
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // 2: Pages
        var kids = new StringBuilder();
        for (var i = 0; i < pages.Count; i++)
        {
            if (i > 0) kids.Append(' ');
            kids.Append(3 + (i * 3)).Append(" 0 R");
        }
        offsets[2] = output.Position;
        WriteAscii($"2 0 obj\n<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>\nendobj\n");

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var w = Math.Max(1, page.WidthPx);
            var h = Math.Max(1, page.HeightPx);
            // Fit within 612x792 pt bounding box preserving exact aspect ratio
            var scale = Math.Min(612.0 / w, 792.0 / h);
            if (scale > 1.0) scale = 1.0;
            var ptW = Math.Max(1.0, w * scale);
            var ptH = Math.Max(1.0, h * scale);
            var ptWStr = ptW.ToString("0.##", CultureInfo.InvariantCulture);
            var ptHStr = ptH.ToString("0.##", CultureInfo.InvariantCulture);

            var pageObj = 3 + (i * 3);
            var imgObj = 4 + (i * 3);
            var cntObj = 5 + (i * 3);

            offsets[pageObj] = output.Position;
            WriteAscii(
                $"{pageObj} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {ptWStr} {ptHStr}] " +
                $"/Resources << /XObject << /Im0 {imgObj} 0 R >> >> /Contents {cntObj} 0 R >>\nendobj\n");

            offsets[imgObj] = output.Position;
            WriteAscii(
                $"{imgObj} 0 obj\n<< /Type /XObject /Subtype /Image /Width {w} /Height {h} " +
                $"/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {page.JpegBytes.Length} >>\nstream\n");
            output.Write(page.JpegBytes, 0, page.JpegBytes.Length);
            WriteAscii("\nendstream\nendobj\n");

            var content = $"q\n{ptWStr} 0 0 {ptHStr} 0 0 cm\n/Im0 Do\nQ\n";
            var contentBytes = Encoding.ASCII.GetBytes(content);
            offsets[cntObj] = output.Position;
            WriteAscii($"{cntObj} 0 obj\n<< /Length {contentBytes.Length} >>\nstream\n");
            output.Write(contentBytes, 0, contentBytes.Length);
            WriteAscii("endstream\nendobj\n");
        }

        var xrefPos = output.Position;
        WriteAscii($"xref\n0 {totalObjects + 1}\n");
        WriteAscii("0000000000 65535 f \n");
        for (var obj = 1; obj <= totalObjects; obj++)
        {
            WriteAscii($"{offsets[obj]:D10} 00000 n \n");
        }
        WriteAscii($"trailer\n<< /Size {totalObjects + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
    }
}
