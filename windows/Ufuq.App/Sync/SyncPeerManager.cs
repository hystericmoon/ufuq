using Ufuq.Core.Agents;
using Ufuq.Core.Notch;
using Ufuq.Core.Sync;
using Ufuq.Core.Usage;

namespace Ufuq.App.Sync;

internal enum PeerLinkStatus
{
    Connecting,
    Live,
    Unreachable,
    PairAgain,
}

internal sealed record LinkedPeerState
{
    public required PairingPayload Payload { get; init; }
    public PeerLinkStatus Status { get; init; } = PeerLinkStatus.Connecting;
    public string? StatusDetail { get; init; }
    public SyncSnapshot? Snapshot { get; init; }
    public DateTimeOffset? LastSeen { get; init; }

    public string Id => Payload.DeviceId;
    public string DisplayName => !string.IsNullOrWhiteSpace(Payload.Name) ? Payload.Name! : Payload.Host;
}

internal sealed class SyncPeerManager : IDisposable
{
    private sealed record CachedEndpoint(string Host, int Port, DateTimeOffset ResolvedAt, SyncPeerClient Client);

    private readonly SyncPeerStore _store;
    private readonly string _clientName;
    private readonly object _lock = new();
    private readonly Dictionary<string, LinkedPeerState> _peers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _loops = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CachedEndpoint> _clients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<SyncPeerClient>> _inflightResolutions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _seenBeamIdsByPeer = new(StringComparer.Ordinal);
    private readonly HashSet<string> _globalInboundBeamIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, string>> _lastAgentStatesByPeer = new(StringComparer.Ordinal);
    private readonly HashSet<string> _mutualDeviceIds = new(StringComparer.Ordinal);
    private bool _started;

    public event Action? PeersChanged;
    public event Func<SyncBeamPayload, string, Task>? PeerBeamReceived;
    public event Action<PeekEvent>? PeerPeek;

    public SyncPeerManager(SyncPeerStore? store = null, string? clientName = null)
    {
        _store = store ?? SyncPeerStore.Default();
        _clientName = string.IsNullOrWhiteSpace(clientName) ? Environment.MachineName : clientName;
        foreach (var p in _store.LoadPeers())
        {
            _peers[p.DeviceId] = new LinkedPeerState { Payload = p };
        }
    }

    public IReadOnlyList<LinkedPeerState> Peers
    {
        get { lock (_lock) return _peers.Values.ToList(); }
    }

    public IReadOnlyList<LinkedPeerState> LivePeers
    {
        get { lock (_lock) return _peers.Values.Where(p => p.Status == PeerLinkStatus.Live).ToList(); }
    }

    public void StartAll()
    {
        IReadOnlyList<PairingPayload> saved;
        lock (_lock)
        {
            _started = true;
            saved = _store.LoadPeers();
            var ids = saved.Select(p => p.DeviceId).ToHashSet(StringComparer.Ordinal);
            foreach (var staleId in _loops.Keys.Where(id => !ids.Contains(id)).ToList())
            {
                _loops[staleId].Cancel();
                _loops[staleId].Dispose();
                _loops.Remove(staleId);
                _peers.Remove(staleId);
                _clients.Remove(staleId);
                _inflightResolutions.Remove(staleId);
            }
            foreach (var p in saved)
            {
                if (!_peers.ContainsKey(p.DeviceId))
                {
                    _peers[p.DeviceId] = new LinkedPeerState { Payload = p };
                }
            }
        }
        foreach (var p in saved)
        {
            EnsureLoopStarted(p);
        }
        PeersChanged?.Invoke();
    }

    public void StopAll()
    {
        lock (_lock)
        {
            _started = false;
            foreach (var cts in _loops.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            _loops.Clear();
            _clients.Clear();
            _inflightResolutions.Clear();
            foreach (var id in _peers.Keys.ToList())
            {
                _peers[id] = _peers[id] with { Status = PeerLinkStatus.Connecting, StatusDetail = null };
            }
        }
        PeersChanged?.Invoke();
    }

    public async Task<(bool Ok, string Message, PairingPayload? Linked)> LinkComputerAsync(
        string rawText,
        string selfDeviceId,
        Func<PairingPayload?> localPairing)
    {
        if (!PairingPayload.TryParse(rawText, out var payload) || payload is null)
        {
            return (false, "That doesn't look like a valid Ufuq pairing link.", null);
        }
        if (string.Equals(payload.DeviceId, selfDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "That pairing code belongs to this PC.", null);
        }

        var (host, port) = await MdnsResolver.ResolveAsync(payload);
        var client = new SyncPeerClient(payload, host, port, _clientName);
        var snapRes = await client.GetSnapshotAsync();
        if (snapRes.NeedsPairAgain)
        {
            return (false, "Pairing key was rejected. Copy a fresh code and try again.", null);
        }
        if (!snapRes.IsAvailable || snapRes.Value is null)
        {
            return (false, snapRes.Error ?? "Computer not reachable", null);
        }

        if (localPairing() is { } mine)
        {
            var ackRes = await client.RegisterPeerAsync(mine);
            if (ackRes.IsAvailable && ackRes.Value?.Accepted == true)
            {
                lock (_lock) _mutualDeviceIds.Add(payload.DeviceId);
            }
        }

        UpsertPeer(payload, snapRes.Value);
        return (true, $"Linked with {(!string.IsNullOrWhiteSpace(payload.Name) ? payload.Name : payload.Host)}!", payload);
    }

    public SyncPeerAck AcceptIncomingPeer(PairingPayload payload, string selfDeviceId)
    {
        if (string.Equals(payload.DeviceId, selfDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            return new SyncPeerAck
            {
                Accepted = false,
                DeviceId = selfDeviceId,
                GeneratedAt = DateTimeOffset.UtcNow,
                Name = Environment.MachineName,
            };
        }
        lock (_lock) _mutualDeviceIds.Add(payload.DeviceId);
        UpsertPeer(payload, initialSnapshot: null);
        return new SyncPeerAck
        {
            Accepted = true,
            DeviceId = selfDeviceId,
            GeneratedAt = DateTimeOffset.UtcNow,
            Name = Environment.MachineName,
        };
    }

    public void DisconnectPeer(string deviceId)
    {
        lock (_lock)
        {
            if (_loops.TryGetValue(deviceId, out var cts))
            {
                cts.Cancel();
                cts.Dispose();
                _loops.Remove(deviceId);
            }
            _peers.Remove(deviceId);
            _clients.Remove(deviceId);
            _inflightResolutions.Remove(deviceId);
            _seenBeamIdsByPeer.Remove(deviceId);
            _lastAgentStatesByPeer.Remove(deviceId);
            _mutualDeviceIds.Remove(deviceId);
            _store.Remove(deviceId);
        }
        PeersChanged?.Invoke();
    }

    public void MarkInboundBeamSeen(string id)
    {
        lock (_lock)
        {
            _globalInboundBeamIds.Add(id);
            if (_globalInboundBeamIds.Count > 200)
            {
                _globalInboundBeamIds.Clear();
            }
        }
    }

    public async Task SendBeamToAllAsync(SyncBeamPayload payload)
    {
        var targets = Peers;
        foreach (var target in targets)
        {
            try
            {
                var client = await GetOrResolveClientAsync(target.Payload, forceRelocate: false, CancellationToken.None);
                await client.SendBeamAsync(payload);
            }
            catch { }
        }
    }

    public async Task SendFileToOneWayPeersAsync(string filePath, SyncBeamItem item)
    {
        List<LinkedPeerState> targets;
        lock (_lock)
        {
            targets = _peers.Values.Where(p => !_mutualDeviceIds.Contains(p.Id)).ToList();
        }
        if (targets.Count == 0 || !File.Exists(filePath)) return;
        byte[] bytes;
        try { bytes = await File.ReadAllBytesAsync(filePath); }
        catch { return; }

        var payload = new SyncBeamPayload
        {
            Id = item.Id,
            Kind = "file",
            Title = item.Title,
            MimeType = item.MimeType,
            FileBase64 = Convert.ToBase64String(bytes),
            CreatedAt = item.CreatedAt,
        };
        foreach (var target in targets)
        {
            try
            {
                var client = await GetOrResolveClientAsync(target.Payload, forceRelocate: false, CancellationToken.None);
                await client.SendBeamAsync(payload);
            }
            catch { }
        }
    }

    public static IReadOnlyList<AiUsageSample> MapUsageSamples(SyncSnapshot? snap, DateTimeOffset now)
    {
        if (snap is null || snap.Readings.Count == 0) return [];
        var list = new List<AiUsageSample>();
        foreach (var r in snap.Readings)
        {
            var provider = r.Provider.ToLowerInvariant() switch
            {
                "claude" => UsageProvider.Claude,
                "codex" => UsageProvider.Codex,
                _ => UsageProvider.Antigravity,
            };
            var window = r.Kind switch
            {
                "weekly" => "Week",
                "modelGroup" => r.Group ?? "Model",
                _ => "5-hour",
            };
            TimeSpan? resetsIn = r.ResetsAt is { } rs && rs > now ? rs - now : null;
            list.Add(new AiUsageSample(
                Provider: r.AccountName,
                Kind: provider,
                Fraction: Math.Clamp(r.Fraction, 0, 1),
                ResetsIn: resetsIn,
                Window: window,
                IsBetaSource: r.IsEstimated));
        }
        return list;
    }

    public static IReadOnlyList<AgentSession> MapAgentSessions(SyncSnapshot? snap)
    {
        if (snap is null || snap.Agents.Count == 0) return [];
        return snap.Agents.Select(a => new AgentSession
        {
            Id = a.Id,
            Title = a.Title,
            Cwd = a.ProjectName ?? string.Empty,
            State = a.State switch
            {
                "waiting" => AgentSessionState.Waiting,
                "done" => AgentSessionState.Done,
                _ => AgentSessionState.Running,
            },
            UpdatedAt = a.UpdatedAt,
        }).ToList();
    }

    private void UpsertPeer(PairingPayload payload, SyncSnapshot? initialSnapshot)
    {
        bool shouldStart;
        lock (_lock)
        {
            _store.Upsert(payload);
            _peers[payload.DeviceId] = new LinkedPeerState
            {
                Payload = payload,
                Status = initialSnapshot is not null ? PeerLinkStatus.Live : PeerLinkStatus.Connecting,
                Snapshot = initialSnapshot,
                LastSeen = initialSnapshot is not null ? DateTimeOffset.UtcNow : null,
            };
            shouldStart = _started;
        }
        if (shouldStart)
        {
            EnsureLoopStarted(payload, restart: true);
        }
        PeersChanged?.Invoke();
    }

    private void EnsureLoopStarted(PairingPayload payload, bool restart = false)
    {
        CancellationTokenSource cts;
        lock (_lock)
        {
            if (!_started) return;
            if (_loops.TryGetValue(payload.DeviceId, out var existing))
            {
                if (!restart) return;
                existing.Cancel();
                existing.Dispose();
                _loops.Remove(payload.DeviceId);
            }
            cts = new CancellationTokenSource();
            _loops[payload.DeviceId] = cts;
        }
        _ = Task.Run(() => RunPeerLoopAsync(payload, cts.Token));
    }

    private async Task<SyncPeerClient> GetOrResolveClientAsync(PairingPayload payload, bool forceRelocate, CancellationToken ct)
    {
        Task<SyncPeerClient> resolveTask;
        lock (_lock)
        {
            if (!forceRelocate &&
                _clients.TryGetValue(payload.DeviceId, out var cached) &&
                (DateTimeOffset.UtcNow - cached.ResolvedAt) < TimeSpan.FromMinutes(5))
            {
                return cached.Client;
            }

            if (_inflightResolutions.TryGetValue(payload.DeviceId, out var existingTask))
            {
                resolveTask = existingTask;
            }
            else
            {
                resolveTask = ResolveAndCacheClientAsync(payload);
                _inflightResolutions[payload.DeviceId] = resolveTask;
            }
        }
        return await resolveTask.WaitAsync(ct);
    }

    private async Task<SyncPeerClient> ResolveAndCacheClientAsync(PairingPayload payload)
    {
        try
        {
            var (host, port) = await MdnsResolver.ResolveAsync(payload);
            lock (_lock)
            {
                if (_clients.TryGetValue(payload.DeviceId, out var existing) &&
                    string.Equals(existing.Host, host, StringComparison.OrdinalIgnoreCase) &&
                    existing.Port == port)
                {
                    var refreshed = existing with { ResolvedAt = DateTimeOffset.UtcNow };
                    _clients[payload.DeviceId] = refreshed;
                    return refreshed.Client;
                }
                var client = new SyncPeerClient(payload, host, port, _clientName);
                _clients[payload.DeviceId] = new CachedEndpoint(host, port, DateTimeOffset.UtcNow, client);
                return client;
            }
        }
        finally
        {
            lock (_lock) _inflightResolutions.Remove(payload.DeviceId);
        }
    }

    private async Task RunPeerLoopAsync(PairingPayload payload, CancellationToken ct)
    {
        try
        {
            var peerName = !string.IsNullOrWhiteSpace(payload.Name) ? payload.Name! : payload.Host;
            var client = await GetOrResolveClientAsync(payload, forceRelocate: false, ct);

            var initialBeams = await client.GetBeamItemsAsync(ct);
            if (initialBeams.IsAvailable && initialBeams.Value is not null)
            {
                lock (_lock)
                {
                    if (!_seenBeamIdsByPeer.TryGetValue(payload.DeviceId, out var set))
                    {
                        set = new HashSet<string>(StringComparer.Ordinal);
                        _seenBeamIdsByPeer[payload.DeviceId] = set;
                    }
                    foreach (var item in initialBeams.Value.Items) set.Add(item.Id);
                }
            }

            await Task.WhenAll(
                SnapshotLoopAsync(payload, peerName, ct),
                EventsLoopAsync(payload, peerName, ct));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.LogCrash("SyncPeerManager.RunPeerLoopAsync", ex);
        }
    }

    private async Task SnapshotLoopAsync(PairingPayload payload, string peerName, CancellationToken ct)
    {
        var backoffSec = 2;
        var relocate = false;

        while (!ct.IsCancellationRequested)
        {
            var client = await GetOrResolveClientAsync(payload, relocate, ct);
            relocate = false;

            var res = await client.GetSnapshotAsync(ct);
            if (res.IsAvailable && res.Value is not null)
            {
                backoffSec = 2;
                HandleAgentTransitions(payload.DeviceId, peerName, res.Value.Agents);
                UpdatePeer(payload.DeviceId, p => p with
                {
                    Status = PeerLinkStatus.Live,
                    StatusDetail = null,
                    Snapshot = res.Value,
                    LastSeen = DateTimeOffset.UtcNow,
                });
                try { await Task.Delay(TimeSpan.FromSeconds(30), ct); }
                catch (OperationCanceledException) { break; }
            }
            else if (res.NeedsPairAgain)
            {
                UpdatePeer(payload.DeviceId, p => p with { Status = PeerLinkStatus.PairAgain, StatusDetail = "Pair again" });
                break;
            }
            else
            {
                relocate = true;
                UpdatePeer(payload.DeviceId, p => p with { Status = PeerLinkStatus.Unreachable, StatusDetail = res.Error ?? "Offline" });
                try { await Task.Delay(TimeSpan.FromSeconds(backoffSec), ct); }
                catch (OperationCanceledException) { break; }
                backoffSec = Math.Min(backoffSec * 2, 60);
            }
        }
    }

    private async Task EventsLoopAsync(PairingPayload payload, string peerName, CancellationToken ct)
    {
        var cursor = 0;
        var backoffSec = 2;
        var relocate = false;

        while (!ct.IsCancellationRequested)
        {
            var client = await GetOrResolveClientAsync(payload, relocate, ct);
            relocate = false;

            var res = await client.GetEventsAsync(cursor, ct);
            if (res.IsAvailable && res.Value is not null)
            {
                backoffSec = 2;
                cursor = res.Value.LatestSeq;
                var hasBeam = false;
                foreach (var ev in res.Value.Events)
                {
                    if (ev.ModuleId == "beam") hasBeam = true;
                    else if (ev.ModuleId is "agents" or "usage")
                    {
                        PeerPeek?.Invoke(new PeekEvent($"peer.{payload.DeviceId}.{ev.Id}.{ev.Seq}", ev.ModuleId, $"{ev.Title} · {peerName}", ev.Message));
                    }
                }
                if (hasBeam)
                {
                    await FetchAndDeliverBeamsAsync(payload.DeviceId, peerName, client, ct);
                }
                if (res.Value.Events.Count == 0)
                {
                    try { await Task.Delay(500, ct); }
                    catch (OperationCanceledException) { break; }
                }
            }
            else if (res.NeedsPairAgain)
            {
                break;
            }
            else
            {
                relocate = true;
                try { await Task.Delay(TimeSpan.FromSeconds(backoffSec), ct); }
                catch (OperationCanceledException) { break; }
                backoffSec = Math.Min(backoffSec * 2, 60);
            }
        }
    }

    private async Task FetchAndDeliverBeamsAsync(string deviceId, string peerName, SyncPeerClient client, CancellationToken ct)
    {
        var listRes = await client.GetBeamItemsAsync(ct);
        if (!listRes.IsAvailable || listRes.Value is null) return;

        foreach (var item in listRes.Value.Items.Reverse())
        {
            bool seen;
            lock (_lock)
            {
                if (!_seenBeamIdsByPeer.TryGetValue(deviceId, out var set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    _seenBeamIdsByPeer[deviceId] = set;
                }
                seen = set.Contains(item.Id) || _globalInboundBeamIds.Contains(item.Id);
                if (!seen) set.Add(item.Id);
            }
            if (seen) continue;

            string? fileBase64 = null;
            if (item.Kind == "file")
            {
                var fileRes = await client.GetBeamFileAsync(item.Id, ct);
                if (!fileRes.IsAvailable || fileRes.Value is null) continue;
                fileBase64 = Convert.ToBase64String(fileRes.Value);
            }

            var payload = new SyncBeamPayload
            {
                Id = item.Id,
                Kind = item.Kind,
                Title = item.Title,
                MimeType = item.MimeType,
                Text = item.Text,
                FileBase64 = fileBase64,
                CreatedAt = item.CreatedAt,
            };
            if (PeerBeamReceived is not null)
            {
                await PeerBeamReceived.Invoke(payload, peerName);
            }
        }
    }

    private void HandleAgentTransitions(string deviceId, string peerName, IReadOnlyList<SyncAgentStatus> agents)
    {
        Dictionary<string, string>? prev;
        var next = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in agents) next[a.Id] = a.State;

        lock (_lock)
        {
            _lastAgentStatesByPeer.TryGetValue(deviceId, out prev);
            _lastAgentStatesByPeer[deviceId] = next;
        }
        if (prev is null) return;

        foreach (var a in agents)
        {
            if (prev.TryGetValue(a.Id, out var oldState) && oldState == a.State) continue;
            if (a.State == "waiting")
            {
                PeerPeek?.Invoke(new PeekEvent($"peer.agent.{deviceId}.{a.Id}.wait", "agents", $"{a.Title} · {peerName}", "Needs input"));
            }
            else if (a.State == "done")
            {
                PeerPeek?.Invoke(new PeekEvent($"peer.agent.{deviceId}.{a.Id}.done", "agents", $"{a.Title} · {peerName}", "Finished"));
            }
        }
    }

    private void UpdatePeer(string deviceId, Func<LinkedPeerState, LinkedPeerState> transform)
    {
        lock (_lock)
        {
            if (!_peers.TryGetValue(deviceId, out var curr)) return;
            _peers[deviceId] = transform(curr);
        }
        PeersChanged?.Invoke();
    }

    public void Dispose() => StopAll();
}
