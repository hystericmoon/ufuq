namespace Ufuq.Core.Prayer;

public static class PrayerSnapshots
{
    public static PrayerSnapshot? At(
        DateTimeOffset now,
        PrayerLocation? location,
        CalculationSettings? settings = null,
        PrayerCalculator? calculator = null,
        IReadOnlyDictionary<Prayer, int>? iqamahOffsets = null)
    {
        if (location is null) return null;
        var calc = calculator ?? new PrayerCalculator();
        var s = settings ?? new CalculationSettings();
        try
        {
            var zone = location.TimeZone;
            var localNow = TimeZoneInfo.ConvertTime(now, zone);
            var date = DateOnly.FromDateTime(localNow.DateTime);
            var today = calc.Schedule(date, location.Latitude, location.Longitude, location.TimeZoneId, s, location.Elevation);
            var tomorrow = calc.Schedule(date.AddDays(1), location.Latitude, location.Longitude, location.TimeZoneId, s, location.Elevation);
            var next = NextPrayer(now, [today, tomorrow], iqamahOffsets);
            var slots = Enum.GetValues<PrayerTimeSlot>().Select(slot => new SlotTime(slot, today.Time(slot))).ToList();
            return new PrayerSnapshot(location.Name, location.TimeZoneId, date, slots, next);
        }
        catch
        {
            return null;
        }
    }

    public static NextPrayer NextPrayer(
        DateTimeOffset now,
        IReadOnlyList<PrayerSchedule> days,
        IReadOnlyDictionary<Prayer, int>? iqamahOffsets = null)
    {
        foreach (var day in days)
        {
            foreach (var prayer in PrayerExtensions.FivePrayers)
            {
                var time = day.Time(prayer);
                if (time > now)
                {
                    var shown = prayer == Prayer.Dhuhr && day.Date.DayOfWeek == DayOfWeek.Friday
                        ? Prayer.Jumuah
                        : prayer;
                    DateTimeOffset? iqamah = null;
                    if (iqamahOffsets != null && iqamahOffsets.TryGetValue(prayer, out var mins) && mins > 0)
                    {
                        iqamah = time.AddMinutes(mins);
                    }
                    return new NextPrayer(shown, time, iqamah);
                }
            }
        }
        return new NextPrayer(Prayer.Fajr, days[^1].Fajr, null);
    }

    /// <summary>Progress 0..1 from previous prayer (or 6h before Fajr) to next prayer.</summary>
    public static float Progress(PrayerSnapshot snapshot, DateTimeOffset now, PrayerCalculator? calculator = null, PrayerLocation? location = null, CalculationSettings? settings = null)
    {
        var next = snapshot.Next.Time;
        DateTimeOffset? prev = null;
        foreach (var slot in snapshot.Today)
        {
            if (slot.Slot.ToPrayer() is not null && slot.Time <= now && slot.Time < next)
            {
                prev = slot.Time;
            }
        }
        if (prev is null && location is not null)
        {
            try
            {
                var yest = (calculator ?? new PrayerCalculator()).Schedule(
                    snapshot.Date.AddDays(-1), location.Latitude, location.Longitude, location.TimeZoneId, settings, location.Elevation);
                prev = yest.Isha;
            }
            catch
            {
                prev = null;
            }
        }
        var start = prev ?? next.AddHours(-6);
        var span = (next - start).TotalSeconds;
        if (span <= 0) return 0f;
        return (float)Math.Clamp((now - start).TotalSeconds / span, 0.0, 1.0);
    }
}
