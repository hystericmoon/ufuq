using Windows.Devices.Enumeration;

namespace Ufuq.App.Platform;

internal sealed record BluetoothAudioDevice(string Id, string Name, int? BatteryPercent)
{
    public string WingText => BatteryPercent is int pct ? $"{ShortName} {pct}%" : ShortName;

    public string ShortName
    {
        get
        {
            var n = Name.Trim();
            return n.Length <= 14 ? n : n[..13].TrimEnd() + "…";
        }
    }
}

/// <summary>
/// Detects connected Bluetooth audio accessories (headphones, earbuds, speakers) and reads
/// Windows DEVPKEY_Bluetooth_Battery when exposed by the headset's HFP/GATT battery service.
/// </summary>
internal sealed class BluetoothAudioMonitor
{
    private const string BatteryPropKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string CategoryPropKey = "System.Devices.Aep.Category";
    private const string ConnectedPropKey = "System.Devices.Aep.IsConnected";

    // Classic Bluetooth + Bluetooth LE paired and currently connected devices
    private const string Selector =
        "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR " +
        "System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\") AND " +
        "System.Devices.Aep.IsConnected:=System.StructuredQueryType.Boolean#True";

    private static readonly string[] RequestedProps = [BatteryPropKey, CategoryPropKey, ConnectedPropKey];

    private string? _lastDeviceId;
    private bool _seeded;

    public async Task<(BluetoothAudioDevice? Device, bool JustConnected)> PollAsync(CancellationToken ct = default)
    {
        try
        {
            var infos = await DeviceInformation.FindAllAsync(Selector, RequestedProps);
            if (ct.IsCancellationRequested) return (null, false);
            BluetoothAudioDevice? best = null;

            foreach (var info in infos)
            {
                if (string.IsNullOrWhiteSpace(info.Name)) continue;
                if (!LooksLikeAudio(info)) continue;

                int? battery = null;
                if (info.Properties.TryGetValue(BatteryPropKey, out var rawBatt) && rawBatt is not null)
                {
                    if (rawBatt is byte b) battery = Math.Clamp((int)b, 0, 100);
                    else if (rawBatt is int i) battery = Math.Clamp(i, 0, 100);
                    else if (rawBatt is uint u) battery = Math.Clamp((int)u, 0, 100);
                }

                var candidate = new BluetoothAudioDevice(info.Id, info.Name.Trim(), battery);
                if (best is null || (candidate.BatteryPercent.HasValue && !best.BatteryPercent.HasValue))
                {
                    best = candidate;
                }
            }

            var justConnected = _seeded && best is not null && !string.Equals(best.Id, _lastDeviceId, StringComparison.OrdinalIgnoreCase);
            _lastDeviceId = best?.Id;
            _seeded = true;
            return (best, justConnected);
        }
        catch
        {
            return (null, false);
        }
    }

    private static bool LooksLikeAudio(DeviceInformation info)
    {
        if (info.Properties.TryGetValue(CategoryPropKey, out var catObj) && catObj is string[] cats)
        {
            foreach (var c in cats)
            {
                if (c.Contains("Audio", StringComparison.OrdinalIgnoreCase) ||
                    c.Contains("Headphone", StringComparison.OrdinalIgnoreCase) ||
                    c.Contains("Headset", StringComparison.OrdinalIgnoreCase) ||
                    c.Contains("Speaker", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        var name = info.Name;
        return name.Contains("AirPods", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Buds", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Headphone", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Headset", StringComparison.OrdinalIgnoreCase)
            || name.Contains("WH-", StringComparison.OrdinalIgnoreCase)
            || name.Contains("WF-", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Beats", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Bose", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Jabra", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Speaker", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Audio", StringComparison.OrdinalIgnoreCase);
    }
}
