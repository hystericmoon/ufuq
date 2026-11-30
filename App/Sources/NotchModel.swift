import SwiftUI
import UfuqCore

/// The tiles of the open panel, in reading and Tab order.
enum BentoTileID: String, CaseIterable, Identifiable {
    case prayer, ai, agents, actions, meetings, timer, transcribe, system, battery, nowPlaying, clipboard

    var id: String { rawValue }

    var widgetID: BentoWidgetID {
        switch self {
        case .prayer: return .prayer
        case .ai: return .ai
        case .agents: return .agents
        case .actions: return .actions
        case .meetings: return .meetings
        case .timer: return .timer
        case .transcribe: return .transcribe
        case .system: return .system
        case .battery: return .battery
        case .nowPlaying: return .nowPlaying
        case .clipboard: return .clipboard
        }
    }

    init?(_ widgetID: BentoWidgetID) {
        self.init(rawValue: widgetID.rawValue)
    }
}

/// One AI usage line: an account or a provider with its worst window.
struct AIUsageRow: Equatable, Identifiable {
    var id: String
    var provider: UsageProvider
    var name: String
    var fraction: Double
    /// e.g. "Week 41% · resets in 2 h 10 min".
    var detail: String
    /// Optional second line (e.g. "7d 18.4M · ~$14.20" or secondary Codex window).
    var secondaryDetail: String? = nil
    var isBetaSource = false
    /// Non-nil for a Claude token-count row: tokens in the current 5-hour block, no percent.
    var tokens: Int? = nil
    /// The source could not be read; the row shows a dash.
    var isUnavailable = false
    /// Spoken value for VoiceOver; empty falls back to `detail`.
    var accessibilityValue = ""
}

/// What the open panel shows. A small tile appears only while its module has something live.
struct BentoContent: Equatable {
    var snapshot: PrayerSnapshot?
    var now = Date()
    var ai: [AIUsageRow] = []
    var battery: BatteryStatus?
    var agents: [AgentSession] = []
    var actions: [GitHubBuild] = []
    var nowPlaying: NowPlaying?
    /// When the current track was first seen paused; nil while playing.
    var nowPlayingPausedSince: Date?
    var meeting: MeetingEvent?
    var mediaDevices = MediaDeviceSnapshot()
    var isDNDActive = false
    var timer: TimerSnapshot?
    var systemStats: SystemStatsSnapshot?
    var stayAwakeActive = false
    var transcribeActive = false
    var transcript = ""
    var clipboard: [ClipboardItem] = []
    var widgetPreferences = BentoWidgetPreferences.default

    /// Playing, or paused for less than a minute (the same window as the right wing).
    var showsNowPlaying: Bool {
        guard let nowPlaying else { return false }
        if nowPlaying.isPlaying { return true }
        guard let since = nowPlayingPausedSince else { return true }
        return now.timeIntervalSince(since) <= NowPlayingModule.pausedWingWindow
    }

    var showsMeetings: Bool {
        meeting != nil || mediaDevices.isMicInUse || mediaDevices.isCameraInUse
    }

    var showsTranscribe: Bool {
        transcribeActive || !transcript.isEmpty
    }

    var showsPrayerTile: Bool {
        widgetPreferences.isVisible(.prayer)
    }

    var showsAITile: Bool {
        widgetPreferences.isVisible(.ai)
    }

    var isCompactAI: Bool {
        showsAITile && widgetPreferences.compactAI
    }

    var availableSmallWidgets: Set<BentoWidgetID> {
        var available = Set<BentoWidgetID>()
        if !agents.isEmpty { available.insert(.agents) }
        if !actions.isEmpty { available.insert(.actions) }
        if showsMeetings { available.insert(.meetings) }
        if timer != nil { available.insert(.timer) }
        if showsTranscribe { available.insert(.transcribe) }
        if systemStats != nil { available.insert(.system) }
        if battery != nil { available.insert(.battery) }
        if showsNowPlaying { available.insert(.nowPlaying) }
        if !clipboard.isEmpty { available.insert(.clipboard) }
        return available
    }

    var smallTiles: [BentoTileID] {
        widgetPreferences.visibleSmallWidgets(from: availableSmallWidgets).compactMap { BentoTileID($0) }
    }

    var availableAllWidgets: Set<BentoWidgetID> {
        var set = availableSmallWidgets
        set.insert(.prayer)
        set.insert(.ai)
        return set
    }

    var gridPlan: BentoGridPlan {
        let items = widgetPreferences
            .visibleWidgets(from: availableAllWidgets)
            .map { ($0, widgetPreferences.span(for: $0)) }
        return BentoGridPlanner.pack(items)
    }

    var tileOrder: [BentoTileID] {
        gridPlan.placements.compactMap { BentoTileID($0.widget) }
    }
}

/// Where the pointer is relative to the body. `x` is points from the body's centre.
struct JellyPointer: Equatable {
    var hovering = false
    var x: CGFloat = 0
    var pressed = false
}

/// What the SwiftUI views observe. The controller writes it; views never write state directly.
@MainActor
final class NotchModel: ObservableObject {
    @Published var state: NotchState = .collapsed
    @Published var layout = WingLayout()
    @Published var snapshot: PrayerSnapshot?
    @Published var now = Date()
    @Published var ai: [AIUsageRow] = []
    @Published var battery: BatteryStatus?
    @Published var agents: [AgentSession] = []
    @Published var actions: [GitHubBuild] = []
    @Published var nowPlaying: NowPlaying?
    @Published var nowPlayingPausedSince: Date?
    @Published var meeting: MeetingEvent?
    @Published var mediaDevices = MediaDeviceSnapshot()
    @Published var isDNDActive = false
    @Published var timer: TimerSnapshot?
    @Published var systemStats: SystemStatsSnapshot?
    @Published var stayAwakeActive = false
    @Published var transcribeActive = false
    @Published var transcript = ""
    @Published var clipboard: [ClipboardItem] = []
    /// The tile that gets focus when the panel opens (the last one used).
    @Published var focusedTile: BentoTileID = .prayer
    /// Height of the black strip on top of the open panel.
    @Published var stripHeight: CGFloat = 32
    /// Size of the black shape for the current state.
    @Published var shapeSize = NotchGeometry.collapsedSize
    /// Maximum body width available on the current display for horizontal Bento scrolling.
    @Published var maxExpandedBodyWidth: CGFloat? = nil
    /// Height of the camera housing the content must stay below; 0 on screens without a notch.
    @Published var topInset: CGFloat = 0
    /// Space between the wings: the camera housing, or a small gap on the floating pill.
    @Published var centerGap: CGFloat = 16
    /// Bumped each time the panel opens, so the expanded view moves keyboard and VoiceOver focus in.
    @Published var focusToken = 0

    // MARK: Phase 7 contract (set in the main session; each field has one writer)

    /// Pointer over the body. Writer: motion layer (NotchController hover tracking).
    @Published var pointer = JellyPointer()
    /// Horizontal swipe shear on the collapsed body, degrees. Writer: NotchController scroll tracking.
    @Published var swipeSkew: CGFloat = 0
    /// A file drag near the top edge, nil otherwise. Writer: File Tray. Reader: motion (the neck).
    @Published var fileDrag: FileDragState?
    /// Bumped once per accepted drop. Writer: File Tray. Reader: motion (the swallow bulge).
    @Published var swallowToken = 0
    /// Tray contents, in order. Writer: File Tray.
    @Published var tray: [TrayItem] = []
    /// Custom widget order & hidden set from `AppSettings.widgetPreferences`.
    @Published var widgetPreferences: BentoWidgetPreferences = AppSettings.widgetPreferences {
        didSet {
            if oldValue != widgetPreferences {
                onWidgetPreferencesChanged(widgetPreferences)
            }
        }
    }
    /// True while the user is editing widget layout inside the expanded notch.
    @Published var isCustomizingWidgets = false {
        didSet {
            if oldValue != isCustomizingWidgets {
                onCustomizingChanged(isCustomizingWidgets)
            }
        }
    }

    var content: BentoContent {
        BentoContent(snapshot: snapshot, now: now, ai: ai, battery: battery, agents: agents, actions: actions,
            nowPlaying: nowPlaying, nowPlayingPausedSince: nowPlayingPausedSince,
            meeting: meeting, mediaDevices: mediaDevices, isDNDActive: isDNDActive,
            timer: timer, systemStats: systemStats, stayAwakeActive: stayAwakeActive,
            transcribeActive: transcribeActive, transcript: transcript,
            clipboard: clipboard, widgetPreferences: widgetPreferences)
    }

    var onEscape: () -> Void = {}
    var onTapCollapsed: () -> Void = {}
    var onPeekAction: (URL) -> Void = { _ in }
    var onWidgetPreferencesChanged: (BentoWidgetPreferences) -> Void = { _ in }
    var onCustomizingChanged: (Bool) -> Void = { _ in }
}
