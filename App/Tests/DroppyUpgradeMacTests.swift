import SwiftUI
import XCTest
import UfuqCore
@testable import Ufuq

@MainActor
final class DroppyUpgradeMacTests: XCTestCase {
    func testConcaveNotchEarsFlareTopEdgeAndStayWithinPaddedWindow() {
        let size = CGSize(width: 368, height: 32)
        let rect = CGRect(origin: .zero, size: size)
        let earRadius = NotchGeometry.earRadius
        let eared = JellyShape(
            width: size.width,
            height: size.height,
            bottomRadius: Tokens.Radius.collapsed,
            earRadius: earRadius
        ).path(in: rect)

        let bounds = eared.boundingRect
        XCTAssertEqual(bounds.minY, 0, accuracy: 0.01)
        XCTAssertEqual(bounds.minX, -earRadius, accuracy: 0.5)
        XCTAssertEqual(bounds.maxX, size.width + earRadius, accuracy: 0.5)
        XCTAssertGreaterThanOrEqual(NotchGeometry.jellyMarginX, earRadius + Jelly.maxLean)

        // Top ear corners are inside the flared top edge, while lower sides stay at the nominal width.
        XCTAssertTrue(eared.contains(CGPoint(x: -earRadius + 2, y: 0.5)))
        XCTAssertTrue(eared.contains(CGPoint(x: size.width + earRadius - 2, y: 0.5)))
        XCTAssertFalse(eared.contains(CGPoint(x: -earRadius + 1, y: 15)))
        XCTAssertFalse(eared.contains(CGPoint(x: size.width + earRadius - 1, y: 15)))

        let shellBounds = EaredNotchShape(bottomRadius: 28, earRadius: earRadius)
            .path(in: CGRect(x: 0, y: 0, width: 496, height: 288))
            .boundingRect
        XCTAssertEqual(shellBounds.minX, -earRadius, accuracy: 0.5)
        XCTAssertEqual(shellBounds.maxX, 496 + earRadius, accuracy: 0.5)
    }

    func testGlassAmountPersistsAndMigratesFromLegacyGlassStyle() {
        let prevAmount = UserDefaults.standard.object(forKey: AppSettings.glassAmountKey)
        let prevStyle = UserDefaults.standard.object(forKey: AppSettings.glassStyleKey)
        defer {
            if let prevAmount {
                UserDefaults.standard.set(prevAmount, forKey: AppSettings.glassAmountKey)
            } else {
                UserDefaults.standard.removeObject(forKey: AppSettings.glassAmountKey)
            }
            if let prevStyle {
                UserDefaults.standard.set(prevStyle, forKey: AppSettings.glassStyleKey)
            } else {
                UserDefaults.standard.removeObject(forKey: AppSettings.glassStyleKey)
            }
        }

        UserDefaults.standard.removeObject(forKey: AppSettings.glassAmountKey)
        UserDefaults.standard.set(UfuqGlassStyle.frosted.rawValue, forKey: AppSettings.glassStyleKey)
        XCTAssertEqual(AppSettings.glassAmount, 0.45, accuracy: 0.001)

        AppSettings.glassAmount = 0.0
        XCTAssertEqual(AppSettings.glassAmount, 0.0, accuracy: 0.001)
        XCTAssertEqual(AppSettings.glassStyle, .solid)

        AppSettings.glassAmount = 0.92
        XCTAssertEqual(AppSettings.glassAmount, 0.92, accuracy: 0.001)
        XCTAssertEqual(AppSettings.glassStyle, .automatic)
    }

    func testWidgetPreferencesReorderAndHideBentoTilesAndResizeLayout() {
        let now = Date()
        var prefs = BentoWidgetPreferences.default
        prefs.hidden = [.prayer, .battery]
        prefs.moveSmall(.clipboard, by: -8) // move clipboard to first small slot

        let content = BentoContent(
            now: now,
            battery: BatteryStatus(percent: 80, isCharging: true, isPluggedIn: true),
            systemStats: SystemStatsSnapshot(cpuPercent: 10, memoryUsedBytes: 1_000, memoryTotalBytes: 2_000),
            clipboard: [ClipboardItem(text: "hello", copiedAt: now, sourceApp: "Notes")],
            widgetPreferences: prefs
        )

        XCTAssertFalse(content.showsPrayerTile)
        XCTAssertTrue(content.showsAITile)
        XCTAssertEqual(content.smallTiles, [.clipboard, .system])
        XCTAssertEqual(content.tileOrder, [.ai, .clipboard, .system])

        let hiddenPrayerWidth = BentoLayout.width(
            smallTiles: content.smallTiles.count,
            showPrayer: content.showsPrayerTile,
            showAI: content.showsAITile
        )
        XCTAssertLessThan(hiddenPrayerWidth, BentoLayout.width(smallTiles: 2))
        XCTAssertEqual(BentoLayout.width(smallTiles: 0, customizing: true), BentoLayout.customizerWidth)
    }

    func testPrayerSettingsRoundTripAndFeedPrayerModule() {
        let prevLoc = UserDefaults.standard.object(forKey: AppSettings.prayerLocationKey)
        let prevSettings = UserDefaults.standard.object(forKey: AppSettings.prayerSettingsKey)
        let prevLead = UserDefaults.standard.object(forKey: AppSettings.prayerPreAdhanMinutesKey)
        defer {
            if let prevLoc { UserDefaults.standard.set(prevLoc, forKey: AppSettings.prayerLocationKey) }
            else { UserDefaults.standard.removeObject(forKey: AppSettings.prayerLocationKey) }
            if let prevSettings { UserDefaults.standard.set(prevSettings, forKey: AppSettings.prayerSettingsKey) }
            else { UserDefaults.standard.removeObject(forKey: AppSettings.prayerSettingsKey) }
            if let prevLead { UserDefaults.standard.set(prevLead, forKey: AppSettings.prayerPreAdhanMinutesKey) }
            else { UserDefaults.standard.removeObject(forKey: AppSettings.prayerPreAdhanMinutesKey) }
        }

        let bandung = PrayerCityPreset.all.first { $0.id == "bandung" }!.location
        AppSettings.prayerLocationRecord = bandung
        AppSettings.prayerSettings = CalculationSettings(
            method: .mwl,
            asr: .hanafi,
            offsets: PrayerOffsets(subuh: 2, maghrib: -1)
        )
        AppSettings.prayerPreAdhanMinutes = 15

        XCTAssertEqual(AppSettings.prayerLocation.name, "Bandung")
        XCTAssertEqual(AppSettings.prayerSettings.method, .mwl)
        XCTAssertEqual(AppSettings.prayerSettings.asr, .hanafi)
        XCTAssertEqual(AppSettings.prayerSettings.offsets.subuh, 2)
        XCTAssertEqual(AppSettings.prayerPreAdhanLead, 900)

        let module = PrayerModule(
            location: AppSettings.prayerLocation,
            settings: AppSettings.prayerSettings,
            preAdhanLead: AppSettings.prayerPreAdhanLead
        )
        let snap = module.snapshot(at: Date(timeIntervalSince1970: 1_795_680_000))
        XCTAssertEqual(snap?.locationName, "Bandung")
    }

    func testHoverHitTestingRespectsEarsAndExitMargin() {
        let model = NotchModel()
        let host = NotchHostingView(rootView: NotchRootView(model: model))
        host.bodySize = CGSize(width: 400, height: 38)
        let panel = NotchPanel(contentRect: NSRect(x: 682, y: 1125, width: 436, height: 44))
        panel.contentView = host

        // Center of collapsed notch is inside.
        XCTAssertTrue(host.isScreenPointInsideBody(NSPoint(x: 900, y: 1150), margin: 0))
        // Concave ear flare at top-right (200 + 8 = 208 pt from center 900 -> 1108) is inside near top.
        XCTAssertTrue(host.isScreenPointInsideBody(NSPoint(x: 1108, y: 1166), margin: 0))
        // 4 pt past bottom edge (1169 - 38 - 4 = 1127) is outside at 0 margin, inside with 6 pt hysteresis.
        XCTAssertFalse(host.isScreenPointInsideBody(NSPoint(x: 900, y: 1127), margin: 0))
        XCTAssertTrue(host.isScreenPointInsideBody(NSPoint(x: 900, y: 1127), margin: 6))
        // Far below panel is outside even with hysteresis.
        XCTAssertFalse(host.isScreenPointInsideBody(NSPoint(x: 900, y: 1050), margin: 6))
        panel.close()
    }

    func testHoverMorphMetricsAndCloseSettleWindow() {
        // The window shrink delay (460 ms) must outlive the close spring so the panel never clips.
        XCTAssertLessThan(Jelly.closeSpring.settleTime, 0.46)

        let metrics = ScreenMetrics(
            frame: CGRect(x: 0, y: 0, width: 1512, height: 982),
            visibleFrame: CGRect(x: 0, y: 0, width: 1512, height: 944),
            safeAreaTop: 38,
            auxLeftWidth: 650,
            auxRightWidth: 650
        )
        let collapsed = NotchGeometry.size(for: .collapsed, metrics: metrics)
        let expanded = NotchGeometry.size(for: .expanded, metrics: metrics)
        XCTAssertGreaterThan(expanded.width, collapsed.width)
        XCTAssertGreaterThan(expanded.height, collapsed.height)

        var machine = NotchStateMachine()
        machine.mouseEntered(hoverEnabled: true)
        XCTAssertTrue(machine.isExpanded)
        XCTAssertEqual(machine.origin, .hover)
        XCTAssertEqual(NotchState.shown(machine.state, onActiveDisplay: true, peek: nil, hud: nil).kind, .expanded)

        machine.mouseExited()
        XCTAssertFalse(machine.isExpanded)
        XCTAssertEqual(NotchState.shown(machine.state, onActiveDisplay: true, peek: nil, hud: nil).kind, .collapsed)
    }
}
