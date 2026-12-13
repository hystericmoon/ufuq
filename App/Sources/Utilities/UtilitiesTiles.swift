import SwiftUI
import UfuqCore

@MainActor
enum TimerControl {
    static var module: TimerModule?
    static var onChanged: () -> Void = {}

    static func startFocus() {
        module?.startPomodoroFocus()
        onChanged()
    }

    static func togglePause() {
        module?.togglePause()
        onChanged()
    }

    static func advance() {
        module?.advancePomodoro()
        onChanged()
    }

    static func stop() {
        module?.stop()
        onChanged()
    }
}

/// Bento tile: CPU & RAM live visualizations, Network rates + Stay Awake, Timer, and Voice quick actions (`1×1` to `4×2`).
struct SystemTile: View {
    let stats: SystemStatsSnapshot
    let stayAwakeActive: Bool
    let timerActive: Bool
    let transcribeActive: Bool
    var cols: Int = 1
    var rows: Int = 1

    @ObservedObject private var stayAwake = StayAwakeController.shared
    @ObservedObject private var transcriber = SpeechTranscriber.shared
    @Environment(\.bentoEditMode) private var isBentoEditing

    private var isAwakeOn: Bool { stayAwakeActive || stayAwake.isActive }
    private var isVoiceOn: Bool { transcribeActive || transcriber.isRecording }

    private var cpuFraction: Double {
        min(1, max(0, stats.cpuPercent / 100))
    }

    private var cpuColor: Color {
        if stats.cpuPercent >= 90 { return Tokens.stateCritical }
        if stats.cpuPercent >= 75 { return Tokens.stateWarning }
        return Tokens.accent
    }

    private var memoryColor: Color {
        if stats.memoryFraction >= 0.90 { return Tokens.stateCritical }
        if stats.memoryFraction >= 0.80 { return Tokens.stateWarning }
        return Color(hex: 0x6E9BFF)
    }

    private var headerStatusText: String? {
        if let msg = transcriber.statusMessage, !msg.isEmpty, !isVoiceOn {
            return msg
        }
        if isAwakeOn { return "Screen awake" }
        return nil
    }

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
        .accessibilityLabel("System")
        .accessibilityValue("CPU \(stats.formattedCPU), memory \(stats.formattedMemory)")
    }

    /// 1×1 (inner 120 × 88)
    private var compactBody: some View {
        VStack(alignment: .leading, spacing: 4) {
            headerRow(trailing: "↓\(compactRate(stats.downloadBytesPerSec))")
            miniMetricBar(label: "CPU", value: stats.formattedCPU, fraction: cpuFraction, color: cpuColor)
            miniMetricBar(label: "RAM", value: stats.formattedMemory, fraction: stats.memoryFraction, color: memoryColor)
            Spacer(minLength: 0)
            HStack(spacing: 6) {
                actionButton(symbol: "cup.and.saucer.fill", label: nil, active: isAwakeOn,
                             a11yLabel: isAwakeOn ? "Turn off Stay Awake" : "Keep Mac awake") {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    StayAwakeController.shared.toggle()
                }
                actionButton(symbol: "timer", label: nil, active: timerActive,
                             a11yLabel: timerActive ? "Stop Focus Timer" : "Start 25 minute Focus Timer") {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    timerActive ? TimerControl.stop() : TimerControl.startFocus()
                }
                actionButton(symbol: "waveform", label: nil, active: isVoiceOn,
                             a11yLabel: isVoiceOn ? "Stop Voice Transcribe" : "Start Voice Transcribe") {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    SpeechTranscriber.shared.toggleRecording()
                }
                Spacer(minLength: 0)
            }
        }
    }

    /// 2×1, 3×1, 4×1 (inner 272..576 × 88)
    private var wideRowBody: some View {
        VStack(alignment: .leading, spacing: 4) {
            headerRow(
                statusBadge: headerStatusText,
                trailing: "↓ \(compactRate(stats.downloadBytesPerSec))  ↑ \(compactRate(stats.uploadBytesPerSec))"
            )
            HStack(spacing: 8) {
                cpuMiniCard
                ramMiniCard
            }
            .frame(maxHeight: .infinity)
            labeledActionRow(expandedLabels: cols >= 3)
        }
    }

    /// 1×2 (inner 120 × 208)
    private var tallColumnBody: some View {
        VStack(alignment: .leading, spacing: 5) {
            headerRow(trailing: stats.formattedCPU)
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 7) {
                    ringGauge(percent: Int(stats.cpuPercent.rounded()), color: cpuColor, diameter: 24)
                    VStack(alignment: .leading, spacing: 0) {
                        Text("CPU")
                            .font(Tokens.Typography.caption)
                            .foregroundStyle(Tokens.textSecondary)
                        Text(stats.formattedCPU)
                            .font(Tokens.Typography.value)
                            .monospacedDigit()
                            .foregroundStyle(Tokens.textPrimary)
                    }
                }
                cpuSparkline(height: 15)
                HStack(spacing: 7) {
                    ringGauge(percent: stats.memoryPercent, color: memoryColor, diameter: 24)
                    VStack(alignment: .leading, spacing: 0) {
                        Text("RAM")
                            .font(Tokens.Typography.caption)
                            .foregroundStyle(Tokens.textSecondary)
                        Text(stats.formattedMemory)
                            .font(Tokens.Typography.value)
                            .monospacedDigit()
                            .foregroundStyle(Tokens.textPrimary)
                            .lineLimit(1)
                            .minimumScaleFactor(0.85)
                    }
                }
                segmentedBar(fraction: stats.memoryFraction, segments: 8, color: memoryColor, height: 4)
            }
            networkRow
            Spacer(minLength: 0)
            VStack(spacing: 4) {
                fullWidthActionButton(symbol: "cup.and.saucer.fill", label: isAwakeOn ? "Awake On" : "Awake", active: isAwakeOn,
                                      a11yLabel: isAwakeOn ? "Turn off Stay Awake" : "Keep Mac awake") {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    StayAwakeController.shared.toggle()
                }
                fullWidthActionButton(symbol: "timer", label: timerActive ? "Focus On" : "Focus 25m", active: timerActive,
                                      a11yLabel: timerActive ? "Stop Focus Timer" : "Start 25 minute Focus Timer") {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    timerActive ? TimerControl.stop() : TimerControl.startFocus()
                }
                fullWidthActionButton(symbol: "waveform", label: isVoiceOn ? "Listening" : "Voice", active: isVoiceOn,
                                      a11yLabel: isVoiceOn ? "Stop Voice Transcribe" : "Start Voice Transcribe") {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    SpeechTranscriber.shared.toggleRecording()
                }
            }
        }
    }

    /// 2×2, 3×2, 4×2 (inner 272..576 × 208)
    private var largeBody: some View {
        VStack(alignment: .leading, spacing: 8) {
            headerRow(
                statusBadge: headerStatusText,
                trailing: "↓ \(compactRate(stats.downloadBytesPerSec))  ↑ \(compactRate(stats.uploadBytesPerSec))"
            )
            HStack(spacing: 8) {
                VStack(alignment: .leading, spacing: 8) {
                    HStack(spacing: 8) {
                        ringGauge(percent: Int(stats.cpuPercent.rounded()), color: cpuColor, diameter: 34)
                        VStack(alignment: .leading, spacing: 1) {
                            Text("CPU")
                                .font(Tokens.Typography.caption)
                                .foregroundStyle(Tokens.textSecondary)
                            Text(stats.formattedCPU)
                                .font(.system(size: 14, weight: .bold))
                                .monospacedDigit()
                                .foregroundStyle(Tokens.textPrimary)
                        }
                        Spacer(minLength: 0)
                    }
                    cpuSparkline(height: 52)
                }
                .padding(.horizontal, 9)
                .padding(.vertical, 10)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .center)
                .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.white.opacity(0.045)))

                VStack(alignment: .leading, spacing: 8) {
                    HStack(spacing: 8) {
                        ringGauge(percent: stats.memoryPercent, color: memoryColor, diameter: 34)
                        VStack(alignment: .leading, spacing: 1) {
                            Text("RAM")
                                .font(Tokens.Typography.caption)
                                .foregroundStyle(Tokens.textSecondary)
                            Text(stats.formattedMemory)
                                .font(.system(size: 13, weight: .bold))
                                .monospacedDigit()
                                .foregroundStyle(Tokens.textPrimary)
                                .lineLimit(1)
                                .minimumScaleFactor(0.85)
                        }
                        Spacer(minLength: 0)
                    }
                    VStack(alignment: .leading, spacing: 6) {
                        Text("\(stats.memoryPercent)% pressure")
                            .font(.system(size: 10.5, weight: .medium))
                            .monospacedDigit()
                            .foregroundStyle(Tokens.textSecondary)
                        segmentedBar(fraction: stats.memoryFraction, segments: 10, color: memoryColor, height: 10)
                    }
                }
                .padding(.horizontal, 9)
                .padding(.vertical, 10)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .center)
                .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.white.opacity(0.045)))
            }
            labeledActionRow(expandedLabels: cols >= 3)
        }
    }

    // MARK: - Visual Subviews

    private var cpuMiniCard: some View {
        HStack(spacing: 7) {
            ringGauge(percent: Int(stats.cpuPercent.rounded()), color: cpuColor, diameter: 24)
            VStack(alignment: .leading, spacing: 1) {
                Text("CPU")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(Tokens.textSecondary)
                Text(stats.formattedCPU)
                    .font(.system(size: 11, weight: .bold))
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textPrimary)
            }
            Spacer(minLength: 2)
            cpuSparkline(height: 20)
                .frame(maxWidth: cols >= 3 ? 88 : 42)
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 5)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.white.opacity(0.045)))
    }

    private var ramMiniCard: some View {
        HStack(spacing: 7) {
            ringGauge(percent: stats.memoryPercent, color: memoryColor, diameter: 24)
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 4) {
                    Text("RAM")
                        .font(.system(size: 10, weight: .semibold))
                        .foregroundStyle(Tokens.textSecondary)
                    Spacer(minLength: 2)
                    Text(stats.formattedMemory)
                        .font(.system(size: 10.5, weight: .semibold))
                        .monospacedDigit()
                        .foregroundStyle(Tokens.textPrimary)
                        .lineLimit(1)
                }
                segmentedBar(fraction: stats.memoryFraction, segments: 8, color: memoryColor, height: 5)
            }
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 5)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.white.opacity(0.045)))
    }

    private func ringGauge(percent: Int, color: Color, diameter: CGFloat) -> some View {
        let clamped = min(100, max(0, percent))
        return ZStack {
            Circle().stroke(Tokens.Fill.track, lineWidth: diameter >= 30 ? 3.2 : 2.6)
            Circle()
                .trim(from: 0, to: CGFloat(clamped) / 100)
                .stroke(color, style: StrokeStyle(lineWidth: diameter >= 30 ? 3.2 : 2.6, lineCap: .round))
                .rotationEffect(.degrees(-90))
            Text("\(clamped)")
                .font(.system(size: diameter >= 30 ? 10 : 8.5, weight: .bold))
                .monospacedDigit()
                .foregroundStyle(Tokens.textPrimary)
                .minimumScaleFactor(0.7)
        }
        .frame(width: diameter, height: diameter)
    }

    private func cpuSparkline(height: CGFloat) -> some View {
        let samples = stats.cpuHistory.isEmpty ? [stats.cpuPercent] : stats.cpuHistory
        return GeometryReader { geo in
            let w = max(geo.size.width, 1)
            let h = max(geo.size.height, 1)
            if samples.count >= 2 {
                let step = w / CGFloat(samples.count - 1)
                let points = samples.enumerated().map { idx, val in
                    CGPoint(x: CGFloat(idx) * step, y: h - (CGFloat(min(100, max(2, val))) / 100.0) * (h - 2) - 1)
                }
                ZStack {
                    Path { p in
                        p.move(to: CGPoint(x: points[0].x, y: h))
                        for pt in points { p.addLine(to: pt) }
                        p.addLine(to: CGPoint(x: points.last!.x, y: h))
                        p.closeSubpath()
                    }
                    .fill(LinearGradient(colors: [cpuColor.opacity(0.32), cpuColor.opacity(0.03)], startPoint: .top, endPoint: .bottom))

                    Path { p in
                        p.move(to: points[0])
                        for pt in points.dropFirst() { p.addLine(to: pt) }
                    }
                    .stroke(cpuColor, style: StrokeStyle(lineWidth: 1.5, lineCap: .round, lineJoin: .round))
                }
            } else {
                let bars = 6
                HStack(alignment: .bottom, spacing: 2) {
                    ForEach(0..<bars, id: \.self) { idx in
                        let threshold = Double(idx + 1) / Double(bars)
                        let active = cpuFraction >= threshold - 0.12
                        RoundedRectangle(cornerRadius: 1.5)
                            .fill(active ? cpuColor : Tokens.Fill.track)
                            .frame(height: max(4, h * CGFloat(0.35 + 0.65 * Double(idx + 1) / Double(bars))))
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottom)
            }
        }
        .frame(height: height)
    }

    private func segmentedBar(fraction: Double, segments: Int, color: Color, height: CGFloat = 5) -> some View {
        let clamped = min(1, max(0, fraction))
        let filled = Int((clamped * Double(segments)).rounded())
        return HStack(spacing: 2) {
            ForEach(0..<segments, id: \.self) { idx in
                RoundedRectangle(cornerRadius: 1.5, style: .continuous)
                    .fill(idx < filled ? color : Tokens.Fill.track)
                    .frame(maxWidth: .infinity, minHeight: height, maxHeight: height)
            }
        }
    }

    private func miniMetricBar(label: String, value: String, fraction: Double, color: Color) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 4) {
                Text(label)
                    .font(.system(size: 9.5, weight: .semibold))
                    .foregroundStyle(Tokens.textSecondary)
                Spacer(minLength: 2)
                Text(value)
                    .font(.system(size: 10, weight: .semibold))
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textPrimary)
                    .lineLimit(1)
            }
            GeometryReader { geo in
                ZStack(alignment: .leading) {
                    Capsule().fill(Tokens.Fill.track)
                    Capsule()
                        .fill(color)
                        .frame(width: max(3, geo.size.width * min(1, max(0, fraction))))
                }
            }
            .frame(height: 3.5)
        }
    }

    private func headerRow(statusBadge: String? = nil, trailing: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 6) {
            Text("SYSTEM")
                .font(Tokens.Typography.tileLabel)
                .tracking(0.4)
                .foregroundStyle(Tokens.textSecondary)
                .accessibilityAddTraits(.isHeader)
            if let statusBadge {
                Text(statusBadge)
                    .font(.system(size: 9.5, weight: .semibold))
                    .foregroundStyle(statusBadge.contains("Allow") ? Tokens.stateWarning : Tokens.accent)
                    .lineLimit(1)
            }
            Spacer(minLength: 4)
            Text(trailing)
                .font(.system(size: 10, weight: .medium))
                .monospacedDigit()
                .foregroundStyle(Tokens.textSecondary)
                .lineLimit(1)
        }
        .padding(.trailing, isBentoEditing ? 56 : 0)
        .frame(minHeight: 16)
    }

    private var networkRow: some View {
        HStack(spacing: 4) {
            Text("↓ \(compactRate(stats.downloadBytesPerSec))")
                .lineLimit(1)
            Spacer(minLength: 2)
            Text("↑ \(compactRate(stats.uploadBytesPerSec))")
                .lineLimit(1)
        }
        .font(Tokens.Typography.caption)
        .monospacedDigit()
        .foregroundStyle(Tokens.textSecondary)
    }

    private func labeledActionRow(expandedLabels: Bool) -> some View {
        HStack(spacing: 6) {
            actionButton(
                symbol: "cup.and.saucer.fill",
                label: isAwakeOn ? (expandedLabels ? "Awake On" : "Awake On") : (expandedLabels ? "Stay Awake" : "Awake"),
                active: isAwakeOn,
                fillWidth: true,
                a11yLabel: isAwakeOn ? "Turn off Stay Awake" : "Keep Mac awake"
            ) {
                FeedbackEngine.shared.trigger(.widgetToggle)
                StayAwakeController.shared.toggle()
            }
            actionButton(
                symbol: "timer",
                label: timerActive ? "Focus On" : (expandedLabels ? "Focus 25m" : "Focus"),
                active: timerActive,
                fillWidth: true,
                a11yLabel: timerActive ? "Stop Focus Timer" : "Start 25 minute Focus Timer"
            ) {
                FeedbackEngine.shared.trigger(.widgetToggle)
                timerActive ? TimerControl.stop() : TimerControl.startFocus()
            }
            actionButton(
                symbol: "waveform",
                label: isVoiceOn ? "Listening" : (expandedLabels ? "Voice Note" : "Voice"),
                active: isVoiceOn,
                fillWidth: true,
                a11yLabel: isVoiceOn ? "Stop Voice Transcribe" : "Start Voice Transcribe"
            ) {
                FeedbackEngine.shared.trigger(.widgetToggle)
                SpeechTranscriber.shared.toggleRecording()
            }
        }
    }

    private func compactRate(_ bytesPerSec: Double) -> String {
        let rate = max(0, bytesPerSec)
        if rate < 1024 { return "\(Int(rate.rounded()))B/s" }
        let kb = rate / 1024
        if kb < 1024 { return "\(Int(kb.rounded()))K/s" }
        let mb = kb / 1024
        if mb < 1024 { return String(format: "%.1fM/s", mb) }
        return String(format: "%.1fG/s", mb / 1024)
    }

    private func actionButton(
        symbol: String,
        label: String?,
        active: Bool,
        fillWidth: Bool = false,
        a11yLabel: String,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            HStack(spacing: 5) {
                Image(systemName: symbol)
                    .font(.system(size: 11, weight: .semibold))
                if let label {
                    Text(label)
                        .font(.system(size: 11, weight: .semibold))
                        .lineLimit(1)
                }
            }
            .foregroundStyle(active ? Tokens.notchBg : Tokens.textPrimary)
            .frame(maxWidth: fillWidth ? .infinity : nil)
            .frame(width: fillWidth ? nil : 28, height: 28)
            .padding(.horizontal, fillWidth ? 6 : 0)
            .background(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(active ? Tokens.accent : Tokens.Fill.pill)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .stroke(active ? Color.clear : Tokens.Border.hairline, lineWidth: 0.65)
            )
        }
        .buttonStyle(TactileButtonStyle())
        .accessibilityLabel(a11yLabel)
    }

    private func fullWidthActionButton(
        symbol: String,
        label: String,
        active: Bool,
        a11yLabel: String,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            HStack(spacing: 6) {
                Image(systemName: symbol)
                    .font(.system(size: 10, weight: .semibold))
                Text(label)
                    .font(.system(size: 11, weight: .semibold))
                    .lineLimit(1)
                Spacer(minLength: 0)
            }
            .foregroundStyle(active ? Tokens.notchBg : Tokens.textPrimary)
            .padding(.horizontal, 8)
            .frame(maxWidth: .infinity, minHeight: 22, maxHeight: 22)
            .background(
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .fill(active ? Tokens.accent : Tokens.Fill.pill)
            )
            .overlay(
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .stroke(active ? Color.clear : Tokens.Border.hairline, lineWidth: 0.65)
            )
        }
        .buttonStyle(TactileButtonStyle())
        .accessibilityLabel(a11yLabel)
    }
}

/// Bento tile: active countdown or Pomodoro focus/break cycle (`1×1` to `4×2`).
struct TimerTile: View {
    let snapshot: TimerSnapshot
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
        .accessibilityLabel(snapshot.mode.displayName)
        .accessibilityValue("\(TimerFormat.accessibilityDuration(snapshot.remaining)) remaining")
    }

    /// 1×1 (inner 120 × 88)
    private var compactBody: some View {
        VStack(alignment: .leading, spacing: 4) {
            headerRow
            Text(snapshot.formattedRemaining)
                .font(.system(size: 22, weight: .bold))
                .monospacedDigit()
                .foregroundStyle(snapshot.status == .finished ? Tokens.accent : Tokens.textPrimary)
                .lineLimit(1)
            linearBar
            Spacer(minLength: 0)
            controlsRow(labeled: false)
        }
    }

    /// 2×1, 3×1, 4×1 (inner 272..576 × 88)
    private var wideRowBody: some View {
        VStack(alignment: .leading, spacing: 6) {
            headerRow
            HStack(alignment: .center, spacing: 12) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(snapshot.formattedRemaining)
                        .font(.system(size: 26, weight: .bold))
                        .monospacedDigit()
                        .foregroundStyle(snapshot.status == .finished ? Tokens.accent : Tokens.textPrimary)
                        .lineLimit(1)
                    linearBar
                }
                Spacer(minLength: 4)
                controlsRow(labeled: cols >= 3, compactWidth: true)
            }
            Spacer(minLength: 0)
        }
    }

    /// 1×2 (inner 120 × 208)
    private var tallColumnBody: some View {
        VStack(alignment: .leading, spacing: 8) {
            headerRow
            Spacer(minLength: 0)
            HStack {
                Spacer(minLength: 0)
                ringGauge(diameter: 84, fontSize: 19)
                Spacer(minLength: 0)
            }
            Text(statusSubtitle)
                .font(Tokens.Typography.caption)
                .foregroundStyle(Tokens.textSecondary)
                .frame(maxWidth: .infinity, alignment: .center)
                .lineLimit(1)
            Spacer(minLength: 0)
            controlsRow(labeled: false)
        }
    }

    /// 2×2, 3×2, 4×2 (inner 272..576 × 208)
    private var largeBody: some View {
        VStack(alignment: .leading, spacing: 8) {
            headerRow
            Spacer(minLength: 0)
            HStack(alignment: .center, spacing: 16) {
                ringGauge(diameter: 88, fontSize: 18, showIcon: true)
                VStack(alignment: .leading, spacing: 4) {
                    Text(snapshot.formattedRemaining)
                        .font(.system(size: cols >= 3 ? 38 : 32, weight: .bold))
                        .monospacedDigit()
                        .foregroundStyle(snapshot.status == .finished ? Tokens.accent : Tokens.textPrimary)
                        .lineLimit(1)
                        .minimumScaleFactor(0.8)
                    Text(statusSubtitle)
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textSecondary)
                        .lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            Spacer(minLength: 0)
            controlsRow(labeled: true)
        }
    }

    private var headerRow: some View {
        HStack(alignment: .firstTextBaseline) {
            Text(snapshot.mode.displayName.uppercased())
                .font(Tokens.Typography.tileLabel)
                .tracking(0.4)
                .foregroundStyle(Tokens.textSecondary)
                .accessibilityAddTraits(.isHeader)
            Spacer(minLength: 4)
            if snapshot.mode != .countdown {
                Text("#\(snapshot.cycleCount + 1)")
                    .font(Tokens.Typography.caption)
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textSecondary)
            }
        }
        .padding(.trailing, isBentoEditing ? 56 : 0)
        .frame(minHeight: 16)
    }

    private var statusSubtitle: String {
        switch snapshot.status {
        case .finished: return "Session complete"
        case .paused: return "Paused"
        case .running: return snapshot.mode == .countdown ? "Counting down" : "Cycle #\(snapshot.cycleCount + 1)"
        case .idle: return "Idle"
        }
    }

    private var linearBar: some View {
        GeometryReader { geo in
            ZStack(alignment: .leading) {
                Capsule().fill(Tokens.Fill.track)
                Capsule()
                    .fill(Tokens.accent)
                    .frame(width: max(4, geo.size.width * snapshot.progress))
            }
        }
        .frame(height: 4)
    }

    private func ringGauge(diameter: CGFloat, fontSize: CGFloat, showIcon: Bool = false) -> some View {
        ZStack {
            Circle().stroke(Tokens.Fill.track, lineWidth: 6)
            Circle()
                .trim(from: 0, to: min(1, max(0, snapshot.progress)))
                .stroke(Tokens.accent, style: StrokeStyle(lineWidth: 6, lineCap: .round))
                .rotationEffect(.degrees(-90))
            if showIcon {
                Image(systemName: snapshot.status == .paused ? "pause.fill" : "timer")
                    .font(.system(size: fontSize, weight: .semibold))
                    .foregroundStyle(Tokens.accent)
            } else {
                Text(snapshot.formattedRemaining)
                    .font(.system(size: fontSize, weight: .bold))
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textPrimary)
                    .lineLimit(1)
                    .minimumScaleFactor(0.65)
                    .padding(.horizontal, 8)
            }
        }
        .frame(width: diameter, height: diameter)
    }

    private func controlsRow(labeled: Bool, compactWidth: Bool = false) -> some View {
        HStack(spacing: 6) {
            if snapshot.status != .finished {
                Button {
                    TimerControl.togglePause()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: snapshot.status == .running ? "pause.fill" : "play.fill")
                            .font(.system(size: 11, weight: .semibold))
                        if labeled {
                            Text(snapshot.status == .running ? "Pause" : "Resume")
                                .font(.system(size: 11, weight: .semibold))
                        }
                    }
                    .foregroundStyle(Tokens.notchBg)
                    .frame(maxWidth: labeled && !compactWidth ? .infinity : nil)
                    .frame(width: labeled ? nil : 28, height: 28)
                    .padding(.horizontal, labeled ? 10 : 0)
                    .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Tokens.accent))
                }
                .buttonStyle(.plain)
                .accessibilityLabel(snapshot.status == .running ? "Pause timer" : "Resume timer")
            }

            if snapshot.mode != .countdown {
                Button {
                    TimerControl.advance()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "forward.end.fill")
                            .font(.system(size: 11, weight: .semibold))
                        if labeled {
                            Text("Next")
                                .font(.system(size: 11, weight: .semibold))
                        }
                    }
                    .foregroundStyle(Tokens.textPrimary)
                    .frame(maxWidth: labeled && !compactWidth ? .infinity : nil)
                    .frame(width: labeled ? nil : 28, height: 28)
                    .padding(.horizontal, labeled ? 10 : 0)
                    .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Tokens.Fill.tile))
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Next Pomodoro phase")
            }

            if !labeled { Spacer(minLength: 0) }

            Button {
                TimerControl.stop()
            } label: {
                HStack(spacing: 4) {
                    Image(systemName: "xmark")
                        .font(.system(size: 11, weight: .semibold))
                    if labeled {
                        Text("Stop")
                            .font(.system(size: 11, weight: .semibold))
                    }
                }
                .foregroundStyle(Tokens.textSecondary)
                .frame(maxWidth: labeled && !compactWidth ? .infinity : nil)
                .frame(width: labeled ? nil : 28, height: 28)
                .padding(.horizontal, labeled ? 10 : 0)
                .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Tokens.Fill.tile))
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Stop timer")
        }
    }
}

/// Bento tile: live Speech transcription and quick copy (`1×1` to `4×2`).
struct TranscribeTile: View {
    let isRecording: Bool
    let transcript: String
    var cols: Int = 1
    var rows: Int = 1
    @Environment(\.bentoEditMode) private var isBentoEditing

    private var lineLimit: Int {
        if rows >= 2 && cols >= 2 { return 7 }
        if rows >= 2 { return 7 }
        return cols >= 2 ? 2 : 2
    }

    var body: some View {
        VStack(alignment: .leading, spacing: rows >= 2 ? 8 : 4) {
            HStack(alignment: .firstTextBaseline) {
                Text("VOICE")
                    .font(Tokens.Typography.tileLabel)
                    .tracking(0.4)
                    .foregroundStyle(Tokens.textSecondary)
                    .accessibilityAddTraits(.isHeader)
                Spacer(minLength: 4)
                HStack(spacing: 4) {
                    if isRecording {
                        Circle()
                            .fill(Tokens.stateCritical)
                            .frame(width: 6, height: 6)
                    }
                    Text(isRecording ? "REC" : "READY")
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(isRecording ? Tokens.stateCritical : Tokens.accent)
                }
            }
            .padding(.trailing, isBentoEditing ? 56 : 0)
            .frame(minHeight: 16)

            Group {
                if rows >= 2 && cols >= 2 {
                    Text(transcript.isEmpty ? (isRecording ? "Listening for speech…" : "Press Record to start transcribing.") : transcript)
                        .font(.system(size: 12))
                        .foregroundStyle(transcript.isEmpty ? Tokens.textSecondary : Tokens.textPrimary)
                        .lineLimit(lineLimit)
                        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                        .padding(8)
                        .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.white.opacity(0.04)))
                } else {
                    Text(transcript.isEmpty ? (isRecording ? "Listening…" : "No text yet") : transcript)
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(transcript.isEmpty ? Tokens.textSecondary : Tokens.textPrimary)
                        .lineLimit(lineLimit)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
            }

            if !(rows >= 2 && cols >= 2) {
                Spacer(minLength: 0)
            }

            HStack(spacing: 6) {
                let labeled = cols >= 2
                Button {
                    SpeechTranscriber.shared.toggleRecording()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: isRecording ? "stop.fill" : "mic.fill")
                            .font(.system(size: 11, weight: .semibold))
                        if labeled {
                            Text(isRecording ? "Stop" : "Record")
                                .font(.system(size: 11, weight: .semibold))
                        }
                    }
                    .foregroundStyle(Tokens.notchBg)
                    .frame(maxWidth: labeled ? .infinity : nil)
                    .frame(width: labeled ? nil : 28, height: 28)
                    .padding(.horizontal, labeled ? 8 : 0)
                    .background(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .fill(isRecording ? Tokens.stateCritical : Tokens.textPrimary)
                    )
                }
                .buttonStyle(TactileButtonStyle())
                .accessibilityLabel(isRecording ? "Stop recording" : "Start recording")

                Button {
                    SpeechTranscriber.shared.copyTranscript()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "doc.on.doc")
                            .font(.system(size: 11, weight: .semibold))
                        if labeled {
                            Text("Copy")
                                .font(.system(size: 11, weight: .semibold))
                        }
                    }
                    .foregroundStyle(Tokens.textPrimary)
                    .frame(maxWidth: labeled ? .infinity : nil)
                    .frame(width: labeled ? nil : 28, height: 28)
                    .padding(.horizontal, labeled ? 8 : 0)
                    .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Tokens.Fill.pill))
                    .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).stroke(Tokens.Border.hairline, lineWidth: 0.65))
                }
                .buttonStyle(TactileButtonStyle())
                .disabled(transcript.isEmpty)
                .accessibilityLabel("Copy transcript")

                if !labeled { Spacer(minLength: 0) }

                Button {
                    SpeechTranscriber.shared.clear()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "xmark")
                            .font(.system(size: 11, weight: .semibold))
                        if labeled {
                            Text("Clear")
                                .font(.system(size: 11, weight: .semibold))
                        }
                    }
                    .foregroundStyle(Tokens.textSecondary)
                    .frame(maxWidth: labeled && rows >= 2 ? .infinity : nil)
                    .frame(width: labeled ? (rows >= 2 ? nil : 64) : 28, height: 28)
                    .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Tokens.Fill.pill))
                    .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).stroke(Tokens.Border.hairline, lineWidth: 0.65))
                }
                .buttonStyle(TactileButtonStyle())
                .accessibilityLabel("Close voice tile")
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Voice Transcribe")
        .accessibilityValue(isRecording ? "Recording" : transcript)
    }
}
