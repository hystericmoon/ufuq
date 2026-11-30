using System.Globalization;

namespace Ufuq.Core.Usage;

public enum UsageProvider { Claude, Codex, Antigravity }

public enum UsageLevel { Normal, Warning, Critical }

public enum UsageAlert { ReachedWarning, ReachedCritical, Reset }

public abstract record UsageResult<out T>
{
    public sealed record Available<TValue>(TValue Value) : UsageResult<TValue>;
    public sealed record Unavailable(string Reason) : UsageResult<Nothing>
    {
        public static implicit operator Unavailable(string reason) => new(reason);
    }
}

public readonly struct Nothing;

public sealed record UsageThresholds(double Warning = 0.80, double Critical = 0.95)
{
    public static readonly UsageThresholds Default = new();

    public UsageLevel Level(double fraction) => fraction switch
    {
        var f when f >= Critical => UsageLevel.Critical,
        var f when f >= Warning => UsageLevel.Warning,
        _ => UsageLevel.Normal,
    };

    public UsageAlert? Alert(double prevFraction, DateTimeOffset? prevResetsAt, double currFraction, DateTimeOffset? currResetsAt)
    {
        var prevLevel = Level(prevFraction);
        var currLevel = Level(currFraction);
        if (currLevel > prevLevel)
        {
            return currLevel == UsageLevel.Critical ? UsageAlert.ReachedCritical : UsageAlert.ReachedWarning;
        }
        if (prevResetsAt is not null && currResetsAt is not null && currResetsAt > prevResetsAt.Value.AddSeconds(60) && currFraction < prevFraction)
        {
            return UsageAlert.Reset;
        }
        return null;
    }
}

public abstract record UsageWindowKind
{
    public sealed record Session5h : UsageWindowKind;
    public sealed record Weekly : UsageWindowKind;
    public sealed record ModelGroup(string Name) : UsageWindowKind;

    public static readonly UsageWindowKind Session5hInstance = new Session5h();
    public static readonly UsageWindowKind WeeklyInstance = new Weekly();

    public string ShortLabel => this switch
    {
        Session5h => "5h",
        Weekly => "week",
        ModelGroup m => m.Name,
        _ => string.Empty,
    };
}

public sealed record UsageSnapshot(double Fraction, DateTimeOffset CapturedAt, DateTimeOffset? ResetsAt = null);

public sealed record UsageWindowReading(UsageWindowKind Kind, UsageSnapshot Snapshot);

public sealed record AiUsageSample(
    string Provider,
    UsageProvider Kind,
    double Fraction,
    TimeSpan? ResetsIn = null,
    string? Window = null,
    long? Tokens = null,
    long? WeeklyTokens = null,
    bool IsBetaSource = false
)
{
    public bool IsTokenCount => Tokens is not null;
}

public static class TokenFormat
{
    private static (string Num, int Scale) Scaled(long n)
    {
        var v = Math.Max(0L, n);
        return v switch
        {
            >= 1_000_000_000 => (One(v / 1e9), 3),
            >= 1_000_000 => (One(v / 1e6), 2),
            >= 1_000 => (One(v / 1e3), 1),
            _ => (v.ToString(CultureInfo.InvariantCulture), 0),
        };
    }

    private static string One(double x)
    {
        var text = x < 100
            ? x.ToString("0.0", CultureInfo.InvariantCulture)
            : x.ToString("0", CultureInfo.InvariantCulture);
        return text.EndsWith(".0", StringComparison.Ordinal) ? text[..^2] : text;
    }

    public static string Compact(long n)
    {
        var (num, scale) = Scaled(n);
        return num + scale switch { 3 => "B", 2 => "M", 1 => "K", _ => "" };
    }

    public static string Spoken(long n)
    {
        var (num, scale) = Scaled(n);
        return scale switch
        {
            3 => $"{num} billion tokens",
            2 => $"{num} million tokens",
            1 => $"{num} thousand tokens",
            _ => num == "1" ? "1 token" : $"{num} tokens",
        };
    }

    public static string HoursMinutes(TimeSpan d)
    {
        var minutes = (long)Math.Ceiling(Math.Max(0.0, d.TotalSeconds) / 60.0);
        return $"{minutes / 60}:{minutes % 60:D2}";
    }
}
