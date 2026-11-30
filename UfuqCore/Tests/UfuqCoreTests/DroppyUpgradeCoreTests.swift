import XCTest
@testable import UfuqCore

final class DroppyUpgradeCoreTests: XCTestCase {
    func testGlassMixClampingAndOpacityCurve() {
        XCTAssertEqual(UfuqGlassMix.clamp(-0.5), 0)
        XCTAssertEqual(UfuqGlassMix.clamp(1.5), 1)
        XCTAssertEqual(UfuqGlassMix.clamp(.nan), UfuqGlassMix.defaultAmount)

        XCTAssertTrue(UfuqGlassMix.isSolid(0.0))
        XCTAssertTrue(UfuqGlassMix.isSolid(0.02))
        XCTAssertFalse(UfuqGlassMix.isSolid(0.05))

        XCTAssertEqual(UfuqGlassMix.overlayBlackOpacity(for: 0.0), 1.0, accuracy: 0.001)
        XCTAssertEqual(UfuqGlassMix.overlayBlackOpacity(for: 1.0), 0.18, accuracy: 0.001)
        XCTAssertGreaterThan(
            UfuqGlassMix.overlayBlackOpacity(for: 0.3),
            UfuqGlassMix.overlayBlackOpacity(for: 0.8)
        )

        XCTAssertEqual(UfuqGlassMix.styleName(for: 0.0), "Solid Black")
        XCTAssertEqual(UfuqGlassMix.styleName(for: 0.5), "Smoked Glass")
        XCTAssertEqual(UfuqGlassMix.styleName(for: 0.9), "Liquid Glass")
    }

    func testBentoWidgetPreferencesNormalizeHideAndReorder() throws {
        var prefs = BentoWidgetPreferences(smallOrder: [.clipboard, .timer, .clipboard, .prayer], hidden: [.battery])
        let norm = prefs.normalized()
        XCTAssertEqual(norm.smallOrder.first, .clipboard)
        XCTAssertEqual(norm.smallOrder[1], .timer)
        XCTAssertFalse(norm.smallOrder.contains(.prayer))
        XCTAssertEqual(norm.smallOrder.count, BentoWidgetID.defaultSmallOrder.count)

        let visible = norm.visibleSmallWidgets(from: [.timer, .battery, .clipboard])
        XCTAssertEqual(visible, [.clipboard, .timer])

        prefs.toggle(.battery)
        XCTAssertTrue(prefs.isVisible(.battery))

        var reorder = BentoWidgetPreferences.default
        reorder.moveSmall(.nowPlaying, by: -1)
        let movedIdx = reorder.smallOrder.firstIndex(of: .nowPlaying)
        let batIdx = reorder.smallOrder.firstIndex(of: .battery)
        XCTAssertNotNil(movedIdx)
        XCTAssertNotNil(batIdx)
        XCTAssertLessThan(movedIdx!, batIdx!)

        let encoded = try XCTUnwrap(reorder.encodeJSON())
        let decoded = BentoWidgetPreferences.decodeJSON(encoded)
        XCTAssertEqual(decoded, reorder)
    }

    func testPrayerLocationRecordAndPresets() {
        let bandung = PrayerCityPreset.all.first { $0.id == "bandung" }
        XCTAssertNotNil(bandung)
        let loc = bandung!.location.toLocation()
        XCTAssertEqual(loc.name, "Bandung")
        XCTAssertEqual(loc.elevation, 768)
        XCTAssertEqual(PrayerCityPreset.matching(loc)?.id, "bandung")

        let clamped = PrayerLocationRecord(
            name: "  ", latitude: 120, longitude: -200, timeZoneIdentifier: "Asia/Jakarta", elevation: -10
        ).toLocation()
        XCTAssertEqual(clamped.name, "Custom")
        XCTAssertEqual(clamped.latitude, 90)
        XCTAssertEqual(clamped.longitude, -180)
        XCTAssertEqual(clamped.elevation, 0)
    }

    func testBentoGridPlannerSupportsCustomSpansUpTo4x2AndReordering() throws {
        var prefs = BentoWidgetPreferences.default
        // Clamp out-of-range span to max width 4, max height 2.
        prefs.setSpan(.system, to: BentoWidgetSpan(cols: 6, rows: 5))
        XCTAssertEqual(prefs.span(for: .system), BentoWidgetSpan(cols: 4, rows: 2))

        // Resize AI to 2x1 and System to 3x1, and move System before AI.
        prefs.setSpan(.ai, to: BentoWidgetSpan(cols: 2, rows: 1))
        prefs.setSpan(.system, to: BentoWidgetSpan(cols: 3, rows: 1))
        prefs.move(.system, by: -6)

        let plan = BentoGridPlanner.pack([
            (.system, prefs.span(for: .system)),
            (.ai, prefs.span(for: .ai)),
            (.battery, prefs.span(for: .battery)),
            (.timer, prefs.span(for: .timer)),
        ])
        // System (3x1) takes col 0..2 row 0.
        XCTAssertEqual(plan.placements[0], BentoGridPlacement(widget: .system, col: 0, row: 0, cols: 3, rows: 1))
        // AI (2x1) fits at col 0..1 row 1 directly underneath System.
        XCTAssertEqual(plan.placements[1], BentoGridPlacement(widget: .ai, col: 0, row: 1, cols: 2, rows: 1))
        // Battery (1x1) fits at col 2 row 1 right next to AI under System!
        XCTAssertEqual(plan.placements[2], BentoGridPlacement(widget: .battery, col: 2, row: 1, cols: 1, rows: 1))
        // Timer (1x1) starts col 3 row 0.
        XCTAssertEqual(plan.placements[3], BentoGridPlacement(widget: .timer, col: 3, row: 0, cols: 1, rows: 1))
        XCTAssertEqual(plan.totalColumns, 4)

        let roundTripped = BentoWidgetPreferences.decodeJSON(try XCTUnwrap(prefs.encodeJSON()))
        XCTAssertEqual(roundTripped, prefs.normalized())
    }
}
