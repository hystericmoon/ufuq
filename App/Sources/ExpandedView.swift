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

private struct BentoEditModeKey: EnvironmentKey {
    static let defaultValue = false
}

extension EnvironmentValues {
    var bentoEditMode: Bool {
        get { self[BentoEditModeKey.self] }
        set { self[BentoEditModeKey.self] = newValue }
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
    var maxBodyWidth: CGFloat? = nil
    var isCustomizing: Binding<Bool> = .constant(false)
    var onUpdateWidgetPreferences: ((BentoWidgetPreferences) -> Void)? = nil
    var onEscape: () -> Void = {}

    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.colorSchemeContrast) private var contrast
    @AppStorage(AppSettings.glassAmountKey) private var storedGlassAmount = UfuqGlassMix.defaultAmount
    @AppStorage(AppSettings.shapeStyleKey) private var shapeStyleRaw = UfuqShapeStyle.standard.rawValue
    @AppStorage(AppSettings.accentKey) private var accentRaw = UfuqAccent.emerald.rawValue
    @FocusState private var keyFocus: BentoTileID?
    @AccessibilityFocusState private var voiceOverFocus: BentoTileID?
    @ObservedObject private var tray = TrayController.shared
    @FocusState private var trayFocus: UUID?

    @State private var draggedWidget: BentoWidgetID?
    @State private var dragStartFrame: CGRect?
    @State private var dragTranslation: CGSize = .zero
    @State private var previewPreferences: BentoWidgetPreferences?
    @State private var resizingWidget: BentoWidgetID?
    @State private var resizeTargetSpan: BentoWidgetSpan?

    private static let quickCycleSpans: [BentoWidgetSpan] = [
        BentoWidgetSpan(cols: 1, rows: 1),
        BentoWidgetSpan(cols: 2, rows: 1),
        BentoWidgetSpan(cols: 2, rows: 2),
        BentoWidgetSpan(cols: 3, rows: 2),
        BentoWidgetSpan(cols: 4, rows: 2),
        BentoWidgetSpan(cols: 1, rows: 2),
        BentoWidgetSpan(cols: 3, rows: 1),
        BentoWidgetSpan(cols: 4, rows: 1),
    ]

    private var resolvedGlassAmount: Double {
        UfuqGlassMix.clamp(storedGlassAmount)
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
                tiles
                if tray.isRowShown && !isCustomizing.wrappedValue {
                    TrayRow(tray: tray, focus: $trayFocus, focusable: focusable, accent: resolvedAccent)
                }
                if isCustomizing.wrappedValue {
                    DirectEditTrayBar(
                        preferences: content.widgetPreferences,
                        accent: resolvedAccent,
                        onUpdate: { prefs in
                            onUpdateWidgetPreferences?(prefs)
                        },
                        onDone: {
                            clearEditInteractionState()
                            isCustomizing.wrappedValue = false
                        }
                    )
                    .frame(maxWidth: maxBodyWidth)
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
        .onChange(of: isCustomizing.wrappedValue) { _, customizing in
            if !customizing {
                clearEditInteractionState()
            }
        }
        .onExitCommand { onEscape() }
    }

    /// The collapsed wings, lined up with the hardware notch, plus optional trailing shelf & customize buttons.
    private var strip: some View {
        let hasTrailingAccessories = onUpdateWidgetPreferences != nil
        return ZStack {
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
            CollapsedView(
                layout: layout,
                centerGap: centerGap,
                trailingAccessoryReserve: hasTrailingAccessories ? 52 : 0
            )
            if hasTrailingAccessories {
                HStack(spacing: 4) {
                    Spacer(minLength: 0)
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
                                .font(.system(size: 11, weight: .semibold))
                                .foregroundStyle(tray.isRowShown ? resolvedAccent : Tokens.textSecondary)
                                .frame(width: 24, height: 22)
                                .background(
                                    Capsule().fill(tray.isRowShown ? resolvedAccent.opacity(0.16) : Tokens.Fill.pill)
                                )
                                .overlay(
                                    Capsule().stroke(
                                        tray.isRowShown ? resolvedAccent.opacity(0.35) : Tokens.Border.hairline,
                                        lineWidth: 0.65
                                    )
                                )
                                .contentShape(Capsule())
                            if !tray.items.isEmpty {
                                Text("\(min(tray.items.count, 99))")
                                    .font(.system(size: 8.5, weight: .bold))
                                    .monospacedDigit()
                                    .foregroundStyle(Tokens.notchBg)
                                    .padding(.horizontal, 3.5)
                                    .frame(minWidth: 13, minHeight: 13)
                                    .background(Capsule().fill(resolvedAccent))
                                    .offset(x: 4, y: -3)
                            }
                        }
                    }
                    .buttonStyle(TactileButtonStyle())
                    .help(tray.isRowShown ? "Hide file shelf" : "Show file shelf")
                    .accessibilityLabel(tray.isRowShown ? "Hide file shelf" : "Show file shelf")

                    Button {
                        FeedbackEngine.shared.trigger(.widgetToggle)
                        isCustomizing.wrappedValue.toggle()
                    } label: {
                        Image(systemName: isCustomizing.wrappedValue ? "checkmark" : "slider.horizontal.3")
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(isCustomizing.wrappedValue ? Tokens.notchBg : Tokens.textSecondary)
                            .frame(width: 24, height: 22)
                            .background(
                                Capsule().fill(isCustomizing.wrappedValue ? Tokens.textPrimary : Tokens.Fill.pill)
                            )
                            .overlay(
                                Capsule().stroke(
                                    isCustomizing.wrappedValue ? Color.white.opacity(0.35) : Tokens.Border.hairline,
                                    lineWidth: 0.65
                                )
                            )
                            .contentShape(Capsule())
                    }
                    .buttonStyle(TactileButtonStyle())
                    .help(isCustomizing.wrappedValue ? "Done customizing widgets" : "Customize widgets")
                    .accessibilityLabel(isCustomizing.wrappedValue ? "Done customizing widgets" : "Customize widgets")
                }
                .padding(.trailing, 8)
            }
        }
        .frame(height: stripHeight)
    }

    private var activeEditPreferences: BentoWidgetPreferences {
        if isCustomizing.wrappedValue, let previewPreferences {
            return previewPreferences
        }
        return content.widgetPreferences.normalized()
    }

    private var activeGridPlan: BentoGridPlan {
        let prefs = activeEditPreferences
        let items = prefs
            .visibleWidgets(from: content.availableAllWidgets)
            .map { ($0, prefs.span(for: $0)) }
        return BentoGridPlanner.pack(items)
    }

    private var tiles: some View {
        let editing = isCustomizing.wrappedValue
        let plan = activeGridPlan
        let gridWidth = max(BentoLayout.spanWidth(plan.totalColumns), editing ? 460 : 0)
        let shouldScrollHorizontally = maxBodyWidth.map { gridWidth > $0 } ?? false
        let gridCanvas = ZStack(alignment: .topLeading) {
            ForEach(plan.placements, id: \.widget) { placement in
                if let tileID = BentoTileID(placement.widget) {
                    let rect = frameForPlacement(placement)
                    let isDragged = editing && draggedWidget == placement.widget
                    let drawX = isDragged ? (dragStartFrame?.minX ?? rect.minX) + dragTranslation.width : rect.minX
                    let drawY = isDragged ? (dragStartFrame?.minY ?? rect.minY) + dragTranslation.height : rect.minY
                    let tileRadius = max(12, CGFloat(resolvedShapeStyle.expandedRadius) - BentoLayout.padding)

                    tile(tileID, width: rect.width, height: rect.height) {
                        gridTileView(for: placement)
                            .environment(\.bentoEditMode, editing)
                            .allowsHitTesting(!editing)
                    }
                    .contentShape(RoundedRectangle(cornerRadius: tileRadius, style: .continuous))
                    .gesture(
                        DragGesture(minimumDistance: 6, coordinateSpace: .named("bentoGrid"))
                            .onChanged { value in
                                guard editing else { return }
                                handleTileDragChanged(widget: placement.widget, startRect: rect, translation: value.translation, plan: plan)
                            }
                            .onEnded { _ in
                                guard editing else { return }
                                commitTileDrag()
                            },
                        including: editing ? .all : .subviews
                    )
                    .overlay {
                        if editing {
                            editableTileChrome(
                                placement: placement,
                                width: rect.width,
                                height: rect.height,
                                tileRadius: tileRadius,
                                isDragged: isDragged
                            )
                        }
                    }
                    .scaleEffect(isDragged ? 1.03 : 1)
                    .shadow(color: Color.black.opacity(isDragged ? 0.55 : 0), radius: 14, y: 6)
                    .zIndex(isDragged ? 100 : (resizingWidget == placement.widget ? 90 : 1))
                    .offset(x: drawX, y: drawY)
                }
            }

            if editing,
               let resizingWidget,
               let targetSpan = resizeTargetSpan,
               let originPlacement = plan.placements.first(where: { $0.widget == resizingWidget }) {
                let previewRect = frameForPlacement(originPlacement)
                let previewW = BentoLayout.spanWidth(targetSpan.cols)
                let previewH = BentoLayout.spanHeight(targetSpan.rows)
                let tileRadius = max(8, CGFloat(resolvedShapeStyle.expandedRadius) - BentoLayout.padding)
                RoundedRectangle(cornerRadius: tileRadius, style: .continuous)
                    .fill(resolvedAccent.opacity(0.12))
                    .overlay(
                        RoundedRectangle(cornerRadius: tileRadius, style: .continuous)
                            .stroke(resolvedAccent, lineWidth: 2)
                    )
                    .overlay(alignment: .bottomTrailing) {
                        Text(targetSpan.label)
                            .font(.system(size: 11, weight: .bold))
                            .monospacedDigit()
                            .foregroundStyle(Tokens.notchBg)
                            .padding(.horizontal, 7)
                            .padding(.vertical, 3)
                            .background(Capsule().fill(resolvedAccent))
                            .padding(8)
                    }
                    .frame(width: previewW, height: previewH)
                    .offset(x: previewRect.minX, y: previewRect.minY)
                    .allowsHitTesting(false)
                    .zIndex(120)
            }
        }
        .coordinateSpace(name: "bentoGrid")
        .frame(
            width: gridWidth,
            height: BentoLayout.bodyHeight,
            alignment: .topLeading
        )
        .animation(reduceMotion ? nil : .spring(response: 0.24, dampingFraction: 0.84), value: plan.placements)

        return Group {
            if plan.placements.isEmpty {
                VStack(spacing: 8) {
                    Text("All widgets hidden")
                        .font(Tokens.Typography.value)
                        .foregroundStyle(Tokens.textSecondary)
                    if editing {
                        Text("Tap + below to add widgets back to the HUD")
                            .font(Tokens.Typography.caption)
                            .foregroundStyle(Tokens.textSecondary)
                    } else if onUpdateWidgetPreferences != nil {
                        Button("Customize widgets") {
                            isCustomizing.wrappedValue = true
                        }
                        .buttonStyle(.bordered)
                    }
                }
                .frame(width: max(gridWidth, 296), height: BentoLayout.bodyHeight)
            } else if shouldScrollHorizontally, let maxBodyWidth {
                ScrollView(.horizontal, showsIndicators: false) {
                    gridCanvas
                }
                .frame(width: maxBodyWidth, height: BentoLayout.bodyHeight)
            } else {
                gridCanvas
            }
        }
    }

    private func frameForPlacement(_ placement: BentoGridPlacement) -> CGRect {
        let width = BentoLayout.spanWidth(placement.cols)
        let height = BentoLayout.spanHeight(placement.rows)
        let x = CGFloat(placement.col) * (BentoLayout.smallWidth + BentoLayout.gap)
        let y = CGFloat(placement.row) * (BentoLayout.rowHeight + BentoLayout.gap)
        return CGRect(x: x, y: y, width: width, height: height)
    }

    private func clearEditInteractionState() {
        draggedWidget = nil
        dragStartFrame = nil
        dragTranslation = .zero
        previewPreferences = nil
        resizingWidget = nil
        resizeTargetSpan = nil
    }

    private func handleTileDragChanged(
        widget: BentoWidgetID,
        startRect: CGRect,
        translation: CGSize,
        plan: BentoGridPlan
    ) {
        if draggedWidget == nil {
            draggedWidget = widget
            dragStartFrame = startRect
            previewPreferences = content.widgetPreferences.normalized()
        }
        dragTranslation = translation
        guard let origin = dragStartFrame else { return }
        let center = CGPoint(x: origin.midX + translation.width, y: origin.midY + translation.height)
        if let hit = plan.placements.first(where: { candidate in
            candidate.widget != widget && frameForPlacement(candidate).insetBy(dx: -2, dy: -2).contains(center)
        }) {
            var next = previewPreferences ?? content.widgetPreferences.normalized()
            next.move(widget, toPositionOf: hit.widget)
            if next != previewPreferences {
                FeedbackEngine.shared.trigger(.widgetToggle)
                if reduceMotion {
                    previewPreferences = next
                } else {
                    withAnimation(.spring(response: 0.24, dampingFraction: 0.84)) {
                        previewPreferences = next
                    }
                }
            }
        }
    }

    private func commitTileDrag() {
        if let finalPrefs = previewPreferences, finalPrefs != content.widgetPreferences.normalized() {
            onUpdateWidgetPreferences?(finalPrefs)
        }
        clearEditInteractionState()
    }

    private func cycleSpan(for widget: BentoWidgetID) {
        FeedbackEngine.shared.trigger(.widgetToggle)
        var next = content.widgetPreferences.normalized()
        let current = next.span(for: widget)
        let choices = Self.quickCycleSpans
        let nextIndex = (choices.firstIndex(of: current).map { ($0 + 1) % choices.count }) ?? 0
        next.setSpan(widget, to: choices[nextIndex])
        onUpdateWidgetPreferences?(next)
    }

    private func hideWidget(_ widget: BentoWidgetID) {
        FeedbackEngine.shared.trigger(.widgetToggle)
        var next = content.widgetPreferences.normalized()
        if next.isVisible(widget) {
            next.toggle(widget)
            onUpdateWidgetPreferences?(next)
        }
    }

    private func spanForCornerDrag(baseWidth: CGFloat, baseHeight: CGFloat, translation: CGSize) -> BentoWidgetSpan {
        let stepX = BentoLayout.smallWidth + BentoLayout.gap
        let stepY = BentoLayout.rowHeight + BentoLayout.gap
        let cols = min(4, max(1, Int(((baseWidth + translation.width + BentoLayout.gap) / stepX).rounded())))
        let rows = min(2, max(1, Int(((baseHeight + translation.height + BentoLayout.gap) / stepY).rounded())))
        return BentoWidgetSpan(cols: cols, rows: rows)
    }

    @ViewBuilder
    private func editableTileChrome(
        placement: BentoGridPlacement,
        width: CGFloat,
        height: CGFloat,
        tileRadius: CGFloat,
        isDragged: Bool
    ) -> some View {
        let shape = RoundedRectangle(cornerRadius: tileRadius, style: .continuous)
        let currentSpan = BentoWidgetSpan(cols: placement.cols, rows: placement.rows)
        ZStack {
            shape
                .strokeBorder(
                    isDragged ? resolvedAccent : resolvedAccent.opacity(0.58),
                    style: isDragged ? StrokeStyle(lineWidth: 1.75) : StrokeStyle(lineWidth: 1.25, dash: [5, 4])
                )
                .allowsHitTesting(false)

            VStack {
                HStack(spacing: 4) {
                    Spacer(minLength: 0)
                    Button {
                        cycleSpan(for: placement.widget)
                    } label: {
                        Text(currentSpan.label)
                            .font(.system(size: 10, weight: .bold))
                            .monospacedDigit()
                            .foregroundStyle(Tokens.notchBg)
                            .padding(.horizontal, 6)
                            .frame(height: 20)
                            .background(Capsule().fill(resolvedAccent.opacity(0.92)))
                    }
                    .buttonStyle(.plain)
                    .help("Click to cycle size, or drag bottom-right corner")
                    .accessibilityLabel("Resize \(placement.widget.displayName), current size \(currentSpan.label)")

                    Button {
                        hideWidget(placement.widget)
                    } label: {
                        Image(systemName: "xmark")
                            .font(.system(size: 9, weight: .bold))
                            .foregroundStyle(Tokens.textPrimary)
                            .frame(width: 20, height: 20)
                            .background(Circle().fill(Color.black.opacity(0.75)))
                            .overlay(Circle().stroke(Color.white.opacity(0.22), lineWidth: 0.75))
                    }
                    .buttonStyle(.plain)
                    .help("Hide \(placement.widget.displayName)")
                    .accessibilityLabel("Hide \(placement.widget.displayName)")
                }
                Spacer(minLength: 0)
                HStack {
                    Spacer(minLength: 0)
                    ResizeCornerHandle(accent: resolvedAccent)
                        .highPriorityGesture(
                            DragGesture(minimumDistance: 2, coordinateSpace: .named("bentoGrid"))
                                .onChanged { value in
                                    resizingWidget = placement.widget
                                    resizeTargetSpan = spanForCornerDrag(
                                        baseWidth: width,
                                        baseHeight: height,
                                        translation: value.translation
                                    )
                                }
                                .onEnded { value in
                                    let chosen = spanForCornerDrag(
                                        baseWidth: width,
                                        baseHeight: height,
                                        translation: value.translation
                                    )
                                    resizingWidget = nil
                                    resizeTargetSpan = nil
                                    if chosen != currentSpan {
                                        FeedbackEngine.shared.trigger(.widgetToggle)
                                        var next = content.widgetPreferences.normalized()
                                        next.setSpan(placement.widget, to: chosen)
                                        onUpdateWidgetPreferences?(next)
                                    }
                                }
                        )
                        .help("Drag corner to resize \(placement.widget.displayName)")
                        .accessibilityLabel("Drag corner to resize \(placement.widget.displayName)")
                }
            }
            .padding(7)
        }
    }

    @ViewBuilder
    private func gridTileView(for placement: BentoGridPlacement) -> some View {
        switch placement.widget {
        case .prayer:
            PrayerTile(
                snapshot: content.snapshot,
                now: content.now,
                accent: resolvedAccent,
                cols: placement.cols,
                rows: placement.rows
            )
        case .ai:
            AITile(
                rows: content.ai,
                cols: placement.cols,
                rowsCount: placement.rows
            )
        default:
            if let tileID = BentoTileID(placement.widget) {
                smallTile(tileID, cols: placement.cols, rows: placement.rows)
            }
        }
    }

    @ViewBuilder
    private func smallTile(_ id: BentoTileID, cols: Int, rows: Int) -> some View {
        switch id {
        case .battery:
            if let battery = content.battery { BatteryTile(status: battery, cols: cols, rows: rows) }
        case .agents:
            AgentsTile(sessions: content.agents, now: content.now, cols: cols, rows: rows)
        case .actions:
            ActionsTile(builds: content.actions, now: content.now, cols: cols, rows: rows)
        case .meetings:
            MeetingsTile(
                meeting: content.meeting,
                devices: content.mediaDevices,
                isDNDActive: content.isDNDActive,
                now: content.now,
                cols: cols,
                rows: rows)
        case .timer:
            if let timer = content.timer { TimerTile(snapshot: timer, cols: cols, rows: rows) }
        case .transcribe:
            TranscribeTile(isRecording: content.transcribeActive, transcript: content.transcript, cols: cols, rows: rows)
        case .system:
            if let stats = content.systemStats {
                SystemTile(
                    stats: stats,
                    stayAwakeActive: content.stayAwakeActive,
                    timerActive: content.timer != nil,
                    transcribeActive: content.transcribeActive,
                    cols: cols,
                    rows: rows)
            }
        case .nowPlaying:
            if let nowPlaying = content.nowPlaying {
                NowPlayingTile(track: nowPlaying, now: content.now, cols: cols, rows: rows, accent: resolvedAccent)
            }
        case .clipboard:
            ClipboardTile(items: content.clipboard, accent: resolvedAccent, cols: cols, rows: rows)
        case .prayer, .ai:
            EmptyView()
        }
    }

    private func tileActiveHighlight(_ id: BentoTileID) -> Color? {
        switch id {
        case .transcribe where content.transcribeActive:
            return Tokens.stateCritical
        case .agents:
            if content.agents.contains(where: { $0.state == .waiting }) {
                return Tokens.stateWarning
            }
            return nil
        default:
            return nil
        }
    }

    private func tile<Content: View>(
        _ id: BentoTileID, width: CGFloat, height: CGFloat, @ViewBuilder content: () -> Content
    ) -> some View {
        let tileRadius = max(12, CGFloat(resolvedShapeStyle.expandedRadius) - BentoLayout.padding)
        return OpticalTileContainer(
            radius: tileRadius,
            isGlass: resolvedSurface == .glass,
            glassAmount: resolvedGlassAmount,
            isFocused: keyFocus == id,
            activeHighlight: tileActiveHighlight(id)
        ) {
            content()
                .padding(BentoLayout.tilePadding)
                .frame(width: width, height: height, alignment: .topLeading)
        }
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
        let rimIntensity = surface == .glass ? max(0.35, UfuqGlassMix.clamp(glassAmount)) : 0.25
        fill
            .overlay(shape.stroke(OpticalRim.shellStroke(intensity: rimIntensity), lineWidth: 0.9))
            .overlay(shape.stroke(Tokens.textMuted, lineWidth: bordered ? 1 : 0))
            .clipShape(shape)
            .mask(shape)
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
                    .clipShape(shape)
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

private struct ResizeCornerHandle: View {
    let accent: Color

    var body: some View {
        ZStack(alignment: .bottomTrailing) {
            Color.clear.frame(width: 22, height: 22)
            Path { path in
                path.move(to: CGPoint(x: 10, y: 18))
                path.addLine(to: CGPoint(x: 18, y: 10))
                path.move(to: CGPoint(x: 14, y: 18))
                path.addLine(to: CGPoint(x: 18, y: 14))
            }
            .stroke(accent, style: StrokeStyle(lineWidth: 1.75, lineCap: .round))
            .frame(width: 20, height: 20)
        }
        .contentShape(Rectangle())
    }
}

/// Slim bottom tray shown under live Bento tiles in direct-on-HUD customize mode.
private struct DirectEditTrayBar: View {
    let preferences: BentoWidgetPreferences
    let accent: Color
    let onUpdate: (BentoWidgetPreferences) -> Void
    let onDone: () -> Void

    private var normalized: BentoWidgetPreferences {
        preferences.normalized()
    }

    private var hiddenWidgets: [BentoWidgetID] {
        normalized.order.filter { !normalized.isVisible($0) }
    }

    var body: some View {
        HStack(spacing: 8) {
            if hiddenWidgets.isEmpty {
                HStack(spacing: 6) {
                    Image(systemName: "hand.draw")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(accent)
                    Text("Drag tiles to reorder · Tap size badge or drag corner to resize")
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textSecondary)
                        .lineLimit(1)
                }
                Spacer(minLength: 4)
            } else {
                Text("HIDDEN")
                    .font(.system(size: 9, weight: .bold))
                    .tracking(0.4)
                    .foregroundStyle(Tokens.textMuted)
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 6) {
                        ForEach(hiddenWidgets) { widget in
                            Button {
                                FeedbackEngine.shared.trigger(.widgetToggle)
                                var next = normalized
                                next.toggle(widget)
                                onUpdate(next)
                            } label: {
                                HStack(spacing: 4) {
                                    Image(systemName: "plus")
                                        .font(.system(size: 9, weight: .bold))
                                    Image(systemName: widget.symbolName)
                                        .font(.system(size: 10, weight: .semibold))
                                    Text(widget.displayName)
                                        .font(.system(size: 10.5, weight: .semibold))
                                        .lineLimit(1)
                                }
                                .foregroundStyle(Tokens.textPrimary)
                                .padding(.horizontal, 8)
                                .frame(height: 26)
                                .background(
                                    Capsule().fill(Tokens.Fill.tile)
                                )
                                .overlay(
                                    Capsule().stroke(accent.opacity(0.36), lineWidth: 0.75)
                                )
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel("Show \(widget.displayName)")
                        }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }

            if !hiddenWidgets.isEmpty {
                Button("Show All") {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    var next = normalized
                    next.hidden.removeAll()
                    onUpdate(next)
                }
                .buttonStyle(TactileButtonStyle())
                .font(Tokens.Typography.caption)
                .foregroundStyle(accent)
                .padding(.horizontal, 9)
                .frame(height: 26)
                .background(Capsule().fill(accent.opacity(0.14)))
                .overlay(Capsule().stroke(accent.opacity(0.30), lineWidth: 0.65))
                .accessibilityLabel("Show all hidden widgets")
            }

            Button("Reset") {
                FeedbackEngine.shared.trigger(.widgetToggle)
                onUpdate(.default)
            }
            .buttonStyle(TactileButtonStyle())
            .font(Tokens.Typography.caption)
            .foregroundStyle(Tokens.textSecondary)
            .padding(.horizontal, 9)
            .frame(height: 26)
            .background(Capsule().fill(Tokens.Fill.pill))
            .overlay(Capsule().stroke(Tokens.Border.hairline, lineWidth: 0.65))
            .accessibilityLabel("Reset widget layout to default")

            Button("Done", action: onDone)
                .buttonStyle(TactileButtonStyle())
                .font(Tokens.Typography.value)
                .foregroundStyle(Tokens.notchBg)
                .padding(.horizontal, 12)
                .frame(height: 26)
                .background(Capsule().fill(Tokens.textPrimary))
                .accessibilityLabel("Done customizing widgets")
        }
        .padding(.horizontal, 10)
        .frame(height: BentoLayout.editTrayHeight)
        .background(
            RoundedRectangle(cornerRadius: max(8, CGFloat(AppSettings.shapeStyle.expandedRadius) - BentoLayout.padding), style: .continuous)
                .fill(Tokens.Fill.tile)
        )
        .overlay(
            RoundedRectangle(cornerRadius: max(8, CGFloat(AppSettings.shapeStyle.expandedRadius) - BentoLayout.padding), style: .continuous)
                .stroke(Tokens.Border.hairline, lineWidth: 0.75)
        )
    }
}

/// Uppercase tile heading with an optional trailing value.
private struct TileLabel: View {
    let title: String
    var trailing: String?
    @Environment(\.bentoEditMode) private var isBentoEditing

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 6) {
            Text(title.uppercased())
                .font(Tokens.Typography.tileLabel)
                .tracking(0.75)
                .foregroundStyle(Tokens.textSecondary)
                .accessibilityAddTraits(.isHeader)
            Spacer(minLength: 6)
            if let trailing {
                Text(trailing)
                    .font(Tokens.Typography.monoMeta)
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textMuted)
                    .lineLimit(1)
            }
        }
        .padding(.trailing, isBentoEditing ? 56 : 0)
        .frame(minHeight: 18)
    }
}

// MARK: - Prayer

struct PrayerTile: View {
    let snapshot: PrayerSnapshot?
    let now: Date
    var accent: Color = Tokens.accentPrayer
    var cols: Int = 2
    var rows: Int = 2

    var body: some View {
        VStack(alignment: .leading, spacing: rows == 1 ? 6 : 10) {
            TileLabel(title: "Prayer", trailing: cols >= 2 ? snapshot?.locationName : nil)
            if let snapshot {
                if rows == 1 && cols == 1 {
                    compactSquareBody(snapshot)
                } else if rows == 1 {
                    wideRowBody(snapshot)
                } else if cols == 1 {
                    tallColumnBody(snapshot)
                } else if cols >= 3 {
                    largeSplitBody(snapshot)
                } else {
                    VStack(alignment: .leading, spacing: 4) {
                        countdown(snapshot, size: 46)
                        if let nextSlot = snapshot.today.first(where: { $0.prayer == snapshot.nextSlot }) {
                            Text("Next at \(PrayerFormat.clock(nextSlot.time, in: snapshot.timeZone))")
                                .font(Tokens.Typography.caption)
                                .monospacedDigit()
                                .foregroundStyle(Tokens.textSecondary)
                        }
                    }
                    Spacer(minLength: 0)
                    timesGrid(snapshot, columns: 2, rowHeight: 27)
                }
            } else {
                Spacer(minLength: 0)
                Text("Prayer times unavailable")
                    .font(Tokens.Typography.collapsed)
                    .foregroundStyle(Tokens.textSecondary)
                Spacer(minLength: 0)
            }
        }
    }

    /// 1×1 (inner 120 × 88)
    private func compactSquareBody(_ snapshot: PrayerSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("\(snapshot.next.displayName) in")
                .font(Tokens.Typography.caption)
                .foregroundStyle(accent)
            Text(Self.countdownText(snapshot.next.remaining(from: now)))
                .font(.system(size: 26, weight: .bold, design: .rounded))
                .tracking(-0.6)
                .monospacedDigit()
                .contentTransition(.numericText())
                .foregroundStyle(Tokens.textPrimary)
                .lineLimit(1)
                .minimumScaleFactor(0.75)
            Spacer(minLength: 0)
            if let nextSlot = snapshot.today.first(where: { $0.prayer == snapshot.nextSlot }) {
                timeCell(nextSlot, snapshot: snapshot)
            }
        }
    }

    /// 2×1, 3×1, 4×1 (inner 272..576 × 88)
    private func wideRowBody(_ snapshot: PrayerSnapshot) -> some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 0) {
                Text("\(snapshot.next.displayName) in")
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(accent)
                Text(Self.countdownText(snapshot.next.remaining(from: now)))
                    .font(.system(size: cols >= 3 ? 28 : 24, weight: .semibold))
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textPrimary)
                    .lineLimit(1)
                    .minimumScaleFactor(0.75)
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel("\(snapshot.next.displayName) in \(PrayerFormat.spoken(snapshot.next.remaining(from: now))), \(snapshot.locationName)")

            Spacer(minLength: 4)

            if cols >= 3 {
                timesGrid(snapshot, columns: 3)
                    .frame(maxWidth: cols >= 4 ? 380 : 296)
            } else {
                let slots = upcomingSlots(snapshot, limit: 2)
                VStack(alignment: .trailing, spacing: 3) {
                    ForEach(slots, id: \.prayer) { slot in
                        timeCell(slot, snapshot: snapshot)
                            .frame(maxWidth: 124)
                    }
                }
            }
        }
    }

    /// 1×2 (inner 120 × 208)
    private func tallColumnBody(_ snapshot: PrayerSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            countdown(snapshot, size: 28)
            if let nextSlot = snapshot.today.first(where: { $0.prayer == snapshot.nextSlot }) {
                Text("Next \(PrayerFormat.clock(nextSlot.time, in: snapshot.timeZone))")
                    .font(Tokens.Typography.caption)
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textSecondary)
            }
            Spacer(minLength: 0)
            timesGrid(snapshot, columns: 1, rowHeight: 19)
        }
    }

    /// 3×2, 4×2 (inner 424..576 × 208)
    private func largeSplitBody(_ snapshot: PrayerSnapshot) -> some View {
        HStack(alignment: .center, spacing: 16) {
            VStack(alignment: .leading, spacing: 6) {
                countdown(snapshot, size: 44)
                if let nextSlot = snapshot.today.first(where: { $0.prayer == snapshot.nextSlot }) {
                    Text("Next at \(PrayerFormat.clock(nextSlot.time, in: snapshot.timeZone))")
                        .font(Tokens.Typography.caption)
                        .monospacedDigit()
                        .foregroundStyle(Tokens.textSecondary)
                }
            }
            .frame(minWidth: 150, alignment: .leading)
            Spacer(minLength: 4)
            timesGrid(snapshot, columns: cols >= 4 ? 3 : 2, rowHeight: 26)
                .frame(maxWidth: cols >= 4 ? 360 : 250)
        }
        .frame(maxHeight: .infinity, alignment: .center)
    }

    private func upcomingSlots(_ snapshot: PrayerSnapshot, limit: Int) -> [SlotTime] {
        guard let nextIndex = snapshot.today.firstIndex(where: { $0.prayer == snapshot.nextSlot }) else {
            return Array(snapshot.today.prefix(limit))
        }
        return (0..<min(limit, snapshot.today.count)).map { offset in
            snapshot.today[(nextIndex + offset) % snapshot.today.count]
        }
    }

    private func countdown(_ snapshot: PrayerSnapshot, size: CGFloat) -> some View {
        let next = snapshot.next
        let remaining = next.remaining(from: now)
        return VStack(alignment: .leading, spacing: 0) {
            Text("\(next.displayName) in")
                .font(size >= 36 ? Tokens.Typography.collapsed : Tokens.Typography.caption)
                .foregroundStyle(accent)
            Text(Self.countdownText(remaining))
                .font(.system(size: size, weight: .semibold, design: .rounded))
                .tracking(size >= 36 ? -1.2 : -0.6)
                .monospacedDigit()
                .contentTransition(.numericText())
                .foregroundStyle(Tokens.textPrimary)
                .lineLimit(1)
                .minimumScaleFactor(0.7)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(next.displayName) in \(PrayerFormat.spoken(remaining)), \(snapshot.locationName)")
    }

    private func timesGrid(_ snapshot: PrayerSnapshot, columns: Int, rowHeight: CGFloat = 20) -> some View {
        let chunks = stride(from: 0, to: snapshot.today.count, by: columns).map {
            Array(snapshot.today[$0..<min($0 + columns, snapshot.today.count)])
        }
        return Grid(horizontalSpacing: 4, verticalSpacing: columns == 1 ? 2 : 4) {
            ForEach(Array(chunks.enumerated()), id: \.offset) { _, row in
                GridRow {
                    ForEach(row, id: \.prayer) { slot in
                        timeCell(slot, snapshot: snapshot, height: rowHeight)
                    }
                }
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Today")
    }

    private func timeCell(_ slot: SlotTime, snapshot: PrayerSnapshot, height: CGFloat = 20) -> some View {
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
                .fixedSize() // a time must never truncate ("17:…")
        }
        .padding(.horizontal, 7)
        .frame(maxWidth: .infinity, minHeight: height, maxHeight: height)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(isNext ? accent.opacity(0.16) : Color.clear))
        .overlay(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .stroke(isNext ? accent.opacity(0.32) : Color.clear, lineWidth: 0.7))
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
    var cols: Int = 2
    var rowsCount: Int = 2
    @ObservedObject private var peerManager = SyncPeerManager.shared
    @State private var selectedPeerID: String? = nil

    private var isCompact: Bool { rowsCount == 1 }
    private var activePeer: LinkedPeerState? {
        guard let selectedPeerID else { return nil }
        return peerManager.livePeers.first(where: { $0.id == selectedPeerID })
    }
    private var activeRows: [AIUsageRow] {
        if let peer = activePeer {
            return SyncPeerManager.aiRows(from: peer.snapshot, now: Date())
        }
        return rows
    }
    private var visibleRows: [AIUsageRow] {
        activeRows.filter { !($0.provider == .codex && $0.isUnavailable) }
    }

    var body: some View {
        let shownRows = visibleRows
        let trailing = (isCompact && cols <= 2 && shownRows.count > 2) ? "+\(shownRows.count - 2) more" : nil
        VStack(alignment: .leading, spacing: isCompact ? 5 : 8) {
            HStack(spacing: 6) {
                TileLabel(title: "AI usage", trailing: trailing)
                if !peerManager.livePeers.isEmpty {
                    Spacer(minLength: 4)
                    PeerEnvironmentSwitcher(
                        localTitle: "This Mac",
                        peers: peerManager.livePeers,
                        selectedPeerID: $selectedPeerID
                    )
                }
            }
            if shownRows.isEmpty {
                Spacer(minLength: 0)
                VStack(alignment: .leading, spacing: 4) {
                    Text("No usage yet")
                        .font(Tokens.Typography.collapsed)
                        .foregroundStyle(Tokens.textPrimary)
                    if !isCompact && cols >= 2 {
                        Text("Claude, Codex and Antigravity limits show here.")
                            .font(Tokens.Typography.caption)
                            .foregroundStyle(Tokens.textSecondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
                .accessibilityElement(children: .combine)
                Spacer(minLength: 0)
            } else if isCompact && cols == 1 {
                VStack(alignment: .leading, spacing: 4) {
                    ForEach(shownRows.prefix(2)) { row in
                        AIRowView(row: row, compact: true)
                    }
                }
                Spacer(minLength: 0)
            } else if isCompact && cols == 2 {
                if shownRows.count >= 2 {
                    HStack(spacing: 8) {
                        ForEach(shownRows.prefix(2)) { row in
                            AIMiniCardView(row: row)
                        }
                    }
                    .frame(maxHeight: .infinity)
                } else {
                    ForEach(shownRows.prefix(1)) { row in
                        AIRowView(row: row, cardSurface: true)
                    }
                    Spacer(minLength: 0)
                }
            } else if isCompact && cols >= 3 {
                if shownRows.count <= cols {
                    HStack(spacing: 8) {
                        ForEach(shownRows.prefix(cols)) { row in
                            AIMiniCardView(row: row)
                        }
                    }
                    .frame(maxHeight: .infinity)
                } else {
                    LazyVGrid(
                        columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)],
                        spacing: 4
                    ) {
                        ForEach(shownRows.prefix(4)) { row in
                            AIRowView(row: row, compact: true, cardSurface: false)
                        }
                    }
                    Spacer(minLength: 0)
                }
            } else if !isCompact && cols >= 3 {
                let fillCard = shownRows.count <= 2
                LazyVGrid(
                    columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)],
                    spacing: 8
                ) {
                    ForEach(shownRows.prefix(4)) { row in
                        AIRowView(row: row, ringDiameter: 36, cardSurface: true, fillHeight: fillCard)
                    }
                }
                .frame(maxHeight: fillCard ? .infinity : nil, alignment: .top)
                if !fillCard {
                    Spacer(minLength: 0)
                }
            } else if !isCompact && cols == 1 {
                let fillCard = shownRows.count <= 2
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(shownRows.prefix(3)) { row in
                        AIRowView(
                            row: row,
                            compact: false,
                            ringDiameter: 26,
                            cardSurface: true,
                            fillHeight: fillCard,
                            showBetaBadge: false
                        )
                    }
                }
                .frame(maxHeight: fillCard ? .infinity : nil, alignment: .top)
                if !fillCard {
                    Spacer(minLength: 0)
                }
            } else {
                let useCards = shownRows.count <= 3
                let fillCard = useCards && shownRows.count <= 2
                VStack(alignment: .leading, spacing: useCards ? 8 : 6) {
                    ForEach(shownRows.prefix(4)) { row in
                        AIRowView(row: row, compact: false, ringDiameter: useCards ? 34 : 28, cardSurface: useCards, fillHeight: fillCard)
                    }
                }
                .frame(maxHeight: fillCard ? .infinity : nil, alignment: .top)
                if !fillCard {
                    Spacer(minLength: 0)
                }
            }
        }
    }
}

private struct AIMiniCardView: View {
    let row: AIUsageRow

    private var percent: Int { Int((min(max(row.fraction, 0), 1) * 100).rounded(.down)) }
    private var isTokenRow: Bool { row.tokens != nil }
    private var showsArc: Bool { !isTokenRow && !row.isUnavailable }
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

    private var summaryLine: String {
        if row.isUnavailable { return row.detail }
        let shortPrimary = row.detail
            .replacingOccurrences(of: "5-hour ", with: "5h ")
            .replacingOccurrences(of: "5h local tokens", with: "5h local")
            .replacingOccurrences(of: " est.", with: "")
        if let secondary = row.secondaryDetail, !secondary.isEmpty {
            let shortSec = secondary
                .replacingOccurrences(of: "Week ", with: "Wk ")
                .replacingOccurrences(of: " est.", with: "")
            return "\(shortPrimary) · \(shortSec)"
        }
        return shortPrimary
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack(spacing: 7) {
                ZStack {
                    Circle().stroke(Tokens.Fill.track, lineWidth: 2.8)
                    if showsArc {
                        Circle()
                            .trim(from: 0, to: min(max(row.fraction, 0), 1))
                            .stroke(ringColor, style: StrokeStyle(lineWidth: 2.8, lineCap: .round))
                            .rotationEffect(.degrees(-90))
                    }
                    Text(ringText)
                        .font(.system(size: 10, weight: .bold, design: .rounded))
                        .monospacedDigit()
                        .minimumScaleFactor(0.6)
                        .lineLimit(1)
                        .foregroundStyle(row.isUnavailable ? Tokens.textMuted : Tokens.textPrimary)
                        .padding(.horizontal, 2)
                }
                .frame(width: 32, height: 32)

                VStack(alignment: .leading, spacing: 1) {
                    Text(row.name)
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundStyle(Tokens.textPrimary)
                        .lineLimit(1)
                        .minimumScaleFactor(0.82)
                    if row.isBetaSource {
                        Text("Beta source")
                            .font(.system(size: 10))
                            .foregroundStyle(Tokens.textMuted)
                            .lineLimit(1)
                    } else if level >= .warning {
                        Text(level == .critical ? "Near limit" : "High usage")
                            .font(.system(size: 10, weight: .semibold))
                            .foregroundStyle(ringColor)
                            .lineLimit(1)
                    }
                }
                Spacer(minLength: 0)
            }
            Spacer(minLength: 0)
            Text(summaryLine)
                .font(.system(size: 11.5))
                .monospacedDigit()
                .foregroundStyle(level >= .warning ? ringColor : (row.isUnavailable ? Tokens.textMuted : Tokens.textSecondary))
                .lineLimit(1)
                .minimumScaleFactor(0.85)
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 8)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Color.white.opacity(0.045)))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(row.name + (row.isBetaSource ? ", beta source" : ""))
        .accessibilityValue(row.accessibilityValue.isEmpty ? "\(percent) percent. \(row.detail)" : row.accessibilityValue)
    }
}

private struct AIRowView: View {
    let row: AIUsageRow
    var compact: Bool = false
    var ringDiameter: CGFloat = 32
    var cardSurface: Bool = false
    var fillHeight: Bool = false
    var showBetaBadge: Bool = true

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
        let effectiveRing: CGFloat = compact ? 24 : ringDiameter
        let stroke: CGFloat = compact ? 2.8 : 3.5
        HStack(spacing: compact ? 6 : 8) {
            ZStack {
                Circle().stroke(Tokens.Fill.track, lineWidth: stroke)
                if showsArc {
                    Circle()
                        .trim(from: 0, to: min(max(row.fraction, 0), 1))
                        .stroke(ringColor, style: StrokeStyle(lineWidth: stroke, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                }
                Text(ringText)
                    .font(compact ? .system(size: 8.5, weight: .semibold) : Tokens.Typography.ring)
                    .monospacedDigit()
                    .minimumScaleFactor(0.6)
                    .lineLimit(1)
                    .foregroundStyle(row.isUnavailable ? Tokens.textMuted : Tokens.textPrimary)
                    .padding(.horizontal, 3)
            }
            .frame(width: effectiveRing, height: effectiveRing)

            VStack(alignment: .leading, spacing: 0) {
                HStack(spacing: 4) {
                    Text(row.name)
                        .font(compact ? Tokens.Typography.value : Tokens.Typography.collapsed)
                        .foregroundStyle(Tokens.textPrimary)
                        .lineLimit(1)
                    if row.isBetaSource && !compact && showBetaBadge {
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
                if !compact, let secondary = row.secondaryDetail, !secondary.isEmpty {
                    Text(secondary)
                        .font(Tokens.Typography.caption)
                        .monospacedDigit()
                        .foregroundStyle(Tokens.textMuted)
                        .lineLimit(1)
                }
            }
            Spacer(minLength: 0)
        }
        .padding(cardSurface ? 10 : 0)
        .frame(
            minHeight: compact ? 32 : (cardSurface ? 64 : 40),
            maxHeight: fillHeight ? .infinity : nil,
            alignment: .center
        )
        .background(
            Group {
                if cardSurface {
                    RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Color.white.opacity(0.045))
                }
            }
        )
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(row.name + (row.isBetaSource ? ", beta source" : ""))
        .accessibilityValue(accessibilityValueText)
    }
}

// MARK: - Battery

struct BatteryTile: View {
    let status: BatteryStatus
    var cols: Int = 1
    var rows: Int = 1

    private var fillColor: Color {
        if status.percent <= 10 && !status.isPluggedIn { return Tokens.stateCritical }
        if status.isCharging { return Tokens.accent }
        return Tokens.textPrimary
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
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Battery")
        .accessibilityValue("\(status.percent) percent, \(status.stateText)")
    }

    private var compactBody: some View {
        VStack(alignment: .leading, spacing: 8) {
            TileLabel(title: "Battery")
            Spacer(minLength: 0)
            Text("\(status.percent)%")
                .font(Tokens.Typography.title)
                .monospacedDigit()
                .foregroundStyle(Tokens.textPrimary)
            progressBar(height: 4)
            Text(status.stateText)
                .font(Tokens.Typography.caption)
                .foregroundStyle(Tokens.textSecondary)
        }
    }

    private var wideRowBody: some View {
        VStack(alignment: .leading, spacing: 8) {
            TileLabel(title: "Battery", trailing: status.stateText)
            Spacer(minLength: 0)
            HStack(alignment: .center, spacing: 14) {
                Text("\(status.percent)%")
                    .font(.system(size: 30, weight: .bold))
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textPrimary)
                    .fixedSize()
                VStack(alignment: .leading, spacing: 4) {
                    progressBar(height: 6)
                    HStack(spacing: 4) {
                        Image(systemName: status.isCharging ? "bolt.fill" : (status.isPluggedIn ? "powerplug.fill" : "battery.75"))
                            .font(.system(size: 10, weight: .semibold))
                            .foregroundStyle(fillColor)
                        Text(status.isPluggedIn ? "Power Adapter" : "Internal Battery")
                            .font(Tokens.Typography.caption)
                            .foregroundStyle(Tokens.textSecondary)
                    }
                }
            }
        }
    }

    private var tallColumnBody: some View {
        VStack(alignment: .leading, spacing: 8) {
            TileLabel(title: "Battery")
            Spacer(minLength: 0)
            HStack {
                Spacer(minLength: 0)
                ringGauge(diameter: 76, labelFont: .system(size: 18, weight: .bold))
                Spacer(minLength: 0)
            }
            Spacer(minLength: 0)
            HStack(spacing: 4) {
                Image(systemName: status.isCharging ? "bolt.fill" : "battery.75")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(fillColor)
                Text(status.stateText)
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(Tokens.textSecondary)
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity, alignment: .center)
        }
    }

    private var largeBody: some View {
        VStack(alignment: .leading, spacing: 10) {
            TileLabel(title: "Battery", trailing: status.isPluggedIn ? "AC Power" : "Internal")
            Spacer(minLength: 0)
            HStack(alignment: .center, spacing: 16) {
                ringGauge(diameter: 80, labelFont: .system(size: 14, weight: .bold), iconOnly: true)
                VStack(alignment: .leading, spacing: 4) {
                    Text("\(status.percent)%")
                        .font(.system(size: 36, weight: .bold))
                        .monospacedDigit()
                        .foregroundStyle(Tokens.textPrimary)
                    Text(status.stateText)
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textSecondary)
                }
                Spacer(minLength: 0)
            }
            Spacer(minLength: 0)
            progressBar(height: 6)
        }
    }

    private func ringGauge(diameter: CGFloat, labelFont: Font, iconOnly: Bool = false) -> some View {
        ZStack {
            Circle().stroke(Tokens.Fill.track, lineWidth: 6)
            Circle()
                .trim(from: 0, to: CGFloat(min(max(status.percent, 0), 100)) / 100)
                .stroke(fillColor, style: StrokeStyle(lineWidth: 6, lineCap: .round))
                .rotationEffect(.degrees(-90))
            if iconOnly {
                Image(systemName: status.isCharging ? "bolt.fill" : (status.isPluggedIn ? "powerplug.fill" : "battery.75"))
                    .font(.system(size: 20, weight: .semibold))
                    .foregroundStyle(fillColor)
            } else {
                Text("\(status.percent)%")
                    .font(labelFont)
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textPrimary)
            }
        }
        .frame(width: diameter, height: diameter)
    }

    private func progressBar(height: CGFloat) -> some View {
        GeometryReader { proxy in
            ZStack(alignment: .leading) {
                Capsule().fill(Tokens.Fill.track)
                Capsule()
                    .fill(fillColor)
                    .frame(width: max(height, proxy.size.width * CGFloat(status.percent) / 100))
            }
        }
        .frame(height: height)
    }
}

// MARK: - Clipboard

struct ClipboardTile: View {
    let items: [ClipboardItem]
    var accent: Color = Tokens.accentPrayer
    var cols: Int = 1
    var rows: Int = 1
    @ObservedObject private var monitor = ClipboardMonitor.shared

    private var maxItems: Int {
        if rows >= 2 && cols >= 3 { return 12 }
        if rows >= 2 { return 7 }
        return cols >= 3 ? 6 : 3
    }

    private var usesTwoColumns: Bool {
        cols >= 3 && items.count > (rows >= 2 ? 4 : 3)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            TileLabel(title: "Clipboard", trailing: items.isEmpty ? nil : "\(items.count)")
            let shown = Array(items.prefix(maxItems))
            if usesTwoColumns {
                LazyVGrid(
                    columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)],
                    spacing: 2
                ) {
                    ForEach(shown) { item in
                        clipboardRow(item)
                    }
                }
            } else {
                ForEach(shown) { item in
                    clipboardRow(item)
                }
            }
            Spacer(minLength: 0)
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Clipboard")
    }

    private func clipboardRow(_ item: ClipboardItem) -> some View {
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
                } else if cols >= 2 && !usesTwoColumns, let source = item.sourceApp, !source.isEmpty {
                    Text(source)
                        .font(.system(size: 9, weight: .medium))
                        .foregroundStyle(Tokens.textMuted)
                        .lineLimit(1)
                }
            }
            .frame(maxWidth: .infinity, minHeight: 26, alignment: .leading)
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

    private static let appNameLock = NSLock()
    private static var appNameCache: [String: String?] = [:]

    static func appName(_ bundleID: String?) -> String? {
        guard let bundleID else { return nil }
        appNameLock.lock()
        if let cached = appNameCache[bundleID] {
            appNameLock.unlock()
            return cached
        }
        appNameLock.unlock()

        let resolved: String?
        if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) {
            resolved = FileManager.default.displayName(atPath: url.path).replacingOccurrences(of: ".app", with: "")
        } else {
            resolved = nil
        }

        appNameLock.lock()
        if appNameCache.count > 128 { appNameCache.removeAll(keepingCapacity: true) }
        appNameCache[bundleID] = resolved
        appNameLock.unlock()
        return resolved
    }

    static func open(_ bundleID: String?) {
        guard let bundleID, let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) else { return }
        NSWorkspace.shared.openApplication(at: url, configuration: NSWorkspace.OpenConfiguration())
    }
}

struct AgentsTile: View {
    let sessions: [AgentSession]
    let now: Date
    var cols: Int = 1
    var rows: Int = 1
    @ObservedObject private var peerManager = SyncPeerManager.shared
    @State private var selectedPeerID: String? = nil

    private var activePeer: LinkedPeerState? {
        guard let selectedPeerID else { return nil }
        return peerManager.livePeers.first(where: { $0.id == selectedPeerID })
    }

    private var activeSessions: [AgentSession] {
        if let peer = activePeer {
            return SyncPeerManager.agentSessions(from: peer.snapshot)
        }
        return sessions
    }

    private var maxRows: Int {
        if rows >= 2 && cols >= 3 { return 8 }
        if rows >= 2 { return 5 }
        return cols >= 3 ? 4 : 2
    }

    private var usesTwoColumns: Bool {
        cols >= 3 && activeSessions.count > 2
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 6) {
                TileLabel(
                    title: "Agents",
                    trailing: activeSessions.count > maxRows ? "+\(activeSessions.count - maxRows) more" : nil)
                if !peerManager.livePeers.isEmpty {
                    Spacer(minLength: 4)
                    PeerEnvironmentSwitcher(
                        localTitle: "This Mac",
                        peers: peerManager.livePeers,
                        selectedPeerID: $selectedPeerID
                    )
                }
            }
            let shown = Array(activeSessions.prefix(maxRows))
            if usesTwoColumns {
                LazyVGrid(
                    columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)],
                    spacing: 4
                ) {
                    ForEach(shown) { session in
                        AgentRow(session: session, now: now, showAppName: true)
                    }
                }
            } else {
                ForEach(shown) { session in
                    AgentRow(session: session, now: now, showAppName: cols >= 2)
                }
            }
            Spacer(minLength: 0)
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Agents")
    }
}

private struct PeerEnvironmentSwitcher: View {
    let localTitle: String
    let peers: [LinkedPeerState]
    @Binding var selectedPeerID: String?

    var body: some View {
        HStack(spacing: 3) {
            pill(title: localTitle, id: nil)
            ForEach(peers) { peer in
                pill(title: peer.displayName, id: peer.id)
            }
        }
    }

    private func pill(title: String, id: String?) -> some View {
        let selected = selectedPeerID == id
        return Button {
            selectedPeerID = id
        } label: {
            Text(title)
                .font(.system(size: 9.5, weight: selected ? .semibold : .medium))
                .lineLimit(1)
                .padding(.horizontal, 7)
                .padding(.vertical, 2.5)
                .background(
                    Capsule()
                        .fill(selected ? Color.white.opacity(0.16) : Tokens.Fill.pill)
                )
                .overlay(
                    Capsule()
                        .stroke(selected ? Color.white.opacity(0.28) : Tokens.Border.hairline, lineWidth: 0.6)
                )
                .foregroundStyle(selected ? Tokens.textPrimary : Tokens.textSecondary)
        }
        .buttonStyle(TactileButtonStyle())
    }
}

private struct AgentRow: View {
    let session: AgentSession
    let now: Date
    var showAppName: Bool = false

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
            HStack(spacing: 6) {
                if session.state == .running {
                    MatrixWorkingGlyph(color: Tokens.providerAntigravity, dotSize: 2.5, spacing: 1.5, active: true)
                } else {
                    Circle()
                        .fill(session.state == .waiting ? Tokens.stateWarning : Tokens.textMuted)
                        .frame(width: 5, height: 5)
                        .accessibilityHidden(true)
                }
                Text(session.title)
                    .font(Tokens.Typography.value)
                    .foregroundStyle(Tokens.textPrimary)
                    .lineLimit(1)
                if showAppName, let app = AgentTileFormat.appName(session.appBundleID) {
                    Text(app)
                        .font(Tokens.Typography.monoMeta)
                        .foregroundStyle(Tokens.textMuted)
                        .lineLimit(1)
                }
                Spacer(minLength: 4)
                Text(word)
                    .font(Tokens.Typography.monoMeta)
                    .monospacedDigit()
                    .contentTransition(.numericText())
                    .foregroundStyle(session.state == .waiting ? Tokens.stateWarning : Tokens.textSecondary)
                    .lineLimit(1)
                    .fixedSize()
            }
            .frame(maxWidth: .infinity, minHeight: 30, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(TactileButtonStyle())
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
    var cols: Int = 1
    var rows: Int = 1

    private var maxRows: Int {
        if rows >= 2 && cols >= 3 { return 6 }
        if rows >= 2 { return 4 }
        return cols >= 3 ? 4 : 2
    }

    private var usesTwoColumns: Bool {
        cols >= 3 && builds.count > 2
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            TileLabel(
                title: "Actions",
                trailing: builds.count > maxRows ? "+\(builds.count - maxRows) more" : nil)
            let shown = Array(builds.prefix(maxRows))
            if usesTwoColumns {
                LazyVGrid(
                    columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)],
                    spacing: 4
                ) {
                    ForEach(shown) { build in
                        ActionsRow(build: build, now: now, showDetail: true)
                    }
                }
            } else {
                ForEach(shown) { build in
                    ActionsRow(build: build, now: now, showDetail: cols >= 2)
                }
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
    var showDetail: Bool = false

    private var contextLine: String? {
        let base = ActionsTileFormat.context(build)
        if showDetail, let failed = build.failedWorkflows.first {
            return [base, failed].compactMap { $0 }.joined(separator: " · ")
        }
        return base
    }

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
                if let context = contextLine {
                    Text(context)
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textSecondary)
                        .lineLimit(1)
                        .truncationMode(.middle)
                }
            }
            .frame(maxWidth: .infinity, minHeight: 30, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(ActionsTileFormat.label(build))
    }
}
