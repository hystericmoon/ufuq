import Foundation

/// What the Mac has to share right now.
public struct SyncSnapshotContent: Sendable {
    public var readings: [SyncReading]
    public var agents: [SyncAgent]
    public var mac: SyncMacStatus?

    public init(readings: [SyncReading] = [], agents: [SyncAgent] = [], mac: SyncMacStatus? = nil) {
        self.readings = readings
        self.agents = agents
        self.mac = mac
    }
}

public struct SyncCommandResult: Sendable {
    public var ok: Bool
    public var message: String?
    public var mac: SyncMacStatus?

    public init(ok: Bool, message: String? = nil, mac: SyncMacStatus? = nil) {
        self.ok = ok
        self.message = message
        self.mac = mac
    }
}

public enum SyncAuth {
    /// The `X-Ufuq-Auth` value a client sends: its clock, sealed with the shared key.
    public static func token(sealer: SyncSealer, now: Date) throws -> String {
        let plain = Data("\(SyncProtocol.authPrefix)\(Int(now.timeIntervalSince1970))".utf8)
        return SyncCoding.base64URLEncode(try sealer.seal(plain))
    }

    /// True when the token opens with our key and its time is within `maxClockSkew` of `now`.
    public static func verify(_ token: String?, sealer: SyncSealer, now: Date) -> Bool {
        issuedAt(token, sealer: sealer, now: now) != nil
    }

    /// The client time sealed in a valid token, or nil when it fails to open or is outside the skew window.
    public static func issuedAt(_ token: String?, sealer: SyncSealer, now: Date) -> Date? {
        guard let token, let sealed = SyncCoding.base64URLDecode(token),
              let plain = try? sealer.open(sealed),
              let text = String(data: plain, encoding: .utf8), text.hasPrefix(SyncProtocol.authPrefix),
              let seconds = TimeInterval(text.dropFirst(SyncProtocol.authPrefix.count)),
              abs(now.timeIntervalSince1970 - seconds) <= SyncProtocol.maxClockSkew else { return nil }
        return Date(timeIntervalSince1970: seconds)
    }
}

/// Maps a parsed request to a response. Transport-free, so it is tested on Linux.
/// Order: unpaired or replayed requests get an empty 401 before anything else is revealed.
public struct SyncRouter: Sendable {
    public typealias ContentProvider = @Sendable () async -> SyncSnapshotContent
    /// Called for each request that passes auth and the replay guard: the client's name (or nil
    /// when it sent none) and the time. Runs on the router's caller; hop to the main actor yourself.
    public typealias AuthenticatedHandler = @Sendable (String?, Date) -> Void

    public typealias BeamReceivedHandler = @Sendable (SyncBeamPayload) async -> Void
    public typealias CommandHandler = @Sendable (SyncCommand) async -> SyncCommandResult
    public typealias PeerReceivedHandler = @Sendable (PairingPayload) async -> SyncPeerAck

    private let sealer: SyncSealer
    private let log: SyncEventLog
    private let content: ContentProvider
    private let now: @Sendable () -> Date
    private let longPollTimeout: TimeInterval
    private let onAuthenticated: AuthenticatedHandler?
    private let beamStore: SyncBeamStore?
    private let onBeamReceived: BeamReceivedHandler?
    private let onCommand: CommandHandler?
    private let onPeerReceived: PeerReceivedHandler?
    private let replayGuard = SyncReplayGuard()

    public init(sealer: SyncSealer, log: SyncEventLog, content: @escaping ContentProvider,
                now: @escaping @Sendable () -> Date = { Date() },
                longPollTimeout: TimeInterval = SyncProtocol.longPollTimeout,
                onAuthenticated: AuthenticatedHandler? = nil,
                beamStore: SyncBeamStore? = nil,
                onBeamReceived: BeamReceivedHandler? = nil,
                onCommand: CommandHandler? = nil,
                onPeerReceived: PeerReceivedHandler? = nil) {
        self.sealer = sealer
        self.log = log
        self.content = content
        self.now = now
        self.longPollTimeout = longPollTimeout
        self.onAuthenticated = onAuthenticated
        self.beamStore = beamStore
        self.onBeamReceived = onBeamReceived
        self.onCommand = onCommand
        self.onPeerReceived = onPeerReceived
    }

    /// The `X-Ufuq-Client` value trimmed, without control characters and cut to
    /// `maxClientNameLength`; nil when absent or empty.
    public static func clientName(from headers: [String: String]) -> String? {
        guard let raw = headers[SyncProtocol.clientHeader.lowercased()] else { return nil }
        let cleaned = String(raw.unicodeScalars.filter { !CharacterSet.controlCharacters.contains($0) })
            .trimmingCharacters(in: .whitespaces)
        guard !cleaned.isEmpty else { return nil }
        return String(cleaned.prefix(SyncProtocol.maxClientNameLength))
    }

    public func handle(_ request: HTTPRequest) async -> HTTPResponse {
        let token = request.headers[SyncProtocol.authHeader.lowercased()]
        let at = now()
        // A token is usable once: a replay on the same network gets the same empty 401 as a stranger.
        // Keyed on the canonical encoding, so a re-padded copy of the same bytes is still a replay.
        guard let token, let issued = SyncAuth.issuedAt(token, sealer: sealer, now: at),
              let sealed = SyncCoding.base64URLDecode(token),
              await replayGuard.admit(SyncCoding.base64URLEncode(sealed), expires: issued.addingTimeInterval(SyncProtocol.maxClockSkew), now: at) else {
            return HTTPResponse(status: 401)
        }
        onAuthenticated?(Self.clientName(from: request.headers), at)
        do {
            switch request.path {
            case "/v1/snapshot":
                guard request.method == "GET" else { return HTTPResponse(status: 405) }
                let c = await content()
                return try ok(SyncSnapshot(generatedAt: now(), readings: c.readings, agents: c.agents, mac: c.mac))
            case "/v1/events":
                guard request.method == "GET" else { return HTTPResponse(status: 405) }
                var since = Int(request.query["since"] ?? "0") ?? 0
                // A cursor ahead of the log means the Mac app restarted; start over.
                let latest = await log.latestSeq
                if since > latest || since < 0 { since = 0 }
                let events = await log.wait(since: since, timeout: longPollTimeout)
                // The cursor is the last event handed out (or `since`), so none is skipped.
                let batch = SyncEventBatch(generatedAt: now(), latestSeq: events.last?.seq ?? since, events: events)
                return try ok(batch)
            case "/v1/beam":
                if request.method == "GET" {
                    let items = await beamStore?.list() ?? []
                    return try ok(SyncBeamList(generatedAt: now(), items: items))
                } else if request.method == "POST" {
                    guard let plain = try? sealer.open(request.body),
                          let payload = try? SyncCoding.decode(SyncBeamPayload.self, from: plain) else {
                        return HTTPResponse(status: 400)
                    }
                    guard abs(at.timeIntervalSince(payload.createdAt)) <= SyncProtocol.maxClockSkew else {
                        return HTTPResponse(status: 400)
                    }
                    await onBeamReceived?(payload)
                    return try ok(SyncBeamAck(generatedAt: now(), id: payload.id))
                } else {
                    return HTTPResponse(status: 405)
                }
            case "/v1/beam/file":
                guard request.method == "GET" else { return HTTPResponse(status: 405) }
                guard let id = request.query["id"], !id.isEmpty,
                      let data = await beamStore?.fileData(for: id) else {
                    return HTTPResponse(status: 404)
                }
                return HTTPResponse(status: 200, body: try sealer.seal(data))
            case "/v1/command":
                guard request.method == "POST" else { return HTTPResponse(status: 405) }
                guard let plain = try? sealer.open(request.body),
                      let command = try? SyncCoding.decode(SyncCommand.self, from: plain) else {
                    return HTTPResponse(status: 400)
                }
                guard abs(at.timeIntervalSince(command.createdAt)) <= SyncProtocol.maxClockSkew else {
                    return HTTPResponse(status: 400)
                }
                let result = await onCommand?(command) ?? SyncCommandResult(ok: false, message: "Remote command handler unavailable")
                return try ok(SyncCommandAck(generatedAt: now(), ok: result.ok, message: result.message, mac: result.mac))
            case "/v1/peer":
                guard request.method == "POST" else { return HTTPResponse(status: 405) }
                guard let plain = try? sealer.open(request.body),
                      let peerReq = try? SyncCoding.decode(SyncPeerRequest.self, from: plain),
                      let validPayload = try? peerReq.payload.validated() else {
                    return HTTPResponse(status: 400)
                }
                guard abs(at.timeIntervalSince(peerReq.createdAt)) <= SyncProtocol.maxClockSkew else {
                    return HTTPResponse(status: 400)
                }
                let ack = await onPeerReceived?(validPayload)
                    ?? SyncPeerAck(accepted: false, deviceId: "", generatedAt: now())
                return try ok(ack)
            default:
                return HTTPResponse(status: 404)
            }
        } catch {
            return HTTPResponse(status: 500)
        }
    }

    private func ok<T: Encodable>(_ value: T) throws -> HTTPResponse {
        HTTPResponse(status: 200, body: try sealer.seal(try SyncCoding.encode(value)))
    }
}
