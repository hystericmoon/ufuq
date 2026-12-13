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
    public static double CollapsedRadius(this UfuqShapeStyle style) => style switch
    {
        UfuqShapeStyle.Sharp => 10,
        UfuqShapeStyle.Standard => 16,
        UfuqShapeStyle.Soft => 20,
        _ => 16,
    };

    public static double PeekRadius(this UfuqShapeStyle style) => style switch
    {
        UfuqShapeStyle.Sharp => 18,
        UfuqShapeStyle.Standard => 26,
        UfuqShapeStyle.Soft => 30,
        _ => 26,
    };

    public static double ExpandedRadius(this UfuqShapeStyle style) => style switch
    {
        UfuqShapeStyle.Sharp => 28,
        UfuqShapeStyle.Standard => 38,
        UfuqShapeStyle.Soft => 44,
        _ => 38,
    };

    public static double FloatingRadius(this UfuqShapeStyle style) => style switch
    {
        UfuqShapeStyle.Sharp => 16,
        UfuqShapeStyle.Standard => 24,
        UfuqShapeStyle.Soft => 28,
        _ => 24,
    };
}

public sealed record DesktopSettings
{
    public string CityName { get; init; } = Cities.Default.Name;
    public CalcMethod Method { get; init; } = CalcMethod.Kemenag;
    public AsrMethod Asr { get; init; } = AsrMethod.Standard;
    public double CustomFajrAngle { get; init; } = 20.0;
    public double CustomIshaAngle { get; init; } = 18.0;
    public int PrayerPreAdhanMinutes { get; init; } = 10;
    public PrayerOffsets PrayerOffsets { get; init; } = new();
    public List<string> ClaudeDirs { get; init; } = [];
    public bool HoverToOpen { get; init; } = true;
    public bool LaunchAtLogin { get; init; }
    public bool ShowOnAllDisplays { get; init; }
    public bool ClaudeLiveLimitsEnabled { get; init; }
    public bool? ReduceMotion { get; init; }
    public double GlassAmount { get; init; } = 0.78;
    public UfuqAccent Accent { get; init; } = UfuqAccent.Emerald;
    public UfuqShapeStyle ShapeStyle { get; init; } = UfuqShapeStyle.Standard;
    public double? FloatingPlayerX { get; init; }
    public double? FloatingPlayerY { get; init; }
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
    public bool BrightnessHudEnabled { get; init; } = true;
    public bool DownloadsMonitorEnabled { get; init; } = true;
    public bool BluetoothMonitorEnabled { get; init; } = true;
    public bool FeedbackSoundsEnabled { get; init; }
    public bool CalendarMeetingsEnabled { get; init; } = true;
    public string? CalendarIcsUrl { get; init; }
    public bool AutoDndEnabled { get; init; }
    public int PomodoroFocusMinutes { get; init; } = 25;
    public int PomodoroShortBreakMinutes { get; init; } = 5;
    public int PomodoroLongBreakMinutes { get; init; } = 15;
    public int PomodoroCyclesBeforeLong { get; init; } = 4;
    public bool UseCustomLocation { get; init; }
    public string CustomLocationName { get; init; } = "Custom";
    public double CustomLatitude { get; init; } = Cities.Default.Latitude;
    public double CustomLongitude { get; init; } = Cities.Default.Longitude;
    public int CustomElevation { get; init; }
    public string? CustomTimeZoneId { get; init; }

    [JsonIgnore]
    public PrayerLocation Location
    {
        get
        {
            if (UseCustomLocation)
            {
                var name = string.IsNullOrWhiteSpace(CustomLocationName) ? "Custom" : CustomLocationName.Trim();
                var tzId = string.IsNullOrWhiteSpace(CustomTimeZoneId) ? TimeZoneInfo.Local.Id : CustomTimeZoneId.Trim();
                return new PrayerLocation(
                    name,
                    Math.Clamp(CustomLatitude, -85.0, 85.0),
                    Math.Clamp(CustomLongitude, -180.0, 180.0),
                    tzId,
                    Math.Clamp(CustomElevation, 0, 9000));
            }
            return Cities.ByName(CityName) ?? Cities.Default;
        }
    }

    [JsonIgnore]
    public PomodoroConfig Pomodoro => new PomodoroConfig(
        PomodoroFocusMinutes,
        PomodoroShortBreakMinutes,
        PomodoroLongBreakMinutes,
        PomodoroCyclesBeforeLong).Normalized();

    [JsonIgnore]
    public CalculationSettings Calculation => new(
        Method: Method,
        CustomFajrAngle: Math.Clamp(CustomFajrAngle, 10.0, 25.0),
        CustomIshaAngle: Math.Clamp(CustomIshaAngle, 10.0, 25.0),
        Asr: Asr,
        Offsets: PrayerOffsets);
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
            var o = loaded.PrayerOffsets ?? new PrayerOffsets();
            var clampedOffsets = new PrayerOffsets(
                Fajr: Math.Clamp(o.Fajr, -30, 30),
                Sunrise: Math.Clamp(o.Sunrise, -30, 30),
                Dhuhr: Math.Clamp(o.Dhuhr, -30, 30),
                Asr: Math.Clamp(o.Asr, -30, 30),
                Maghrib: Math.Clamp(o.Maghrib, -30, 30),
                Isha: Math.Clamp(o.Isha, -30, 30));
            return loaded with
            {
                GlassAmount = Math.Clamp(loaded.GlassAmount, 0.0, 1.0),
                PrayerPreAdhanMinutes = Math.Clamp(loaded.PrayerPreAdhanMinutes, 0, 60),
                PrayerOffsets = clampedOffsets,
                CustomFajrAngle = Math.Clamp(loaded.CustomFajrAngle, 10.0, 25.0),
                CustomIshaAngle = Math.Clamp(loaded.CustomIshaAngle, 10.0, 25.0),
                PomodoroFocusMinutes = Math.Clamp(loaded.PomodoroFocusMinutes, 5, 90),
                PomodoroShortBreakMinutes = Math.Clamp(loaded.PomodoroShortBreakMinutes, 1, 30),
                PomodoroLongBreakMinutes = Math.Clamp(loaded.PomodoroLongBreakMinutes, 5, 60),
                PomodoroCyclesBeforeLong = Math.Clamp(loaded.PomodoroCyclesBeforeLong, 2, 8),
                CustomLatitude = double.IsFinite(loaded.CustomLatitude) ? Math.Clamp(loaded.CustomLatitude, -85.0, 85.0) : Cities.Default.Latitude,
                CustomLongitude = double.IsFinite(loaded.CustomLongitude) ? Math.Clamp(loaded.CustomLongitude, -180.0, 180.0) : Cities.Default.Longitude,
                CustomElevation = Math.Clamp(loaded.CustomElevation, 0, 9000),
                Widgets = (loaded.Widgets ?? new BentoWidgetPreferences()).Normalize(),
            };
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
