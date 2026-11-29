import SwiftUI
import UfuqCore

/// How the open panel's body is drawn.
enum PanelSurface {
    /// Liquid Glass on macOS 26, a dark material on 14–15; continuously tinted via `glassAmount`.
    case glass
    /// Solid black: Reduce Transparency, Increase Contrast, `glassAmount <= 0.02`, and snapshot tests.
    case solid
}

/// Outer shell silhouette with optional concave top-corner ears.
struct EaredNotchShape: Shape {
    var bottomRadius: CGFloat
    var earRadius: CGFloat
    var lean: CGFloat = 0
    var skew: CGFloat = 0
    var bulge: CGFloat = 0

    var animatableData: AnimatablePair<
        AnimatablePair<CGFloat, CGFloat>,
        AnimatablePair<CGFloat, AnimatablePair<CGFloat, CGFloat>>
    > {
        get {
            AnimatablePair(
                AnimatablePair(bottomRadius, earRadius),
                AnimatablePair(lean, AnimatablePair(skew, bulge))
            )
        }
        set {
            bottomRadius = newValue.first.first
            earRadius = newValue.first.second
            lean = newValue.second.first
            skew = newValue.second.second.first
            bulge = newValue.second.second.second
        }
    }

    func path(in rect: CGRect) -> Path {
        JellyShape(
            width: rect.width,
            height: rect.height,
            bottomRadius: bottomRadius,
            lean: lean,
            skew: skew,
            bulge: bulge,
            earRadius: earRadius
        ).path(in: rect)
    }
}

/// The open panel, design canvas option A: the collapsed wings stay in the top strip;
/// below it Prayer and AI are tall tiles and the small tiles stack in columns of two.
struct ExpandedView: View {
    let content: BentoContent
    let layout: WingLayout
    let centerGap: CGFloat
    let stripHeight: CGFloat
    @Binding var focusedTile: BentoTileID
    let focusToken: Int
    /// Nil follows the accessibility settings and Black↔Glass slider.
    var surface: PanelSurface?
    /// False only in snapshot tests: `ImageRenderer` does not draw AppKit-backed focusable views.
    var focusable = true
    var earRadius: CGFloat = 0
    /// True in standalone previews/snapshots; false inside `NotchRootView` where the unified morphing shell draws the background.
    var drawsBackground = true
    var isCustomizing: Binding<Bool> = .constant(false)
    var onUpdateWidgetPreferences: ((BentoWidgetPreferences) -> Void)? = nil
    var onEscape: () -> Void = {}

    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency
    @Environment(\.colorSchemeContrast) private var contrast
    @AppStorage(AppSettings.glassAmountKey) private var storedGlassAmount = UfuqGlassMix.defaultAmount
    @AppStorage(AppSettings.shapeStyleKey) private var shapeStyleRaw = UfuqShapeStyle.standard.rawValue
    @AppStorage(AppSettings.accentKey) private var accentRaw = UfuqAccent.emerald.rawValue
    @FocusState private var keyFocus: BentoTileID?
    @AccessibilityFocusState private var voiceOverFocus: BentoTileID?
    @ObservedObject private var tray = TrayController.shared
    @FocusState private var trayFocus: UUID?

    private var resolvedGlassAmount: Double {
        if UserDefaults.standard.object(forKey: AppSettings.glassAmountKey) != nil {
            return UfuqGlassMix.clamp(storedGlassAmount)
        }
        return AppSettings.glassAmount
    }

    private var resolvedShapeStyle: UfuqShapeStyle {
        UfuqShapeStyle(rawValue: shapeStyleRaw) ?? .standard
    }

    private var resolvedAccent: Color {
        Color(hex: (UfuqAccent(rawValue: accentRaw) ?? .emerald).hex)
    }

    private var resolvedSurface: PanelSurface {
        if let surface { return surface }
        if reduceTransparency || contrast == .increased || UfuqGlassMix.isSolid(resolvedGlassAmount) {
            return .solid
        }
        return .glass
    }

    var body: some View {
        VStack(spacing: 0) {
            strip
            VStack(spacing: BentoLayout.gap) {
                if isCustomizing.wrappedValue {
                    WidgetCustomizerView(
                        preferences: content.widgetPreferences,
                        accent: resolvedAccent,
                        onUpdate: { prefs in
                            onUpdateWidgetPreferences?(prefs)
                        },
                        onDone: { isCustomizing.wrappedValue = false }
                    )
                } else {
                    tiles
                    if tray.isRowShown {
                        TrayRow(tray: tray, focus: $trayFocus, focusable: focusable, accent: resolvedAccent)
                    }
                }
            }
            .padding(BentoLayout.padding)
        }
        .background(
            Group {
                if drawsBackground {
                    PanelBody(
                        surface: resolvedSurface,
                        glassAmount: resolvedGlassAmount,
                        bottomRadius: CGFloat(resolvedShapeStyle.expandedRadius),
                        earRadius: earRadius,
                        bordered: contrast == .increased
                    )
                }
            }
        )
        .environment(\.colorScheme, .dark)
        .trayDrop(tray)
        .onAppear { requestFocus() }
        .onDisappear { tray.wantsFocus = false; tray.revealed = false }
        .onChange(of: focusToken) { _, _ in requestFocus() }
        .onChange(of: keyFocus) { _, tile in
            if let tile {
                focusedTile = tile
                tray.wantsFocus = false
            }
        }
        .onExitCommand { onEscape() }
    }

    /// The collapsed wings, lined up with the tiles' text below them, plus an optional customize button.
    private var strip: some View {
        ZStack {
            if resolvedSurface == .glass && centerGap > 24 {
                // Keep the hardware camera housing pitch black even at 100% Liquid Glass.
                UnevenRoundedRectangle(
                    topLeadingRadius: 0,
                    bottomLeadingRadius: 12,
                    bottomTrailingRadius: 12,
                    topTrailingRadius: 0,
                    style: .continuous
                )
                .fill(Tokens.notchBg)
                .frame(width: centerGap, height: stripHeight)
            }
            HStack(spacing: 4) {
                CollapsedView(layout: layout, centerGap: centerGap)
                if onUpdateWidgetPreferences != nil {
                    Button {
                        FeedbackEngine.shared.trigger(.widgetToggle)
                        if tray.isRowShown && tray.items.isEmpty {
                            tray.revealed = false
                        } else {
                            tray.revealed.toggle()
                        }
                    } label: {
                        ZStack(alignment: .topTrailing) {
                            Image(systemName: tray.isRowShown ? "tray.and.arrow.down.fill" : "tray.fill")
                                .font(.system(size: 12, weight: .semibold))
                                .foregroundStyle(tray.isRowShown ? resolvedAccent : Tokens.textSecondary)
                                .frame(width: 28, height: 28)
                                .contentShape(Rectangle())
                            if !tray.items.isEmpty {
                                Text("\(min(tray.items.count, 99))")
                                    .font(.system(size: 9, weight: .bold))
                                    .monospacedDigit()
                                    .foregroundStyle(Tokens.notchBg)
                                    .padding(.horizontal, 4)
                                    .frame(minWidth: 14, minHeight: 14)
                                    .background(Capsule().fill(resolvedAccent))
                                    .offset(x: 2, y: 1)
                            }
                        }
                    }
                    .buttonStyle(.plain)
                    .help(tray.isRowShown ? "Hide file shelf" : "Show file shelf")
                    .accessibilityLabel(tray.isRowShown ? "Hide file shelf" : "Show file shelf")

                    Button {
                        FeedbackEngine.shared.trigger(.widgetToggle)
                        isCustomizing.wrappedValue.toggle()
                    } label: {
                        Image(systemName: isCustomizing.wrappedValue ? "checkmark.circle.fill" : "slider.horizontal.3")
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(isCustomizing.wrappedValue ? resolvedAccent : Tokens.textSecondary)
                            .frame(width: 28, height: 28)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .help(isCustomizing.wrappedValue ? "Done customizing widgets" : "Customize widgets")
                    .accessibilityLabel(isCustomizing.wrappedValue ? "Done customizing widgets" : "Customize widgets")
                }
            }
            .padding(.horizontal, 8)
        }
        .frame(height: stripHeight)
    }

    private var tiles: some View {
        HStack(alignment: .top, spacing: BentoLayout.gap) {
            if content.showsPrayerTile {
                tile(.prayer, width: BentoLayout.prayerWidth, height: BentoLayout.bodyHeight) {
                    PrayerTile(snapshot: content.snapshot, now: content.now, accent: resolvedAccent)
                }
            }
            if content.showsAITile {
                tile(.ai, width: BentoLayout.aiWidth, height: BentoLayout.bodyHeight) {
                    AITile(rows: content.ai)
                }
            }
            ForEach(Array(smallColumns.enumerated()), id: \.offset) { _, column in
                VStack(spacing: BentoLayout.gap) {
                    ForEach(column) { id in
                        tile(id, width: BentoLayout.smallWidth,
                             height: column.count == 1 ? BentoLayout.bodyHeight : BentoLayout.rowHeight) {
                            smallTile(id)
                        }
                    }
                }
            }
            if !content.showsPrayerTile && !content.showsAITile && smallColumns.isEmpty {
                VStack(spacing: 8) {
                    Text("All widgets hidden")
                        .font(Tokens.Typography.value)
                        .foregroundStyle(Tokens.textSecondary)
                    if onUpdateWidgetPreferences != nil {
                        Button("Customize widgets") {
                            isCustomizing.wrappedValue = true
                        }
                        .buttonStyle(.bordered)
                    }
                }
                .frame(width: 296, height: BentoLayout.bodyHeight)
            }
        }
    }

    private var smallColumns: [[BentoTileID]] {
        let small = content.smallTiles
        return stride(from: 0, to: small.count, by: BentoLayout.smallTilesPerColumn).map {
            Array(small[$0..<min($0 + BentoLayout.smallTilesPerColumn, small.count)])
        }
    }

    @ViewBuilder
    private func smallTile(_ id: BentoTileID) -> some View {
        switch id {
        case .battery:
            if let battery = content.battery { BatteryTile(status: battery) }
        case .agents:
            AgentsTile(sessions: content.agents, now: content.now)
        case .actions:
            ActionsTile(builds: content.actions, now: content.now)
        case .meetings:
            MeetingsTile(
                meeting: content.meeting,
                devices: content.mediaDevices,
                isDNDActive: content.isDNDActive,
                now: content.now)
        case .timer:
            if let timer = content.timer { TimerTile(snapshot: timer) }
        case .transcribe:
            TranscribeTile(isRecording: content.transcribeActive, transcript: content.transcript)
        case .system:
            if let stats = content.systemStats {
                SystemTile(
                    stats: stats,
                    stayAwakeActive: content.stayAwakeActive,
                    timerActive: content.timer != nil,
                    transcribeActive: content.transcribeActive)
            }
        case .nowPlaying:
            if let nowPlaying = content.nowPlaying { NowPlayingTile(track: nowPlaying, now: content.now) }
        case .clipboard:
            ClipboardTile(items: content.clipboard, accent: resolvedAccent)
        case .prayer, .ai:
            EmptyView()
        }
    }

    private func tile<Content: View>(
        _ id: BentoTileID, width: CGFloat, height: CGFloat, @ViewBuilder content: () -> Content
    ) -> some View {
        let tileRadius = max(8, CGFloat(resolvedShapeStyle.expandedRadius) - BentoLayout.padding)
        let shape = RoundedRectangle(cornerRadius: tileRadius, style: .continuous)
        let rimOpacity = resolvedSurface == .glass ? 0.08 * resolvedGlassAmount : 0
        return content()
            .padding(BentoLayout.tilePadding)
            .frame(width: width, height: height, alignment: .topLeading)
            .background(shape.fill(resolvedSurface == .solid ? Tokens.cardBg : Tokens.Fill.tile))
            .overlay(shape.stroke(Color.white.opacity(rimOpacity), lineWidth: 0.75))
            .overlay(shape.stroke(Tokens.textPrimary, lineWidth: 2).opacity(keyFocus == id ? 1 : 0))
            .contentShape(shape)
            .modifier(TileFocus(
                enabled: focusable, id: id, keyFocus: $keyFocus, voiceOverFocus: $voiceOverFocus,
                onSpace: {
                    guard id == .nowPlaying, let track = self.content.nowPlaying,
                          let command = NowPlayingFormat.command(for: .space, track: track, at: self.content.now)
                    else { return .ignored }
                    NowPlayingControl.send(command)
                    return .handled
                },
                onArrow: { delta in
                    if id == .nowPlaying, let track = self.content.nowPlaying,
                       let command = NowPlayingFormat.command(
                           for: delta < 0 ? .left : .right, track: track, at: self.content.now) {
                        NowPlayingControl.send(command)
                        return .handled
                    }
                    return move(from: id, by: delta)
                },
                onReturn: {
                    if id == .meetings,
                       let meeting = self.content.meeting,
                       meeting.canJoin(at: self.content.now),
                       let url = meeting.joinURL {
                        NSWorkspace.shared.open(url)
                        return .handled
                    }
                    return .ignored
                }))
    }

    private func requestFocus() {
        // ⌥⇧T and the Services item ask for the tray row; keep asking until the user picks a tile.
        if tray.wantsFocus, tray.isRowShown, focusable {
            trayFocus = tray.items.first?.id ?? TrayFocus.zoneID
            return
        }
        guard let fallback = content.tileOrder.first else {
            keyFocus = nil
            voiceOverFocus = nil
            return
        }
        let tile = content.tileOrder.contains(focusedTile) ? focusedTile : fallback
        keyFocus = tile
        voiceOverFocus = tile
    }

    private func move(from id: BentoTileID, by delta: Int) -> KeyPress.Result {
        let order = content.tileOrder
        guard let index = order.firstIndex(of: id) else { return .ignored }
        keyFocus = order[(index + delta + order.count) % order.count]
        return .handled
    }
}

/// Keyboard and VoiceOver focus for one tile; ←/→ move to the neighbour (or seek Now Playing).
private struct TileFocus: ViewModifier {
    let enabled: Bool
    let id: BentoTileID
    var keyFocus: FocusState<BentoTileID?>.Binding
    var voiceOverFocus: AccessibilityFocusState<BentoTileID?>.Binding
    let onSpace: () -> KeyPress.Result
    let onArrow: (Int) -> KeyPress.Result
    let onReturn: () -> KeyPress.Result

    func body(content: Content) -> some View {
        if enabled {
            content
                .focusable()
                .focusEffectDisabled()
                .focused(keyFocus, equals: id)
                .accessibilityFocused(voiceOverFocus, equals: id)
                .onKeyPress(.space) { onSpace() }
                .onKeyPress(.rightArrow) { onArrow(1) }
                .onKeyPress(.leftArrow) { onArrow(-1) }
                .onKeyPress(.return) { onReturn() }
        } else {
            content
        }
    }
}

/// The unified shell: continuous Black (0.0) ↔ Liquid Glass (1.0) with concave top ears and rounded bottom corners.
struct PanelBody: View {
    let surface: PanelSurface
    let glassAmount: Double
    let bottomRadius: CGFloat
    let earRadius: CGFloat
    let bordered: Bool
    var lean: CGFloat = 0
    var skew: CGFloat = 0
    var bulge: CGFloat = 0

    private var shape: EaredNotchShape {
        EaredNotchShape(
            bottomRadius: bottomRadius,
            earRadius: earRadius,
            lean: lean,
            skew: skew,
            bulge: bulge
        )
    }

    private var blackOverlay: Color {
        Color.black.opacity(UfuqGlassMix.overlayBlackOpacity(for: glassAmount))
    }

    var body: some View {
        let rimOpacity = surface == .glass ? 0.14 * UfuqGlassMix.clamp(glassAmount) : 0
        fill
            .overlay(shape.stroke(Color.white.opacity(rimOpacity), lineWidth: 0.75))
            .overlay(shape.stroke(Tokens.textMuted, lineWidth: bordered ? 1 : 0))
    }

    @ViewBuilder
    private var fill: some View {
        switch surface {
        case .solid:
            shape.fill(Tokens.notchBg)
        case .glass:
            #if compiler(>=6.2)
            if #available(macOS 26.0, *) {
                Color.clear
                    .glassEffect(.regular.tint(Tokens.Fill.glassTint), in: shape)
                    .overlay(shape.fill(blackOverlay))
            } else {
                material
            }
            #else
            material
            #endif
        }
    }

    /// macOS 14–15: a dark material with the same continuous black tint.
    private var material: some View {
        shape.fill(.regularMaterial).overlay(shape.fill(blackOverlay))
    }
}

/// In-notch Bento widget customizer: toggle primary/small tiles and reorder small widget slots live.
private struct WidgetCustomizerView: View {
    let preferences: BentoWidgetPreferences
    let accent: Color
    let onUpdate: (BentoWidgetPreferences) -> Void
    let onDone: () -> Void

    private var normalized: BentoWidgetPreferences {
        preferences.normalized()
    }

    private var activeCount: Int {
        BentoWidgetID.allCases.filter { normalized.isVisible($0) }.count
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                VStack(alignment: .leading, spacing: 2) {
                    HStack(spacing: 6) {
                        Text("CUSTOMIZE NOTCH")
                            .font(Tokens.Typography.tileLabel)
                            .tracking(0.4)
                            .foregroundStyle(Tokens.textSecondary)
                        Text("\(activeCount) of \(BentoWidgetID.allCases.count) active")
                            .font(.system(size: 10, weight: .semibold))
                            .monospacedDigit()
                            .foregroundStyle(accent)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(Capsule().fill(accent.opacity(0.16)))
                    }
                    Text("Add, remove, or reorder Bento tiles")
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textMuted)
                }
                Spacer()
                HStack(spacing: 6) {
                    primaryChip(.prayer)
                    primaryChip(.ai)
                }
                if !normalized.hidden.isEmpty {
                    Button("Show All") {
                        FeedbackEngine.shared.trigger(.widgetToggle)
                        var next = normalized
                        next.hidden.removeAll()
                        onUpdate(next)
                    }
                    .buttonStyle(.plain)
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(accent)
                    .padding(.horizontal, 10)
                    .frame(height: 28)
                    .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(accent.opacity(0.14)))
                    .accessibilityLabel("Show all hidden widgets")
                }
                Button("Reset") {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    onUpdate(.default)
                }
                .buttonStyle(.plain)
                .font(Tokens.Typography.caption)
                .foregroundStyle(Tokens.textSecondary)
                .padding(.horizontal, 10)
                .frame(height: 28)
                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Tokens.Fill.tile))
                .accessibilityLabel("Reset widget layout to default")

                Button("Done", action: onDone)
                    .buttonStyle(.plain)
                    .font(Tokens.Typography.value)
                    .foregroundStyle(Tokens.notchBg)
                    .padding(.horizontal, 12)
                    .frame(height: 28)
                    .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(accent))
                    .accessibilityLabel("Done customizing widgets")
            }

            LazyVGrid(
                columns: [GridItem(.flexible(), spacing: 8), GridItem(.flexible(), spacing: 8), GridItem(.flexible(), spacing: 8)],
                spacing: 8
            ) {
                let order = normalized.smallOrder
                ForEach(Array(order.enumerated()), id: \.element) { index, widget in
                    smallSlotCard(widget: widget, index: index, total: order.count)
                }
            }
        }
        .frame(width: BentoLayout.customizerWidth - 2 * BentoLayout.padding, height: BentoLayout.bodyHeight, alignment: .top)
    }

    private func primaryChip(_ widget: BentoWidgetID) -> some View {
        let visible = normalized.isVisible(widget)
        return Button {
            FeedbackEngine.shared.trigger(.widgetToggle)
            var next = normalized
            next.toggle(widget)
            onUpdate(next)
        } label: {
            HStack(spacing: 5) {
                Image(systemName: visible ? "checkmark.circle.fill" : "plus.circle")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(visible ? accent : Tokens.textMuted)
                Image(systemName: widget.symbolName)
                    .font(.system(size: 10, weight: .semibold))
                Text(widget.displayName)
                    .font(Tokens.Typography.caption)
            }
            .foregroundStyle(visible ? Tokens.textPrimary : Tokens.textMuted)
            .padding(.horizontal, 8)
            .frame(height: 28)
            .background(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(visible ? accent.opacity(0.20) : Tokens.Fill.tile.opacity(0.7))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .strokeBorder(
                        visible ? accent.opacity(0.55) : Tokens.textMuted.opacity(0.35),
                        style: visible ? StrokeStyle(lineWidth: 1) : StrokeStyle(lineWidth: 1, dash: [3, 3])
                    )
            )
        }
        .buttonStyle(.plain)
        .accessibilityLabel("\(widget.displayName), \(visible ? "visible" : "hidden")")
    }

    private func smallSlotCard(widget: BentoWidgetID, index: Int, total: Int) -> some View {
        let visible = normalized.isVisible(widget)
        return HStack(spacing: 4) {
            Button {
                FeedbackEngine.shared.trigger(.widgetToggle)
                var next = normalized
                next.toggle(widget)
                onUpdate(next)
            } label: {
                HStack(spacing: 6) {
                    Image(systemName: visible ? "checkmark.circle.fill" : "plus.circle")
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(visible ? accent : Tokens.textMuted)
                    Image(systemName: widget.symbolName)
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(visible ? Tokens.textPrimary : Tokens.textMuted)
                        .frame(width: 14)
                    Text(widget.displayName)
                        .font(Tokens.Typography.value)
                        .foregroundStyle(visible ? Tokens.textPrimary : Tokens.textMuted)
                        .lineLimit(1)
                    if visible {
                        let visibleIndex = normalized.smallOrder
                            .filter { normalized.isVisible($0) }
                            .firstIndex(of: widget)
                        if let visibleIndex {
                            Text("#\(visibleIndex + 1)")
                                .font(.system(size: 9, weight: .semibold))
                                .monospacedDigit()
                                .foregroundStyle(accent)
                                .padding(.horizontal, 4)
                                .padding(.vertical, 1)
                                .background(Capsule().fill(accent.opacity(0.16)))
                        }
                    }
                }
                .frame(maxWidth: .infinity, minHeight: 28, alignment: .leading)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel("\(widget.displayName), \(visible ? "active" : "hidden")")

            Button {
                FeedbackEngine.shared.trigger(.widgetToggle)
                var next = normalized
                next.moveSmall(widget, by: -1)
                onUpdate(next)
            } label: {
                Image(systemName: "chevron.left")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(index > 0 ? Tokens.textSecondary : Tokens.textMuted.opacity(0.35))
                    .frame(width: 28, height: 28)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .disabled(index == 0)
            .accessibilityLabel("Move \(widget.displayName) earlier")

            Button {
                FeedbackEngine.shared.trigger(.widgetToggle)
                var next = normalized
                next.moveSmall(widget, by: 1)
                onUpdate(next)
            } label: {
                Image(systemName: "chevron.right")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(index < total - 1 ? Tokens.textSecondary : Tokens.textMuted.opacity(0.35))
                    .frame(width: 28, height: 28)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .disabled(index == total - 1)
            .accessibilityLabel("Move \(widget.displayName) later")
        }
        .padding(.horizontal, 8)
        .frame(height: 46)
        .background(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(Tokens.Fill.tile)
                .opacity(visible ? 1 : 0.52)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(
                    visible ? accent.opacity(0.42) : Tokens.textMuted.opacity(0.28),
                    style: visible ? StrokeStyle(lineWidth: 1) : StrokeStyle(lineWidth: 1, dash: [3, 3])
                )
        )
    }
}

/// Uppercase tile heading with an optional trailing value.
private struct TileLabel: View {
    let title: String
    var trailing: String?

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 4) {
            Text(title.uppercased())
                .font(Tokens.Typography.tileLabel)
                .tracking(0.4)
                .foregroundStyle(Tokens.textSecondary)
                .accessibilityAddTraits(.isHeader)
            Spacer(minLength: 4)
            if let trailing {
                Text(trailing)
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(Tokens.textSecondary)
                    .lineLimit(1)
            }
        }
        .frame(minHeight: 16)
    }
}

// MARK: - Prayer

struct PrayerTile: View {
    let snapshot: PrayerSnapshot?
    let now: Date
    var accent: Color = Tokens.accentPrayer

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            TileLabel(title: "Prayer", trailing: snapshot?.locationName)
            if let snapshot {
                countdown(snapshot)
                Spacer(minLength: 0)
                times(snapshot)
            } else {
                Spacer(minLength: 0)
                Text("Prayer times unavailable")
                    .font(Tokens.Typography.collapsed)
                    .foregroundStyle(Tokens.textSecondary)
                Spacer(minLength: 0)
            }
        }
    }

    private func countdown(_ snapshot: PrayerSnapshot) -> some View {
        let next = snapshot.next
        let remaining = next.remaining(from: now)
        return VStack(alignment: .leading, spacing: 0) {
            Text("\(next.displayName) in")
                .font(Tokens.Typography.collapsed)
                .foregroundStyle(accent)
            Text(Self.countdownText(remaining))
                .font(Tokens.Typography.countdown)
                .monospacedDigit()
                .foregroundStyle(Tokens.textPrimary)
                .lineLimit(1)
                .minimumScaleFactor(0.7)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(next.displayName) in \(PrayerFormat.spoken(remaining)), \(snapshot.locationName)")
    }

    /// Two columns, three rows: Subuh Terbit / Dzuhur Ashar / Maghrib Isya.
    private func times(_ snapshot: PrayerSnapshot) -> some View {
        let pairs = stride(from: 0, to: snapshot.today.count, by: 2).map {
            Array(snapshot.today[$0..<min($0 + 2, snapshot.today.count)])
        }
        return Grid(horizontalSpacing: 4, verticalSpacing: 4) {
            ForEach(Array(pairs.enumerated()), id: \.offset) { _, pair in
                GridRow {
                    ForEach(pair, id: \.prayer) { slot in
                        timeCell(slot, snapshot: snapshot)
                    }
                }
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Today")
    }

    private func timeCell(_ slot: SlotTime, snapshot: PrayerSnapshot) -> some View {
        let isNext = snapshot.nextSlot == slot.prayer
        let name = slot.prayer == .dzuhur && snapshot.date.isFriday ? "Jumat" : slot.prayer.displayName
        let time = PrayerFormat.clock(slot.time, in: snapshot.timeZone)
        return HStack(spacing: 4) {
            Text(name)
                .font(Tokens.Typography.caption)
                .foregroundStyle(isNext ? accent : Tokens.textSecondary)
                .lineLimit(1)
                .fixedSize()
            Spacer(minLength: 0)
            Text(time)
                .font(Tokens.Typography.value)
                .monospacedDigit()
                .foregroundStyle(Tokens.textPrimary)
                .lineLimit(1)
                .fixedSize() // a time must never truncate ("17:…"); the 94 pt cell fits name + time
        }
        .padding(.horizontal, 4)
        .frame(maxWidth: .infinity, minHeight: 20, maxHeight: 20)
        .background(
            RoundedRectangle(cornerRadius: 4, style: .continuous)
                .fill(isNext ? accent.opacity(0.18) : Color.clear))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(name) \(time)")
        .accessibilityValue(isNext ? "next" : "")
    }

    /// "1:05:09" or "5:09" under an hour.
    static func countdownText(_ interval: TimeInterval) -> String {
        let total = Int(max(0, interval).rounded(.down))
        let h = total / 3600
        let m = (total % 3600) / 60
        let s = total % 60
        return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%d:%02d", m, s)
    }
}

// MARK: - AI usage

struct AITile: View {
    let rows: [AIUsageRow]

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            TileLabel(title: "AI usage")
            if rows.isEmpty {
                Spacer(minLength: 0)
                VStack(alignment: .leading, spacing: 4) {
                    Text("No usage yet")
                        .font(Tokens.Typography.collapsed)
                        .foregroundStyle(Tokens.textPrimary)
                    Text("Claude, Codex and Antigravity limits show here.")
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textSecondary)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .accessibilityElement(children: .combine)
                Spacer(minLength: 0)
            } else {
                VStack(alignment: .leading, spacing: rows.contains(where: { $0.secondaryDetail != nil }) ? 6 : 8) {
                    ForEach(rows.prefix(4)) { row in
                        AIRowView(row: row)
                    }
                }
                Spacer(minLength: 0)
            }
        }
    }
}

private struct AIRowView: View {
    let row: AIUsageRow

    private var percent: Int { Int((min(max(row.fraction, 0), 1) * 100).rounded(.down)) }
    /// Token and unavailable rows never use the amber or red levels.
    private var level: UsageLevel { showsArc ? UsageThresholds.default.level(for: row.fraction) : .normal }

    private var ringText: String {
        if let tokens = row.tokens { return TokenFormat.compact(tokens) }
        return row.isUnavailable ? "—" : "\(percent)"
    }

    private var ringColor: Color {
        switch level {
        case .critical: return Tokens.stateCritical
        case .warning: return Tokens.stateWarning
        default:
            switch row.provider {
            case .claude: return Tokens.providerClaude
            case .codex: return Tokens.providerCodex
            case .antigravity: return Tokens.providerAntigravity
            }
        }
    }

    private var isTokenRow: Bool { row.tokens != nil }
    private var showsArc: Bool { !isTokenRow && !row.isUnavailable }

    private var accessibilityValueText: String {
        if !row.accessibilityValue.isEmpty { return row.accessibilityValue }
        return "\(percent) percent of the 5-hour limit. \(row.detail)"
    }

    var body: some View {
        HStack(spacing: 8) {
            ZStack {
                Circle().stroke(Tokens.Fill.track, lineWidth: 3.5)
                if showsArc {
                    Circle()
                        .trim(from: 0, to: min(max(row.fraction, 0), 1))
                        .stroke(ringColor, style: StrokeStyle(lineWidth: 3.5, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                }
                Text(ringText)
                    .font(Tokens.Typography.ring)
                    .monospacedDigit()
                    .minimumScaleFactor(0.6)
                    .lineLimit(1)
                    .foregroundStyle(row.isUnavailable ? Tokens.textMuted : Tokens.textPrimary)
                    .padding(.horizontal, 4)
            }
            .frame(width: 32, height: 32)

            VStack(alignment: .leading, spacing: 0) {
                HStack(spacing: 4) {
                    Text(row.name)
                        .font(Tokens.Typography.collapsed)
                        .foregroundStyle(Tokens.textPrimary)
                        .lineLimit(1)
                    if row.isBetaSource {
                        Text("Beta source")
                            .font(Tokens.Typography.caption)
                            .foregroundStyle(Tokens.textSecondary)
                            .padding(.horizontal, 4)
                            .overlay(RoundedRectangle(cornerRadius: 4).stroke(Tokens.textMuted, lineWidth: 1))
                            .fixedSize()
                    }
                }
                Text(row.detail)
                    .font(Tokens.Typography.caption)
                    .monospacedDigit()
                    .foregroundStyle(level >= .warning ? ringColor : (row.isUnavailable ? Tokens.textMuted : Tokens.textSecondary))
                    .lineLimit(1)
                if let secondary = row.secondaryDetail, !secondary.isEmpty {
                    Text(secondary)
                        .font(Tokens.Typography.caption)
                        .monospacedDigit()
                        .foregroundStyle(Tokens.textMuted)
                        .lineLimit(1)
                }
            }
            Spacer(minLength: 0)
        }
        .frame(minHeight: 36)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(row.name + (row.isBetaSource ? ", beta source" : ""))
        .accessibilityValue(accessibilityValueText)
    }
}

// MARK: - Battery

struct BatteryTile: View {
    let status: BatteryStatus

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            TileLabel(title: "Battery")
            Spacer(minLength: 0)
            Text("\(status.percent)%")
                .font(Tokens.Typography.title)
                .monospacedDigit()
                .foregroundStyle(Tokens.textPrimary)
            GeometryReader { proxy in
                ZStack(alignment: .leading) {
                    Capsule().fill(Tokens.Fill.track)
                    Capsule()
                        .fill(status.percent <= 10 && !status.isPluggedIn ? Tokens.stateCritical : Tokens.textPrimary)
                        .frame(width: proxy.size.width * CGFloat(status.percent) / 100)
                }
            }
            .frame(height: 4)
            Text(status.stateText)
                .font(Tokens.Typography.caption)
                .foregroundStyle(Tokens.textSecondary)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Battery")
        .accessibilityValue("\(status.percent) percent, \(status.stateText)")
    }
}

// MARK: - Clipboard

struct ClipboardTile: View {
    let items: [ClipboardItem]
    var accent: Color = Tokens.accentPrayer
    @ObservedObject private var monitor = ClipboardMonitor.shared

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            TileLabel(title: "Clipboard", trailing: items.isEmpty ? nil : "\(items.count)")
            ForEach(items.prefix(3)) { item in
                Button {
                    monitor.copy(item)
                } label: {
                    HStack(spacing: 4) {
                        if item.isPinned {
                            Image(systemName: "pin.fill")
                                .font(.system(size: 8))
                                .foregroundStyle(accent)
                                .accessibilityHidden(true)
                        }
                        Text(item.preview)
                            .font(Tokens.Typography.caption)
                            .foregroundStyle(Tokens.textPrimary)
                            .lineLimit(1)
                        Spacer(minLength: 4)
                        if monitor.copiedItemID == item.id {
                            Text("Copied")
                                .font(.system(size: 9, weight: .semibold))
                                .foregroundStyle(accent)
                        }
                    }
                    .frame(maxWidth: .infinity, minHeight: 22, alignment: .leading)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .contextMenu {
                    Button("Beam to Phone") { SyncService.shared.beamClipboard(item.text) }
                    Button(item.isPinned ? "Unpin" : "Pin") { monitor.togglePin(item.id) }
                    Button("Delete", role: .destructive) { monitor.remove(item.id) }
                    Divider()
                    Button("Clear unpinned") { monitor.clearUnpinned() }
                }
                .accessibilityLabel(item.preview)
                .accessibilityHint(item.isPinned ? "Pinned, press to copy" : "Press to copy")
            }
            Spacer(minLength: 0)
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Clipboard")
    }
}

// MARK: - Agents

/// Words for the Agents tile and its spoken labels.
enum AgentTileFormat {
    static func stateWord(_ session: AgentSession, now: Date) -> String {
        switch session.state {
        case .waiting: return "Needs input"
        case .done: return "Done"
        case .idle: return "Idle"
        case .running:
            let seconds = Int(now.timeIntervalSince(session.runningSince ?? session.updatedAt))
            if seconds < 60 { return "Running <1m" }
            let minutes = seconds / 60
            return minutes < 60 ? "Running \(minutes)m" : "Running \(minutes / 60)h \(minutes % 60)m"
        }
    }

    static func spokenState(_ session: AgentSession) -> String {
        switch session.state {
        case .waiting: return "needs input"
        case .done: return "done"
        case .idle: return "idle"
        case .running: return "running"
        }
    }

    static func appName(_ bundleID: String?) -> String? {
        guard let bundleID, let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) else { return nil }
        return FileManager.default.displayName(atPath: url.path).replacingOccurrences(of: ".app", with: "")
    }

    static func open(_ bundleID: String?) {
        guard let bundleID, let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) else { return }
        NSWorkspace.shared.openApplication(at: url, configuration: NSWorkspace.OpenConfiguration())
    }
}

struct AgentsTile: View {
    let sessions: [AgentSession]
    let now: Date

    private static let maxRows = 2

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            TileLabel(
                title: "Agents",
                trailing: sessions.count > Self.maxRows ? "+\(sessions.count - Self.maxRows) more" : nil)
            ForEach(sessions.prefix(Self.maxRows)) { session in
                AgentRow(session: session, now: now)
            }
            Spacer(minLength: 0)
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Agents")
    }
}

private struct AgentRow: View {
    let session: AgentSession
    let now: Date

    private var word: String { AgentTileFormat.stateWord(session, now: now) }

    private var label: String {
        var text = "\(session.title), \(AgentTileFormat.spokenState(session))"
        if let app = AgentTileFormat.appName(session.appBundleID) { text += ", opens \(app)" }
        return text
    }

    var body: some View {
        Button {
            AgentTileFormat.open(session.appBundleID)
        } label: {
            HStack(spacing: 4) {
                Text(session.title)
                    .font(Tokens.Typography.value)
                    .foregroundStyle(Tokens.textPrimary)
                    .lineLimit(1)
                Spacer(minLength: 4)
                Text(word)
                    .font(Tokens.Typography.caption)
                    .monospacedDigit()
                    .foregroundStyle(session.state == .waiting ? Tokens.stateWarning : Tokens.textSecondary)
                    .lineLimit(1)
                    .fixedSize()
            }
            .frame(maxWidth: .infinity, minHeight: 28, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(session.appBundleID == nil)
        .accessibilityLabel(label)
    }
}

// MARK: - Actions

/// Words, glyphs and spoken labels for the Actions tile.
enum ActionsTileFormat {
    static func stateWord(_ build: GitHubBuild, now: Date) -> String {
        switch build.state {
        case .failed: return "Failed"
        case .passed: return "Passed"
        case .running:
            let seconds = Int(now.timeIntervalSince(build.startedAt ?? build.updatedAt))
            if seconds < 60 { return "Running <1m" }
            let minutes = seconds / 60
            return minutes < 60 ? "Running \(minutes)m" : "Running \(minutes / 60)h \(minutes % 60)m"
        }
    }

    static func symbol(_ build: GitHubBuild) -> String {
        switch build.state {
        case .failed: return "xmark.circle.fill"
        case .passed: return "checkmark.circle.fill"
        case .running: return "clock"
        }
    }

    static func spokenState(_ build: GitHubBuild) -> String {
        switch build.state {
        case .failed: return "failed"
        case .passed: return "passed"
        case .running: return "running"
        }
    }

    /// "PR #12", else the branch.
    static func context(_ build: GitHubBuild) -> String? {
        if let pr = build.prNumber { return "PR #\(pr)" }
        return build.branch
    }

    static func label(_ build: GitHubBuild) -> String {
        ([build.repoName, context(build)].compactMap { $0 } + [spokenState(build), "opens in browser"])
            .joined(separator: ", ")
    }

    static func open(_ build: GitHubBuild) {
        guard let url = URL(string: build.url) else { return }
        NSWorkspace.shared.open(url)
    }
}

struct ActionsTile: View {
    let builds: [GitHubBuild]
    let now: Date

    private static let maxRows = 2

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            TileLabel(
                title: "Actions",
                trailing: builds.count > Self.maxRows ? "+\(builds.count - Self.maxRows) more" : nil)
            ForEach(builds.prefix(Self.maxRows)) { build in
                ActionsRow(build: build, now: now)
            }
            Spacer(minLength: 0)
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("GitHub Actions")
    }
}

private struct ActionsRow: View {
    let build: GitHubBuild
    let now: Date

    var body: some View {
        Button {
            ActionsTileFormat.open(build)
        } label: {
            VStack(alignment: .leading, spacing: 0) {
                HStack(spacing: 4) {
                    Text(build.repoName)
                        .font(Tokens.Typography.value)
                        .foregroundStyle(Tokens.textPrimary)
                        .lineLimit(1)
                    Spacer(minLength: 4)
                    HStack(spacing: 2) {
                        Image(systemName: ActionsTileFormat.symbol(build))
                            .imageScale(.small)
                            .accessibilityHidden(true)
                        Text(ActionsTileFormat.stateWord(build, now: now))
                            .monospacedDigit()
                            .lineLimit(1)
                    }
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(build.state == .failed ? Tokens.stateCritical : Tokens.textSecondary)
                    .fixedSize()
                }
                // Two builds of one repo must be told apart: PR number, else branch.
                if let context = ActionsTileFormat.context(build) {
                    Text(context)
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textSecondary)
                        .lineLimit(1)
                        .truncationMode(.middle)
                }
            }
            .frame(maxWidth: .infinity, minHeight: 28, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(ActionsTileFormat.label(build))
    }
}
