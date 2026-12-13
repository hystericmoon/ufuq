import Foundation

public enum UfuqAccent: String, CaseIterable, Codable, Equatable, Sendable {
    case emerald
    case sky
    case amber
    case coral
    case indigo

    public var displayName: String {
        switch self {
        case .emerald: return "Emerald"
        case .sky: return "Sky"
        case .amber: return "Amber"
        case .coral: return "Coral"
        case .indigo: return "Indigo"
        }
    }

    public var hex: UInt32 {
        switch self {
        case .emerald: return 0x4FD1A5
        case .sky: return 0x6E9BFF
        case .amber: return 0xFFB340
        case .coral: return 0xD97757
        case .indigo: return 0x9B8CFF
        }
    }
}

public enum UfuqGlassStyle: String, CaseIterable, Codable, Equatable, Sendable {
    case automatic
    case frosted
    case solid

    public var displayName: String {
        switch self {
        case .automatic: return "Automatic glass"
        case .frosted: return "Frosted dark"
        case .solid: return "Solid obsidian"
        }
    }
}

/// Pure helpers for continuous Black (0.0) ↔ Liquid Glass (1.0) surface blending.
public enum UfuqGlassMix {
    public static let defaultAmount: Double = 0.78
    public static let solidThreshold: Double = 0.02

    public static func clamp(_ amount: Double) -> Double {
        guard amount.isFinite else { return defaultAmount }
        return min(1.0, max(0.0, amount))
    }

    public static func defaultAmount(for legacy: UfuqGlassStyle) -> Double {
        switch legacy {
        case .solid: return 0.0
        case .frosted: return 0.45
        case .automatic: return 0.85
        }
    }

    public static func isSolid(_ amount: Double) -> Bool {
        clamp(amount) <= solidThreshold
    }

    /// Black tint laid over Liquid Glass / material so white text keeps WCAG AA contrast
    /// and the Black↔Glass slider blends continuously across the full range.
    /// Maps `(solidThreshold, 1.0]` smoothly from `0.92` down to `0.18`.
    public static func overlayBlackOpacity(for amount: Double) -> Double {
        let clamped = clamp(amount)
        if clamped <= solidThreshold { return 1.0 }
        return 0.92 - (clamped * 0.74)
    }

    public static func percentage(_ amount: Double) -> Int {
        Int((clamp(amount) * 100).rounded())
    }

    public static func styleName(for amount: Double) -> String {
        let clamped = clamp(amount)
        if clamped <= solidThreshold { return "Solid Black" }
        if clamped < 0.35 { return "Deep Obsidian" }
        if clamped < 0.72 { return "Smoked Glass" }
        return "Liquid Glass"
    }
}

public enum UfuqShapeStyle: String, CaseIterable, Codable, Equatable, Sendable {
    case standard
    case pill
    case crisp

    public var displayName: String {
        switch self {
        case .standard: return "Standard"
        case .pill: return "Soft pill"
        case .crisp: return "Crisp"
        }
    }

    public var collapsedRadius: Double {
        switch self {
        case .standard: return 16
        case .pill: return 20
        case .crisp: return 10
        }
    }

    public var peekRadius: Double {
        switch self {
        case .standard: return 26
        case .pill: return 30
        case .crisp: return 18
        }
    }

    public var expandedRadius: Double {
        switch self {
        case .standard: return 38
        case .pill: return 44
        case .crisp: return 28
        }
    }
}
