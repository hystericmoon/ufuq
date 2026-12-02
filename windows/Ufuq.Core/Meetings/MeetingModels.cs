using System.Globalization;
using System.Text.RegularExpressions;

namespace Ufuq.Core.Meetings;

public enum MeetingProvider { GoogleMeet, Zoom, Teams, Webex, Other }

public static class MeetingProviderExtensions
{
    public static string DisplayName(this MeetingProvider p) => p switch
    {
        MeetingProvider.GoogleMeet => "Google Meet",
        MeetingProvider.Zoom => "Zoom",
        MeetingProvider.Teams => "Teams",
        MeetingProvider.Webex => "Webex",
        _ => "Meeting",
    };
}

public sealed record MeetingEvent(
    string Id,
    string Title,
    DateTimeOffset StartDate,
    DateTimeOffset EndDate,
    string? JoinUrl,
    MeetingProvider? Provider,
    bool IsAllDay = false)
{
    public bool CanJoin(DateTimeOffset now) =>
        !string.IsNullOrWhiteSpace(JoinUrl) &&
        now >= StartDate.AddMinutes(-5) &&
        now < EndDate;
}

public sealed record MediaDeviceSnapshot(
    bool IsMicInUse,
    bool IsCameraInUse,
    bool IsMicMuted,
    bool CanMuteMic);

public static partial class MeetingUrlParser
{
    [GeneratedRegex(@"https?://[^\s<>""'\)\]]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    public static (string? Url, MeetingProvider? Provider) ExtractJoinLink(params string?[] fields)
    {
        foreach (var field in fields)
        {
            if (string.IsNullOrWhiteSpace(field)) continue;
            foreach (Match m in UrlRegex().Matches(field))
            {
                var url = m.Value.TrimEnd('.', ',', ';');
                var lower = url.ToLowerInvariant();
                if (lower.Contains("meet.google.com/")) return (url, MeetingProvider.GoogleMeet);
                if (lower.Contains("zoom.us/")) return (url, MeetingProvider.Zoom);
                if (lower.Contains("teams.microsoft.com/")) return (url, MeetingProvider.Teams);
                if (lower.Contains("webex.com/")) return (url, MeetingProvider.Webex);
            }
        }
        return (null, null);
    }
}

public static class IcsCalendarParser
{
    public static IReadOnlyList<MeetingEvent> Parse(string icsContent, DateTimeOffset windowStart, DateTimeOffset windowEnd)
    {
        if (string.IsNullOrWhiteSpace(icsContent)) return [];
        var unfolded = icsContent.Replace("\r\n ", "").Replace("\r\n\t", "").Replace("\n ", "").Replace("\n\t", "");
        var events = new List<MeetingEvent>();

        string? uid = null, summary = null, location = null, desc = null, url = null;
        DateTimeOffset? start = null, end = null;
        bool inEvent = false, allDay = false;

        foreach (var rawLine in unfolded.Split(["\r\n", "\n"], StringSplitOptions.None))
        {
            if (rawLine == "BEGIN:VEVENT")
            {
                inEvent = true;
                uid = summary = location = desc = url = null;
                start = end = null;
                allDay = false;
                continue;
            }
            if (rawLine == "END:VEVENT" && inEvent)
            {
                inEvent = false;
                if (start is { } s && !string.IsNullOrWhiteSpace(summary))
                {
                    var e = end ?? s.AddHours(1);
                    if (e >= windowStart && s <= windowEnd)
                    {
                        var (joinUrl, provider) = MeetingUrlParser.ExtractJoinLink(url, location, desc);
                        events.Add(new MeetingEvent(
                            uid ?? $"{summary}-{s.ToUnixTimeSeconds()}",
                            summary.Trim(),
                            s,
                            e,
                            joinUrl,
                            provider,
                            allDay));
                    }
                }
                continue;
            }
            if (!inEvent) continue;

            var colon = rawLine.IndexOf(':');
            if (colon <= 0) continue;
            var keyPart = rawLine[..colon];
            var val = rawLine[(colon + 1)..].Replace("\\n", "\n").Replace("\\,", ",");
            var key = keyPart.Split(';')[0].ToUpperInvariant();

            switch (key)
            {
                case "UID": uid = val; break;
                case "SUMMARY": summary = val; break;
                case "LOCATION": location = val; break;
                case "DESCRIPTION": desc = val; break;
                case "URL": url = val; break;
                case "DTSTART":
                    (start, allDay) = ParseIcsDate(keyPart, val);
                    break;
                case "DTEND":
                    (end, _) = ParseIcsDate(keyPart, val);
                    break;
            }
        }

        return events.OrderBy(e => e.StartDate).ToList();
    }

    private static (DateTimeOffset? Date, bool AllDay) ParseIcsDate(string keyPart, string val)
    {
        var v = val.Trim();
        if (v.Length == 8 && DateOnly.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dOnly))
        {
            var dt = dOnly.ToDateTime(TimeOnly.MinValue);
            return (new DateTimeOffset(dt, TimeZoneInfo.Local.GetUtcOffset(dt)), true);
        }
        if (v.EndsWith('Z') && DateTimeOffset.TryParseExact(v, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var utc))
        {
            return (utc.ToLocalTime(), false);
        }
        if (DateTime.TryParseExact(v, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var localDt))
        {
            var tzOffset = TimeZoneInfo.Local.GetUtcOffset(localDt);
            if (keyPart.Contains("TZID=", StringComparison.OrdinalIgnoreCase))
            {
                var tzId = keyPart.Split(';').FirstOrDefault(p => p.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase))?[5..];
                if (!string.IsNullOrWhiteSpace(tzId) && TimeZoneInfo.TryFindSystemTimeZoneById(tzId, out var tz))
                {
                    tzOffset = tz.GetUtcOffset(localDt);
                }
            }
            return (new DateTimeOffset(localDt, tzOffset).ToLocalTime(), false);
        }
        return (null, false);
    }
}
