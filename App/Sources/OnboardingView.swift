import AppKit
import AVFoundation
import SwiftUI
import UfuqCore

struct OnboardingView: View {
    @Environment(\.dismiss) private var dismiss
    @AppStorage(AppSettings.accentKey) private var accentRaw = UfuqAccent.emerald.rawValue
    @AppStorage(AppSettings.glassAmountKey) private var glassAmount = UfuqGlassMix.defaultAmount

    @State private var calendarGranted = EventKitCalendarSource.isAuthorized
    @State private var speechGranted = SpeechTranscriber.isAuthorized
    @State private var micGranted = AVCaptureDevice.authorizationStatus(for: .audio) == .authorized

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            header

            VStack(alignment: .leading, spacing: 10) {
                Text("PERMISSIONS · ONLY WHAT YOU TURN ON")
                    .font(Tokens.Typography.monoBadge)
                    .tracking(0.5)
                    .foregroundStyle(.secondary)

                VStack(spacing: 8) {
                    permissionRow(
                        symbol: "calendar",
                        title: "Calendar & Meetings",
                        detail: "Shows your next meeting and Join button 5 min before.",
                        granted: calendarGranted
                    ) {
                        Task {
                            calendarGranted = await EventKitCalendarSource.shared.requestAccess()
                            if calendarGranted { CalendarControl.refresh() }
                        }
                    }

                    permissionRow(
                        symbol: "waveform",
                        title: "Voice Transcribe",
                        detail: "On-device Speech transcription for voice notes and tray audio.",
                        granted: speechGranted
                    ) {
                        Task {
                            speechGranted = await SpeechTranscriber.shared.requestAuthorization()
                        }
                    }

                    permissionRow(
                        symbol: "mic.fill",
                        title: "Microphone",
                        detail: "Used only while recording a voice note.",
                        granted: micGranted
                    ) {
                        Task {
                            micGranted = await AVCaptureDevice.requestAccess(for: .audio)
                        }
                    }
                }
                .padding(12)
                .background(
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .fill(Color.primary.opacity(0.04))
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .stroke(Color.primary.opacity(0.09), lineWidth: 0.75)
                )
            }

            VStack(alignment: .leading, spacing: 8) {
                Text("MAKE IT YOURS")
                    .font(Tokens.Typography.monoBadge)
                    .tracking(0.5)
                    .foregroundStyle(.secondary)

                VStack(alignment: .leading, spacing: 10) {
                    HStack(spacing: 12) {
                        Picker("Accent", selection: $accentRaw) {
                            ForEach(UfuqAccent.allCases, id: \.rawValue) { item in
                                Text(item.displayName).tag(item.rawValue)
                            }
                        }
                        HStack(spacing: 6) {
                            Text("Black")
                                .font(.caption)
                                .foregroundStyle(.secondary)
                            Slider(
                                value: Binding(
                                    get: { UfuqGlassMix.clamp(glassAmount) },
                                    set: { AppSettings.glassAmount = $0; glassAmount = UfuqGlassMix.clamp($0) }
                                ),
                                in: 0...1
                            )
                            .frame(width: 130)
                            .accessibilityLabel("Panel surface from black to glass")
                            Text("Glass")
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                    }

                    HStack(spacing: 6) {
                        KbdChip(text: "⌥Space")
                        Text("Open")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                        KbdChip(text: "⌥⇧T")
                        Text("File Tray")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                        KbdChip(text: "Esc")
                        Text("Close")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
                .padding(12)
                .background(
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .fill(Color.primary.opacity(0.04))
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .stroke(Color.primary.opacity(0.09), lineWidth: 0.75)
                )
            }

            Spacer(minLength: 0)

            HStack {
                Spacer()
                Button("Start Using Ufuq") {
                    AppSettings.hasCompletedOnboarding = true
                    dismiss()
                }
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.borderedProminent)
            }
        }
        .padding(24)
        .frame(width: 492, height: 520)
        .onAppear {
            calendarGranted = EventKitCalendarSource.isAuthorized
            speechGranted = SpeechTranscriber.isAuthorized
            micGranted = AVCaptureDevice.authorizationStatus(for: .audio) == .authorized
        }
    }

    private var header: some View {
        HStack(spacing: 14) {
            Image(nsImage: NSApp.applicationIconImage ?? NSImage())
                .resizable()
                .frame(width: 48, height: 48)
                .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 12, style: .continuous)
                        .stroke(Color.primary.opacity(0.12), lineWidth: 0.75)
                )
            VStack(alignment: .leading, spacing: 2) {
                Text("Welcome to Ufuq")
                    .font(.title2.bold())
                Text("Prayer times, AI usage, agents, meetings, and utilities in your Mac's notch.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
            }
        }
    }

    private func permissionRow(
        symbol: String,
        title: String,
        detail: String,
        granted: Bool,
        action: @escaping () -> Void
    ) -> some View {
        HStack(alignment: .center, spacing: 10) {
            SquircleIconBadge(
                systemName: symbol,
                tint: granted ? Tokens.accentPrayer : Tokens.textSecondary,
                size: 28,
                iconSize: 12
            )
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.subheadline.weight(.semibold))
                Text(detail).font(.caption).foregroundStyle(.secondary)
            }
            Spacer(minLength: 8)
            if granted {
                Label("Allowed", systemImage: "checkmark.circle.fill")
                    .font(.callout)
                    .foregroundStyle(Tokens.accentPrayer)
            } else {
                Button("Allow", action: action)
            }
        }
    }
}
