import Foundation
import UfuqCore

struct LinkedPeerState: Identifiable, Equatable {
    enum ConnectionStatus: Equatable {
        case connecting
        case live
        case unreachable(String)
        case pairAgain

        var label: String {
            switch self {
            case .connecting: return "Connecting…"
            case .live: return "Connected"
            case .unreachable(let reason): return reason
            case .pairAgain: return "Pair again"
            }
        }

        var isLive: Bool {
            if case .live = self { return true }
            return false
        }
    }

    var payload: PairingPayload
    var status: ConnectionStatus = .connecting
    var snapshot: SyncSnapshot?
    var lastSeen: Date?

    var id: String { payload.deviceId }
    var displayName: String {
        let trimmed = payload.name?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return trimmed.isEmpty ? payload.host : trimmed
    }
}

enum PeerLinkError: LocalizedError, Equatable {
    case invalidCode
    case selfDevice
    case unreachable(String)

    var errorDescription: String? {
        switch self {
        case .invalidCode:
            return "That doesn't look like a valid Ufuq pairing link."
        case .selfDevice:
            return "That pairing code belongs to this Mac."
        case .unreachable(let reason):
            return reason
        }
    }
}

/// Manages encrypted LAN connections from this Mac to linked peer computers (e.g. a Windows PC).
/// Keeps each linked computer's AI quotas & agents cleanly separated from this Mac's own environment
/// while allowing seamless two-way File Beam, clipboard sync, and tagged agent alerts.
@MainActor
final class SyncPeerManager: ObservableObject {
    static let shared = SyncPeerManager()

    @Published private(set) var peers: [LinkedPeerState] = []

    var onPeerBeamReceived: ((SyncBeamPayload, String) -> Void)?
    var onPeerPeek: ((PeekEvent) -> Void)?

    private let store: SyncPeerStore
    private let clientName: String?
    private let transport: SyncPeerTransport
    private var tasks: [String: Task<Void, Never>] = [:]
    private var seenBeamIdsByPeer: [String: BoundedIDSet] = [:]
    private var globalInboundBeamIds = BoundedIDSet(capacity: 200)
    private var lastAgentStatesByPeer: [String: [String: SyncAgentState]] = [:]
    private var mutualDeviceIds: Set<String> = []
    private var isStarted = false

    private struct BoundedIDSet {
        private let capacity: Int
        private var set: Set<String> = []
        private var order: [String] = []

        init(capacity: Int = 200) {
            self.capacity = max(1, capacity)
        }

        func contains(_ id: String) -> Bool {
            set.contains(id)
        }

        @discardableResult
        mutating func insert(_ id: String) -> Bool {
            guard set.insert(id).inserted else { return false }
            order.append(id)
            if order.count > capacity {
                let evicted = order.removeFirst()
                set.remove(evicted)
            }
            return true
        }
    }

    init(
        store: SyncPeerStore = .standard,
        clientName: String? = Host.current().localizedName,
        transport: SyncPeerTransport = NetworkSyncPeerTransport()
    ) {
        self.store = store
        self.clientName = clientName
        self.transport = transport
        self.peers = store.loadPeers().map { LinkedPeerState(payload: $0) }
    }

    var livePeers: [LinkedPeerState] {
        peers.filter { $0.status.isLive }
    }

    func startAll() {
        isStarted = true
        let saved = store.loadPeers()
        let savedIds = Set(saved.map(\.deviceId))

        // Stop removed peers.
        for id in tasks.keys where !savedIds.contains(id) {
            tasks[id]?.cancel()
            tasks.removeValue(forKey: id)
        }
        peers.removeAll { !savedIds.contains($0.id) }

        for payload in saved {
            if !peers.contains(where: { $0.id == payload.deviceId }) {
                peers.append(LinkedPeerState(payload: payload))
            }
            if tasks[payload.deviceId] == nil {
                startLoop(for: payload)
            }
        }
    }

    func stopAll() {
        isStarted = false
        for task in tasks.values { task.cancel() }
        tasks.removeAll()
        for i in peers.indices {
            peers[i].status = .connecting
        }
    }

    func linkComputer(
        rawText: String,
        selfDeviceId: String,
        localPairing: () -> PairingPayload?
    ) async -> Result<PairingPayload, PeerLinkError> {
        let payload: PairingPayload
        do {
            payload = try PairingPayload.decode(rawText)
        } catch {
            return .failure(.invalidCode)
        }
        guard payload.deviceId != selfDeviceId else {
            return .failure(.selfDevice)
        }
        guard let client = SyncPeerClient(pairing: payload, clientName: clientName, transport: transport) else {
            return .failure(.invalidCode)
        }

        // Verify reachability right away so the user gets immediate feedback.
        switch await client.snapshot() {
        case .pairAgain:
            return .failure(.unreachable("Pairing key was rejected. Copy a fresh code and try again."))
        case .unreachable(let reason):
            return .failure(.unreachable(reason))
        case .available(let snap):
            // Attempt 1-step mutual link back (best-effort; older hosts return 404).
            if let mine = localPairing() {
                if case .available(let ack) = await client.registerPeer(mine), ack.accepted {
                    mutualDeviceIds.insert(payload.deviceId)
                }
            }
            upsertPeer(payload, initialSnapshot: snap)
            return .success(payload)
        }
    }

    func acceptIncomingPeer(_ payload: PairingPayload, selfDeviceId: String) -> SyncPeerAck {
        guard payload.deviceId != selfDeviceId else {
            return SyncPeerAck(accepted: false, deviceId: selfDeviceId, generatedAt: Date(), name: Host.current().localizedName)
        }
        mutualDeviceIds.insert(payload.deviceId)
        upsertPeer(payload, initialSnapshot: nil)
        return SyncPeerAck(accepted: true, deviceId: selfDeviceId, generatedAt: Date(), name: Host.current().localizedName)
    }

    func disconnectPeer(deviceId: String) {
        tasks[deviceId]?.cancel()
        tasks.removeValue(forKey: deviceId)
        seenBeamIdsByPeer.removeValue(forKey: deviceId)
        lastAgentStatesByPeer.removeValue(forKey: deviceId)
        mutualDeviceIds.remove(deviceId)
        _ = store.remove(deviceId: deviceId)
        peers.removeAll { $0.id == deviceId }
    }

    func refreshPeer(deviceId: String) {
        guard let payload = peers.first(where: { $0.id == deviceId })?.payload,
              let client = SyncPeerClient(pairing: payload, clientName: clientName, transport: transport) else {
            return
        }
        Task { [weak self] in
            guard let self else { return }
            switch await client.snapshot() {
            case .available(let snap):
                self.updatePeer(deviceId) {
                    $0.status = .live
                    $0.snapshot = snap
                    $0.lastSeen = Date()
                }
            case .pairAgain:
                self.updatePeer(deviceId) { $0.status = .pairAgain }
            case .unreachable(let reason):
                self.updatePeer(deviceId) { $0.status = .unreachable(reason) }
            }
        }
    }

    /// Remember an item ID received via `POST /v1/beam` so peer polling won't process it a second time.
    func markInboundBeamSeen(id: String) {
        globalInboundBeamIds.insert(id)
    }

    /// Sends a beam payload directly to a specific linked peer (or all peers if `toDeviceId == nil`).
    func sendBeam(_ payload: SyncBeamPayload, toDeviceId: String? = nil) async -> Bool {
        let targets = peers.filter { toDeviceId == nil || $0.id == toDeviceId }
        guard !targets.isEmpty else { return false }
        var anyOk = false
        for target in targets {
            guard let client = SyncPeerClient(pairing: target.payload, clientName: clientName, transport: transport) else {
                continue
            }
            if case .available = await client.sendBeam(payload) {
                anyOk = true
            }
        }
        return anyOk
    }

    /// Pushes a file directly via `POST /v1/beam` only to one-way peers (mutual peers pull via `/v1/events`).
    func sendFileToOneWayPeers(url: URL, item: SyncBeamItem) async {
        let targets = peers.filter { !mutualDeviceIds.contains($0.id) }
        guard !targets.isEmpty, let fileData = try? Data(contentsOf: url) else { return }
        let payload = SyncBeamPayload(
            id: item.id,
            kind: .file,
            title: item.title,
            mimeType: item.mimeType,
            fileBase64: fileData.base64EncodedString(),
            createdAt: item.createdAt
        )
        for target in targets {
            guard let client = SyncPeerClient(pairing: target.payload, clientName: clientName, transport: transport) else {
                continue
            }
            _ = await client.sendBeam(payload)
        }
    }

    // MARK: - Environment Projection Helpers

    static func aiRows(from snapshot: SyncSnapshot?, now: Date) -> [AIUsageRow] {
        guard let readings = snapshot?.readings, !readings.isEmpty else { return [] }
        var grouped: [String: (account: UsageAccount, items: [UsageWindowReading])] = [:]
        var order: [String] = []
        for r in readings {
            let kind: UsageWindowKind
            switch r.kind {
            case "session5h": kind = .session5h
            case "weekly": kind = .weekly
            case "modelGroup": kind = .modelGroup(r.group ?? "Model")
            default: continue
            }
            let reading = UsageWindowReading(
                kind: kind,
                snapshot: UsageSnapshot(fraction: r.fraction, capturedAt: r.capturedAt, resetsAt: r.resetsAt),
                isEstimated: r.isEstimated
            )
            if grouped[r.accountId] == nil {
                order.append(r.accountId)
                grouped[r.accountId] = (
                    UsageAccount(id: r.accountId, provider: r.provider, displayName: r.accountName),
                    [reading]
                )
            } else {
                grouped[r.accountId]?.items.append(reading)
            }
        }
        let lines = order.compactMap { id -> AIUsageLine? in
            guard let entry = grouped[id] else { return nil }
            return AIUsageLine(id: id, provider: entry.account.provider, name: entry.account.displayName, value: .limits(entry.items))
        }
        return AIUsageRows.bentoRows(from: lines, now: now)
    }

    static func agentSessions(from snapshot: SyncSnapshot?) -> [AgentSession] {
        guard let agents = snapshot?.agents else { return [] }
        return agents.map { a in
            let state: AgentSessionState
            switch a.state {
            case .running: state = .running
            case .waiting: state = .waiting
            case .done: state = .done
            }
            return AgentSession(
                id: a.id,
                title: a.title,
                cwd: a.projectName ?? "",
                state: state,
                updatedAt: a.updatedAt
            )
        }
    }

    // MARK: - Private Polling Loops

    private func upsertPeer(_ payload: PairingPayload, initialSnapshot: SyncSnapshot?) {
        _ = store.upsert(payload)
        if let idx = peers.firstIndex(where: { $0.id == payload.deviceId }) {
            peers[idx].payload = payload
            if let initialSnapshot {
                peers[idx].snapshot = initialSnapshot
                peers[idx].status = .live
                peers[idx].lastSeen = Date()
            }
        } else {
            peers.append(LinkedPeerState(
                payload: payload,
                status: initialSnapshot != nil ? .live : .connecting,
                snapshot: initialSnapshot,
                lastSeen: initialSnapshot != nil ? Date() : nil
            ))
        }
        if isStarted {
            tasks[payload.deviceId]?.cancel()
            startLoop(for: payload)
        }
    }

    private func startLoop(for payload: PairingPayload) {
        let deviceId = payload.deviceId
        guard let client = SyncPeerClient(pairing: payload, clientName: clientName, transport: transport) else {
            updatePeer(deviceId) { $0.status = .pairAgain }
            return
        }
        tasks[deviceId] = Task { [weak self] in
            guard let self else { return }
            await self.runPeerLoops(deviceId: deviceId, peerName: payload.name ?? payload.host, client: client)
        }
    }

    private func runPeerLoops(deviceId: String, peerName: String, client: SyncPeerClient) async {
        // Seed existing beam IDs on first link so we don't re-import old history.
        if case .available(let list) = await client.beamItems() {
            var seen = seenBeamIdsByPeer[deviceId] ?? BoundedIDSet(capacity: 200)
            for item in list.items { seen.insert(item.id) }
            seenBeamIdsByPeer[deviceId] = seen
        }

        await withTaskGroup(of: Void.self) { group in
            group.addTask { [weak self] in
                await self?.snapshotLoop(deviceId: deviceId, peerName: peerName, client: client)
            }
            group.addTask { [weak self] in
                await self?.eventsLoop(deviceId: deviceId, peerName: peerName, client: client)
            }
        }
    }

    private func snapshotLoop(deviceId: String, peerName: String, client: SyncPeerClient) async {
        var backoff: TimeInterval = 2
        while !Task.isCancelled {
            switch await client.snapshot() {
            case .available(let snap):
                backoff = 2
                await MainActor.run {
                    self.handleAgentTransitions(deviceId: deviceId, peerName: peerName, agents: snap.agents)
                    self.updatePeer(deviceId) {
                        $0.status = .live
                        $0.snapshot = snap
                        $0.lastSeen = Date()
                    }
                }
                try? await Task.sleep(nanoseconds: 30_000_000_000)
            case .pairAgain:
                await MainActor.run {
                    self.updatePeer(deviceId) { $0.status = .pairAgain }
                }
                return
            case .unreachable(let reason):
                await MainActor.run {
                    self.updatePeer(deviceId) { $0.status = .unreachable(reason) }
                }
                try? await Task.sleep(nanoseconds: UInt64(backoff * 1_000_000_000))
                backoff = min(backoff * 2, 60)
            }
        }
    }

    private func eventsLoop(deviceId: String, peerName: String, client: SyncPeerClient) async {
        var cursor = 0
        var backoff: TimeInterval = 2
        while !Task.isCancelled {
            switch await client.events(since: cursor) {
            case .available(let batch):
                backoff = 2
                cursor = batch.latestSeq
                var hasBeamEvent = false
                for ev in batch.events {
                    if ev.moduleId == "beam" {
                        hasBeamEvent = true
                    } else if ev.moduleId == "agents" || ev.moduleId == "usage" {
                        await MainActor.run {
                            self.onPeerPeek?(PeekEvent(
                                id: "peer-\(deviceId)-\(ev.id)-\(ev.seq)",
                                moduleID: ev.moduleId,
                                title: "\(ev.title) · \(peerName)",
                                message: ev.message,
                                priority: ev.priority == .critical ? .critical : .normal
                            ))
                        }
                    }
                }
                if hasBeamEvent {
                    await fetchAndDeliverBeams(deviceId: deviceId, peerName: peerName, client: client)
                }
                if batch.events.isEmpty {
                    try? await Task.sleep(nanoseconds: 500_000_000)
                }
            case .pairAgain:
                return
            case .unreachable:
                try? await Task.sleep(nanoseconds: UInt64(backoff * 1_000_000_000))
                backoff = min(backoff * 2, 60)
            }
        }
    }

    private func fetchAndDeliverBeams(deviceId: String, peerName: String, client: SyncPeerClient) async {
        guard case .available(let list) = await client.beamItems() else { return }
        for item in list.items.reversed() {
            let alreadySeen = await MainActor.run { () -> Bool in
                let peerSeen = self.seenBeamIdsByPeer[deviceId]?.contains(item.id) ?? false
                let globalSeen = self.globalInboundBeamIds.contains(item.id)
                if peerSeen || globalSeen { return true }
                self.seenBeamIdsByPeer[deviceId, default: BoundedIDSet(capacity: 200)].insert(item.id)
                return false
            }
            if alreadySeen { continue }

            var fileBase64: String? = nil
            if item.kind == .file {
                guard case .available(let rawBytes) = await client.beamFile(id: item.id) else {
                    continue
                }
                fileBase64 = rawBytes.base64EncodedString()
            }

            let payload = SyncBeamPayload(
                id: item.id,
                kind: item.kind,
                title: item.title,
                mimeType: item.mimeType,
                text: item.text,
                fileBase64: fileBase64,
                createdAt: item.createdAt
            )
            await MainActor.run {
                self.onPeerBeamReceived?(payload, peerName)
            }
        }
    }

    private func handleAgentTransitions(deviceId: String, peerName: String, agents: [SyncAgent]) {
        let prev = lastAgentStatesByPeer[deviceId]
        var next: [String: SyncAgentState] = [:]
        for a in agents { next[a.id] = a.state }
        lastAgentStatesByPeer[deviceId] = next
        guard let prev else { return }

        for a in agents where prev[a.id] != a.state {
            if a.state == .waiting {
                onPeerPeek?(PeekEvent(
                    id: "peer-agent-\(deviceId)-\(a.id)-waiting",
                    moduleID: "agents",
                    title: "\(a.title) · \(peerName)",
                    message: "Needs input",
                    priority: .critical
                ))
            } else if a.state == .done {
                onPeerPeek?(PeekEvent(
                    id: "peer-agent-\(deviceId)-\(a.id)-done",
                    moduleID: "agents",
                    title: "\(a.title) · \(peerName)",
                    message: "Finished",
                    priority: .normal
                ))
            }
        }
    }

    private func updatePeer(_ deviceId: String, mutate: (inout LinkedPeerState) -> Void) {
        guard let idx = peers.firstIndex(where: { $0.id == deviceId }) else { return }
        mutate(&peers[idx])
    }
}
