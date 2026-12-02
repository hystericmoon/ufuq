import Foundation
import SwiftUI
import UfuqCore
import UniformTypeIdentifiers

/// Owns the sync server, the pairing key and the event log. Off unless the user turns on
/// "Share with phone on this network".
@MainActor
final class SyncService: ObservableObject {
    static let shared = SyncService()

    @Published private(set) var isRunning = false
    @Published private(set) var port: UInt16?
    /// Bumped when the key changes, so the pairing view shows the new code.
    @Published private(set) var pairingRevision = 0
    /// The paired phone's name (from `X-Ufuq-Client`), or nil when none has connected since
    /// pairing or the phone is too old to send it. Survives restarts.
    @Published private(set) var connectedPhone: String?
    /// When the paired phone last made an authenticated request.
    @Published private(set) var lastSeen: Date?
    /// True right after "Forget phone", until a phone pairs again.
    @Published private(set) var phoneWasForgotten = false

    /// What to share: wired to the usage and agent modules when they exist (empty until then).
    var contentProvider: @Sendable () async -> SyncSnapshotContent = { SyncSnapshotContent() }
    /// Called on the main actor when the paired phone beams an item to the Mac.
    var onBeamReceived: (@MainActor (SyncBeamPayload) -> Void)?
    /// Called when the paired phone sends a remote command (volume, mute, DND, media).
    var onCommand: (@Sendable (SyncCommand) async -> SyncCommandResult)?

    /// True once a phone has connected with the current key.
    var hasPairedPhone: Bool { lastSeen != nil }

    let beamStore = SyncBeamStore()
    private let log = SyncEventLog()
    private let keyStore: SyncKeyStore
    private var server: SyncServer?

    private static let deviceIDKey = "syncDeviceID"
    private static let phoneNameKey = "syncConnectedPhone"
    private static let lastSeenKey = "syncLastSeen"
    private static let preferredPortKey = "syncPreferredPort"

    init(keyStore: SyncKeyStore = .standard) {
        self.keyStore = keyStore
        let defaults = UserDefaults.standard
        connectedPhone = defaults.string(forKey: Self.phoneNameKey)
        if let seen = defaults.object(forKey: Self.lastSeenKey) as? Date { lastSeen = seen }
    }

    init(previewConnectedPhone: String?, lastSeen: Date?, isRunning: Bool = true, keyStore: SyncKeyStore) {
        self.keyStore = keyStore
        self.connectedPhone = previewConnectedPhone
        self.lastSeen = lastSeen
        self.isRunning = isRunning
    }

    var selfDeviceID: String { deviceID }

    private var deviceID: String {
        if let id = UserDefaults.standard.string(forKey: Self.deviceIDKey) { return id }
        let id = UUID().uuidString.lowercased()
        UserDefaults.standard.set(id, forKey: Self.deviceIDKey)
        return id
    }

    /// Starts or stops the server to match the setting.
    func apply() {
        if AppSettings.syncEnabled { start() } else { stop() }
    }

    func start() {
        guard server == nil else { return }
        guard let keyData = ensureKey(), let sealer = try? CryptoKitSealer(keyData: keyData) else {
            NSLog("Ufuq sync: no pairing key available")
            return
        }
        let provider = contentProvider
        // Requests still in flight with a forgotten key must not mark the phone as seen again.
        let revision = pairingRevision
        // Strong on purpose: the router lives in `server`, which `stop()` releases.
        let service = self
        let commandHandler = onCommand
        let router = SyncRouter(
            sealer: sealer, log: log, content: { await provider() },
            onAuthenticated: { name, at in
                Task { @MainActor in service.markSeen(name: name, at: at, revision: revision) }
            },
            beamStore: beamStore,
            onBeamReceived: { payload in
                await MainActor.run { service.onBeamReceived?(payload) }
            },
            onCommand: { command in
                guard let commandHandler else {
                    return SyncCommandResult(ok: false, message: "Remote command handler unavailable")
                }
                return await commandHandler(command)
            },
            onPeerReceived: { payload in
                await MainActor.run {
                    SyncPeerManager.shared.acceptIncomingPeer(payload, selfDeviceId: service.deviceID)
                }
            })
        let savedPort = UserDefaults.standard.integer(forKey: Self.preferredPortKey)
        let preferredPort = (1...65535).contains(savedPort) ? UInt16(savedPort) : nil
        let server = SyncServer(router: router, serviceName: "ufuq-\(deviceID)", preferredPort: preferredPort)
        server.onPortChange = { [weak self] port in
            self?.port = port
            self?.isRunning = port != nil
            if let port {
                UserDefaults.standard.set(Int(port), forKey: Self.preferredPortKey)
            }
        }
        do {
            try server.start()
            self.server = server
            SyncPeerManager.shared.startAll()
        } catch {
            NSLog("Ufuq sync: could not start: \(error)")
        }
    }

    func stop() {
        SyncPeerManager.shared.stopAll()
        server?.stop()
        server = nil
        port = nil
        isRunning = false
    }

    /// Deletes the key. A running server restarts with a new one, so the old phone gets 401.
    func forgetPhone() {
        keyStore.deleteKey()
        connectedPhone = nil
        lastSeen = nil
        UserDefaults.standard.removeObject(forKey: Self.phoneNameKey)
        UserDefaults.standard.removeObject(forKey: Self.lastSeenKey)
        phoneWasForgotten = true
        pairingRevision += 1
        if server != nil {
            stop()
            start()
        }
    }

    /// The QR contents, or nil while the server has no port yet or sharing is off.
    func pairingPayload() -> PairingPayload? {
        guard isRunning, let port, let keyData = keyStore.loadKey() else { return nil }
        let host = ProcessInfo.processInfo.hostName
        return PairingPayload(host: host, port: Int(port), deviceId: deviceID, keyData: keyData,
                              name: Host.current().localizedName)
    }

    /// Queues a peek for the phone. No-op while sharing is off.
    func publish(_ event: PeekEvent) {
        guard isRunning else { return }
        let log = log
        Task { await log.append(event, at: Date()) }
    }

    @discardableResult
    func beamFile(url: URL) -> Bool {
        var isDir: ObjCBool = false
        guard FileManager.default.fileExists(atPath: url.path, isDirectory: &isDir), !isDir.boolValue,
              let attrs = try? FileManager.default.attributesOfItem(atPath: url.path),
              let size = attrs[.size] as? NSNumber,
              size.intValue <= SyncBeamStore.maxFileBytes else {
            return false
        }
        let id = UUID().uuidString.lowercased()
        let filename = url.lastPathComponent
        let mimeType = UTType(filenameExtension: url.pathExtension)?.preferredMIMEType ?? "application/octet-stream"
        let item = SyncBeamItem(
            id: id, kind: .file, title: filename, mimeType: mimeType,
            byteSize: size.int64Value, createdAt: Date(), source: "mac"
        )
        let store = beamStore
        Task { await store.add(item, fileURL: url) }
        publish(PeekEvent(id: "beam-\(id)", moduleID: "beam", title: "Beamed from Mac", message: filename, priority: .normal))
        Task { await SyncPeerManager.shared.sendFileToOneWayPeers(url: url, item: item) }
        return true
    }

    func beamClipboard(_ text: String, autoSynced: Bool = false) {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        let uuid = UUID().uuidString.lowercased()
        let id = autoSynced ? "auto-clip-\(uuid)" : uuid
        let preview = String(trimmed.prefix(80))
        let item = SyncBeamItem(
            id: id, kind: .clipboard, title: preview, mimeType: "text/plain",
            text: text, byteSize: Int64(text.utf8.count), createdAt: Date(), source: "mac"
        )
        let store = beamStore
        Task { await store.add(item) }
        publish(PeekEvent(
            id: "beam-\(id)",
            moduleID: "beam",
            title: autoSynced ? "Clipboard synced" : "Beamed from Mac",
            message: preview,
            priority: .normal
        ))
        let payload = SyncBeamPayload(
            id: id, kind: .clipboard, title: preview, mimeType: "text/plain",
            text: text, createdAt: item.createdAt
        )
        Task { _ = await SyncPeerManager.shared.sendBeam(payload) }
    }

    func beamLink(_ urlString: String) {
        let trimmed = urlString.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        let id = UUID().uuidString.lowercased()
        let item = SyncBeamItem(
            id: id, kind: .link, title: trimmed, mimeType: "text/uri-list",
            text: trimmed, byteSize: Int64(trimmed.utf8.count), createdAt: Date(), source: "mac"
        )
        let store = beamStore
        Task { await store.add(item) }
        publish(PeekEvent(id: "beam-\(id)", moduleID: "beam", title: "Beamed from Mac", message: trimmed, priority: .normal))
        let payload = SyncBeamPayload(
            id: id, kind: .link, title: trimmed, mimeType: "text/uri-list",
            text: trimmed, createdAt: item.createdAt
        )
        Task { _ = await SyncPeerManager.shared.sendBeam(payload) }
    }

    func beamNote(title: String, body: String) {
        let cleanTitle = title.trimmingCharacters(in: .whitespacesAndNewlines)
        let effectiveTitle = cleanTitle.isEmpty ? String(body.prefix(40)) : cleanTitle
        let id = UUID().uuidString.lowercased()
        let item = SyncBeamItem(
            id: id, kind: .note, title: effectiveTitle, mimeType: "text/plain",
            text: body, byteSize: Int64(body.utf8.count), createdAt: Date(), source: "mac"
        )
        let store = beamStore
        Task { await store.add(item) }
        publish(PeekEvent(id: "beam-\(id)", moduleID: "beam", title: "Beamed from Mac", message: effectiveTitle, priority: .normal))
        let payload = SyncBeamPayload(
            id: id, kind: .note, title: effectiveTitle, mimeType: "text/plain",
            text: body, createdAt: item.createdAt
        )
        Task { _ = await SyncPeerManager.shared.sendBeam(payload) }
    }

    private func markSeen(name: String?, at: Date, revision: Int) {
        guard revision == pairingRevision else { return }
        phoneWasForgotten = false
        lastSeen = at
        UserDefaults.standard.set(at, forKey: Self.lastSeenKey)
        if let name, name != connectedPhone {
            connectedPhone = name
            UserDefaults.standard.set(name, forKey: Self.phoneNameKey)
        }
    }

    private func ensureKey() -> Data? {
        if let existing = keyStore.loadKey(), existing.count == PairingPayload.keyLength { return existing }
        guard let fresh = SyncKeyStore.randomKey(), keyStore.saveKey(fresh) else { return nil }
        return fresh
    }
}
