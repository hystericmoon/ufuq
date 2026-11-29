import Foundation

/// Platform-independent identifier for Bento tiles in the expanded notch panel.
public enum BentoWidgetID: String, CaseIterable, Codable, Identifiable, Hashable, Sendable {
    case prayer
    case ai
    case agents
    case actions
    case meetings
    case timer
    case transcribe
    case system
    case battery
    case nowPlaying
    case clipboard

    public var id: String { rawValue }

    public var isPrimary: Bool {
        self == .prayer || self == .ai
    }

    public var displayName: String {
        switch self {
        case .prayer: return "Prayer Times"
        case .ai: return "AI Usage"
        case .agents: return "Agents"
        case .actions: return "GitHub Actions"
        case .meetings: return "Meetings"
        case .timer: return "Timer"
        case .transcribe: return "Transcribe"
        case .system: return "System Stats"
        case .battery: return "Battery"
        case .nowPlaying: return "Now Playing"
        case .clipboard: return "Clipboard"
        }
    }

    public var symbolName: String {
        switch self {
        case .prayer: return "moon.stars"
        case .ai: return "sparkles"
        case .agents: return "terminal"
        case .actions: return "hammer"
        case .meetings: return "video"
        case .timer: return "timer"
        case .transcribe: return "waveform"
        case .system: return "cpu"
        case .battery: return "battery.75"
        case .nowPlaying: return "music.note"
        case .clipboard: return "doc.on.clipboard"
        }
    }

    public static let defaultSmallOrder: [BentoWidgetID] = [
        .agents, .actions, .meetings, .timer, .transcribe, .system, .battery, .nowPlaying, .clipboard,
    ]
}

/// Persisted order and visibility preferences for expanded-panel Bento widgets.
public struct BentoWidgetPreferences: Codable, Equatable, Sendable {
    public var smallOrder: [BentoWidgetID]
    public var hidden: Set<BentoWidgetID>

    public init(
        smallOrder: [BentoWidgetID] = BentoWidgetID.defaultSmallOrder,
        hidden: Set<BentoWidgetID> = []
    ) {
        self.smallOrder = smallOrder
        self.hidden = hidden
    }

    public static let `default` = BentoWidgetPreferences()

    /// Deduplicates `smallOrder`, strips primary IDs, and appends any missing small widget IDs.
    public func normalized() -> BentoWidgetPreferences {
        var seen = Set<BentoWidgetID>()
        var result: [BentoWidgetID] = []
        for id in smallOrder where !id.isPrimary && seen.insert(id).inserted {
            result.append(id)
        }
        for id in BentoWidgetID.defaultSmallOrder where seen.insert(id).inserted {
            result.append(id)
        }
        return BentoWidgetPreferences(smallOrder: result, hidden: hidden)
    }

    public func isVisible(_ id: BentoWidgetID) -> Bool {
        !hidden.contains(id)
    }

    public func visibleSmallWidgets(from available: Set<BentoWidgetID>) -> [BentoWidgetID] {
        normalized().smallOrder.filter { available.contains($0) && !hidden.contains($0) }
    }

    public mutating func toggle(_ id: BentoWidgetID) {
        if hidden.contains(id) {
            hidden.remove(id)
        } else {
            hidden.insert(id)
        }
    }

    public mutating func moveSmall(_ id: BentoWidgetID, by delta: Int) {
        guard !id.isPrimary, delta != 0 else { return }
        var order = normalized().smallOrder
        guard let index = order.firstIndex(of: id) else { return }
        let target = min(order.count - 1, max(0, index + delta))
        guard target != index else { return }
        order.remove(at: index)
        order.insert(id, at: target)
        smallOrder = order
    }

    public func encodeJSON() -> Data? {
        try? JSONEncoder().encode(normalized())
    }

    public static func decodeJSON(_ data: Data) -> BentoWidgetPreferences? {
        try? JSONDecoder().decode(BentoWidgetPreferences.self, from: data).normalized()
    }
}
