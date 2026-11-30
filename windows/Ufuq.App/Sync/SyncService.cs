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
            OnClientAuthenticated);

        var server = new SyncServer(router);
        var port = server.Start(_getSettings().SyncPreferredPort);
        _server = server;

        if (_getSettings().SyncPreferredPort != port)
        {
            _saveSettings(_getSettings() with { SyncPreferredPort = port });
        }

        _mdns = new MdnsAdvertiser($"ufuq-{deviceId}", port);
        _mdns.Start();
        StateChanged?.Invoke();
    }

    public void Stop()
    {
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
        }
        catch { }
    }

    private void OnClientAuthenticated(string? clientName)
    {
        var s = _getSettings();
        var nextName = !string.IsNullOrWhiteSpace(clientName) ? clientName : (s.SyncConnectedPhone ?? "Android phone");
        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _saveSettings(s with { SyncConnectedPhone = nextName, SyncLastSeenUnixSec = nowSec });
        StateChanged?.Invoke();
    }

    public void Dispose() => Stop();
}
