import AppKit
import SwiftUI
import UfuqCore

@MainActor
final class FloatingNowPlayingModel: ObservableObject {
    @Published var track: NowPlaying?
    @Published var now: Date = Date()
}

/// Pure layout and formatting helpers for the detached Floating Now Playing mini-player.
enum FloatingNowPlayingLayout {
    static func clampedOrigin(
        _ desired: NSPoint?,
        panelSize: CGSize,
        visibleFrame: NSRect,
        margin: CGFloat = 24
    ) -> NSPoint {
        let raw = desired ?? NSPoint(
            x: visibleFrame.maxX - panelSize.width - margin,
            y: visibleFrame.minY + margin
        )
        let maxX = max(visibleFrame.minX, visibleFrame.maxX - panelSize.width)
        let maxY = max(visibleFrame.minY, visibleFrame.maxY - panelSize.height)
        return NSPoint(
            x: min(max(raw.x, visibleFrame.minX), maxX),
            y: min(max(raw.y, visibleFrame.minY), maxY)
        )
    }

    static func progressFraction(position: TimeInterval?, duration: TimeInterval?) -> Double? {
        guard let position, let duration, duration > 0 else { return nil }
        return min(1, max(0, position / duration))
    }

    static func timeString(_ seconds: TimeInterval) -> String {
        let clamped = max(0, Int(seconds.rounded(.down)))
        let mins = clamped / 60
        let secs = clamped % 60
        return String(format: "%d:%02d", mins, secs)
    }
}

/// Detached draggable Now Playing mini-player that floats above windows even when the notch is collapsed.
final class FloatingNowPlayingPanel: NSPanel {
    static let size = CGSize(width: 284, height: 112)
    var onClose: (() -> Void)?

    init(model: FloatingNowPlayingModel, onClose: @escaping () -> Void) {
        self.onClose = onClose
        super.init(
            contentRect: NSRect(origin: .zero, size: Self.size),
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: false
        )
        isFloatingPanel = true
        level = .floating
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        backgroundColor = .clear
        isOpaque = false
        hasShadow = false
        hidesOnDeactivate = false
        isMovableByWindowBackground = true
        isReleasedWhenClosed = false
        animationBehavior = .utilityWindow
        title = "Ufuq Now Playing"
        setAccessibilityLabel("Ufuq Floating Now Playing")

        let container = NSView(frame: NSRect(origin: .zero, size: Self.size))
        container.autoresizingMask = [.width, .height]
        let host = NSHostingView(rootView: FloatingNowPlayingView(model: model, onClose: onClose))
        host.sizingOptions = []
        host.translatesAutoresizingMaskIntoConstraints = true
        host.frame = container.bounds
        host.autoresizingMask = [.width, .height]
        container.addSubview(host)
        contentView = container
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    override func cancelOperation(_ sender: Any?) {
        onClose?()
    }
}

private enum FloatingArtworkCache {
    private static var lastData: Data?
    private static var lastImage: NSImage?

    static func image(for data: Data) -> NSImage? {
        if lastData == data { return lastImage }
        let image = NSImage(data: data)
        lastData = data
        lastImage = image
        return image
    }
}

struct FloatingNowPlayingView: View {
    @ObservedObject var model: FloatingNowPlayingModel
    let onClose: () -> Void

    @AppStorage(AppSettings.glassAmountKey) private var storedGlassAmount = UfuqGlassMix.defaultAmount
    @AppStorage(AppSettings.accentKey) private var accentRaw = UfuqAccent.emerald.rawValue
    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency
    @Environment(\.colorSchemeContrast) private var contrast

    private var resolvedGlassAmount: Double {
        UfuqGlassMix.clamp(storedGlassAmount)
    }

    private var resolvedAccent: Color {
        Color(hex: (UfuqAccent(rawValue: accentRaw) ?? .emerald).hex)
    }

    private var isSolid: Bool {
        reduceTransparency || contrast == .increased || UfuqGlassMix.isSolid(resolvedGlassAmount)
    }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: Tokens.Radius.peek, style: .continuous)
        VStack(spacing: 8) {
            if let track = model.track {
                topRow(track: track)
                if let duration = track.duration,
                   let position = track.position(at: model.now),
                   let fraction = FloatingNowPlayingLayout.progressFraction(position: position, duration: duration) {
                    progressRow(position: position, duration: duration, fraction: fraction)
                } else {
                    Spacer(minLength: 0)
                }
                controlsRow(track: track)
            } else {
                emptyState
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 10)
        .frame(width: FloatingNowPlayingPanel.size.width, height: FloatingNowPlayingPanel.size.height)
        .background {
            if isSolid {
                shape.fill(Tokens.notchBg)
            } else {
                #if compiler(>=6.2)
                if #available(macOS 26.0, *) {
                    Color.clear
                        .glassEffect(.regular.tint(Tokens.Fill.glassTint), in: shape)
                        .overlay(shape.fill(Color.black.opacity(UfuqGlassMix.overlayBlackOpacity(for: resolvedGlassAmount))))
                        .clipShape(shape)
                        .mask(shape)
                } else {
                    shape.fill(.regularMaterial)
                        .overlay(shape.fill(Color.black.opacity(UfuqGlassMix.overlayBlackOpacity(for: resolvedGlassAmount))))
                }
                #else
                shape.fill(.regularMaterial)
                    .overlay(shape.fill(Color.black.opacity(UfuqGlassMix.overlayBlackOpacity(for: resolvedGlassAmount))))
                #endif
            }
        }
        .overlay(
            shape.stroke(
                OpticalRim.shellStroke(intensity: contrast == .increased ? 1.0 : (isSolid ? 0.35 : max(0.45, resolvedGlassAmount))),
                lineWidth: contrast == .increased ? 1.25 : 0.9
            )
        )
        .environment(\.colorScheme, .dark)
        .onKeyPress(.space) {
            guard model.track != nil else { return .ignored }
            FeedbackEngine.shared.trigger(.mediaTap)
            NowPlayingControl.send(.playPause)
            return .handled
        }
        .onKeyPress(.leftArrow) {
            guard let track = model.track, track.position(at: model.now) != nil else { return .ignored }
            FeedbackEngine.shared.trigger(.mediaTap)
            NowPlayingControl.send(.seek(to: NowPlayingFormat.seekTarget(track, by: -10, at: model.now)))
            return .handled
        }
        .onKeyPress(.rightArrow) {
            guard let track = model.track, track.position(at: model.now) != nil else { return .ignored }
            FeedbackEngine.shared.trigger(.mediaTap)
            NowPlayingControl.send(.seek(to: NowPlayingFormat.seekTarget(track, by: 10, at: model.now)))
            return .handled
        }
    }

    private func topRow(track: NowPlaying) -> some View {
        HStack(spacing: 10) {
            artwork(for: track)
            VStack(alignment: .leading, spacing: 1) {
                MarqueeText(
                    text: track.title,
                    font: .system(size: 13, weight: .semibold),
                    color: Tokens.textPrimary
                )
                if let artist = track.artist {
                    MarqueeText(
                        text: artist,
                        font: .system(size: 11),
                        color: Tokens.textSecondary
                    )
                }
            }
            Spacer(minLength: 4)
            closeButton
        }
    }

    private func progressRow(position: TimeInterval, duration: TimeInterval, fraction: Double) -> some View {
        HStack(spacing: 6) {
            Text(FloatingNowPlayingLayout.timeString(position))
                .font(Tokens.Typography.monoMeta)
                .monospacedDigit()
                .foregroundStyle(Tokens.textMuted)
            GeometryReader { geo in
                let width = max(geo.size.width, 1)
                ZStack(alignment: .leading) {
                    Capsule()
                        .fill(Tokens.Fill.track)
                        .frame(height: 3.5)
                    Capsule()
                        .fill(resolvedAccent)
                        .frame(width: max(3.5, width * fraction), height: 3.5)
                }
                .frame(maxHeight: .infinity)
                .contentShape(Rectangle())
                .gesture(
                    DragGesture(minimumDistance: 0)
                        .onEnded { value in
                            let ratio = min(1, max(0, value.location.x / width))
                            FeedbackEngine.shared.trigger(.mediaTap)
                            NowPlayingControl.send(.seek(to: ratio * duration))
                        }
                )
            }
            .frame(height: 12)
            Text(FloatingNowPlayingLayout.timeString(duration))
                .font(Tokens.Typography.monoMeta)
                .monospacedDigit()
                .foregroundStyle(Tokens.textMuted)
        }
    }

    private func controlsRow(track: NowPlaying) -> some View {
        HStack(spacing: 18) {
            Spacer(minLength: 0)
            controlButton("backward.fill", label: "Previous track") {
                NowPlayingControl.send(.previous)
            }
            Button {
                FeedbackEngine.shared.trigger(.mediaTap)
                NowPlayingControl.send(.playPause)
            } label: {
                Image(systemName: track.isPlaying ? "pause.fill" : "play.fill")
                    .font(.system(size: 13, weight: .bold))
                    .foregroundStyle(Tokens.notchBg)
                    .frame(width: 30, height: 30)
                    .background(Circle().fill(Tokens.textPrimary))
                    .overlay(Circle().stroke(Color.white.opacity(0.35), lineWidth: 0.75))
            }
            .buttonStyle(TactileButtonStyle())
            .accessibilityLabel(NowPlayingFormat.playPauseLabel(track))
            controlButton("forward.fill", label: "Next track") {
                NowPlayingControl.send(.next)
            }
            Spacer(minLength: 0)
        }
    }

    private var emptyState: some View {
        VStack(spacing: 6) {
            HStack {
                Spacer()
                closeButton
            }
            HStack(spacing: 8) {
                Image(systemName: "music.note")
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundStyle(Tokens.textSecondary)
                Text("Nothing playing")
                    .font(Tokens.Typography.value)
                    .foregroundStyle(Tokens.textSecondary)
            }
            Spacer(minLength: 0)
        }
    }

    private var closeButton: some View {
        Button {
            FeedbackEngine.shared.trigger(.widgetToggle)
            onClose()
        } label: {
            Image(systemName: "xmark")
                .font(.system(size: 9.5, weight: .bold))
                .foregroundStyle(Tokens.textSecondary)
                .frame(width: 24, height: 24)
                .background(Circle().fill(Tokens.Fill.pill))
                .overlay(Circle().stroke(Tokens.Border.hairline, lineWidth: 0.6))
                .contentShape(Circle())
        }
        .buttonStyle(TactileButtonStyle())
        .accessibilityLabel("Close Floating Now Playing")
    }

    private func controlButton(_ symbol: String, label: String, action: @escaping () -> Void) -> some View {
        Button {
            FeedbackEngine.shared.trigger(.mediaTap)
            action()
        } label: {
            Image(systemName: symbol)
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(Tokens.textPrimary)
                .frame(width: 28, height: 28)
                .contentShape(Rectangle())
        }
        .buttonStyle(TactileButtonStyle(scale: 0.92))
        .accessibilityLabel(label)
    }

    @ViewBuilder
    private func artwork(for track: NowPlaying) -> some View {
        let shape = RoundedRectangle(cornerRadius: 10, style: .continuous)
        Group {
            if let data = track.artwork, let image = FloatingArtworkCache.image(for: data) {
                Image(nsImage: image).resizable().scaledToFill()
            } else if let urlString = track.artworkURL, let url = URL(string: urlString) {
                AsyncImage(url: url) { phase in
                    if let image = phase.image {
                        image.resizable().scaledToFill()
                    } else {
                        artworkPlaceholder
                    }
                }
            } else {
                artworkPlaceholder
            }
        }
        .frame(width: 44, height: 44)
        .clipShape(shape)
        .overlay(shape.stroke(Tokens.Border.hairline, lineWidth: 0.75))
        .accessibilityHidden(true)
    }

    private var artworkPlaceholder: some View {
        ZStack {
            Tokens.Fill.track
            Image(systemName: "music.note")
                .font(.system(size: 16, weight: .semibold))
                .foregroundStyle(Tokens.textSecondary)
        }
    }
}

/// Manages showing, hiding, positioning, and ticking the detached Floating Now Playing mini-player.
@MainActor
final class FloatingNowPlayingController: ObservableObject {
    static let shared = FloatingNowPlayingController()

    private static let originXKey = "floatingNowPlayingOriginX"
    private static let originYKey = "floatingNowPlayingOriginY"

    @Published private(set) var isShown = false

    private let model = FloatingNowPlayingModel()
    private var panel: FloatingNowPlayingPanel?
    private var tickTask: Task<Void, Never>?
    private var moveObserver: NSObjectProtocol?

    private init() {}

    func toggle(track: NowPlaying?) {
        if isShown {
            close()
        } else {
            show(track: track)
        }
    }

    func update(track: NowPlaying?) {
        model.track = track
        model.now = Date()
    }

    func show(track: NowPlaying?) {
        model.track = track
        model.now = Date()

        let panel = self.panel ?? FloatingNowPlayingPanel(model: model) { [weak self] in
            self?.close()
        }
        self.panel = panel

        let defaults = UserDefaults.standard
        let desired: NSPoint?
        if defaults.object(forKey: Self.originXKey) != nil && defaults.object(forKey: Self.originYKey) != nil {
            desired = NSPoint(
                x: defaults.double(forKey: Self.originXKey),
                y: defaults.double(forKey: Self.originYKey)
            )
        } else {
            desired = nil
        }

        let visible = (NSScreen.main ?? NSScreen.screens.first)?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let origin = FloatingNowPlayingLayout.clampedOrigin(desired, panelSize: FloatingNowPlayingPanel.size, visibleFrame: visible)
        panel.setFrameOrigin(origin)
        panel.orderFrontRegardless()
        isShown = true

        if moveObserver == nil {
            moveObserver = NotificationCenter.default.addObserver(
                forName: NSWindow.didMoveNotification,
                object: panel,
                queue: .main
            ) { [weak panel] _ in
                guard let origin = panel?.frame.origin else { return }
                UserDefaults.standard.set(Double(origin.x), forKey: Self.originXKey)
                UserDefaults.standard.set(Double(origin.y), forKey: Self.originYKey)
            }
        }

        tickTask?.cancel()
        tickTask = Task { @MainActor [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 1_000_000_000)
                guard !Task.isCancelled, let self, self.isShown else { break }
                self.model.now = Date()
            }
        }
    }

    func close() {
        tickTask?.cancel()
        tickTask = nil
        panel?.orderOut(nil)
        isShown = false
    }
}
