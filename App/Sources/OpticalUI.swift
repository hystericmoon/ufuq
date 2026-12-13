import SwiftUI

/// Reusable Optical Glass & Telemetry primitives (`DESIGN.md`).
/// Calm, monochrome-first surfaces with hairline precision and zero idle animation waste.

// MARK: - Tactile Press Button Style

/// Instant pointer-down response (`scale 0.97`), matching Emil Design Eng & Apple Design.
struct TactileButtonStyle: ButtonStyle {
    var scale: CGFloat = 0.97
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .scaleEffect(configuration.isPressed && !reduceMotion ? scale : 1)
            .opacity(configuration.isPressed ? 0.88 : 1)
            .animation(reduceMotion ? nil : .easeOut(duration: 0.11), value: configuration.isPressed)
    }
}

// MARK: - Optical Specular Rim Gradient

enum OpticalRim {
    /// Subtle top-to-bottom specular catch-light for outer floating shells (notch & floating cards).
    static func shellStroke(intensity: Double) -> LinearGradient {
        let clamped = min(max(intensity, 0), 1)
        return LinearGradient(
            colors: [
                Color.white.opacity(0.26 * clamped),
                Color.white.opacity(0.11 * clamped),
                Color.white.opacity(0.06 * clamped),
            ],
            startPoint: .top,
            endPoint: .bottom
        )
    }

    /// Subtle double-bezel hairline for Bento tiles, brighter along the top edge.
    static func tileStroke(hovered: Bool, isGlass: Bool, glassAmount: Double) -> LinearGradient {
        let base = isGlass ? max(0.35, glassAmount) : 0.65
        let topOpacity = (hovered ? 0.24 : 0.13) * base
        let bottomOpacity = (hovered ? 0.12 : 0.05) * base
        return LinearGradient(
            colors: [
                Color.white.opacity(topOpacity),
                Color.white.opacity(bottomOpacity),
            ],
            startPoint: .top,
            endPoint: .bottom
        )
    }
}

// MARK: - 4-Dot Matrix Working Glyph (UI Stacks style)

/// Calm 2×2 dot matrix indicator for actively running agents/tasks.
/// Runs only when `active == true` and `!reduceMotion`; renders static dots otherwise (zero idle CPU).
struct MatrixWorkingGlyph: View {
    var color: Color = Tokens.providerAntigravity
    var dotSize: CGFloat = 3
    var spacing: CGFloat = 2
    var active: Bool = true
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var phase: Int = 0

    var body: some View {
        let grid = VStack(spacing: spacing) {
            HStack(spacing: spacing) {
                dot(index: 0)
                dot(index: 1)
            }
            HStack(spacing: spacing) {
                dot(index: 3)
                dot(index: 2)
            }
        }
        .accessibilityHidden(true)

        if active && !reduceMotion {
            grid.task {
                // Lightweight 320ms step tick (~3 Hz) — practically zero CPU while looking crisp.
                while !Task.isCancelled {
                    try? await Task.sleep(nanoseconds: 320_000_000)
                    guard !Task.isCancelled else { break }
                    withAnimation(.easeInOut(duration: 0.24)) {
                        phase = (phase + 1) % 4
                    }
                }
            }
        } else {
            grid
        }
    }

    private func dot(index: Int) -> some View {
        let isLit = !active || reduceMotion || phase == index || (phase + 3) % 4 == index
        return Circle()
            .fill(color)
            .frame(width: dotSize, height: dotSize)
            .opacity(isLit ? 1.0 : 0.26)
    }
}

// MARK: - Recessed Keyboard Shortcut Chip

struct KbdChip: View {
    let text: String

    var body: some View {
        Text(text)
            .font(Tokens.Typography.monoBadge)
            .foregroundStyle(Tokens.textSecondary)
            .padding(.horizontal, 5)
            .padding(.vertical, 2)
            .background(
                RoundedRectangle(cornerRadius: 5, style: .continuous)
                    .fill(Color.white.opacity(0.08))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 5, style: .continuous)
                    .stroke(Color.white.opacity(0.12), lineWidth: 0.6)
            )
    }
}

// MARK: - Squircle Icon Badge

struct SquircleIconBadge: View {
    let systemName: String
    let tint: Color
    var size: CGFloat = 32
    var iconSize: CGFloat = 14

    var body: some View {
        let radius = max(7, size * 0.30)
        Image(systemName: systemName)
            .font(.system(size: iconSize, weight: .semibold))
            .foregroundStyle(tint)
            .frame(width: size, height: size)
            .background(
                RoundedRectangle(cornerRadius: radius, style: .continuous)
                    .fill(tint.opacity(0.14))
            )
            .overlay(
                RoundedRectangle(cornerRadius: radius, style: .continuous)
                    .stroke(tint.opacity(0.28), lineWidth: 0.75)
            )
            .accessibilityHidden(true)
    }
}

// MARK: - Hoverable Bento Tile Container

/// Stepped double-bezel container with subtle hover brighten, top catch-light, and optional
/// calm single-tone active hairline (no rainbow gradients).
struct OpticalTileContainer<Content: View>: View {
    let radius: CGFloat
    let isGlass: Bool
    let glassAmount: Double
    let isFocused: Bool
    let activeHighlight: Color?
    private let content: Content

    @State private var hovered = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    init(
        radius: CGFloat,
        isGlass: Bool,
        glassAmount: Double,
        isFocused: Bool,
        activeHighlight: Color? = nil,
        @ViewBuilder content: () -> Content
    ) {
        self.radius = radius
        self.isGlass = isGlass
        self.glassAmount = glassAmount
        self.isFocused = isFocused
        self.activeHighlight = activeHighlight
        self.content = content()
    }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: radius, style: .continuous)
        let fillColor: Color = {
            if isGlass {
                return hovered ? Tokens.Fill.tileHover : Tokens.Fill.tile
            }
            return hovered ? Tokens.controlBg : Tokens.cardBg
        }()

        content
            .background(shape.fill(fillColor))
            .overlay(
                shape.stroke(
                    OpticalRim.tileStroke(hovered: hovered, isGlass: isGlass, glassAmount: glassAmount),
                    lineWidth: 0.85
                )
            )
            .overlay {
                if let activeHighlight {
                    shape.stroke(activeHighlight.opacity(0.45), lineWidth: 1)
                }
            }
            .overlay(
                shape.stroke(Tokens.textPrimary, lineWidth: 2)
                    .opacity(isFocused ? 1 : 0)
            )
            .contentShape(shape)
            .onHover { inside in
                if reduceMotion {
                    hovered = inside
                } else {
                    withAnimation(.easeOut(duration: 0.14)) {
                        hovered = inside
                    }
                }
            }
    }
}

// MARK: - Optical Toggle Style (Liquid Glass UI / Dinggao inspired)

/// Full-width row toggle with a custom specular capsule switch (replaces stock blue macOS switches).
struct OpticalToggleStyle: ToggleStyle {
    var accent: Color = Tokens.accent
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func makeBody(configuration: Configuration) -> some View {
        HStack(spacing: 12) {
            configuration.label
                .font(.system(size: 13.5, weight: .medium))
                .foregroundStyle(Tokens.textPrimary)
                .frame(maxWidth: .infinity, alignment: .leading)

            OpticalSwitchControl(
                isOn: configuration.$isOn,
                accent: accent,
                reduceMotion: reduceMotion
            )
        }
        .contentShape(Rectangle())
        .onTapGesture {
            FeedbackEngine.shared.trigger(.widgetToggle)
            if reduceMotion {
                configuration.isOn.toggle()
            } else {
                withAnimation(.spring(response: 0.28, dampingFraction: 0.72)) {
                    configuration.isOn.toggle()
                }
            }
        }
    }
}

private struct OpticalSwitchControl: View {
    @Binding var isOn: Bool
    let accent: Color
    let reduceMotion: Bool
    @State private var isPressed = false

    var body: some View {
        ZStack(alignment: isOn ? .trailing : .leading) {
            Capsule(style: .continuous)
                .fill(isOn ? accent : Color.white.opacity(0.10))
                .overlay(
                    Capsule(style: .continuous)
                        .stroke(isOn ? Color.white.opacity(0.28) : Color.white.opacity(0.16), lineWidth: 0.8)
                )
                .frame(width: 44, height: 24)

            Capsule(style: .continuous)
                .fill(Color.white)
                .frame(width: isPressed ? 22 : 18, height: 18)
                .shadow(color: Color.black.opacity(0.28), radius: 2, y: 1)
                .padding(.horizontal, 3)
        }
        .scaleEffect(isPressed && !reduceMotion ? 0.96 : 1)
        .animation(reduceMotion ? nil : .spring(response: 0.26, dampingFraction: 0.72), value: isOn)
        .animation(reduceMotion ? nil : .easeOut(duration: 0.12), value: isPressed)
        .gesture(
            DragGesture(minimumDistance: 0)
                .onChanged { _ in isPressed = true }
                .onEnded { _ in
                    isPressed = false
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    if reduceMotion {
                        isOn.toggle()
                    } else {
                        withAnimation(.spring(response: 0.28, dampingFraction: 0.72)) {
                            isOn.toggle()
                        }
                    }
                }
        )
    }
}

// MARK: - Optical Pill Button Style

struct OpticalPillButtonStyle: ButtonStyle {
    var prominent: Bool = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 12.5, weight: .semibold, design: .rounded))
            .foregroundStyle(prominent ? Tokens.notchBg : Tokens.textPrimary)
            .padding(.horizontal, 13)
            .padding(.vertical, 6)
            .background(
                Capsule(style: .continuous)
                    .fill(prominent ? Tokens.textPrimary : Color.white.opacity(0.09))
            )
            .overlay(
                Capsule(style: .continuous)
                    .stroke(prominent ? Color.white.opacity(0.4) : Tokens.Border.hairline, lineWidth: 0.75)
            )
            .scaleEffect(configuration.isPressed && !reduceMotion ? 0.97 : 1)
            .opacity(configuration.isPressed ? 0.88 : 1)
            .animation(reduceMotion ? nil : .easeOut(duration: 0.11), value: configuration.isPressed)
    }
}

// MARK: - Optical Settings Card & Hairline Divider

struct OpticalDivider: View {
    var body: some View {
        Rectangle()
            .fill(Color.white.opacity(0.075))
            .frame(height: 1)
    }
}

struct OpticalSettingsCard<Content: View>: View {
    let title: String?
    private let content: Content

    init(_ title: String? = nil, @ViewBuilder content: () -> Content) {
        self.title = title
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if let title, !title.isEmpty {
                Text(title.uppercased())
                    .font(Tokens.Typography.monoBadge)
                    .tracking(0.85)
                    .foregroundStyle(Tokens.textMuted)
                    .padding(.leading, 4)
            }

            let shape = RoundedRectangle(cornerRadius: 20, style: .continuous)
            VStack(alignment: .leading, spacing: 14) {
                content
            }
            .padding(18)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(shape.fill(Color(hex: 0x131317)))
            .overlay(
                shape.stroke(
                    OpticalRim.tileStroke(hovered: false, isGlass: false, glassAmount: 1),
                    lineWidth: 0.9
                )
            )
        }
    }
}

