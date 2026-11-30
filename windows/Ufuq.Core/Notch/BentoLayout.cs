using System.Text.Json.Serialization;

namespace Ufuq.Core.Notch;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BentoWidgetId
{
    Prayer,
    Ai,
    Agents,
    Actions,
    Meetings,
    Timer,
    Transcribe,
    System,
    Battery,
    NowPlaying,
    Clipboard,
}

public static class BentoWidgetIdExtensions
{
    public static bool IsPrimary(this BentoWidgetId id) => id is BentoWidgetId.Prayer or BentoWidgetId.Ai;

    public static string DisplayName(this BentoWidgetId id) => id switch
    {
        BentoWidgetId.Prayer => "Prayer Times",
        BentoWidgetId.Ai => "AI Usage",
        BentoWidgetId.Agents => "Agents",
        BentoWidgetId.Actions => "GitHub Actions",
        BentoWidgetId.Meetings => "Meetings",
        BentoWidgetId.Timer => "Timer",
        BentoWidgetId.Transcribe => "Transcribe",
        BentoWidgetId.System => "System Stats",
        BentoWidgetId.Battery => "Battery",
        BentoWidgetId.NowPlaying => "Now Playing",
        BentoWidgetId.Clipboard => "Clipboard",
        _ => id.ToString(),
    };

    public static BentoWidgetSpan DefaultSpan(this BentoWidgetId id) =>
        id.IsPrimary() ? new BentoWidgetSpan(2, 2) : new BentoWidgetSpan(1, 1);

    public static readonly IReadOnlyList<BentoWidgetId> DefaultSmallOrder =
    [
        BentoWidgetId.Timer,
        BentoWidgetId.NowPlaying,
        BentoWidgetId.System,
        BentoWidgetId.Battery,
        BentoWidgetId.Clipboard,
        BentoWidgetId.Agents,
        BentoWidgetId.Actions,
    ];

    public static readonly IReadOnlyList<BentoWidgetId> DefaultOrder =
        new[] { BentoWidgetId.Prayer, BentoWidgetId.Ai }.Concat(DefaultSmallOrder).ToList();
}

public readonly record struct BentoWidgetSpan
{
    public int Cols { get; }
    public int Rows { get; }

    public BentoWidgetSpan(int cols, int rows)
    {
        Cols = Math.Clamp(cols, 1, 4);
        Rows = Math.Clamp(rows, 1, 2);
    }

    public string Label => $"{Cols}×{Rows}";
}

public sealed record BentoGridPlacement(BentoWidgetId Widget, int Col, int Row, int Cols, int Rows);

public sealed record BentoGridPlan(IReadOnlyList<BentoGridPlacement> Placements, int TotalColumns);

/// <summary>Packs ordered widgets with spans 1..4 cols x 1..2 rows into a 2-row Bento grid (matching Mac).</summary>
public static class BentoGridPlanner
{
    public const int MaxRows = 2;

    public static BentoGridPlan Pack(IReadOnlyList<(BentoWidgetId Widget, BentoWidgetSpan Span)> items)
    {
        if (items.Count == 0) return new BentoGridPlan([], 0);
        var row0 = new List<bool>();
        var row1 = new List<bool>();

        bool IsFree(int col, int row, int cols, int rows)
        {
            if (row < 0 || row + rows > MaxRows) return false;
            for (var r = row; r < row + rows; r++)
            {
                var gridRow = r == 0 ? row0 : row1;
                for (var c = col; c < col + cols; c++)
                {
                    if (c < gridRow.Count && gridRow[c]) return false;
                }
            }
            return true;
        }

        void Occupy(int col, int row, int cols, int rows)
        {
            var needed = col + cols;
            while (row0.Count < needed) row0.Add(false);
            while (row1.Count < needed) row1.Add(false);
            for (var r = row; r < row + rows; r++)
            {
                var gridRow = r == 0 ? row0 : row1;
                for (var c = col; c < col + cols; c++) gridRow[c] = true;
            }
        }

        var placements = new List<BentoGridPlacement>(items.Count);
        foreach (var (widget, rawSpan) in items)
        {
            var span = new BentoWidgetSpan(rawSpan.Cols, rawSpan.Rows);
            var placed = false;
            var col = 0;
            while (!placed)
            {
                for (var row = 0; row <= MaxRows - span.Rows; row++)
                {
                    if (IsFree(col, row, span.Cols, span.Rows))
                    {
                        Occupy(col, row, span.Cols, span.Rows);
                        placements.Add(new BentoGridPlacement(widget, col, row, span.Cols, span.Rows));
                        placed = true;
                        break;
                    }
                }
                col++;
            }
        }

        var totalCols = placements.Count == 0 ? 0 : placements.Max(p => p.Col + p.Cols);
        return new BentoGridPlan(placements, totalCols);
    }
}

public sealed record BentoWidgetPreferences
{
    public IReadOnlyList<BentoWidgetId> Order { get; init; } = BentoWidgetIdExtensions.DefaultOrder;
    public IReadOnlySet<BentoWidgetId> Hidden { get; init; } = new HashSet<BentoWidgetId>();
    public IReadOnlyDictionary<BentoWidgetId, BentoWidgetSpan> Spans { get; init; } = new Dictionary<BentoWidgetId, BentoWidgetSpan>();

    public BentoWidgetSpan SpanOf(BentoWidgetId id) =>
        Spans.TryGetValue(id, out var s) ? s : id.DefaultSpan();
}

/// <summary>Exact Mac Bento 5x2 dimensions and Jelly tokens.</summary>
public static class BentoLayout
{
    public const double Padding = 12;
    public const double Gap = 8;
    public const double TilePadding = 12;
    public const double RowHeight = 112;
    public const double SmallWidth = 144;
    public const double EditTrayHeight = 44;
    public static double BodyHeight => (2 * RowHeight) + Gap; // 232

    public static double SpanWidth(int cols)
    {
        var c = Math.Max(0, cols);
        return c == 0 ? 0 : (c * SmallWidth) + ((c - 1) * Gap);
    }

    public static double SpanHeight(int rows)
    {
        var r = Math.Max(0, rows);
        return r == 0 ? 0 : (r * RowHeight) + ((r - 1) * Gap);
    }

    public static double PanelWidth(int gridColumns, bool customizing = false)
    {
        var minWidth = customizing ? 460.0 : 320.0;
        return (2 * Padding) + Math.Max(SpanWidth(gridColumns), minWidth);
    }

    public static double PanelHeight(double stripHeight, bool customizing = false) =>
        stripHeight + (2 * Padding) + BodyHeight + (customizing ? Gap + EditTrayHeight : 0);
}

public static class NotchGeometry
{
    public const double CollapsedWidth = 316;
    public const double CollapsedHeight = 32;
    public const double PeekWidth = 352;
    public const double PeekHeight = 92;
    public const double HudWidth = 248;
    public const double HudHeight = 54;
    public const double EarRadius = 10;

    public const double CollapsedRadius = 14;
    public const double PeekRadius = 22;
}

public static class JellyTokens
{
    public const double HoverSwell = 1.03;
    public const double PressWidth = 0.96;
    public const double PressHeight = 0.92;
    public const double MaxLean = 6.0;
    public const double MaxSkew = 4.0;
    public const int HoverOpenDelayMs = 200;
    public const int HoverCloseDelayMs = 180;
}
