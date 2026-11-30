namespace Ufuq.Core.Prayer;

/// <summary>
/// Astronomical prayer time calculation matching BatoulApps Adhan2 + Kemenag RI ihtiyat,
/// minute rounding, and highland horizon dip.
/// </summary>
public sealed class PrayerCalculator
{
    private const int DipBaselineMeters = 100;

    private enum MinuteRounding { Nearest, Up }

    private sealed record MethodSpec(
        double FajrAngle,
        double? IshaAngle,
        int? IshaIntervalMinutes,
        PrayerOffsets Ihtiyat,
        MinuteRounding Rounding,
        bool HorizonDip
    );

    public PrayerSchedule Schedule(
        DateOnly date,
        double latitude,
        double longitude,
        string timeZoneId,
        CalculationSettings? settings = null,
        int elevation = 0)
    {
        var resolved = settings ?? new CalculationSettings();
        var spec = SpecFor(resolved);
        var shadowMultiplier = resolved.Asr == AsrMethod.Hanafi ? 2.0 : 1.0;

        var solar = SolarTime.Compute(date, latitude, longitude);
        var fajrUtc = solar.TimeForSolarAngle(-spec.FajrAngle, afterTransit: false);
        var sunriseUtc = solar.Sunrise;
        var dhuhrUtc = solar.Transit;
        var asrUtc = solar.Afternoon(shadowMultiplier);
        var maghribUtc = solar.Sunset;
        DateTimeOffset? ishaUtc;
        if (spec.IshaIntervalMinutes is int interval)
        {
            ishaUtc = maghribUtc?.AddMinutes(interval);
        }
        else
        {
            ishaUtc = solar.TimeForSolarAngle(-(spec.IshaAngle ?? 18.0), afterTransit: true);
        }

        if (fajrUtc is null || sunriseUtc is null || dhuhrUtc is null ||
            asrUtc is null || maghribUtc is null || ishaUtc is null)
        {
            throw new InvalidOperationException("Prayer times unavailable for this location");
        }

        var user = resolved.ResolvedOffsets;
        var ih = spec.Ihtiyat;
        var dip = spec.HorizonDip ? DipSeconds(date, latitude, dhuhrUtc.Value, maghribUtc.Value, elevation) : 0L;

        DateTimeOffset Adjust(DateTimeOffset t, int ihtiyat, int offset, bool roundDown = false, int dipSign = 0)
        {
            var shifted = t.AddMinutes(ihtiyat + offset).AddSeconds(dipSign * dip);
            return ApplyRounding(shifted, spec.Rounding, roundDown);
        }

        return new PrayerSchedule(
            Date: date,
            TimeZoneId: timeZoneId,
            Fajr: Adjust(fajrUtc.Value, ih.Fajr, user.Fajr),
            Sunrise: Adjust(sunriseUtc.Value, ih.Sunrise, user.Sunrise, roundDown: true, dipSign: -1),
            Dhuhr: Adjust(dhuhrUtc.Value, ih.Dhuhr, user.Dhuhr),
            Asr: Adjust(asrUtc.Value, ih.Asr, user.Asr),
            Maghrib: Adjust(maghribUtc.Value, ih.Maghrib, user.Maghrib, dipSign: 1),
            Isha: Adjust(ishaUtc.Value, ih.Isha, user.Isha)
        );
    }

    private static MethodSpec SpecFor(CalculationSettings s) => s.Method switch
    {
        CalcMethod.Kemenag => new MethodSpec(
            FajrAngle: 20.0,
            IshaAngle: 18.0,
            IshaIntervalMinutes: null,
            Ihtiyat: new PrayerOffsets(Fajr: 2, Sunrise: -3, Dhuhr: 3, Asr: 2, Maghrib: 3, Isha: 2),
            Rounding: MinuteRounding.Up,
            HorizonDip: true),
        CalcMethod.Mwl => new MethodSpec(
            FajrAngle: 18.0,
            IshaAngle: 17.0,
            IshaIntervalMinutes: null,
            Ihtiyat: new PrayerOffsets(),
            Rounding: MinuteRounding.Nearest,
            HorizonDip: false),
        CalcMethod.UmmAlQura => new MethodSpec(
            FajrAngle: 18.5,
            IshaAngle: null,
            IshaIntervalMinutes: 90,
            Ihtiyat: new PrayerOffsets(),
            Rounding: MinuteRounding.Nearest,
            HorizonDip: false),
        CalcMethod.Custom => new MethodSpec(
            FajrAngle: s.CustomFajrAngle,
            IshaAngle: s.CustomIshaAngle,
            IshaIntervalMinutes: null,
            Ihtiyat: new PrayerOffsets(),
            Rounding: MinuteRounding.Nearest,
            HorizonDip: false),
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    private static long DipSeconds(DateOnly date, double latitude, DateTimeOffset dhuhr, DateTimeOffset maghrib, int elevation)
    {
        var above = elevation - DipBaselineMeters;
        if (above <= 0) return 0;
        var dipDeg = 1.76 / 60.0 * Math.Sqrt(above);
        var halfDayMinutes = (maghrib - dhuhr).TotalMinutes;
        var hourAngle = DegToRad(halfDayMinutes / 4.0);
        var declination = DegToRad(23.44 * Math.Sin(DegToRad(360.0 / 365.0 * (date.DayOfYear - 81))));
        var rate = Math.Cos(DegToRad(latitude)) * Math.Cos(declination) * Math.Sin(hourAngle);
        if (rate < 0.05) return 0;
        return (long)(dipDeg / rate * 4.0 * 60.0);
    }

    private static DateTimeOffset ApplyRounding(DateTimeOffset t, MinuteRounding mode, bool roundDown)
    {
        var truncated = new DateTimeOffset(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, t.Offset);
        if (truncated == t) return t;
        if (roundDown && mode == MinuteRounding.Up) return truncated;
        if (mode == MinuteRounding.Up) return truncated.AddMinutes(1);
        return t.Second >= 30 ? truncated.AddMinutes(1) : truncated;
    }

    private static double DegToRad(double deg) => deg * (Math.PI / 180.0);
    private static double RadToDeg(double rad) => rad * (180.0 / Math.PI);

    /// <summary>Jean Meeus / BatoulApps solar transit, sunrise, sunset, and hour-angle interpolation.</summary>
    private sealed class SolarTime
    {
        public DateTimeOffset? Transit { get; }
        public DateTimeOffset? Sunrise { get; }
        public DateTimeOffset? Sunset { get; }

        private readonly DateOnly _date;
        private readonly double _latitude;
        private readonly double _longitude;
        private readonly SolarCoordinates _solar;
        private readonly SolarCoordinates _prevSolar;
        private readonly SolarCoordinates _nextSolar;
        private readonly double _approxTransit;

        private SolarTime(
            DateOnly date,
            double latitude,
            double longitude,
            SolarCoordinates solar,
            SolarCoordinates prevSolar,
            SolarCoordinates nextSolar,
            double approxTransit,
            DateTimeOffset? transit,
            DateTimeOffset? sunrise,
            DateTimeOffset? sunset)
        {
            _date = date;
            _latitude = latitude;
            _longitude = longitude;
            _solar = solar;
            _prevSolar = prevSolar;
            _nextSolar = nextSolar;
            _approxTransit = approxTransit;
            Transit = transit;
            Sunrise = sunrise;
            Sunset = sunset;
        }

        public static SolarTime Compute(DateOnly date, double latitude, double longitude)
        {
            var jd = JulianDay(date);
            var prev = SolarCoordinates.At(jd - 1);
            var curr = SolarCoordinates.At(jd);
            var next = SolarCoordinates.At(jd + 1);

            var m0 = ApproximateTransit(longitude, curr.ApparentSiderealTime, curr.RightAscension);
            var transitHours = CorrectedTransit(m0, longitude, curr.ApparentSiderealTime,
                curr.RightAscension, prev.RightAscension, next.RightAscension);

            var sunriseHours = CorrectedHourAngle(m0, -50.0 / 60.0, latitude, longitude, afterTransit: false,
                curr.ApparentSiderealTime, curr.RightAscension, prev.RightAscension, next.RightAscension,
                curr.Declination, prev.Declination, next.Declination);
            var sunsetHours = CorrectedHourAngle(m0, -50.0 / 60.0, latitude, longitude, afterTransit: true,
                curr.ApparentSiderealTime, curr.RightAscension, prev.RightAscension, next.RightAscension,
                curr.Declination, prev.Declination, next.Declination);

            return new SolarTime(
                date, latitude, longitude, curr, prev, next, m0,
                FromHours(date, transitHours),
                FromHours(date, sunriseHours),
                FromHours(date, sunsetHours));
        }

        public DateTimeOffset? TimeForSolarAngle(double angle, bool afterTransit)
        {
            var hours = CorrectedHourAngle(_approxTransit, angle, _latitude, _longitude, afterTransit,
                _solar.ApparentSiderealTime, _solar.RightAscension, _prevSolar.RightAscension, _nextSolar.RightAscension,
                _solar.Declination, _prevSolar.Declination, _nextSolar.Declination);
            return FromHours(_date, hours);
        }

        public DateTimeOffset? Afternoon(double shadowLength)
        {
            var tangent = Math.Abs(_latitude - _solar.Declination);
            var inverse = shadowLength + Math.Tan(DegToRad(tangent));
            var angle = RadToDeg(Math.Atan(1.0 / inverse));
            return TimeForSolarAngle(angle, afterTransit: true);
        }

        private static DateTimeOffset? FromHours(DateOnly date, double hours)
        {
            if (double.IsNaN(hours) || double.IsInfinity(hours)) return null;
            var midnight = new DateTimeOffset(date.Year, date.Month, date.Day, 0, 0, 0, TimeSpan.Zero);
            var totalSeconds = Math.Round(hours * 3600.0);
            return midnight.AddSeconds(totalSeconds);
        }

        private static double JulianDay(DateOnly date)
        {
            var y = date.Year;
            var m = date.Month;
            if (m <= 2) { y -= 1; m += 12; }
            var a = y / 100;
            var b = 2 - a + (a / 4);
            return Math.Floor(365.25 * (y + 4716)) + Math.Floor(30.6001 * (m + 1)) + date.Day + b - 1524.5;
        }

        private static double UnwindAngle(double angle)
        {
            var mod = angle % 360.0;
            return mod < 0 ? mod + 360.0 : mod;
        }

        private static double ApproximateTransit(double longitude, double siderealTime, double rightAscension)
        {
            var lw = -longitude;
            return NormalizeOne((rightAscension + lw - siderealTime) / 360.0);
        }

        private static double CorrectedTransit(double approxTransit, double longitude, double siderealTime,
            double ra, double prevRa, double nextRa)
        {
            var lw = -longitude;
            var theta = UnwindAngle(siderealTime + (360.985647 * approxTransit));
            var alpha = UnwindAngle(InterpolateAngles(ra, prevRa, nextRa, approxTransit));
            var h = ClosestAngle(theta - lw - alpha);
            var deltaM = h / -360.0;
            return (approxTransit + deltaM) * 24.0;
        }

        private static double CorrectedHourAngle(double approxTransit, double angle, double latitude, double longitude,
            bool afterTransit, double siderealTime, double ra, double prevRa, double nextRa,
            double dec, double prevDec, double nextDec)
        {
            var lw = -longitude;
            var term1 = Math.Sin(DegToRad(angle)) - (Math.Sin(DegToRad(latitude)) * Math.Sin(DegToRad(dec)));
            var term2 = Math.Cos(DegToRad(latitude)) * Math.Cos(DegToRad(dec));
            if (Math.Abs(term2) < 1e-12) return double.NaN;
            var cosH0 = term1 / term2;
            if (cosH0 < -1.0 || cosH0 > 1.0) return double.NaN;
            var h0 = RadToDeg(Math.Acos(cosH0));
            var m = afterTransit ? approxTransit + (h0 / 360.0) : approxTransit - (h0 / 360.0);
            var theta = UnwindAngle(siderealTime + (360.985647 * m));
            var alpha = UnwindAngle(InterpolateAngles(ra, prevRa, nextRa, m));
            var delta = Interpolate(dec, prevDec, nextDec, m);
            var h = theta - lw - alpha;
            var altitude = AltitudeOfCelestialBody(latitude, delta, h);
            var term3 = altitude - angle;
            var term4 = 360.0 * Math.Cos(DegToRad(delta)) * Math.Cos(DegToRad(latitude)) * Math.Sin(DegToRad(h));
            if (Math.Abs(term4) < 1e-12) return double.NaN;
            return (m + (term3 / term4)) * 24.0;
        }

        private static double AltitudeOfCelestialBody(double observerLatitude, double declination, double localHourAngle)
        {
            var term1 = Math.Sin(DegToRad(observerLatitude)) * Math.Sin(DegToRad(declination));
            var term2 = Math.Cos(DegToRad(observerLatitude)) * Math.Cos(DegToRad(declination)) * Math.Cos(DegToRad(localHourAngle));
            return RadToDeg(Math.Asin(term1 + term2));
        }

        private static double Interpolate(double y2, double y1, double y3, double n)
        {
            var a = y2 - y1;
            var b = y3 - y2;
            var c = b - a;
            return y2 + ((n / 2.0) * (a + b + (n * c)));
        }

        private static double InterpolateAngles(double y2, double y1, double y3, double n)
        {
            var a = UnwindAngle(y2 - y1);
            var b = UnwindAngle(y3 - y2);
            var c = b - a;
            return y2 + ((n / 2.0) * (a + b + (n * c)));
        }

        private static double NormalizeOne(double v) => v - Math.Floor(v);

        private static double ClosestAngle(double angle) =>
            angle >= -180.0 && angle <= 180.0 ? angle : angle - (360.0 * Math.Round(angle / 360.0));
    }

    private readonly record struct SolarCoordinates(double Declination, double RightAscension, double ApparentSiderealTime)
    {
        public static SolarCoordinates At(double julianDay)
        {
            var t = (julianDay - 2451545.0) / 36525.0;
            var l0 = Unwind(280.4664567 + (36000.76983 * t) + (0.0003032 * t * t));
            var m = Unwind(357.52911 + (35999.05029 * t) - (0.0001537 * t * t));
            var omega = Unwind(125.04 - (1934.136 * t));
            var c = ((1.914602 - (0.004817 * t) - (0.000014 * t * t)) * Math.Sin(DegToRad(m)))
                + ((0.019993 - (0.000101 * t)) * Math.Sin(DegToRad(2 * m)))
                + (0.000289 * Math.Sin(DegToRad(3 * m)));
            var trueLong = l0 + c;
            var apparentLong = Unwind(trueLong - 0.00569 - (0.00478 * Math.Sin(DegToRad(omega))));

            var meanObliquity = 23.0 + (26.0 / 60.0) + ((21.448 - (46.8150 * t) - (0.00059 * t * t) + (0.001813 * t * t * t)) / 3600.0);
            var eps0 = meanObliquity + (0.00256 * Math.Cos(DegToRad(omega)));

            var declination = RadToDeg(Math.Asin(Math.Sin(DegToRad(eps0)) * Math.Sin(DegToRad(apparentLong))));
            var rightAscension = Unwind(RadToDeg(Math.Atan2(
                Math.Cos(DegToRad(eps0)) * Math.Sin(DegToRad(apparentLong)),
                Math.Cos(DegToRad(apparentLong)))));

            var lm = Unwind(218.3165 + (481267.8813 * t));
            var deltaPsi = ((-17.20 / 3600.0) * Math.Sin(DegToRad(omega)))
                - ((1.32 / 3600.0) * Math.Sin(DegToRad(2 * l0)))
                - ((0.23 / 3600.0) * Math.Sin(DegToRad(2 * lm)))
                + ((0.21 / 3600.0) * Math.Sin(DegToRad(2 * omega)));
            var deltaEps = ((9.20 / 3600.0) * Math.Cos(DegToRad(omega)))
                + ((0.57 / 3600.0) * Math.Cos(DegToRad(2 * l0)))
                + ((0.10 / 3600.0) * Math.Cos(DegToRad(2 * lm)))
                - ((0.09 / 3600.0) * Math.Cos(DegToRad(2 * omega)));
            var theta0 = 280.46061837 + (360.98564736629 * (julianDay - 2451545.0)) + (0.000387933 * t * t) - ((t * t * t) / 38710000.0);
            var apparentSidereal = theta0 + (deltaPsi * Math.Cos(DegToRad(meanObliquity + deltaEps)));

            return new SolarCoordinates(declination, rightAscension, apparentSidereal);
        }

        private static double Unwind(double angle)
        {
            var mod = angle % 360.0;
            return mod < 0 ? mod + 360.0 : mod;
        }
    }
}
