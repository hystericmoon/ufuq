import SwiftUI

/// Visual tokens from DESIGN.md ("Optical Glass & Telemetry").
enum Tokens {
    static let notchBg = Color(hex: 0x000000)
    static let shellBg = Color(hex: 0x0B0B0E)
    static let cardBg = Color(hex: 0x141417)
    static let controlBg = Color(hex: 0x1C1C20)
    static let track = Color(hex: 0x2A2A30)

    static let textPrimary = Color(hex: 0xFFFFFF)
    static let textSecondary = Color(hex: 0xA1A1A6)
    static let textMuted = Color(hex: 0x8E8E93)

    static let accentPrayer = Color(hex: 0x4FD1A5)
    static var accent: Color { Color(hex: AppSettings.accent.hex) }
    static let providerClaude = Color(hex: 0xD97757)
    static let providerCodex = Color(hex: 0xE5E5EA)
    static let providerAntigravity = Color(hex: 0x6E9BFF)
    static let stateWarning = Color(hex: 0xFFB340)
    static let stateCritical = Color(hex: 0xFF6B5E)

    enum Radius {
        static let collapsed: CGFloat = 16
        static let peek: CGFloat = 26
        static let expanded: CGFloat = 38
        static let floatingCard: CGFloat = 24
        static let iconSquircle: CGFloat = 12
    }

    /// SF Pro Rounded for display numbers/headings + SF Pro for body copy + SF Mono for telemetry.
    enum Typography {
        static let collapsed = Font.system(size: 14, weight: .semibold, design: .rounded)
        static let title = Font.system(size: 30, weight: .bold, design: .rounded)
        static let countdown = Font.system(size: 48, weight: .semibold, design: .rounded)
        /// Open panel: tile label (uppercase), values, captions, ring percentages.
        static let tileLabel = Font.system(size: 11.5, weight: .bold, design: .rounded)
        static let value = Font.system(size: 13.5, weight: .semibold)
        static let caption = Font.system(size: 12.5, weight: .regular)
        static let ring = Font.system(size: 11.5, weight: .bold, design: .rounded)
        /// Monospace micro-telemetry for method tags, elapsed durations, and kbd hints.
        static let monoMeta = Font.system(size: 11, weight: .medium, design: .monospaced)
        static let monoBadge = Font.system(size: 10.5, weight: .semibold, design: .monospaced)
    }

    /// Fills and optical hairlines inside the open panel, over Liquid Glass or solid obsidian.
    enum Fill {
        /// Double-bezel tile fill over glass (crisp stepped obsidian contrast).
        static let tile = Color.white.opacity(0.055)
        /// Subtle tile hover elevation.
        static let tileHover = Color.white.opacity(0.088)
        /// Recessed pill / top-strip control fill.
        static let pill = Color.white.opacity(0.095)
        /// Recessed pill hover fill.
        static let pillHover = Color.white.opacity(0.15)
        /// Ring and bar tracks.
        static let track = Color.white.opacity(0.14)
        /// Tint laid over Liquid Glass and the material fallback, so text keeps AA contrast.
        static let glassTint = Color.black.opacity(0.45)
    }

    enum Border {
        static let hairline = Color.white.opacity(0.10)
        static let hairlineHover = Color.white.opacity(0.19)
        static let specularTop = Color.white.opacity(0.24)
        static let tileSpecularTop = Color.white.opacity(0.11)
        static let solidHairline = Color.white.opacity(0.07)
    }
}

extension Color {
    init(hex: UInt32) {
        self.init(
            .sRGB,
            red: Double((hex >> 16) & 0xFF) / 255,
            green: Double((hex >> 8) & 0xFF) / 255,
            blue: Double(hex & 0xFF) / 255,
            opacity: 1)
    }
}
