using System.Globalization;

namespace Ufuq.Core.Prayer;

public enum Prayer { Fajr, Dhuhr, Asr, Maghrib, Isha, Jumuah }

public enum PrayerTimeSlot { Fajr, Sunrise, Dhuhr, Asr, Maghrib, Isha }

public enum CalcMethod { Kemenag, Mwl, UmmAlQura, Custom }

public enum AsrMethod { Standard, Hanafi }

public static class PrayerExtensions
{
    public static readonly IReadOnlyList<Prayer> FivePrayers =
        [Prayer.Fajr, Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha];

    public static string DisplayName(this Prayer prayer) => prayer switch
    {
        Prayer.Fajr => "Subuh",
        Prayer.Dhuhr => "Dzuhur",
        Prayer.Asr => "Ashar",
        Prayer.Maghrib => "Maghrib",
        Prayer.Isha => "Isya",
        Prayer.Jumuah => "Jumat",
        _ => prayer.ToString(),
    };

    public static string DisplayName(this PrayerTimeSlot slot) => slot switch
    {
        PrayerTimeSlot.Fajr => "Subuh",
        PrayerTimeSlot.Sunrise => "Terbit",
        PrayerTimeSlot.Dhuhr => "Dzuhur",
        PrayerTimeSlot.Asr => "Ashar",
        PrayerTimeSlot.Maghrib => "Maghrib",
        PrayerTimeSlot.Isha => "Isya",
        _ => slot.ToString(),
    };

    public static Prayer? ToPrayer(this PrayerTimeSlot slot) => slot switch
    {
        PrayerTimeSlot.Fajr => Prayer.Fajr,
        PrayerTimeSlot.Sunrise => null,
        PrayerTimeSlot.Dhuhr => Prayer.Dhuhr,
        PrayerTimeSlot.Asr => Prayer.Asr,
        PrayerTimeSlot.Maghrib => Prayer.Maghrib,
        PrayerTimeSlot.Isha => Prayer.Isha,
        _ => null,
    };

    public static string Key(this Prayer prayer) => prayer.ToString().ToLowerInvariant();
}

public sealed record PrayerOffsets(
    int Fajr = 0,
    int Sunrise = 0,
    int Dhuhr = 0,
    int Asr = 0,
    int Maghrib = 0,
    int Isha = 0
);

public sealed record CalculationSettings(
    CalcMethod Method = CalcMethod.Kemenag,
    double CustomFajrAngle = 20.0,
    double CustomIshaAngle = 18.0,
    AsrMethod Asr = AsrMethod.Standard,
    PrayerOffsets? Offsets = null,
    int SunriseRiseMinutes = 15,
    int ZawalMinutes = 10
)
{
    public PrayerOffsets ResolvedOffsets => Offsets ?? new PrayerOffsets();
}

public sealed record PrayerLocation(
    string Name,
    double Latitude,
    double Longitude,
    string TimeZoneId,
    int Elevation = 0
)
{
    public TimeZoneInfo TimeZone
    {
        get
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
            }
            catch
            {
                return TimeZoneInfo.Local;
            }
        }
    }

    public static readonly PrayerLocation Jakarta =
        new("Jakarta", -6.2088, 106.8456, "Asia/Jakarta", Elevation: 8);
}

public static class Cities
{
    public static readonly PrayerLocation Default = PrayerLocation.Jakarta;

    public static readonly IReadOnlyList<PrayerLocation> All =
    [
        PrayerLocation.Jakarta,
        new("Bandung", -6.9175, 107.6191, "Asia/Jakarta", Elevation: 768),
        new("Surabaya", -7.2575, 112.7521, "Asia/Jakarta", Elevation: 5),
        new("Yogyakarta", -7.7956, 110.3695, "Asia/Jakarta", Elevation: 113),
        new("Semarang", -6.9667, 110.4167, "Asia/Jakarta", Elevation: 4),
        new("Medan", 3.5952, 98.6722, "Asia/Jakarta", Elevation: 25),
        new("Makassar", -5.1477, 119.4327, "Asia/Makassar", Elevation: 5),
        new("Denpasar", -8.6705, 115.2126, "Asia/Makassar", Elevation: 4),
        new("Jayapura", -2.5337, 140.7181, "Asia/Jayapura"),
        new("Singapore", 1.3521, 103.8198, "Asia/Singapore", Elevation: 15),
        new("Kuala Lumpur", 3.1390, 101.6869, "Asia/Kuala_Lumpur", Elevation: 22),
        new("Makkah", 21.4225, 39.8262, "Asia/Riyadh", Elevation: 277),
        new("Madinah", 24.4672, 39.6112, "Asia/Riyadh", Elevation: 608),
        new("Istanbul", 41.0082, 28.9784, "Europe/Istanbul", Elevation: 40),
        new("Cairo", 30.0444, 31.2357, "Africa/Cairo", Elevation: 23),
        new("London", 51.5072, -0.1276, "Europe/London", Elevation: 11),
        new("Tokyo", 35.6762, 139.6503, "Asia/Tokyo", Elevation: 40),
        new("Sydney", -33.8688, 151.2093, "Australia/Sydney", Elevation: 19),
        new("New York", 40.7128, -74.0060, "America/New_York", Elevation: 10),
    ];

    public static PrayerLocation? ByName(string name) =>
        All.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
}

public sealed record PrayerSchedule(
    DateOnly Date,
    string TimeZoneId,
    DateTimeOffset Fajr,
    DateTimeOffset Sunrise,
    DateTimeOffset Dhuhr,
    DateTimeOffset Asr,
    DateTimeOffset Maghrib,
    DateTimeOffset Isha
)
{
    public DateTimeOffset Time(PrayerTimeSlot slot) => slot switch
    {
        PrayerTimeSlot.Fajr => Fajr,
        PrayerTimeSlot.Sunrise => Sunrise,
        PrayerTimeSlot.Dhuhr => Dhuhr,
        PrayerTimeSlot.Asr => Asr,
        PrayerTimeSlot.Maghrib => Maghrib,
        PrayerTimeSlot.Isha => Isha,
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };

    public DateTimeOffset Time(Prayer prayer) => prayer switch
    {
        Prayer.Fajr => Fajr,
        Prayer.Dhuhr or Prayer.Jumuah => Dhuhr,
        Prayer.Asr => Asr,
        Prayer.Maghrib => Maghrib,
        Prayer.Isha => Isha,
        _ => throw new ArgumentOutOfRangeException(nameof(prayer)),
    };
}

public sealed record SlotTime(PrayerTimeSlot Slot, DateTimeOffset Time);

public sealed record NextPrayer(Prayer Prayer, DateTimeOffset Time, DateTimeOffset? Iqamah)
{
    public string DisplayName => Prayer.DisplayName();

    public TimeSpan Remaining(DateTimeOffset from)
    {
        var diff = Time - from;
        return diff > TimeSpan.Zero ? diff : TimeSpan.Zero;
    }
}

public sealed record PrayerSnapshot(
    string LocationName,
    string TimeZoneId,
    DateOnly Date,
    IReadOnlyList<SlotTime> Today,
    NextPrayer Next
)
{
    public PrayerTimeSlot? NextSlot
    {
        get
        {
            foreach (var item in Today)
            {
                if (item.Time == Next.Time) return item.Slot;
            }
            return null;
        }
    }
}

public sealed record HijriDate(int Day, int Month, int Year)
{
    private static readonly string[] MonthNames =
    [
        "Muharram", "Safar", "Rabi' al-Awwal", "Rabi' al-Thani",
        "Jumada al-Ula", "Jumada al-Akhirah", "Rajab", "Sha'ban",
        "Ramadan", "Shawwal", "Dhu al-Qi'dah", "Dhu al-Hijjah",
    ];

    public string MonthName => Month >= 1 && Month <= 12 ? MonthNames[Month - 1] : string.Empty;
    public string Formatted => $"{Day} {MonthName} {Year} AH";
}

public static class HijriCalendarHelper
{
    private static readonly UmAlQuraCalendar UmAlQura = new();

    public static HijriDate Of(DateOnly date, int adjustmentDays = 0)
    {
        var shifted = date.AddDays(Math.Clamp(adjustmentDays, -1, 1));
        var dt = shifted.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new HijriDate(
            UmAlQura.GetDayOfMonth(dt),
            UmAlQura.GetMonth(dt),
            UmAlQura.GetYear(dt));
    }
}

public static class PrayerFormat
{
    public static string Clock(DateTimeOffset time, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(time, zone);
        return local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    public static string Countdown(TimeSpan remaining)
    {
        var totalSeconds = Math.Max(0, (long)Math.Ceiling(remaining.TotalSeconds));
        if (totalSeconds < 600)
        {
            var m = totalSeconds / 60;
            var s = totalSeconds % 60;
            return $"{m}:{s:D2}";
        }
        var totalMinutes = (totalSeconds + 59) / 60;
        var hours = totalMinutes / 60;
        var mins = totalMinutes % 60;
        return $"{hours}:{mins:D2}";
    }

    public static string Spoken(TimeSpan interval)
    {
        var totalSeconds = Math.Max(0, (long)Math.Ceiling(interval.TotalSeconds));
        var minutes = (totalSeconds + 59) / 60;
        if (minutes == 0) return "less than a minute";
        var h = minutes / 60;
        var m = minutes % 60;
        var parts = new List<string>(2);
        if (h > 0) parts.Add($"{h} {(h == 1 ? "hour" : "hours")}");
        if (m > 0) parts.Add($"{m} {(m == 1 ? "minute" : "minutes")}");
        return string.Join(" ", parts);
    }
}
