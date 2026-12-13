import CoreGraphics

/// Geometry of the open panel (design canvas option A, "Bento 5×2", owner pick 27 Nov 2026):
/// a black strip at the notch, then Prayer and AI as tall tiles and the small tiles in columns of two.
/// The panel is as wide as its tiles; nothing is reserved for modules that are not live.
enum BentoLayout {
    /// Outer padding of the body; squircle tile radius is concentric with the panel (38 − 16 = 22).
    static let padding: CGFloat = 16
    static let gap: CGFloat = 12
    static let tilePadding: CGFloat = 16
    static let rowHeight: CGFloat = 132
    static let prayerWidth: CGFloat = 244
    static let aiWidth: CGFloat = 272
    static let smallWidth: CGFloat = 168
    static let smallTilesPerColumn = 2
    /// Fixed comfortable width while the user is inside the legacy widget customizer overload.
    static let customizerWidth: CGFloat = 720
    /// Slim bottom edit bar shown under live tiles during direct-on-HUD customize mode.
    static let editTrayHeight: CGFloat = 48
    /// The tray row under the tiles (file shelf); present only while the tray is shown.
    static let trayRowHeight: CGFloat = 96

    static var tileRadius: CGFloat { max(12, CGFloat(AppSettings.shapeStyle.expandedRadius) - padding) }
    /// Two rows and the gap between them: the height of Prayer, AI and a lone small tile.
    static var bodyHeight: CGFloat { 2 * rowHeight + gap }

    static func columns(smallTiles: Int) -> Int {
        let n = max(0, smallTiles)
        return (n + smallTilesPerColumn - 1) / smallTilesPerColumn
    }

    static func spanWidth(_ cols: Int) -> CGFloat {
        let c = max(0, cols)
        guard c > 0 else { return 0 }
        return CGFloat(c) * smallWidth + CGFloat(c - 1) * gap
    }

    static func spanHeight(_ rows: Int) -> CGFloat {
        let r = max(0, rows)
        guard r > 0 else { return 0 }
        return CGFloat(r) * rowHeight + CGFloat(r - 1) * gap
    }

    static func width(gridColumns: Int, customizing: Bool = false) -> CGFloat {
        let minWidth: CGFloat = customizing ? 460 : 320
        return 2 * padding + max(spanWidth(gridColumns), minWidth)
    }

    static func size(gridColumns: Int, stripHeight: CGFloat, trayRow: Bool = false, customizing: Bool = false) -> CGSize {
        CGSize(
            width: width(gridColumns: gridColumns, customizing: customizing),
            height: height(stripHeight: stripHeight, trayRow: trayRow, customizing: customizing)
        )
    }

    static func width(
        smallTiles: Int,
        showPrayer: Bool = true,
        showAI: Bool = true,
        compactAI: Bool = false,
        customizing: Bool = false
    ) -> CGFloat {
        if customizing { return customizerWidth }
        var columnsWidth: CGFloat = 0
        var count = 0
        if showPrayer {
            columnsWidth += prayerWidth
            count += 1
        }
        if showAI {
            if count > 0 { columnsWidth += gap }
            columnsWidth += aiWidth
            count += 1
        }
        // When AI Usage is compact (2x1), the first small tile stacks underneath it.
        let remainingSmall = (showAI && compactAI) ? max(0, smallTiles - 1) : smallTiles
        let smallCols = columns(smallTiles: remainingSmall)
        if smallCols > 0 {
            if count > 0 { columnsWidth += gap }
            columnsWidth += CGFloat(smallCols) * smallWidth + CGFloat(smallCols - 1) * gap
            count += smallCols
        }
        return 2 * padding + max(columnsWidth, 320)
    }

    static func height(stripHeight: CGFloat, trayRow: Bool = false, customizing: Bool = false) -> CGFloat {
        stripHeight + 2 * padding + bodyHeight
            + (trayRow ? gap + trayRowHeight : 0)
            + (customizing ? gap + editTrayHeight : 0)
    }

    static func size(
        smallTiles: Int,
        stripHeight: CGFloat,
        trayRow: Bool = false,
        showPrayer: Bool = true,
        showAI: Bool = true,
        compactAI: Bool = false,
        customizing: Bool = false
    ) -> CGSize {
        CGSize(
            width: width(
                smallTiles: smallTiles,
                showPrayer: showPrayer,
                showAI: showAI,
                compactAI: compactAI,
                customizing: customizing),
            height: height(stripHeight: stripHeight, trayRow: trayRow, customizing: customizing))
    }
}
