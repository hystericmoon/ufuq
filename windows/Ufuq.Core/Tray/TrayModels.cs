using System.IO.Compression;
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
