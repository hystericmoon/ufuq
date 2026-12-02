using System.Text.Json;
using System.Text.Json.Serialization;
using Ufuq.Core.Notch;
using Ufuq.Core.Prayer;

namespace Ufuq.Core.Settings;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UfuqAccent
{
    Emerald,
    Indigo,
    Amber,
    Rose,
    Monochrome,
}

public static class UfuqAccentExtensions
{
    public static uint ToHex(this UfuqAccent accent) => accent switch
    {
        UfuqAccent.Emerald => 0x4FD1A5,
        UfuqAccent.Indigo => 0x6E9BFF,
        UfuqAccent.Amber => 0xFFB340,
        UfuqAccent.Rose => 0xFF6B8A,
        UfuqAccent.Monochrome => 0xE5E5EA,
        _ => 0x4FD1A5,
    };
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UfuqShapeStyle
{
    Sharp,
    Standard,
    Soft,
}

public static class UfuqShapeStyleExtensions
{
    public static double ExpandedRadius(this UfuqShapeStyle style) => style switch
    {
        UfuqShapeStyle.Sharp => 18,
        UfuqShapeStyle.Standard => 28,
        UfuqShapeStyle.Soft => 34,
        _ => 28,
    };
}

public sealed record DesktopSettings
{
    public string CityName { get; init; } = Cities.Default.Name;
    public CalcMethod Method { get; init; } = CalcMethod.Kemenag;
    public AsrMethod Asr { get; init; } = AsrMethod.Standard;
    public List<string> ClaudeDirs { get; init; } = [];
    public bool HoverToOpen { get; init; } = true;
    public bool LaunchAtLogin { get; init; }
    public bool? ReduceMotion { get; init; }
    public double GlassAmount { get; init; } = 0.65;
    public UfuqAccent Accent { get; init; } = UfuqAccent.Emerald;
    public UfuqShapeStyle ShapeStyle { get; init; } = UfuqShapeStyle.Standard;
    public BentoWidgetPreferences Widgets { get; init; } = new();
    public bool AutoCheckUpdates { get; init; } = true;
    public bool BetaUpdates { get; init; }
    public long LastUpdateCheckUnixMs { get; init; }
    public bool HasCompletedOnboarding { get; init; }
    public bool SyncEnabled { get; init; }
    public bool AutoSyncClipboard { get; init; } = true;
    public string? SyncDeviceId { get; init; }
    public int SyncPreferredPort { get; init; }
    public string? SyncConnectedPhone { get; init; }
    public long SyncLastSeenUnixSec { get; init; }
    public List<string> GithubManualRepos { get; init; } = [];
    public bool HudEnabled { get; init; } = true;
    public bool CalendarMeetingsEnabled { get; init; } = true;
    public string? CalendarIcsUrl { get; init; }
    public bool AutoDndEnabled { get; init; }

    [JsonIgnore]
    public PrayerLocation Location => Cities.ByName(CityName) ?? Cities.Default;

    [JsonIgnore]
    public CalculationSettings Calculation => new(Method: Method, Asr: Asr);
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _filePath;

    public SettingsStore(string filePath)
    {
        _filePath = filePath;
    }

    public static SettingsStore Default()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "ufuq")
            : Path.Combine(appData, "Ufuq");
        return new SettingsStore(Path.Combine(dir, "settings.json"));
    }

    public DesktopSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return new DesktopSettings();
            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<DesktopSettings>(json, JsonOptions);
            if (loaded is null) return new DesktopSettings();
            if (Cities.ByName(loaded.CityName) is null) loaded = loaded with { CityName = Cities.Default.Name };
            return loaded with { GlassAmount = Math.Clamp(loaded.GlassAmount, 0.0, 1.0) };
        }
        catch
        {
            return new DesktopSettings();
        }
    }

    public void Save(DesktopSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(_filePath, json);
        }
        catch
        {
            // Read-only profile must not crash the app.
        }
    }
}
