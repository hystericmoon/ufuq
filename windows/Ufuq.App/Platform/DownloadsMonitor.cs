namespace Ufuq.App.Platform;

/// <summary>
/// Watches %USERPROFILE%\Downloads with FileSystemWatcher (zero polling) to surface
/// active browser downloads in the notch wing and emit a "Download ready" peek when complete.
/// </summary>
internal sealed class DownloadsMonitor : IDisposable
{
    private static readonly HashSet<string> PartialExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload",
        ".part",
        ".tmp",
        ".opdownload",
        ".download",
    };

    private readonly object _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _activePartials = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private bool _enabled = true;
    private bool _disposed;

    public event Action<string?>? ActiveDownloadChanged;
    public event Action<string, string>? DownloadCompleted;

    public string? ActiveDownloadName
    {
        get
        {
            lock (_lock)
            {
                return _activePartials.Count == 0
                    ? null
                    : CleanPartialName(_activePartials.OrderByDescending(kv => kv.Value).First().Key);
            }
        }
    }

    public void Start(bool enabled = true)
    {
        _enabled = enabled;
        if (!enabled) return;
        EnsureWatcher();
    }

    public void SetEnabled(bool enabled)
    {
        if (_disposed || _enabled == enabled) return;
        _enabled = enabled;
        if (enabled)
        {
            EnsureWatcher();
        }
        else
        {
            StopWatcher();
            lock (_lock) _activePartials.Clear();
            ActiveDownloadChanged?.Invoke(null);
        }
    }

    private void EnsureWatcher()
    {
        if (_disposed || _watcher is not null) return;
        try
        {
            var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (!Directory.Exists(downloads)) return;

            var fsw = new FileSystemWatcher(downloads)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = true,
            };
            fsw.Created += OnCreated;
            fsw.Renamed += OnRenamed;
            fsw.Deleted += OnDeleted;
            _watcher = fsw;
        }
        catch { }
    }

    private void StopWatcher()
    {
        var fsw = Interlocked.Exchange(ref _watcher, null);
        if (fsw is null) return;
        try
        {
            fsw.EnableRaisingEvents = false;
            fsw.Created -= OnCreated;
            fsw.Renamed -= OnRenamed;
            fsw.Deleted -= OnDeleted;
            fsw.Dispose();
        }
        catch { }
    }

    private void OnCreated(object sender, FileSystemEventArgs e)
    {
        if (_disposed || !_enabled || string.IsNullOrWhiteSpace(e.FullPath)) return;
        if (IsPartial(e.FullPath))
        {
            string? active;
            lock (_lock)
            {
                _activePartials[e.FullPath] = DateTimeOffset.UtcNow;
                active = CleanPartialName(e.FullPath);
            }
            ActiveDownloadChanged?.Invoke(active);
        }
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        if (_disposed || !_enabled || string.IsNullOrWhiteSpace(e.FullPath)) return;
        var wasPartial = IsPartial(e.OldFullPath);
        var isPartial = IsPartial(e.FullPath);

        if (wasPartial && !isPartial)
        {
            string? nextActive;
            lock (_lock)
            {
                _activePartials.Remove(e.OldFullPath);
                nextActive = _activePartials.Count > 0
                    ? CleanPartialName(_activePartials.OrderByDescending(kv => kv.Value).First().Key)
                    : null;
            }
            ActiveDownloadChanged?.Invoke(nextActive);
            var fileName = Path.GetFileName(e.FullPath);
            if (!string.IsNullOrWhiteSpace(fileName) && File.Exists(e.FullPath))
            {
                DownloadCompleted?.Invoke(e.FullPath, fileName);
            }
        }
        else if (isPartial)
        {
            string? active;
            lock (_lock)
            {
                _activePartials.Remove(e.OldFullPath);
                _activePartials[e.FullPath] = DateTimeOffset.UtcNow;
                active = CleanPartialName(e.FullPath);
            }
            ActiveDownloadChanged?.Invoke(active);
        }
    }

    private void OnDeleted(object sender, FileSystemEventArgs e)
    {
        if (_disposed || !_enabled || string.IsNullOrWhiteSpace(e.FullPath)) return;
        if (!IsPartial(e.FullPath)) return;
        string? nextActive;
        var removed = false;
        lock (_lock)
        {
            removed = _activePartials.Remove(e.FullPath);
            nextActive = _activePartials.Count > 0
                ? CleanPartialName(_activePartials.OrderByDescending(kv => kv.Value).First().Key)
                : null;
        }
        if (removed) ActiveDownloadChanged?.Invoke(nextActive);
    }

    public static bool IsPartial(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && PartialExtensions.Contains(ext);
    }

    public static string CleanPartialName(string path)
    {
        var name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name)) return "Downloading";
        var ext = Path.GetExtension(name);
        if (!string.IsNullOrEmpty(ext) && PartialExtensions.Contains(ext))
        {
            var stripped = name[..^ext.Length];
            if (!string.IsNullOrWhiteSpace(stripped)) return stripped;
        }
        return name;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWatcher();
    }
}
