namespace Ufuq.Core.Clipboard;

public sealed record ClipboardEntry(
    Guid Id,
    string Text,
    string Preview,
    DateTimeOffset CopiedAt,
    bool IsPinned = false);

/// <summary>Maintains pinned + recent clipboard text entries up to MaxItems (matching Mac ClipboardHistory).</summary>
public sealed class ClipboardHistory
{
    public const int DefaultMaxItems = 30;
    public const int MaxStoredChars = 8192;

    private readonly List<ClipboardEntry> _items = [];

    public int MaxItems { get; }

    public IReadOnlyList<ClipboardEntry> Items => _items;

    public ClipboardHistory(int maxItems = DefaultMaxItems)
    {
        MaxItems = Math.Max(1, maxItems);
    }

    public bool Record(string? text, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var stored = text.Length > MaxStoredChars ? text[..MaxStoredChars] : text;
        var preview = MakePreview(stored);

        var idx = _items.FindIndex(e => string.Equals(e.Text, stored, StringComparison.Ordinal));
        if (idx >= 0)
        {
            var existing = _items[idx];
            _items.RemoveAt(idx);
            _items.Insert(0, existing with { CopiedAt = now, Preview = preview });
        }
        else
        {
            _items.Insert(0, new ClipboardEntry(Guid.NewGuid(), stored, preview, now, IsPinned: false));
        }
        SortAndTrim();
        return true;
    }

    public bool TogglePin(Guid id)
    {
        var idx = _items.FindIndex(e => e.Id == id);
        if (idx < 0) return false;
        var cur = _items[idx];
        _items[idx] = cur with { IsPinned = !cur.IsPinned };
        SortAndTrim();
        return true;
    }

    public bool Remove(Guid id)
    {
        var removed = _items.RemoveAll(e => e.Id == id);
        return removed > 0;
    }

    public int ClearUnpinned() => _items.RemoveAll(e => !e.IsPinned);

    public ClipboardEntry? Find(Guid id) => _items.FirstOrDefault(e => e.Id == id);

    public static string MakePreview(string text, int maxLength = 100)
    {
        var sample = text.Length > 1024 ? text[..1024] : text;
        var parts = sample.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var collapsed = string.Join(' ', parts);
        if (collapsed.Length <= maxLength) return collapsed;
        return collapsed[..maxLength] + "…";
    }

    private void SortAndTrim()
    {
        var pinned = _items.Where(e => e.IsPinned).OrderByDescending(e => e.CopiedAt).ToList();
        var unpinned = _items.Where(e => !e.IsPinned).OrderByDescending(e => e.CopiedAt).ToList();
        var allowedUnpinned = Math.Max(0, MaxItems - pinned.Count);
        _items.Clear();
        _items.AddRange(pinned);
        _items.AddRange(unpinned.Take(allowedUnpinned));
    }
}
