using Ufuq.Core.Notch;

namespace Ufuq.Core.HUD;

public enum HudKind { Volume, Brightness }

public sealed record HudSample(HudKind Kind, double Level, bool IsMuted, DateTimeOffset Timestamp);

public sealed class HudStateTracker
{
    public static readonly TimeSpan DisplayDuration = TimeSpan.FromMilliseconds(1600);
    private const double MinDelta = 0.005;

    private readonly Dictionary<HudKind, (double Level, bool Muted)> _baselines = [];

    public HudReading? Process(HudSample sample)
    {
        var level = Math.Clamp(sample.Level, 0.0, 1.0);
        if (!_baselines.TryGetValue(sample.Kind, out var prev))
        {
            _baselines[sample.Kind] = (level, sample.IsMuted);
            return null;
        }

        var changed = Math.Abs(level - prev.Level) >= MinDelta || sample.IsMuted != prev.Muted;
        _baselines[sample.Kind] = (level, sample.IsMuted);
        if (!changed) return null;

        var pct = (int)Math.Round(level * 100);
        return sample.Kind switch
        {
            HudKind.Volume => new HudReading(
                sample.IsMuted ? "Muted" : $"{pct}%",
                sample.IsMuted ? 0.0 : level,
                sample.IsMuted ? "\uE74F" : "\uE767",
                sample.IsMuted ? "Volume muted" : $"Volume {pct}%"),
            HudKind.Brightness => new HudReading(
                $"{pct}%",
                level,
                "\uE706",
                $"Brightness {pct}%"),
            _ => null,
        };
    }
}
