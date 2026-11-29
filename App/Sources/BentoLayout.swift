import CoreGraphics

/// Geometry of the open panel (design canvas option A, "Bento 5×2", owner pick 27 Nov 2026):
/// a black strip at the notch, then Prayer and AI as tall tiles and the small tiles in columns of two.
/// The panel is as wide as its tiles; nothing is reserved for modules that are not live.
enum BentoLayout {
    /// Outer padding of the body; tile radius is concentric with the panel (28 − 12 = 16).
    static let padding: CGFloat = 12
    static let gap: CGFloat = 8
    static let tilePadding: CGFloat = 12
    static let rowHeight: CGFloat = 112
    static let prayerWidth: CGFloat = 216
    static let aiWidth: CGFloat = 248
    static let smallWidth: CGFloat = 144
    static let smallTilesPerColumn = 2
    /// Fixed comfortable width while the user is inside the in-notch widget customizer.
    static let customizerWidth: CGFloat = 648
    /// The tray row under the tiles (file shelf); present only while the tray is shown.
    static let trayRowHeight: CGFloat = 88

    static var tileRadius: CGFloat { max(8, CGFloat(AppSettings.shapeStyle.expandedRadius) - padding) }
    /// Two rows and the gap between them: the height of Prayer, AI and a lone small tile.
    static var bodyHeight: CGFloat { 2 * rowHeight + gap }

    static func columns(smallTiles: Int) -> Int {
        let n = max(0, smallTiles)
        return (n + smallTilesPerColumn - 1) / smallTilesPerColumn
    }

    static func width(smallTiles: Int, showPrayer: Bool = true, showAI: Bool = true, customizing: Bool = false) -> CGFloat {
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
        let smallCols = columns(smallTiles: smallTiles)
        if smallCols > 0 {
            if count > 0 { columnsWidth += gap }
            columnsWidth += CGFloat(smallCols) * smallWidth + CGFloat(smallCols - 1) * gap
            count += smallCols
        }
        return 2 * padding + max(columnsWidth, 320)
    }

    static func height(stripHeight: CGFloat, trayRow: Bool = false) -> CGFloat {
        stripHeight + 2 * padding + bodyHeight + (trayRow ? gap + trayRowHeight : 0)
    }

    static func size(
        smallTiles: Int,
        stripHeight: CGFloat,
        trayRow: Bool = false,
        showPrayer: Bool = true,
        showAI: Bool = true,
        customizing: Bool = false
    ) -> CGSize {
        CGSize(
            width: width(smallTiles: smallTiles, showPrayer: showPrayer, showAI: showAI, customizing: customizing),
            height: height(stripHeight: stripHeight, trayRow: trayRow))
    }
}
