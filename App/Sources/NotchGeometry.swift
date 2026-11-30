import CoreGraphics

/// Plain values taken from an `NSScreen`, so the math is testable without AppKit.
struct ScreenMetrics: Equatable {
    var frame: CGRect
    var visibleFrame: CGRect
    /// `safeAreaInsets.top`; above 0 only on screens with a notch.
    var safeAreaTop: CGFloat
    /// `auxiliaryTopLeftArea?.width`, 0 when nil.
    var auxLeftWidth: CGFloat
    /// `auxiliaryTopRightArea?.width`, 0 when nil.
    var auxRightWidth: CGFloat

    var hasNotch: Bool { safeAreaTop > 0 }
}

/// Panel frames in screen coordinates (origin bottom-left, like AppKit).
enum NotchGeometry {
    /// Spec sizes. On a notch screen the collapsed panel is widened so each wing keeps at least
    /// `minWingWidth` beside the camera housing (300 pt alone leaves ~56 pt per wing).
    static let collapsedSize = CGSize(width: 316, height: 32)
    static let peekSize = CGSize(width: 352, height: 92)
    static let hudSize = CGSize(width: 248, height: 54)
    static let minWingWidth: CGFloat = 102
    /// Smallest collapsed height on a screen without a notch (also used when the menu bar is
    /// auto-hidden and reports 0).
    static let minMenuBarHeight: CGFloat = 24
    /// Fallback when the system reports a notch but no auxiliary areas.
    static let fallbackNotchWidth: CGFloat = 200

    static func notchWidth(_ m: ScreenMetrics) -> CGFloat {
        guard m.hasNotch else { return 0 }
        guard m.auxLeftWidth > 0, m.auxRightWidth > 0 else { return fallbackNotchWidth }
        return max(0, m.frame.width - m.auxLeftWidth - m.auxRightWidth)
    }

    /// The camera housing, or nil on a screen without a notch.
    static func notchRect(_ m: ScreenMetrics) -> CGRect? {
        guard m.hasNotch else { return nil }
        let width = notchWidth(m)
        let x: CGFloat
        if m.auxLeftWidth > 0, m.auxRightWidth > 0 {
            x = m.frame.minX + m.auxLeftWidth
        } else {
            x = m.frame.midX - width / 2
        }
        return CGRect(x: x, y: m.frame.maxY - m.safeAreaTop, width: width, height: m.safeAreaTop)
    }

    /// Menu bar height on this screen, at least `minMenuBarHeight`.
    static func menuBarHeight(_ m: ScreenMetrics) -> CGFloat {
        max(minMenuBarHeight, m.frame.maxY - m.visibleFrame.maxY)
    }

    /// Height of the black strip on top of the open panel: the camera housing on a notch screen,
    /// at least the collapsed height elsewhere, so the wings stay where they were.
    static func stripHeight(_ m: ScreenMetrics) -> CGFloat {
        max(collapsedSize.height, m.hasNotch ? m.safeAreaTop : menuBarHeight(m))
    }

    /// `smallTiles`: how many small bento tiles are live (they set the open panel's width).
    static func size(
        for kind: NotchState.Kind,
        metrics m: ScreenMetrics,
        smallTiles: Int = 0,
        trayRow: Bool = false,
        showPrayer: Bool = true,
        showAI: Bool = true,
        compactAI: Bool = false,
        gridColumns: Int? = nil,
        customizing: Bool = false
    ) -> CGSize {
        let notch = notchWidth(m)
        switch kind {
        case .collapsed:
            guard m.hasNotch else {
                // No notch: a notch-like tab over the middle of the menu bar, as tall as the bar.
                return CGSize(width: collapsedSize.width, height: menuBarHeight(m))
            }
            let width = max(collapsedSize.width, notch + 2 * minWingWidth)
            return CGSize(width: width, height: max(collapsedSize.height, m.safeAreaTop))
        case .peek:
            return CGSize(width: max(peekSize.width, notch), height: peekSize.height)
        case .hud:
            let height = m.hasNotch ? max(hudSize.height, m.safeAreaTop + 26) : hudSize.height
            return CGSize(width: max(hudSize.width, notch), height: height)
        case .expanded:
            let rawSize: CGSize
            if let gridColumns {
                rawSize = BentoLayout.size(
                    gridColumns: gridColumns,
                    stripHeight: stripHeight(m),
                    trayRow: trayRow,
                    customizing: customizing
                )
            } else {
                rawSize = BentoLayout.size(
                    smallTiles: smallTiles,
                    stripHeight: stripHeight(m),
                    trayRow: trayRow,
                    showPrayer: showPrayer,
                    showAI: showAI,
                    compactAI: compactAI,
                    customizing: customizing)
            }
            if m.visibleFrame.width > 0 {
                let maxWidth = max(460, m.visibleFrame.width - 2 * jellyMarginX - 16)
                return CGSize(width: min(rawSize.width, maxWidth), height: rawSize.height)
            }
            return rawSize
        }
    }

    /// Concave top-corner ear flare width/radius where the notch meets the menu bar.
    static let earRadius: CGFloat = 10

    /// Room around the body inside the window so a hover swell, lean, bulge, concave ears, or
    /// the drag neck is not clipped. The body stays centered on the notch and flush with the top edge.
    static let jellyMarginX: CGFloat = 18
    static let jellyMarginBottom: CGFloat = 6
    /// Extra room below the body while a file drag reaches for it (the neck).
    static let jellyNeckReach: CGFloat = 64

    /// `windowFrame` grown by the jelly margins (sides and bottom; never above the screen).
    static func paddedWindowFrame(
        for kind: NotchState.Kind,
        metrics m: ScreenMetrics,
        smallTiles: Int = 0,
        trayRow: Bool = false,
        neck: Bool = false,
        showPrayer: Bool = true,
        showAI: Bool = true,
        compactAI: Bool = false,
        gridColumns: Int? = nil,
        customizing: Bool = false
    ) -> CGRect {
        let frame = windowFrame(
            for: kind, metrics: m, smallTiles: smallTiles, trayRow: trayRow,
            showPrayer: showPrayer, showAI: showAI, compactAI: compactAI, gridColumns: gridColumns, customizing: customizing)
        let bottom = neck ? jellyNeckReach : jellyMarginBottom
        return CGRect(
            x: frame.minX - jellyMarginX,
            y: frame.minY - bottom,
            width: frame.width + 2 * jellyMarginX,
            height: frame.height + bottom)
    }

    /// Window frame for a state: always flush with the top edge of the screen. Notch screen:
    /// centered on the notch. Other screens: centered, overlapping the middle of the menu bar.
    static func windowFrame(
        for kind: NotchState.Kind,
        metrics m: ScreenMetrics,
        smallTiles: Int = 0,
        trayRow: Bool = false,
        showPrayer: Bool = true,
        showAI: Bool = true,
        compactAI: Bool = false,
        gridColumns: Int? = nil,
        customizing: Bool = false
    ) -> CGRect {
        let size = size(
            for: kind, metrics: m, smallTiles: smallTiles, trayRow: trayRow,
            showPrayer: showPrayer, showAI: showAI, compactAI: compactAI, gridColumns: gridColumns, customizing: customizing)
        let midX = notchRect(m)?.midX ?? m.frame.midX
        return CGRect(
            x: midX - size.width / 2,
            y: m.frame.maxY - size.height,
            width: size.width,
            height: size.height)
    }
}
