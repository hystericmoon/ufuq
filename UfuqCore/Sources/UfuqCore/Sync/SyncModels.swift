import Foundation

/// Wire models for the Mac -> phone sync (see `docs/sync.md`). Dates travel as ISO 8601 UTC
/// with whole seconds, e.g. `2026-11-26T09:00:00Z`.
public enum SyncProtocol {
    public static let version = 1
    /// Associated data for every sealed box.
    public static let associatedData = Data("ufuq-sync-v1".utf8)
    public static let nonceLength = 12
    public static let tagLength = 16
    /// A client rejects a payload whose `generatedAt` is further than this from its own clock.
    public static let maxClockSkew: TimeInterval = 5 * 60
    public static let longPollTimeout: TimeInterval = 30
    public static let authHeader = "X-Ufuq-Auth"
    /// Optional short name of the phone (e.g. "Samsung SM-S928B"), shown on the Mac after pairing.
    public static let clientHeader = "X-Ufuq-Client"
    /// Longer client names are cut to this many characters.
    public static let maxClientNameLength = 64
    public static let bonjourType = "_ufuq._tcp"
    /// Plaintext prefix of the request token; followed by the client's Unix time in seconds.
    public static let authPrefix = "ufuq-sync-auth:"
}

/// One limit window reading for one account (`UsageWindowReading` plus its account).
public struct SyncReading: Codable, Equatable, Sendable {
    public var accountId: String
    public var accountName: String
    public var provider: UsageProvider
    /// `session5h`, `weekly` or `modelGroup`.
    public var kind: String
    /// The model group name when `kind` is `modelGroup`.
    public var group: String?
    /// 0...1 of the limit used.
    public var fraction: Double
    public var capturedAt: Date
    public var resetsAt: Date?
    public var isEstimated: Bool

    public init(
        accountId: String, accountName: String, provider: UsageProvider, kind: String,
        group: String? = nil, fraction: Double, capturedAt: Date, resetsAt: Date? = nil,
        isEstimated: Bool = false
    ) {
        self.accountId = accountId
        self.accountName = accountName
        self.provider = provider
        self.kind = kind
        self.group = group
        self.fraction = fraction
        self.capturedAt = capturedAt
        self.resetsAt = resetsAt
        self.isEstimated = isEstimated
    }

    public init(account: UsageAccount, reading: UsageWindowReading) {
        var kind: String
        var group: String?
        switch reading.kind {
        case .session5h: kind = "session5h"
        case .weekly: kind = "weekly"
        case .modelGroup(let name): kind = "modelGroup"; group = name
        }
        self.init(
            accountId: account.id, accountName: account.displayName, provider: account.provider,
            kind: kind, group: group, fraction: reading.snapshot.fraction,
            capturedAt: reading.snapshot.capturedAt, resetsAt: reading.snapshot.resetsAt,
            isEstimated: reading.isEstimated)
    }
}

public enum SyncAgentState: String, Codable, Sendable {
    case running, waiting, done
}

public struct SyncAgent: Codable, Equatable, Sendable, Identifiable {
    public var id: String
    public var title: String
    public var state: SyncAgentState
    public var updatedAt: Date
    public var projectName: String?
    public var detail: String?

    public init(
        id: String,
        title: String,
        state: SyncAgentState,
        updatedAt: Date,
        projectName: String? = nil,
        detail: String? = nil
    ) {
        self.id = id
        self.title = title
        self.state = state
        self.updatedAt = updatedAt
        self.projectName = projectName
        self.detail = detail
    }
}

/// Active Mac playback state synced to the phone.
public struct SyncNowPlaying: Codable, Equatable, Sendable {
    public var title: String
    public var artist: String?
    public var album: String?
    public var durationSeconds: Double?
    public var elapsedSeconds: Double?
    public var timestamp: Date?
    public var isPlaying: Bool
    public var playbackRate: Double
    public var appName: String?
    public var artworkBase64: String?
    public var artworkUrl: String?

    public init(
        title: String,
        artist: String? = nil,
        album: String? = nil,
        durationSeconds: Double? = nil,
        elapsedSeconds: Double? = nil,
        timestamp: Date? = nil,
        isPlaying: Bool,
        playbackRate: Double = 1.0,
        appName: String? = nil,
        artworkBase64: String? = nil,
        artworkUrl: String? = nil
    ) {
        self.title = title
        self.artist = artist
        self.album = album
        self.durationSeconds = durationSeconds
        self.elapsedSeconds = elapsedSeconds
        self.timestamp = timestamp
        self.isPlaying = isPlaying
        self.playbackRate = playbackRate
        self.appName = appName
        self.artworkBase64 = artworkBase64
        self.artworkUrl = artworkUrl
    }
}

/// Live Mac focus/pomodoro timer state synced to the phone.
public struct SyncTimerStatus: Codable, Equatable, Sendable {
    public var mode: String
    public var status: String
    public var totalSeconds: Double
    public var remainingSeconds: Double
    public var targetDate: Date?
    public var cycleCount: Int

    public init(
        mode: String,
        status: String,
        totalSeconds: Double,
        remainingSeconds: Double,
        targetDate: Date? = nil,
        cycleCount: Int = 0
    ) {
        self.mode = mode
        self.status = status
        self.totalSeconds = totalSeconds
        self.remainingSeconds = remainingSeconds
        self.targetDate = targetDate
        self.cycleCount = cycleCount
    }
}

/// Live Mac audio, Focus/DND, timer, shortcuts, and media status included in `/v1/snapshot` and `/v1/command` acks.
public struct SyncMacStatus: Codable, Equatable, Sendable {
    public var volume: Double?
    public var isMuted: Bool?
    public var isDndActive: Bool?
    public var hasDndShortcut: Bool
    public var nowPlaying: SyncNowPlaying?
    public var timer: SyncTimerStatus?
    public var shortcuts: [String]?

    public init(
        volume: Double? = nil,
        isMuted: Bool? = nil,
        isDndActive: Bool? = nil,
        hasDndShortcut: Bool = false,
        nowPlaying: SyncNowPlaying? = nil,
        timer: SyncTimerStatus? = nil,
        shortcuts: [String]? = nil
    ) {
        self.volume = volume
        self.isMuted = isMuted
        self.isDndActive = isDndActive
        self.hasDndShortcut = hasDndShortcut
        self.nowPlaying = nowPlaying
        self.timer = timer
        self.shortcuts = shortcuts
    }
}

public enum SyncCommandKind: String, Codable, Equatable, Sendable {
    case setVolume
    case toggleMute
    case toggleDnd
    case mediaPlayPause
    case mediaNext
    case mediaPrevious
    case mediaSeek
    case timerToggle
    case timerReset
    case lockScreen
    case sleepDisplay
    case runShortcut
}

/// `POST /v1/command`.
public struct SyncCommand: Codable, Equatable, Sendable {
    public var kind: SyncCommandKind
    public var value: Double?
    public var text: String?
    public var createdAt: Date

    public init(
        kind: SyncCommandKind,
        value: Double? = nil,
        text: String? = nil,
        createdAt: Date = Date()
    ) {
        self.kind = kind
        self.value = value
        self.text = text
        self.createdAt = createdAt
    }
}

/// `POST /v1/command` response.
public struct SyncCommandAck: Codable, Equatable, Sendable {
    public var version: Int
    public var generatedAt: Date
    public var ok: Bool
    public var message: String?
    public var mac: SyncMacStatus?

    public init(
        version: Int = SyncProtocol.version,
        generatedAt: Date,
        ok: Bool,
        message: String? = nil,
        mac: SyncMacStatus? = nil
    ) {
        self.version = version
        self.generatedAt = generatedAt
        self.ok = ok
        self.message = message
        self.mac = mac
    }
}

/// `GET /v1/snapshot`.
public struct SyncSnapshot: Codable, Equatable, Sendable {
    public var version: Int
    public var generatedAt: Date
    public var readings: [SyncReading]
    public var agents: [SyncAgent]
    public var mac: SyncMacStatus?

    public init(
        version: Int = SyncProtocol.version,
        generatedAt: Date,
        readings: [SyncReading],
        agents: [SyncAgent],
        mac: SyncMacStatus? = nil
    ) {
        self.version = version
        self.generatedAt = generatedAt
        self.readings = readings
        self.agents = agents
        self.mac = mac
    }
}

public enum SyncEventPriority: String, Codable, Sendable {
    case normal, critical
}

/// A peek event for the phone (`PeekEvent` plus a sequence number).
public struct SyncEvent: Codable, Equatable, Sendable {
    public var seq: Int
    public var id: String
    public var moduleId: String
    public var title: String
    public var message: String
    public var priority: SyncEventPriority
    public var createdAt: Date

    public init(seq: Int, id: String, moduleId: String, title: String, message: String,
                priority: SyncEventPriority, createdAt: Date) {
        self.seq = seq
        self.id = id
        self.moduleId = moduleId
        self.title = title
        self.message = message
        self.priority = priority
        self.createdAt = createdAt
    }
}

/// `GET /v1/events?since=<seq>`.
public struct SyncEventBatch: Codable, Equatable, Sendable {
    public var version: Int
    public var generatedAt: Date
    /// The cursor: the last event in `events`, or the request's `since` when empty. Pass it as `since` next time.
    public var latestSeq: Int
    public var events: [SyncEvent]

    public init(version: Int = SyncProtocol.version, generatedAt: Date, latestSeq: Int, events: [SyncEvent]) {
        self.version = version
        self.generatedAt = generatedAt
        self.latestSeq = latestSeq
        self.events = events
    }
}

/// Seals and opens payloads. The CryptoKit implementation lives in the Mac app (CryptoKit is
/// not on Linux). Layout: `nonce (12) || ciphertext || tag (16)`, associated data
/// `SyncProtocol.associatedData`.
public protocol SyncSealer: Sendable {
    func seal(_ plaintext: Data) throws -> Data
    func open(_ sealed: Data) throws -> Data
}

// MARK: - Beam (Mac <-> Android)

public enum SyncBeamKind: String, Codable, Equatable, Sendable {
    case file, link, clipboard, note
}

public struct SyncBeamItem: Codable, Equatable, Sendable, Identifiable {
    public var id: String
    public var kind: SyncBeamKind
    public var title: String
    public var mimeType: String?
    public var text: String?
    public var byteSize: Int64
    public var createdAt: Date
    public var source: String

    public init(
        id: String,
        kind: SyncBeamKind,
        title: String,
        mimeType: String? = nil,
        text: String? = nil,
        byteSize: Int64 = 0,
        createdAt: Date,
        source: String = "mac"
    ) {
        self.id = id
        self.kind = kind
        self.title = title
        self.mimeType = mimeType
        self.text = text
        self.byteSize = byteSize
        self.createdAt = createdAt
        self.source = source
    }
}

/// `GET /v1/beam`.
public struct SyncBeamList: Codable, Equatable, Sendable {
    public var version: Int
    public var generatedAt: Date
    public var items: [SyncBeamItem]

    public init(version: Int = SyncProtocol.version, generatedAt: Date, items: [SyncBeamItem]) {
        self.version = version
        self.generatedAt = generatedAt
        self.items = items
    }
}

/// `POST /v1/beam`.
public struct SyncBeamPayload: Codable, Equatable, Sendable {
    public var id: String
    public var kind: SyncBeamKind
    public var title: String
    public var mimeType: String?
    public var text: String?
    public var fileBase64: String?
    public var createdAt: Date

    public init(
        id: String,
        kind: SyncBeamKind,
        title: String,
        mimeType: String? = nil,
        text: String? = nil,
        fileBase64: String? = nil,
        createdAt: Date
    ) {
        self.id = id
        self.kind = kind
        self.title = title
        self.mimeType = mimeType
        self.text = text
        self.fileBase64 = fileBase64
        self.createdAt = createdAt
    }
}

/// `POST /v1/beam` response.
public struct SyncBeamAck: Codable, Equatable, Sendable {
    public var version: Int
    public var generatedAt: Date
    public var id: String

    public init(version: Int = SyncProtocol.version, generatedAt: Date, id: String) {
        self.version = version
        self.generatedAt = generatedAt
        self.id = id
    }
}

// MARK: - Peer Linking (Mac <-> Windows)

/// `POST /v1/peer`: shares this computer's pairing payload back over an already-authenticated link.
public struct SyncPeerRequest: Codable, Equatable, Sendable {
    public var createdAt: Date
    public var payload: PairingPayload

    public init(createdAt: Date = Date(), payload: PairingPayload) {
        self.createdAt = createdAt
        self.payload = payload
    }
}

/// `POST /v1/peer` response.
public struct SyncPeerAck: Codable, Equatable, Sendable {
    public var accepted: Bool
    public var deviceId: String
    public var generatedAt: Date
    public var name: String?
    public var version: Int

    public init(
        accepted: Bool,
        deviceId: String,
        generatedAt: Date,
        name: String? = nil,
        version: Int = SyncProtocol.version
    ) {
        self.accepted = accepted
        self.deviceId = deviceId
        self.generatedAt = generatedAt
        self.name = name
        self.version = version
    }
}
