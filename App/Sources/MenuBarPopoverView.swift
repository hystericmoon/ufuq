import AppKit
import SwiftUI
import UfuqCore

/// Bespoke Optical Glass & Telemetry command popover for the macOS menu bar
/// (replaces the stock NSMenu dropdown).
struct MenuBarPopoverView: View {
    let onTogglePanel: () -> Void
    @ObservedObject var updater: UpdaterController
    @ObservedObject var stayAwake: StayAwakeController
    @ObservedObject var transcriber: SpeechTranscriber
    @ObservedObject var floatingPlayer: FloatingNowPlayingController
    @ObservedObject var sync: SyncService = .shared

    @AppStorage(AppSettings.accentKey) private var accentRaw = UfuqAccent.emerald.rawValue
    @Environment(\.openWindow) private var openWindow
    @Environment(\.openSettings) private var openSettings
    @Environment(\.dismiss) private var dismiss

    @State private var launchAtLogin = LaunchAtLogin.isEnabled

    private var accent: Color {
        Color(hex: (UfuqAccent(rawValue: accentRaw) ?? .emerald).hex)
    }

    private var isTimerRunning: Bool {
        TimerControl.module?.snapshot() != nil
    }

    var body: some View {
        VStack(spacing: 12) {
            headerCard
            quickActionsGrid
            togglesCard
            commandsCard
        }
        .padding(14)
        .frame(width: 316)
        .background(Tokens.shellBg)
        .environment(\.colorScheme, .dark)
        .onAppear {
            launchAtLogin = LaunchAtLogin.isEnabled
        }
    }

    // MARK: - Header

    private var headerCard: some View {
        let shape = RoundedRectangle(cornerRadius: 18, style: .continuous)
        return HStack(spacing: 10) {
            Image(nsImage: NSApp.applicationIconImage ?? NSImage())
                .resizable()
                .frame(width: 32, height: 32)
                .clipShape(RoundedRectangle(cornerRadius: 9, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .stroke(Tokens.Border.hairline, lineWidth: 0.75)
                )

            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 6) {
                    Text("Ufuq")
                        .font(.system(size: 15, weight: .bold, design: .rounded))
                        .foregroundStyle(Tokens.textPrimary)
                    Text("v\(updater.versionText)")
                        .font(Tokens.Typography.monoBadge)
                        .foregroundStyle(Tokens.textMuted)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(Capsule().fill(Color.white.opacity(0.07)))
                        .overlay(Capsule().stroke(Tokens.Border.hairline, lineWidth: 0.6))
                }
                Text(sync.hasPairedPhone ? "Phone linked · Active" : "Ready in notch")
                    .font(.system(size: 11.5))
                    .foregroundStyle(Tokens.textSecondary)
            }

            Spacer(minLength: 4)

            Button {
                FeedbackEngine.shared.trigger(.widgetToggle)
                dismiss()
                onTogglePanel()
            } label: {
                HStack(spacing: 5) {
                    Text("Open")
                        .font(.system(size: 12, weight: .bold, design: .rounded))
                    Text("⌥Space")
                        .font(.system(size: 9.5, weight: .semibold, design: .monospaced))
                        .opacity(0.7)
                }
                .foregroundStyle(Tokens.notchBg)
                .padding(.horizontal, 11)
                .padding(.vertical, 6)
                .background(Capsule().fill(Tokens.textPrimary))
            }
            .buttonStyle(TactileButtonStyle())
            .accessibilityLabel("Open panel, Option Space")
        }
        .padding(12)
        .background(shape.fill(Color(hex: 0x131317)))
        .overlay(
            shape.stroke(OpticalRim.tileStroke(hovered: false, isGlass: false, glassAmount: 1), lineWidth: 0.85)
        )
    }

    // MARK: - 2×2 Quick Actions Squircle Grid

    private var quickActionsGrid: some View {
        let cols = [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)]
        return LazyVGrid(columns: cols, spacing: 10) {
            QuickActionSquircle(
                symbol: "text.viewfinder",
                title: "Capture OCR",
                subtitle: "Grab screen text",
                active: false,
                activeColor: accent
            ) {
                dismiss()
                TrayController.shared.captureScreenOCR()
            }

            QuickActionSquircle(
                symbol: "timer",
                title: isTimerRunning ? "Stop Timer" : "Focus 25m",
                subtitle: isTimerRunning ? "Active now" : "Start session",
                active: isTimerRunning,
                activeColor: accent
            ) {
                if isTimerRunning {
                    TimerControl.stop()
                } else {
                    TimerControl.startFocus()
                }
            }

            QuickActionSquircle(
                symbol: "cup.and.saucer.fill",
                title: "Stay Awake",
                subtitle: stayAwake.isActive ? "Screen kept on" : "Allow sleep",
                active: stayAwake.isActive,
                activeColor: accent
            ) {
                stayAwake.toggle()
            }

            QuickActionSquircle(
                symbol: "waveform",
                title: transcriber.isRecording ? "Stop Voice" : "Voice Note",
                subtitle: transcriber.isRecording ? "Recording…" : "Transcribe audio",
                active: transcriber.isRecording,
                activeColor: Tokens.stateCritical
            ) {
                transcriber.toggleRecording()
            }
        }
    }

    // MARK: - Toggles Card

    private var togglesCard: some View {
        let shape = RoundedRectangle(cornerRadius: 18, style: .continuous)
        return VStack(spacing: 12) {
            Toggle(
                "Floating Now Playing",
                isOn: Binding(
                    get: { floatingPlayer.isShown },
                    set: { _ in
                        NowPlayingControl.toggleFloating(NowPlayingControl.module?.nowPlaying)
                    }
                )
            )
            .toggleStyle(OpticalToggleStyle(accent: accent))

            OpticalDivider()

            Toggle(
                "Launch at Login",
                isOn: Binding(
                    get: { launchAtLogin },
                    set: { newValue in
                        do {
                            try LaunchAtLogin.setEnabled(newValue)
                        } catch {
                            NSLog("Ufuq: launch at login failed: \(error)")
                        }
                        launchAtLogin = LaunchAtLogin.isEnabled
                    }
                )
            )
            .toggleStyle(OpticalToggleStyle(accent: accent))
        }
        .padding(14)
        .background(shape.fill(Color(hex: 0x131317)))
        .overlay(
            shape.stroke(OpticalRim.tileStroke(hovered: false, isGlass: false, glassAmount: 1), lineWidth: 0.85)
        )
    }

    // MARK: - Commands Footer Card

    private var commandsCard: some View {
        let shape = RoundedRectangle(cornerRadius: 18, style: .continuous)
        return VStack(spacing: 2) {
            PopoverCommandRow(
                symbol: "iphone.and.arrow.forward",
                title: "Pair Phone & PCs…",
                trailingBadge: sync.hasPairedPhone ? "Linked" : nil,
                trailingTint: accent
            ) {
                dismiss()
                NSApp.activate(ignoringOtherApps: true)
                openWindow(id: "pair-phone")
            }

            PopoverCommandRow(symbol: "sparkles", title: "Setup Guide…") {
                dismiss()
                NSApp.activate(ignoringOtherApps: true)
                openWindow(id: "onboarding")
            }

            PopoverCommandRow(symbol: "gearshape", title: "Settings…", kbd: "⌘,") {
                dismiss()
                NSApp.activate(ignoringOtherApps: true)
                openSettings()
            }

            PopoverCommandRow(
                symbol: "arrow.down.circle",
                title: "Check for Updates…",
                trailingBadge: updater.isEnabled ? nil : "Dev",
                disabled: !updater.isEnabled || !updater.canCheckForUpdates
            ) {
                dismiss()
                updater.checkForUpdates()
            }

            OpticalDivider()
                .padding(.vertical, 4)

            PopoverCommandRow(
                symbol: "power",
                title: "Quit Ufuq",
                kbd: "⌘Q",
                destructive: true
            ) {
                NSApp.terminate(nil)
            }
        }
        .padding(8)
        .background(shape.fill(Color(hex: 0x131317)))
        .overlay(
            shape.stroke(OpticalRim.tileStroke(hovered: false, isGlass: false, glassAmount: 1), lineWidth: 0.85)
        )
    }
}

private struct QuickActionSquircle: View {
    let symbol: String
    let title: String
    let subtitle: String
    let active: Bool
    let activeColor: Color
    let action: () -> Void

    @State private var hovered = false

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 18, style: .continuous)
        Button {
            FeedbackEngine.shared.trigger(.widgetToggle)
            action()
        } label: {
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Image(systemName: symbol)
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(active ? activeColor : Tokens.textPrimary)
                        .frame(width: 28, height: 28)
                        .background(
                            RoundedRectangle(cornerRadius: 9, style: .continuous)
                                .fill(active ? activeColor.opacity(0.16) : Color.white.opacity(0.08))
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: 9, style: .continuous)
                                .stroke(active ? activeColor.opacity(0.35) : Tokens.Border.hairline, lineWidth: 0.65)
                        )
                    Spacer()
                    if active {
                        Circle()
                            .fill(activeColor)
                            .frame(width: 6, height: 6)
                    }
                }
                VStack(alignment: .leading, spacing: 1) {
                    Text(title)
                        .font(.system(size: 13, weight: .semibold, design: .rounded))
                        .foregroundStyle(Tokens.textPrimary)
                        .lineLimit(1)
                    Text(subtitle)
                        .font(.system(size: 11))
                        .foregroundStyle(active ? activeColor : Tokens.textMuted)
                        .lineLimit(1)
                }
            }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(
                shape.fill(
                    active
                        ? activeColor.opacity(hovered ? 0.14 : 0.10)
                        : Color(hex: hovered ? 0x1A1A20 : 0x131317)
                )
            )
            .overlay(
                shape.stroke(
                    active ? activeColor.opacity(0.42) : (hovered ? Tokens.Border.hairlineHover : Tokens.Border.hairline),
                    lineWidth: 0.85
                )
            )
            .contentShape(shape)
        }
        .buttonStyle(TactileButtonStyle())
        .onHover { inside in
            withAnimation(.easeOut(duration: 0.12)) { hovered = inside }
        }
    }
}

private struct PopoverCommandRow: View {
    let symbol: String
    let title: String
    var kbd: String? = nil
    var trailingBadge: String? = nil
    var trailingTint: Color = Tokens.textMuted
    var disabled: Bool = false
    var destructive: Bool = false
    let action: () -> Void

    @State private var hovered = false

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 10, style: .continuous)
        Button {
            FeedbackEngine.shared.trigger(.widgetToggle)
            action()
        } label: {
            HStack(spacing: 10) {
                Image(systemName: symbol)
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundStyle(
                        disabled
                            ? Tokens.textMuted.opacity(0.5)
                            : (destructive && hovered ? Tokens.stateCritical : Tokens.textSecondary)
                    )
                    .frame(width: 18)

                Text(title)
                    .font(.system(size: 13, weight: .medium))
                    .foregroundStyle(
                        disabled
                            ? Tokens.textMuted.opacity(0.6)
                            : (destructive && hovered ? Tokens.stateCritical : Tokens.textPrimary)
                    )

                Spacer(minLength: 4)

                if let trailingBadge {
                    Text(trailingBadge)
                        .font(Tokens.Typography.monoBadge)
                        .foregroundStyle(trailingTint)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(Capsule().fill(trailingTint.opacity(0.14)))
                }

                if let kbd {
                    KbdChip(text: kbd)
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 7)
            .background(shape.fill(hovered && !disabled ? Color.white.opacity(0.08) : Color.clear))
            .contentShape(shape)
        }
        .buttonStyle(TactileButtonStyle(scale: 0.985))
        .disabled(disabled)
        .onHover { inside in
            withAnimation(.easeOut(duration: 0.1)) { hovered = inside }
        }
    }
}
