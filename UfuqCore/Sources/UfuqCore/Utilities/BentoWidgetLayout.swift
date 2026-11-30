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

    public static let defaultOrder: [BentoWidgetID] = [
        .prayer, .ai,
    ] + defaultSmallOrder

    public var defaultSpan: BentoWidgetSpan {
        switch self {
        case .prayer, .ai:
            return BentoWidgetSpan(cols: 2, rows: 2)
        default:
            return BentoWidgetSpan(cols: 1, rows: 1)
        }
    }
}

/// Grid span for a Bento widget: 1...4 columns wide and 1...2 rows tall (maximum height 2).
public struct BentoWidgetSpan: Codable, Equatable, Hashable, Sendable {
    public var cols: Int
    public var rows: Int

    public init(cols: Int, rows: Int) {
        self.cols = min(4, max(1, cols))
        self.rows = min(2, max(1, rows))
    }

    public var label: String { "\(cols)×\(rows)" }

    public static let allChoices: [BentoWidgetSpan] = [
        BentoWidgetSpan(cols: 1, rows: 1),
        BentoWidgetSpan(cols: 2, rows: 1),
        BentoWidgetSpan(cols: 3, rows: 1),
        BentoWidgetSpan(cols: 4, rows: 1),
        BentoWidgetSpan(cols: 1, rows: 2),
        BentoWidgetSpan(cols: 2, rows: 2),
        BentoWidgetSpan(cols: 3, rows: 2),
        BentoWidgetSpan(cols: 4, rows: 2),
    ]
}

public struct BentoGridPlacement: Equatable, Sendable {
    public var widget: BentoWidgetID
    public var col: Int
    public var row: Int
    public var cols: Int
    public var rows: Int

    public init(widget: BentoWidgetID, col: Int, row: Int, cols: Int, rows: Int) {
        self.widget = widget
        self.col = col
        self.row = row
        self.cols = cols
        self.rows = rows
    }
}

public struct BentoGridPlan: Equatable, Sendable {
    public var placements: [BentoGridPlacement]
    public var totalColumns: Int

    public init(placements: [BentoGridPlacement], totalColumns: Int) {
        self.placements = placements
        self.totalColumns = totalColumns
    }
}

/// Packs ordered widgets with arbitrary spans (1...4 cols × 1...2 rows) into a 2-row Bento grid.
public enum BentoGridPlanner {
    public static let maxRows = 2

    public static func pack(_ items: [(BentoWidgetID, BentoWidgetSpan)]) -> BentoGridPlan {
        guard !items.isEmpty else { return BentoGridPlan(placements: [], totalColumns: 0) }
        var row0: [Bool] = []
        var row1: [Bool] = []

        func isFree(col: Int, row: Int, cols: Int, rows: Int) -> Bool {
            guard row >= 0, row + rows <= maxRows else { return false }
            for r in row..<(row + rows) {
                let gridRow = r == 0 ? row0 : row1
                for c in col..<(col + cols) {
                    if c < gridRow.count && gridRow[c] { return false }
                }
            }
            return true
        }

        func occupy(col: Int, row: Int, cols: Int, rows: Int) {
            let needed = col + cols
            if row0.count < needed { row0.append(contentsOf: repeatElement(false, count: needed - row0.count)) }
            if row1.count < needed { row1.append(contentsOf: repeatElement(false, count: needed - row1.count)) }
            for r in row..<(row + rows) {
                for c in col..<(col + cols) {
                    if r == 0 { row0[c] = true } else { row1[c] = true }
                }
            }
        }

        var placements: [BentoGridPlacement] = []
        for (widget, rawSpan) in items {
            let span = BentoWidgetSpan(cols: rawSpan.cols, rows: rawSpan.rows)
            var placed = false
            var col = 0
            while !placed {
                for row in 0...(maxRows - span.rows) {
                    if isFree(col: col, row: row, cols: span.cols, rows: span.rows) {
                        occupy(col: col, row: row, cols: span.cols, rows: span.rows)
                        placements.append(BentoGridPlacement(
                            widget: widget, col: col, row: row, cols: span.cols, rows: span.rows
                        ))
                        placed = true
                        break
                    }
                }
                col += 1
            }
        }
        let totalCols = placements.map { $0.col + $0.cols }.max() ?? 0
        return BentoGridPlan(placements: placements, totalColumns: totalCols)
    }
}

/// Persisted order, visibility, and size preferences for expanded-panel Bento widgets.
public struct BentoWidgetPreferences: Codable, Equatable, Sendable {
    public var smallOrder: [BentoWidgetID]
    public var order: [BentoWidgetID]
    public var hidden: Set<BentoWidgetID>
    public var compactAI: Bool
    public var spans: [BentoWidgetID: BentoWidgetSpan]

    public init(
        smallOrder: [BentoWidgetID] = BentoWidgetID.defaultSmallOrder,
        order: [BentoWidgetID]? = nil,
        hidden: Set<BentoWidgetID> = [],
        compactAI: Bool = false,
        spans: [BentoWidgetID: BentoWidgetSpan] = [:]
    ) {
        self.smallOrder = smallOrder
        self.order = order ?? ([.prayer, .ai] + smallOrder.filter { !$0.isPrimary })
        self.hidden = hidden
        self.compactAI = compactAI
        self.spans = spans
    }

    private enum CodingKeys: String, CodingKey {
        case smallOrder
        case order
        case hidden
        case compactAI
        case spans
    }

    public init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        let decodedSmall = try container.decodeIfPresent([BentoWidgetID].self, forKey: .smallOrder) ?? BentoWidgetID.defaultSmallOrder
        self.smallOrder = decodedSmall
        self.order = try container.decodeIfPresent([BentoWidgetID].self, forKey: .order)
            ?? ([.prayer, .ai] + decodedSmall.filter { !$0.isPrimary })
        self.hidden = try container.decodeIfPresent(Set<BentoWidgetID>.self, forKey: .hidden) ?? []
        self.compactAI = try container.decodeIfPresent(Bool.self, forKey: .compactAI) ?? false
        if let rawSpans = try container.decodeIfPresent([String: BentoWidgetSpan].self, forKey: .spans) {
            var parsed: [BentoWidgetID: BentoWidgetSpan] = [:]
            for (k, v) in rawSpans {
                if let id = BentoWidgetID(rawValue: k) {
                    parsed[id] = BentoWidgetSpan(cols: v.cols, rows: v.rows)
                }
            }
            self.spans = parsed
        } else {
            self.spans = [:]
        }
    }

    public func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(smallOrder, forKey: .smallOrder)
        try container.encode(order, forKey: .order)
        try container.encode(hidden, forKey: .hidden)
        try container.encode(compactAI, forKey: .compactAI)
        let rawSpans = Dictionary(uniqueKeysWithValues: spans.map { ($0.key.rawValue, $0.value) })
        try container.encode(rawSpans, forKey: .spans)
    }

    public static let `default` = BentoWidgetPreferences()

    /// Deduplicates `smallOrder` and `order`, and normalizes spans.
    public func normalized() -> BentoWidgetPreferences {
        var seenSmall = Set<BentoWidgetID>()
        var normSmall: [BentoWidgetID] = []
        for id in smallOrder where !id.isPrimary && seenSmall.insert(id).inserted {
            normSmall.append(id)
        }
        for id in BentoWidgetID.defaultSmallOrder where seenSmall.insert(id).inserted {
            normSmall.append(id)
        }

        var seenOrder = Set<BentoWidgetID>()
        var normOrder: [BentoWidgetID] = []
        for id in order where seenOrder.insert(id).inserted {
            normOrder.append(id)
        }
        for id in BentoWidgetID.defaultOrder where seenOrder.insert(id).inserted {
            normOrder.append(id)
        }

        var normSpans: [BentoWidgetID: BentoWidgetSpan] = [:]
        for (id, span) in spans {
            let clamped = BentoWidgetSpan(cols: span.cols, rows: span.rows)
            if clamped != id.defaultSpan {
                normSpans[id] = clamped
            }
        }
        return BentoWidgetPreferences(
            smallOrder: normSmall,
            order: normOrder,
            hidden: hidden,
            compactAI: compactAI,
            spans: normSpans
        )
    }

    public func span(for id: BentoWidgetID) -> BentoWidgetSpan {
        if let custom = spans[id] { return BentoWidgetSpan(cols: custom.cols, rows: custom.rows) }
        if id == .ai && compactAI { return BentoWidgetSpan(cols: 2, rows: 1) }
        return id.defaultSpan
    }

    public mutating func setSpan(_ id: BentoWidgetID, to span: BentoWidgetSpan) {
        let clamped = BentoWidgetSpan(cols: span.cols, rows: span.rows)
        if clamped == id.defaultSpan {
            spans.removeValue(forKey: id)
        } else {
            spans[id] = clamped
        }
        if id == .ai {
            compactAI = (clamped.rows == 1)
        }
    }

    public func isVisible(_ id: BentoWidgetID) -> Bool {
        !hidden.contains(id)
    }

    public func visibleSmallWidgets(from available: Set<BentoWidgetID>) -> [BentoWidgetID] {
        normalized().smallOrder.filter { available.contains($0) && !hidden.contains($0) }
    }

    public func visibleWidgets(from available: Set<BentoWidgetID>) -> [BentoWidgetID] {
        normalized().order.filter { available.contains($0) && !hidden.contains($0) }
    }

    public mutating func toggle(_ id: BentoWidgetID) {
        if hidden.contains(id) {
            hidden.remove(id)
        } else {
            hidden.insert(id)
        }
    }

    public mutating func move(_ id: BentoWidgetID, by delta: Int) {
        guard delta != 0 else { return }
        var full = normalized().order
        guard let index = full.firstIndex(of: id) else { return }
        let target = min(full.count - 1, max(0, index + delta))
        guard target != index else { return }
        full.remove(at: index)
        full.insert(id, at: target)
        order = full
        if !id.isPrimary {
            smallOrder = full.filter { !$0.isPrimary }
        }
    }

    public mutating func move(_ id: BentoWidgetID, toPositionOf target: BentoWidgetID) {
        guard id != target else { return }
        var full = normalized().order
        guard let fromIndex = full.firstIndex(of: id),
              let toIndex = full.firstIndex(of: target) else { return }
        full.remove(at: fromIndex)
        full.insert(id, at: toIndex)
        order = full
        smallOrder = full.filter { !$0.isPrimary }
    }

    public mutating func moveSmall(_ id: BentoWidgetID, by delta: Int) {
        guard !id.isPrimary, delta != 0 else { return }
        var normSmall = normalized().smallOrder
        guard let index = normSmall.firstIndex(of: id) else { return }
        let target = min(normSmall.count - 1, max(0, index + delta))
        guard target != index else { return }
        normSmall.remove(at: index)
        normSmall.insert(id, at: target)
        smallOrder = normSmall
        // Keep unified order in sync for small widgets.
        var it = normSmall.makeIterator()
        order = normalized().order.map { $0.isPrimary ? $0 : (it.next() ?? $0) }
    }

    public func encodeJSON() -> Data? {
        try? JSONEncoder().encode(normalized())
    }

    public static func decodeJSON(_ data: Data) -> BentoWidgetPreferences? {
        try? JSONDecoder().decode(BentoWidgetPreferences.self, from: data).normalized()
    }
}
