using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace Ufuq.App.UI;

/// <summary>
/// Shared Optical Glass &amp; Telemetry tokens for Windows (DESIGN.md),
/// aligned 1:1 with macOS Tokens.swift &amp; OpticalUI.swift.
/// </summary>
internal static class DesignTokens
{
    // Core neutral surfaces
    public const uint NotchBg = 0x000000;
    public const uint ShellBg = 0x0B0B0E;
    public const uint CardBg = 0x141417;
    public const uint ControlBg = 0x1C1C20;
    public const uint TrackSolid = 0x2A2A30;

    // Text hierarchy
    public const uint TextPrimary = 0xFFFFFF;
    public const uint TextSecondary = 0xA1A1A6;
    public const uint TextMuted = 0x8E8E93;

    // Semantic / provider colors
    public const uint AccentPrayer = 0x4FD1A5;
    public const uint ProviderClaude = 0xD97757;
    public const uint ProviderCodex = 0xE5E5EA;
    public const uint ProviderAntigravity = 0x6E9BFF;
    public const uint StateWarning = 0xFFB340;
    public const uint StateCritical = 0xFF6B5E;

    // Translucent alpha levels (0–255) over obsidian glass
    public const byte FillTileAlpha = 14;       // ~5.5%
    public const byte FillTileHoverAlpha = 23;  // ~9.0%
    public const byte FillPillAlpha = 24;       // ~9.4%
    public const byte FillTrackAlpha = 36;      // ~14%
    public const byte HairlineAlpha = 26;       // ~10%
    public const byte HairlineHoverAlpha = 48;  // ~19%

    public static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily BodyFont = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");

    private static readonly Dictionary<(uint Hex, byte Alpha), SolidColorBrush> BrushCache = new();

    public static Color ColorFromHex(uint hex, byte alpha = 255) => Color.FromArgb(
        alpha,
        (byte)((hex >> 16) & 0xFF),
        (byte)((hex >> 8) & 0xFF),
        (byte)(hex & 0xFF));

    public static SolidColorBrush Brush(uint hex, byte alpha = 255)
    {
        var key = (hex, alpha);
        if (BrushCache.TryGetValue(key, out var cached)) return cached;
        if (BrushCache.Count > 192) BrushCache.Clear();
        var brush = new SolidColorBrush(ColorFromHex(hex, alpha));
        BrushCache[key] = brush;
        return brush;
    }

    /// <summary>
    /// Top-to-bottom specular catch-light rim for outer floating shells (notch &amp; floating cards).
    /// </summary>
    public static LinearGradientBrush MakeShellRimBrush(double intensity = 0.78)
    {
        var k = Math.Clamp(intensity, 0.0, 1.0);
        return new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop { Color = ColorFromHex(TextPrimary, (byte)(66 * k)), Offset = 0.0 },
                new GradientStop { Color = ColorFromHex(TextPrimary, (byte)(28 * k)), Offset = 0.35 },
                new GradientStop { Color = ColorFromHex(TextPrimary, (byte)(15 * k)), Offset = 1.0 },
            },
        };
    }

    /// <summary>
    /// Subtle double-bezel hairline for Bento tiles, brighter along the top edge.
    /// </summary>
    public static LinearGradientBrush MakeTileRimBrush(bool hovered)
    {
        var topAlpha = (byte)(hovered ? 58 : 30);
        var bottomAlpha = (byte)(hovered ? 26 : 12);
        return new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop { Color = ColorFromHex(TextPrimary, topAlpha), Offset = 0.0 },
                new GradientStop { Color = ColorFromHex(TextPrimary, bottomAlpha), Offset = 1.0 },
            },
        };
    }

    /// <summary>
    /// Enforces tabular numerals on a TextBlock so live countdowns &amp; percentages never jitter.
    /// </summary>
    public static TextBlock ApplyTabular(TextBlock tb)
    {
        Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
        return tb;
    }

    /// <summary>
    /// Calm 2×2 matrix glyph (UI Stacks style) indicating an actively running agent.
    /// Zero timer / idle CPU cost.
    /// </summary>
    public static Grid MakeMatrixGlyph(uint colorHex = ProviderAntigravity, double dotSize = 2.6, double gap = 1.6) =>
        MakeMatrixGlyphWithDots(colorHex, dotSize, gap).Glyph;

    public static (Grid Glyph, Ellipse[] Dots) MakeMatrixGlyphWithDots(uint colorHex = ProviderAntigravity, double dotSize = 2.6, double gap = 1.6)
    {
        var grid = new Grid
        {
            RowSpacing = gap,
            ColumnSpacing = gap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var opacities = new[] { 1.0, 0.70, 0.36, 0.90 };
        var dots = new Ellipse[4];
        for (var i = 0; i < 4; i++)
        {
            var dot = new Ellipse
            {
                Width = dotSize,
                Height = dotSize,
                Fill = Brush(colorHex),
                Opacity = opacities[i],
            };
            Grid.SetRow(dot, i / 2);
            Grid.SetColumn(dot, i % 2);
            grid.Children.Add(dot);
            dots[i] = dot;
        }
        return (grid, dots);
    }

    public static LinearGradientBrush MakeGlassSurfaceBrush(double glassAmount)
    {
        var g = Math.Clamp(glassAmount, 0.0, 1.0);
        var topAlpha = (byte)Math.Clamp(236 - (g * 54), 174, 236);
        var midAlpha = (byte)Math.Clamp(244 - (g * 44), 190, 244);
        var botAlpha = (byte)Math.Clamp(248 - (g * 36), 202, 248);
        return new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
            GradientStops =
            {
                new GradientStop { Color = ColorFromHex(0x16161C, topAlpha), Offset = 0.0 },
                new GradientStop { Color = ColorFromHex(ShellBg, midAlpha), Offset = 0.24 },
                new GradientStop { Color = ColorFromHex(0x07070A, botAlpha), Offset = 1.0 },
            },
        };
    }

    /// <summary>
    /// Tinted squircle icon badge matching macOS SquircleIconBadge.
    /// </summary>
    public static Border MakeSquircleBadge(string glyph, uint tintHex, double size = 32, double iconSize = 14)
    {
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(Math.Max(7, size * 0.30)),
            Background = Brush(tintHex, 36),
            BorderBrush = Brush(tintHex, 72),
            BorderThickness = new Thickness(1),
            Child = new FontIcon
            {
                Glyph = glyph,
                FontSize = iconSize,
                Foreground = Brush(tintHex),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }
}
