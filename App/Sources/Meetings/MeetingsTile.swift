import AppKit
import SwiftUI
import UfuqCore

/// Formatting helpers for the Meetings bento tile.
enum MeetingsTileFormat {
    static func timingBadge(for meeting: MeetingEvent, at now: Date) -> String {
        if meeting.isOngoing(at: now) { return "Now" }
        let until = meeting.timeUntilStart(at: now)
        if until < 60 { return "Soon" }
        let mins = Int((until / 60).rounded(.up))
        if mins < 60 { return "in \(mins)m" }
        return PrayerFormat.clock(meeting.startDate, in: .current)
    }

    static func spokenSummary(
        meeting: MeetingEvent?,
        devices: MediaDeviceSnapshot,
        dndActive: Bool,
        now: Date
    ) -> String {
        var parts: [String] = []
        if let meeting {
            parts.append("\(meeting.title), \(timingBadge(for: meeting, at: now))")
            if meeting.canJoin(at: now), let provider = meeting.provider?.displayName {
                parts.append("Join \(provider) ready")
            }
        } else {
            parts.append("Call devices active")
        }
        parts.append(devices.isMicMuted ? "Microphone muted" : (devices.isMicInUse ? "Microphone active" : "Microphone idle"))
        parts.append(devices.isCameraInUse ? "Camera active" : "Camera idle")
        if dndActive { parts.append("Do Not Disturb active") }
        return parts.joined(separator: ". ")
    }
}

/// Bento tile: next meeting, Join button (5 min before), mic/camera & DND status (`1×1` to `4×2`).
struct MeetingsTile: View {
    let meeting: MeetingEvent?
    let devices: MediaDeviceSnapshot
    let isDNDActive: Bool
    let now: Date
    var cols: Int = 1
    var rows: Int = 1
    @Environment(\.bentoEditMode) private var isBentoEditing

    var body: some View {
        Group {
            if rows >= 2 && cols >= 2 {
                largeBody
            } else if rows >= 2 {
                tallColumnBody
            } else if cols >= 2 {
                wideRowBody
            } else {
                compactBody
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Meetings")
        .accessibilityValue(MeetingsTileFormat.spokenSummary(
            meeting: meeting, devices: devices, dndActive: isDNDActive, now: now))
    }

    /// 1×1 (inner 120 × 88)
    private var compactBody: some View {
        VStack(alignment: .leading, spacing: 2) {
            headerRow
            titleBlock(titleFont: Tokens.Typography.value, lineLimit: 1, showRange: false)
            Spacer(minLength: 0)
            HStack(spacing: 4) {
                micButton(labeled: false)
                cameraBadge(labeled: false)
                Spacer(minLength: 2)
                joinButton(expanded: false)
            }
        }
    }

    /// 2×1, 3×1, 4×1 (inner 272..576 × 88)
    private var wideRowBody: some View {
        VStack(alignment: .leading, spacing: 6) {
            headerRow
            HStack(alignment: .center, spacing: 10) {
                titleBlock(titleFont: .system(size: 13, weight: .semibold), lineLimit: 1, showRange: true)
                Spacer(minLength: 4)
                HStack(spacing: 6) {
                    micButton(labeled: cols >= 3)
                    cameraBadge(labeled: cols >= 3)
                    joinButton(expanded: false)
                }
            }
            Spacer(minLength: 0)
        }
    }

    /// 1×2 (inner 120 × 208)
    private var tallColumnBody: some View {
        VStack(alignment: .leading, spacing: 8) {
            headerRow
            titleBlock(titleFont: .system(size: 13, weight: .semibold), lineLimit: 3, showRange: true)
            Spacer(minLength: 0)
            VStack(spacing: 6) {
                HStack(spacing: 6) {
                    micButton(labeled: false)
                    cameraBadge(labeled: false)
                    Spacer(minLength: 0)
                }
                joinButton(expanded: true)
            }
        }
    }

    /// 2×2, 3×2, 4×2 (inner 272..576 × 208)
    private var largeBody: some View {
        VStack(alignment: .leading, spacing: 10) {
            headerRow
            titleBlock(titleFont: .system(size: 16, weight: .bold), lineLimit: 2, showRange: true)
            HStack(spacing: 6) {
                micButton(labeled: true)
                cameraBadge(labeled: true)
                if isDNDActive {
                    HStack(spacing: 4) {
                        Image(systemName: "moon.fill")
                            .font(.system(size: 10, weight: .semibold))
                        Text("DND")
                            .font(.system(size: 11, weight: .semibold))
                    }
                    .foregroundStyle(Tokens.accentPrayer)
                    .padding(.horizontal, 8)
                    .frame(height: 28)
                    .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(Tokens.accentPrayer.opacity(0.14)))
                }
                Spacer(minLength: 0)
            }
            Spacer(minLength: 0)
            joinButton(expanded: true)
        }
    }

    private var headerRow: some View {
        HStack(alignment: .firstTextBaseline, spacing: 4) {
            Text("MEETINGS")
                .font(Tokens.Typography.tileLabel)
                .tracking(0.75)
                .foregroundStyle(Tokens.textSecondary)
                .fixedSize()
                .accessibilityAddTraits(.isHeader)
            Spacer(minLength: 2)
            if let meeting {
                let badge = MeetingsTileFormat.timingBadge(for: meeting, at: now)
                let text = (isDNDActive && !(rows >= 2 && cols >= 2)) ? "DND · \(shortBadge(badge))" : badge
                Text(text)
                    .font(Tokens.Typography.monoMeta)
                    .monospacedDigit()
                    .foregroundStyle(meeting.canJoin(at: now) || isDNDActive ? Tokens.accent : Tokens.textSecondary)
                    .lineLimit(1)
                    .fixedSize()
            } else if isDNDActive && !(rows >= 2 && cols >= 2) {
                Text("DND")
                    .font(Tokens.Typography.monoMeta)
                    .foregroundStyle(Tokens.accent)
                    .fixedSize()
            }
        }
        .padding(.trailing, isBentoEditing ? 56 : 0)
        .frame(minHeight: 16)
    }

    @ViewBuilder
    private func titleBlock(titleFont: Font, lineLimit: Int, showRange: Bool) -> some View {
        if let meeting {
            VStack(alignment: .leading, spacing: 2) {
                Text(meeting.title)
                    .font(titleFont)
                    .foregroundStyle(Tokens.textPrimary)
                    .lineLimit(lineLimit)
                Text(subtitle(for: meeting, includeEnd: showRange))
                    .font(Tokens.Typography.caption)
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textSecondary)
                    .lineLimit(1)
            }
        } else {
            VStack(alignment: .leading, spacing: 2) {
                Text(devices.isCameraInUse || devices.isMicInUse ? "Call active" : "No meetings")
                    .font(titleFont)
                    .foregroundStyle(Tokens.textPrimary)
                    .lineLimit(1)
                Text(devices.isCameraInUse ? "Camera in use" : "Microphone in use")
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(Tokens.textSecondary)
                    .lineLimit(1)
            }
        }
    }

    private func micButton(labeled: Bool) -> some View {
        Button {
            MediaDeviceMonitor.shared.toggleMicMute()
        } label: {
            HStack(spacing: 4) {
                Image(systemName: devices.isMicMuted ? "mic.slash.fill" : "mic.fill")
                    .font(.system(size: 11, weight: .semibold))
                if labeled {
                    Text(devices.isMicMuted ? "Muted" : (devices.isMicInUse ? "Mic On" : "Mic"))
                        .font(.system(size: 11, weight: .semibold))
                        .lineLimit(1)
                }
            }
            .foregroundStyle(micColor)
            .padding(.horizontal, labeled ? 8 : 0)
            .frame(width: labeled ? nil : 28, height: 28)
            .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Tokens.Fill.pill))
            .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).stroke(Tokens.Border.hairline, lineWidth: 0.65))
        }
        .buttonStyle(TactileButtonStyle())
        .disabled(!devices.canMuteMic)
        .accessibilityLabel(devices.isMicMuted ? "Unmute microphone" : "Mute microphone")
    }

    private func cameraBadge(labeled: Bool) -> some View {
        HStack(spacing: 4) {
            Image(systemName: devices.isCameraInUse ? "video.fill" : "video.slash")
                .font(.system(size: 11, weight: .semibold))
            if labeled {
                Text(devices.isCameraInUse ? "Cam On" : "Cam Off")
                    .font(.system(size: 11, weight: .semibold))
                    .lineLimit(1)
            }
        }
        .foregroundStyle(devices.isCameraInUse ? Tokens.accentPrayer : Tokens.textMuted)
        .padding(.horizontal, labeled ? 8 : 0)
        .frame(width: labeled ? nil : 28, height: 28)
        .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Tokens.Fill.pill))
        .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).stroke(Tokens.Border.hairline, lineWidth: 0.65))
        .accessibilityLabel(devices.isCameraInUse ? "Camera active" : "Camera idle")
    }

    @ViewBuilder
    private func joinButton(expanded: Bool) -> some View {
        if let meeting, meeting.canJoin(at: now), let url = meeting.joinURL {
            Button {
                NSWorkspace.shared.open(url)
            } label: {
                Text(expanded ? "Join \(meeting.provider?.displayName ?? "Meeting")" : "Join")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(Tokens.notchBg)
                    .padding(.horizontal, 12)
                    .frame(maxWidth: expanded ? .infinity : nil)
                    .frame(minHeight: 28)
                    .background(Capsule().fill(Tokens.textPrimary))
            }
            .buttonStyle(TactileButtonStyle())
            .accessibilityLabel("Join \(meeting.title)")
        }
    }

    private func shortBadge(_ badge: String) -> String {
        badge.hasPrefix("in ") ? String(badge.dropFirst(3)) : badge
    }

    private var micColor: Color {
        if devices.isMicMuted { return Tokens.stateCritical }
        return devices.isMicInUse ? Tokens.accentPrayer : Tokens.textSecondary
    }

    private func subtitle(for meeting: MeetingEvent, includeEnd: Bool) -> String {
        let start = PrayerFormat.clock(meeting.startDate, in: .current)
        let timeRange = includeEnd
            ? "\(start)–\(PrayerFormat.clock(meeting.endDate, in: .current))"
            : start
        if let provider = meeting.provider?.displayName {
            return "\(provider) · \(timeRange)"
        }
        return timeRange
    }
}
