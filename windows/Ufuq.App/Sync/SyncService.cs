using System.Net;
using Ufuq.Core.Settings;
using Ufuq.Core.Sync;

namespace Ufuq.App.Sync;

internal sealed class SyncService : IDisposable
{
    private readonly SyncKeyStore _keyStore;
    private readonly Func<DesktopSettings> _getSettings;
    private readonly Action<DesktopSettings> _saveSettings;
    private readonly Func<Task<SyncSnapshot>> _snapshotProvider;
    private readonly Func<SyncBeamPayload, Task> _onBeamReceived;
    private readonly Func<SyncCommand, Task<SyncCommandAck>> _onCommand;

    private SyncServer? _server;
    private MdnsAdvertiser? _mdns;
    private byte[]? _key;

    public SyncEventLog EventLog { get; } = new();
    public SyncBeamStore BeamStore { get; } = new();
    public SyncPeerManager Peers { get; } = new();
    public bool IsRunning => _server is not null;
    public int? Port => _server?.Port;
    public event Action? StateChanged;

    public SyncService(
        SyncKeyStore keyStore,
        Func<DesktopSettings> getSettings,
        Action<DesktopSettings> saveSettings,
        Func<Task<SyncSnapshot>> snapshotProvider,
        Func<SyncBeamPayload, Task> onBeamReceived,
        Func<SyncCommand, Task<SyncCommandAck>> onCommand)
    {
        _keyStore = keyStore;
        _getSettings = getSettings;
        _saveSettings = saveSettings;
        _snapshotProvider = snapshotProvider;
        _onBeamReceived = onBeamReceived;
        _onCommand = onCommand;
    }

    public string EnsureDeviceId()
    {
        var s = _getSettings();
        if (!string.IsNullOrWhiteSpace(s.SyncDeviceId)) return s.SyncDeviceId;
        var id = Guid.NewGuid().ToString("D").ToLowerInvariant();
        _saveSettings(s with { SyncDeviceId = id });
        return id;
    }

    public void Apply()
    {
        if (_getSettings().SyncEnabled) Start();
        else Stop();
    }

    public void Start()
    {
        if (_server is not null) return;
        _key = _keyStore.EnsureKey();
        var deviceId = EnsureDeviceId();

        var router = new SyncRouter(
            _key,
            EventLog,
            BeamStore,
            _snapshotProvider,
            _onBeamReceived,
            _onCommand,
            OnClientAuthenticated,
            onPeerReceived: payload => Task.FromResult(Peers.AcceptIncomingPeer(payload, deviceId)));

        var server = new SyncServer(router);
        var port = server.Start(_getSettings().SyncPreferredPort);
        _server = server;

        if (_getSettings().SyncPreferredPort != port)
        {
            _saveSettings(_getSettings() with { SyncPreferredPort = port });
        }

        _mdns = new MdnsAdvertiser($"ufuq-{deviceId}", port);
        _mdns.Start();
        Peers.StartAll();
        StateChanged?.Invoke();
    }

    public void Stop()
    {
        Peers.StopAll();
        _mdns?.Dispose();
        _mdns = null;
        _server?.Dispose();
        _server = null;
        StateChanged?.Invoke();
    }

    public void ForgetPhone()
    {
        var wasRunning = IsRunning;
        Stop();
        _keyStore.DeleteKey();
        _key = null;
        _saveSettings(_getSettings() with { SyncConnectedPhone = null, SyncLastSeenUnixSec = 0 });
        if (wasRunning) Start();
        StateChanged?.Invoke();
    }

    public PairingPayload? BuildPairingPayload()
    {
        if (!IsRunning) Start();
        if (_key is null || Port is not int port) return null;
        var deviceId = EnsureDeviceId();
        var lanIp = MdnsAdvertiser.GetLanIPv4Addresses().FirstOrDefault()?.ToString();
        var host = !string.IsNullOrWhiteSpace(lanIp) ? lanIp : $"{Dns.GetHostName()}.local";
        return new PairingPayload
        {
            DeviceId = deviceId,
            Host = host,
            Key = SyncProtocol.Base64UrlEncode(_key),
            Name = Environment.MachineName,
            Port = port,
            V = SyncProtocol.Version,
        };
    }

    public void AddOutgoingFile(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length > SyncProtocol.MaxBeamFileBytes) return;
            var id = $"win-{Guid.NewGuid():N}";
            var item = new SyncBeamItem
            {
                Id = id,
                Kind = "file",
                Title = info.Name,
                ByteSize = (int)info.Length,
                Source = "windows",
                CreatedAt = DateTimeOffset.UtcNow,
            };
            BeamStore.AddItem(item, filePath);
            EventLog.Append($"beam-{id}", "beam", "File beamed from PC", info.Name, "normal", DateTimeOffset.UtcNow);
            _ = Peers.SendFileToOneWayPeersAsync(filePath, item);
        }
        catch { }
    }

    public void AddOutgoingClipboard(string text, bool autoSynced = false)
    {
        var trimmed = text.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;
        var guid = Guid.NewGuid().ToString("N");
        var id = autoSynced ? $"auto-clip-{guid}" : $"win-clip-{guid}";
        var preview = trimmed.Length > 80 ? trimmed[..80] : trimmed;
        var now = DateTimeOffset.UtcNow;
        var item = new SyncBeamItem
        {
            Id = id,
            Kind = "clipboard",
            Title = preview,
            MimeType = "text/plain",
            Text = text,
            ByteSize = System.Text.Encoding.UTF8.GetByteCount(text),
            Source = "windows",
            CreatedAt = now,
        };
        BeamStore.AddItem(item);
        EventLog.Append($"beam-{id}", "beam", autoSynced ? "Clipboard synced" : "Beamed from PC", preview, "normal", now);
        var payload = new SyncBeamPayload
        {
            Id = id,
            Kind = "clipboard",
            Title = preview,
            MimeType = "text/plain",
            Text = text,
            CreatedAt = now,
        };
        _ = Peers.SendBeamToAllAsync(payload);
    }

    public void AddOutgoingLink(string url, string? title = null)
    {
        var trimmed = url.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;
        var guid = Guid.NewGuid().ToString("N");
        var id = $"win-link-{guid}";
        var label = !string.IsNullOrWhiteSpace(title) ? title.Trim() : (trimmed.Length > 80 ? trimmed[..80] : trimmed);
        var now = DateTimeOffset.UtcNow;
        var item = new SyncBeamItem
        {
            Id = id,
            Kind = "link",
            Title = label,
            MimeType = "text/uri-list",
            Text = trimmed,
            ByteSize = System.Text.Encoding.UTF8.GetByteCount(trimmed),
            Source = "windows",
            CreatedAt = now,
        };
        BeamStore.AddItem(item);
        EventLog.Append($"beam-{id}", "beam", "Link beamed from PC", label, "normal", now);
        var payload = new SyncBeamPayload
        {
            Id = id,
            Kind = "link",
            Title = label,
            MimeType = "text/uri-list",
            Text = trimmed,
            CreatedAt = now,
        };
        _ = Peers.SendBeamToAllAsync(payload);
    }

    public void AddOutgoingNote(string text, string? title = null)
    {
        var trimmed = text.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;
        var guid = Guid.NewGuid().ToString("N");
        var id = $"win-note-{guid}";
        var label = !string.IsNullOrWhiteSpace(title) ? title.Trim() : (trimmed.Length > 80 ? trimmed[..80] : trimmed);
        var now = DateTimeOffset.UtcNow;
        var item = new SyncBeamItem
        {
            Id = id,
            Kind = "note",
            Title = label,
            MimeType = "text/plain",
            Text = text,
            ByteSize = System.Text.Encoding.UTF8.GetByteCount(text),
            Source = "windows",
            CreatedAt = now,
        };
        BeamStore.AddItem(item);
        EventLog.Append($"beam-{id}", "beam", "Note beamed from PC", label, "normal", now);
        var payload = new SyncBeamPayload
        {
            Id = id,
            Kind = "note",
            Title = label,
            MimeType = "text/plain",
            Text = text,
            CreatedAt = now,
        };
        _ = Peers.SendBeamToAllAsync(payload);
    }

    public void Dispose()
    {
        Stop();
        Peers.Dispose();
    }

    private void OnClientAuthenticated(string? clientName)
    {
        var s = _getSettings();
        var nextName = !string.IsNullOrWhiteSpace(clientName) ? clientName : (s.SyncConnectedPhone ?? "Android phone");
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _saveSettings(s with { SyncConnectedPhone = nextName, SyncLastSeenUnixSec = nowSec });
        StateChanged?.Invoke();
    }
}
