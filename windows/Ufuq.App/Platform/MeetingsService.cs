using Microsoft.Win32;
using Ufuq.Core.Meetings;

namespace Ufuq.App.Platform;

internal sealed class MeetingsService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private IReadOnlyList<MeetingEvent> _events = [];
    private DateTimeOffset _lastCalendarFetch = DateTimeOffset.MinValue;
    private string? _lastCalendarSource;

    public MediaDeviceSnapshot ReadDevices()
    {
        var micInUse = IsConsentDeviceActive("microphone");
        var camInUse = IsConsentDeviceActive("webcam");
        var (canMute, micMuted) = AudioEndpointService.ReadMicMute();
        return new MediaDeviceSnapshot(micInUse, camInUse, micMuted, canMute);
    }

    public bool ToggleMicMute() => AudioEndpointService.ToggleMicMute();

    public async Task<IReadOnlyList<MeetingEvent>> RefreshCalendarAsync(string? icsSource, DateTimeOffset now, bool force = false)
    {
        if (string.IsNullOrWhiteSpace(icsSource))
        {
            _events = [];
            return _events;
        }
        if (!force && icsSource == _lastCalendarSource && (now - _lastCalendarFetch) < TimeSpan.FromMinutes(5))
        {
            return _events;
        }

        _lastCalendarSource = icsSource;
        _lastCalendarFetch = now;
        try
        {
            string? ics = null;
            if (File.Exists(icsSource))
            {
                ics = await File.ReadAllTextAsync(icsSource);
            }
            else if (Uri.TryCreate(icsSource, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            {
                ics = await _http.GetStringAsync(uri);
            }

            if (!string.IsNullOrWhiteSpace(ics))
            {
                _events = IcsCalendarParser.Parse(ics, now.AddHours(-6), now.AddHours(24));
            }
        }
        catch { }

        return _events;
    }

    public MeetingEvent? NextMeeting(DateTimeOffset now)
    {
        var ongoing = _events.FirstOrDefault(e => !e.IsAllDay && e.StartDate <= now && e.EndDate > now);
        if (ongoing is not null) return ongoing;
        return _events.FirstOrDefault(e => !e.IsAllDay && e.EndDate > now && e.StartDate <= now.AddHours(12));
    }

    private static bool IsConsentDeviceActive(string deviceKey)
    {
        try
        {
            var basePath = $@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{deviceKey}";
            if (AnySubkeyActive(Registry.CurrentUser, basePath)) return true;
            if (AnySubkeyActive(Registry.CurrentUser, basePath + @"\NonPackaged")) return true;
        }
        catch { }
        return false;
    }

    private static bool AnySubkeyActive(RegistryKey root, string path)
    {
        using var key = root.OpenSubKey(path);
        if (key is null) return false;
        foreach (var name in key.GetSubKeyNames())
        {
            if (name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase)) continue;
            using var sub = key.OpenSubKey(name);
            if (sub?.GetValue("LastUsedTimeStop") is long stop && stop == 0)
            {
                if (sub.GetValue("LastUsedTimeStart") is long start && start > 0) return true;
            }
        }
        return false;
    }

    public void Dispose() => _http.Dispose();
}
