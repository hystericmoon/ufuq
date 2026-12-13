import AppKit
import SwiftUI
import UfuqCore

/// Words for the Now Playing tile and its spoken labels.
enum NowPlayingFormat {
    /// "Bertaut by Nadin Amizah", or just the title.
    static func description(_ track: NowPlaying) -> String {
        track.artist.map { "\(track.title) by \($0)" } ?? track.title
    }

    static func playPauseLabel(_ track: NowPlaying) -> String {
        "\(track.isPlaying ? "Pause" : "Play"), \(description(track))"
    }

    static func value(_ track: NowPlaying) -> String {
        "\(track.isPlaying ? "Playing" : "Paused"), \(description(track))"
    }

    /// Target of a ±10 s seek from the current position, clamped to the track.
    static func seekTarget(_ track: NowPlaying, by delta: TimeInterval, at now: Date) -> TimeInterval {
        let position = track.position(at: now) ?? 0
        var target = max(0, position + delta)
        if let duration = track.duration { target = min(target, duration) }
        return target
    }

    enum KeyInput {
        case space
        case left
        case right
    }

    /// Maps a focused-tile key press to a media command, or `nil` when the key should fall
    /// through (e.g. arrow keys when the track has no position).
    static func command(for key: KeyInput, track: NowPlaying, at now: Date, seekStep: TimeInterval = 10) -> NowPlayingCommand? {
        switch key {
        case .space:
            return .playPause
        case .left:
            guard track.position(at: now) != nil else { return nil }
            return .seek(to: seekTarget(track, by: -seekStep, at: now))
        case .right:
            guard track.position(at: now) != nil else { return nil }
            return .seek(to: seekTarget(track, by: seekStep, at: now))
        }
    }
}

/// Decodes artwork once per payload; the tile redraws every second.
private enum ArtworkCache {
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

/// Bento Now Playing tile that adapts across all spans (`1×1` to `4×2`).
struct NowPlayingTile: View {
    let track: NowPlaying
    let now: Date
    var cols: Int = 1
    var rows: Int = 1
    var accent: Color = Tokens.accentPrayer
    @Environment(\.bentoEditMode) private var isBentoEditing

    private static let seekStep: TimeInterval = 10

    private var positionAndDuration: (position: TimeInterval, duration: TimeInterval, fraction: Double)? {
        guard let duration = track.duration,
              let position = track.position(at: now),
              let fraction = FloatingNowPlayingLayout.progressFraction(position: position, duration: duration) else {
            return nil
        }
        return (position, duration, fraction)
    }

    private var subtitleWithAlbum: String? {
        let parts = [track.artist, track.album].compactMap { value -> String? in
            guard let trimmed = value?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
                return nil
            }
            return trimmed
        }
        return parts.isEmpty ? nil : parts.joined(separator: " · ")
    }

    var body: some View {
        Group {
            if rows >= 2 && cols >= 3 {
                largeSplitBody
            } else if rows >= 2 && cols == 2 {
                squareHeroBody
            } else if rows >= 2 {
                tallColumnBody
            } else if cols >= 2 {
                wideRowBody
            } else {
                compactBody
            }
        }
        .onKeyPress(.space) {
            NowPlayingControl.send(.playPause)
            return .handled
        }
        .onKeyPress(.leftArrow) { seek(-Self.seekStep) }
        .onKeyPress(.rightArrow) { seek(Self.seekStep) }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Now playing")
        .accessibilityValue(NowPlayingFormat.value(track))
        .accessibilityAction(named: Text(NowPlayingFormat.playPauseLabel(track))) { NowPlayingControl.send(.playPause) }
        .accessibilityAction(named: Text("Next track")) { NowPlayingControl.send(.next) }
        .accessibilityAction(named: Text("Previous track")) { NowPlayingControl.send(.previous) }
        .accessibilityAction(named: Text("Forward 10 seconds")) { _ = seek(Self.seekStep) }
        .accessibilityAction(named: Text("Back 10 seconds")) { _ = seek(-Self.seekStep) }
        .accessibilityAction(named: Text("Float mini player")) { NowPlayingControl.toggleFloating(track) }
    }

    // MARK: - Span Layouts

    /// 1×1 (inner 120 × 88)
    private var compactBody: some View {
        VStack(alignment: .leading, spacing: 6) {
            headerRow(showAppName: false)
            HStack(spacing: 10) {
                artwork(size: 32, radius: 8)
                VStack(alignment: .leading, spacing: 0) {
                    MarqueeText(
                        text: track.title,
                        font: Tokens.Typography.value,
                        color: Tokens.textPrimary
                    )
                    if let artist = track.artist, !artist.isEmpty {
                        MarqueeText(
                            text: artist,
                            font: Tokens.Typography.caption,
                            color: Tokens.textSecondary
                        )
                    }
                }
            }
            Spacer(minLength: 0)
            HStack(spacing: 0) {
                control("backward.fill", label: "Previous track") { NowPlayingControl.send(.previous) }
                Spacer(minLength: 0)
                control(track.isPlaying ? "pause.fill" : "play.fill", label: NowPlayingFormat.playPauseLabel(track)) {
                    NowPlayingControl.send(.playPause)
                }
                Spacer(minLength: 0)
                control("forward.fill", label: "Next track") { NowPlayingControl.send(.next) }
            }
        }
    }

    /// 2×1, 3×1, 4×1 (inner 272..576 × 88)
    private var wideRowBody: some View {
        VStack(alignment: .leading, spacing: 6) {
            headerRow(showAppName: cols >= 3)
            HStack(spacing: 10) {
                artwork(size: 56, radius: 10)
                VStack(alignment: .leading, spacing: 2) {
                    MarqueeText(
                        text: track.title,
                        font: .system(size: 13, weight: .semibold),
                        color: Tokens.textPrimary
                    )
                    if let line = cols >= 3 ? subtitleWithAlbum : track.artist, !line.isEmpty {
                        MarqueeText(
                            text: line,
                            font: Tokens.Typography.caption,
                            color: Tokens.textSecondary
                        )
                    }
                    if let progress = positionAndDuration {
                        Spacer(minLength: 2)
                        progressBar(progress, showTimes: cols >= 3)
                    }
                }
                Spacer(minLength: 4)
                HStack(spacing: cols >= 3 ? 6 : 2) {
                    control("backward.fill", label: "Previous track") { NowPlayingControl.send(.previous) }
                    prominentPlayPauseButton(diameter: 32, iconSize: 13)
                    control("forward.fill", label: "Next track") { NowPlayingControl.send(.next) }
                }
            }
            Spacer(minLength: 0)
        }
    }

    /// 1×2 (inner 120 × 208)
    private var tallColumnBody: some View {
        VStack(alignment: .leading, spacing: 6) {
            headerRow(showAppName: false)
            HStack {
                Spacer(minLength: 0)
                artwork(size: 82, radius: 12)
                Spacer(minLength: 0)
            }
            VStack(alignment: .leading, spacing: 1) {
                MarqueeText(
                    text: track.title,
                    font: .system(size: 13, weight: .semibold),
                    color: Tokens.textPrimary
                )
                if let artist = track.artist, !artist.isEmpty {
                    MarqueeText(
                        text: artist,
                        font: Tokens.Typography.caption,
                        color: Tokens.textSecondary
                    )
                }
            }
            if let progress = positionAndDuration {
                progressBar(progress, showTimes: true)
            }
            Spacer(minLength: 0)
            HStack(spacing: 0) {
                control("backward.fill", label: "Previous track") { NowPlayingControl.send(.previous) }
                Spacer(minLength: 0)
                prominentPlayPauseButton(diameter: 30, iconSize: 12)
                Spacer(minLength: 0)
                control("forward.fill", label: "Next track") { NowPlayingControl.send(.next) }
            }
        }
    }

    /// 2×2 (inner 272 × 208)
    private var squareHeroBody: some View {
        VStack(alignment: .leading, spacing: 8) {
            headerRow(showAppName: true)
            HStack(alignment: .center, spacing: 12) {
                artwork(size: 86, radius: 12)
                VStack(alignment: .leading, spacing: 3) {
                    MarqueeText(
                        text: track.title,
                        font: .system(size: 15, weight: .bold),
                        color: Tokens.textPrimary
                    )
                    if let artist = track.artist, !artist.isEmpty {
                        MarqueeText(
                            text: artist,
                            font: .system(size: 12, weight: .medium),
                            color: Tokens.textSecondary
                        )
                    }
                    if let album = track.album, !album.isEmpty {
                        MarqueeText(
                            text: album,
                            font: Tokens.Typography.caption,
                            color: Tokens.textMuted
                        )
                    }
                }
            }
            Spacer(minLength: 2)
            if let progress = positionAndDuration {
                progressBar(progress, showTimes: true)
            }
            HStack(spacing: 12) {
                Spacer(minLength: 0)
                if track.position(at: now) != nil {
                    control("gobackward.10", label: "Back 10 seconds", size: 12) { _ = seek(-Self.seekStep) }
                }
                control("backward.fill", label: "Previous track", size: 13) { NowPlayingControl.send(.previous) }
                prominentPlayPauseButton(diameter: 36, iconSize: 14)
                control("forward.fill", label: "Next track", size: 13) { NowPlayingControl.send(.next) }
                if track.position(at: now) != nil {
                    control("goforward.10", label: "Forward 10 seconds", size: 12) { _ = seek(Self.seekStep) }
                }
                Spacer(minLength: 0)
            }
        }
    }

    /// 3×2, 4×2 (inner 424..576 × 208)
    private var largeSplitBody: some View {
        HStack(alignment: .center, spacing: 16) {
            artwork(size: 168, radius: 14)
            VStack(alignment: .leading, spacing: 6) {
                headerRow(showAppName: true)
                Spacer(minLength: 2)
                VStack(alignment: .leading, spacing: 3) {
                    MarqueeText(
                        text: track.title,
                        font: .system(size: 17, weight: .bold),
                        color: Tokens.textPrimary
                    )
                    if let artist = track.artist, !artist.isEmpty {
                        MarqueeText(
                            text: artist,
                            font: .system(size: 13, weight: .medium),
                            color: Tokens.textSecondary
                        )
                    }
                    if let album = track.album, !album.isEmpty {
                        MarqueeText(
                            text: album,
                            font: Tokens.Typography.caption,
                            color: Tokens.textMuted
                        )
                    }
                }
                Spacer(minLength: 4)
                if let progress = positionAndDuration {
                    progressBar(progress, showTimes: true)
                }
                HStack(spacing: 16) {
                    if track.position(at: now) != nil {
                        control("gobackward.10", label: "Back 10 seconds", size: 13) { _ = seek(-Self.seekStep) }
                    }
                    control("backward.fill", label: "Previous track", size: 14) { NowPlayingControl.send(.previous) }
                    prominentPlayPauseButton(diameter: 38, iconSize: 15)
                    control("forward.fill", label: "Next track", size: 14) { NowPlayingControl.send(.next) }
                    if track.position(at: now) != nil {
                        control("goforward.10", label: "Forward 10 seconds", size: 13) { _ = seek(Self.seekStep) }
                    }
                    Spacer(minLength: 0)
                }
            }
        }
    }

    // MARK: - Shared Pieces

    private func headerRow(showAppName: Bool) -> some View {
        HStack(spacing: 4) {
            Text("NOW PLAYING")
                .font(Tokens.Typography.tileLabel)
                .tracking(0.75)
                .foregroundStyle(Tokens.textSecondary)
                .lineLimit(1)
            Spacer(minLength: 4)
            if showAppName, let appName = track.appName, !appName.isEmpty {
                Text(appName)
                    .font(Tokens.Typography.monoMeta)
                    .foregroundStyle(Tokens.textMuted)
                    .lineLimit(1)
            }
            Button {
                FeedbackEngine.shared.trigger(.widgetToggle)
                NowPlayingControl.toggleFloating(track)
            } label: {
                Image(systemName: "pip.enter")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(Tokens.textSecondary)
                    .frame(width: 24, height: 24)
                    .background(Circle().fill(Tokens.Fill.pill))
                    .overlay(Circle().stroke(Tokens.Border.hairline, lineWidth: 0.6))
                    .contentShape(Circle())
            }
            .buttonStyle(TactileButtonStyle())
            .padding(.vertical, -4)
            .help("Float mini player")
            .accessibilityLabel("Float mini player")
        }
        .padding(.trailing, isBentoEditing ? 56 : 0)
        .frame(minHeight: 16, alignment: .leading)
    }

    private func progressBar(
        _ progress: (position: TimeInterval, duration: TimeInterval, fraction: Double),
        showTimes: Bool
    ) -> some View {
        VStack(spacing: 3) {
            GeometryReader { geo in
                let width = max(geo.size.width, 1)
                ZStack(alignment: .leading) {
                    Capsule().fill(Tokens.Fill.track).frame(height: 3.5)
                    Capsule().fill(accent).frame(width: max(3.5, width * progress.fraction), height: 3.5)
                }
                .frame(maxHeight: .infinity)
                .contentShape(Rectangle())
                .gesture(
                    DragGesture(minimumDistance: 0)
                        .onEnded { value in
                            let ratio = min(1, max(0, value.location.x / width))
                            FeedbackEngine.shared.trigger(.mediaTap)
                            NowPlayingControl.send(.seek(to: ratio * progress.duration))
                        }
                )
            }
            .frame(height: 10)
            if showTimes {
                HStack {
                    Text(FloatingNowPlayingLayout.timeString(progress.position))
                    Spacer(minLength: 4)
                    Text(FloatingNowPlayingLayout.timeString(progress.duration))
                }
                .font(Tokens.Typography.monoMeta)
                .monospacedDigit()
                .foregroundStyle(Tokens.textMuted)
            }
        }
    }

    private func prominentPlayPauseButton(diameter: CGFloat, iconSize: CGFloat) -> some View {
        Button {
            FeedbackEngine.shared.trigger(.mediaTap)
            NowPlayingControl.send(.playPause)
        } label: {
            Image(systemName: track.isPlaying ? "pause.fill" : "play.fill")
                .font(.system(size: iconSize, weight: .bold))
                .foregroundStyle(Tokens.notchBg)
                .frame(width: diameter, height: diameter)
                .background(Circle().fill(Tokens.textPrimary))
                .overlay(Circle().stroke(Color.white.opacity(0.35), lineWidth: 0.75))
        }
        .buttonStyle(TactileButtonStyle())
        .accessibilityLabel(NowPlayingFormat.playPauseLabel(track))
    }

    private func seek(_ delta: TimeInterval) -> KeyPress.Result {
        guard track.position(at: now) != nil else { return .ignored }
        NowPlayingControl.send(.seek(to: NowPlayingFormat.seekTarget(track, by: delta, at: now)))
        return .handled
    }

    @ViewBuilder
    private func artwork(size: CGFloat, radius: CGFloat) -> some View {
        let shape = RoundedRectangle(cornerRadius: radius, style: .continuous)
        Group {
            if let data = track.artwork, let image = ArtworkCache.image(for: data) {
                Image(nsImage: image).resizable().scaledToFill()
            } else if let urlString = track.artworkURL, let url = URL(string: urlString) {
                AsyncImage(url: url) { phase in
                    if let image = phase.image {
                        image.resizable().scaledToFill()
                    } else {
                        glyph(iconSize: size * 0.36)
                    }
                }
            } else {
                glyph(iconSize: size * 0.36)
            }
        }
        .frame(width: size, height: size)
        .clipShape(shape)
        .overlay(shape.stroke(Color.white.opacity(size >= 56 ? 0.12 : 0), lineWidth: 0.75))
        .accessibilityHidden(true)
    }

    private func glyph(iconSize: CGFloat) -> some View {
        ZStack {
            Tokens.Fill.track
            Image(systemName: "music.note")
                .font(.system(size: max(12, iconSize), weight: .semibold))
                .foregroundStyle(Tokens.textSecondary)
        }
    }

    private func control(_ symbol: String, label: String, size: CGFloat = 12, action: @escaping () -> Void) -> some View {
        Button {
            FeedbackEngine.shared.trigger(.mediaTap)
            action()
        } label: {
            Image(systemName: symbol)
                .font(.system(size: size, weight: .semibold))
                .foregroundStyle(Tokens.textPrimary)
                .frame(width: 28, height: 28)
                .contentShape(Rectangle())
        }
        .buttonStyle(TactileButtonStyle(scale: 0.92))
        .accessibilityLabel(label)
    }
}
