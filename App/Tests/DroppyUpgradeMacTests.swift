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

        var moved = BentoWidgetPreferences.default
        moved.move(.clipboard, toPositionOf: .prayer)
        XCTAssertEqual(moved.order.first, .clipboard)
        XCTAssertEqual(moved.smallOrder.first, .clipboard)

        let normalSize = BentoLayout.size(gridColumns: 4, stripHeight: 32, customizing: false)
        let editSize = BentoLayout.size(gridColumns: 4, stripHeight: 32, customizing: true)
        XCTAssertEqual(editSize.width, normalSize.width)
        XCTAssertEqual(editSize.height, normalSize.height + BentoLayout.gap + BentoLayout.editTrayHeight)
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
        // Expanded panels own their scroll events instead of intercepting collapsed swipe.
        XCTAssertTrue(host.allowsCollapsedSwipe)
        host.allowsCollapsedSwipe = false
        XCTAssertFalse(host.allowsCollapsedSwipe)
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

    func testSettingsPanesMetadataComplete() {
        let panes = SettingsPane.allCases
        XCTAssertEqual(panes.count, 8)
        XCTAssertEqual(Set(panes.map(\.id)).count, 8)
        for pane in panes {
            XCTAssertFalse(pane.title.isEmpty)
            XCTAssertFalse(pane.subtitle.isEmpty)
            XCTAssertFalse(pane.symbolName.isEmpty)
        }
    }

    func testClaudeLiveLimitsNeverReadsKeychainWhenDisabledAndUsesPrivateTokenFile() async throws {
        let dir = FileManager.default.temporaryDirectory
            .appendingPathComponent("ufuq-claude-token-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: dir) }

        let disabledSource = ClaudeKeychainLimitSource(tokenDirectory: dir, isEnabled: { false })
        XCTAssertTrue(disabledSource.saveToken("test-token-123"))
        XCTAssertEqual(disabledSource.readSavedToken(), "test-token-123")

        let attrs = try FileManager.default.attributesOfItem(atPath: disabledSource.tokenFileURL.path)
        let posix = attrs[.posixPermissions] as? NSNumber
        XCTAssertEqual(posix?.intValue, 0o600)

        let account = UsageAccount(id: "claude.test", provider: .claude, displayName: "Claude", configDir: dir.path)
        do {
            _ = try await disabledSource.fetchLimits(for: account)
            XCTFail("Expected missingCredentials when disabled")
        } catch let error as ClaudeKeychainLimitSource.SourceError {
            guard case .missingCredentials = error else {
                return XCTFail("Unexpected error: \(error)")
            }
        }

        disabledSource.deleteSavedToken()
        XCTAssertNil(disabledSource.readSavedToken())
    }

    func testClaudeKeychainExtractAccessTokenFormats() {
        let nestedJSON = Data(#"{"claudeAiOauth":{"accessToken":"sk-ant-oat01-nested"}}"#.utf8)
        XCTAssertEqual(ClaudeKeychainLimitSource.extractAccessToken(from: nestedJSON), "sk-ant-oat01-nested")

        let flatJSON = Data(#"{"accessToken":"sk-ant-oat01-flat"}"#.utf8)
        XCTAssertEqual(ClaudeKeychainLimitSource.extractAccessToken(from: flatJSON), "sk-ant-oat01-flat")

        let hexString = nestedJSON.map { String(format: "%02x", $0) }.joined()
        XCTAssertEqual(
            ClaudeKeychainLimitSource.extractAccessToken(from: Data(hexString.utf8)),
            "sk-ant-oat01-nested"
        )
        XCTAssertEqual(
            ClaudeKeychainLimitSource.extractAccessToken(from: Data(("0x" + hexString).utf8)),
            "sk-ant-oat01-nested"
        )

        let bareToken = Data("  sk-ant-oat01-bare\n".utf8)
        XCTAssertEqual(ClaudeKeychainLimitSource.extractAccessToken(from: bareToken), "sk-ant-oat01-bare")

        XCTAssertNil(ClaudeKeychainLimitSource.extractAccessToken(from: Data("not-a-token".utf8)))
        XCTAssertNil(ClaudeKeychainLimitSource.extractAccessToken(from: Data()))
    }

    func testFeedbackEngineSpecsAndVolumeClamping() {
        for event in FeedbackEvent.allCases {
            let spec = FeedbackEngine.spec(for: event)
            XCTAssertFalse(spec.soundName.isEmpty)
            XCTAssertGreaterThan(spec.volumeScale, 0)
            XCTAssertLessThanOrEqual(spec.volumeScale, 1.0)
        }

        XCTAssertEqual(FeedbackEngine.clampVolume(-0.5), FeedbackEngine.minVolume, accuracy: 0.001)
        XCTAssertEqual(FeedbackEngine.clampVolume(2.0), FeedbackEngine.maxVolume, accuracy: 0.001)
        XCTAssertEqual(FeedbackEngine.clampVolume(.nan), FeedbackEngine.defaultVolume, accuracy: 0.001)
        XCTAssertEqual(
            FeedbackEngine.effectiveVolume(base: 0.5, event: .notchOpen),
            0.5 * FeedbackEngine.spec(for: .notchOpen).volumeScale,
            accuracy: 0.001
        )
    }

    func testFeedbackEngineRespectsTogglesAndDebouncesRapidCalls() {
        var now = Date(timeIntervalSince1970: 1_000)
        var hapticsEnabled = false
        var soundsEnabled = false
        var hapticCalls: [NSHapticFeedbackManager.FeedbackPattern] = []
        var soundCalls: [(String, Float)] = []

        let engine = FeedbackEngine(
            hapticsEnabledProvider: { hapticsEnabled },
            soundsEnabledProvider: { soundsEnabled },
            volumeProvider: { 0.6 },
            hapticPerformer: { hapticCalls.append($0) },
            soundPlayer: { name, vol in soundCalls.append((name, vol)) },
            nowProvider: { now }
        )

        engine.trigger(.notchOpen)
        XCTAssertTrue(hapticCalls.isEmpty)
        XCTAssertTrue(soundCalls.isEmpty)

        hapticsEnabled = true
        soundsEnabled = true
        engine.trigger(.notchOpen)
        XCTAssertEqual(hapticCalls.count, 1)
        XCTAssertEqual(soundCalls.count, 1)
        XCTAssertEqual(soundCalls[0].0, "Tink")
        XCTAssertEqual(soundCalls[0].1, 0.6 * 0.75, accuracy: 0.001)

        // Rapid repeat within 20 ms is debounced.
        now = now.addingTimeInterval(0.020)
        engine.trigger(.notchOpen)
        XCTAssertEqual(hapticCalls.count, 1)
        XCTAssertEqual(soundCalls.count, 1)

        // After 60 ms it fires again.
        now = now.addingTimeInterval(0.060)
        engine.trigger(.notchOpen)
        XCTAssertEqual(hapticCalls.count, 2)
        XCTAssertEqual(soundCalls.count, 2)
    }

    func testTrayFormattedSizeHandlesFoldersAndFiles() {
        let folder = TrayItem(path: "/tmp/Projects", name: "Projects", size: nil, kind: .folder)
        XCTAssertEqual(TrayController.formattedSize(folder), "Folder")

        let file = TrayItem(path: "/tmp/notes.pdf", name: "notes.pdf", size: 2_048, kind: .file)
        XCTAssertFalse(TrayController.formattedSize(file).isEmpty)

        let unsizedFile = TrayItem(path: "/tmp/unknown", name: "unknown", size: nil, kind: .file)
        XCTAssertEqual(TrayController.formattedSize(unsizedFile), "")
    }

    func testBentoLayoutShelfHeightMatchesConstant() {
        XCTAssertEqual(BentoLayout.trayRowHeight, 88)
        let plain = BentoLayout.height(stripHeight: 32, trayRow: false)
        let withShelf = BentoLayout.height(stripHeight: 32, trayRow: true)
        XCTAssertEqual(withShelf - plain, BentoLayout.gap + 88)
    }

    func testFloatingNowPlayingClampsOriginWithinVisibleFrame() {
        let visible = NSRect(x: 0, y: 0, width: 1440, height: 900)
        let size = FloatingNowPlayingPanel.size

        let defaultOrigin = FloatingNowPlayingLayout.clampedOrigin(nil, panelSize: size, visibleFrame: visible)
        XCTAssertEqual(defaultOrigin.x, 1440 - size.width - 24, accuracy: 0.01)
        XCTAssertEqual(defaultOrigin.y, 24, accuracy: 0.01)

        let clampedLow = FloatingNowPlayingLayout.clampedOrigin(NSPoint(x: -500, y: -200), panelSize: size, visibleFrame: visible)
        XCTAssertEqual(clampedLow, NSPoint(x: 0, y: 0))

        let clampedHigh = FloatingNowPlayingLayout.clampedOrigin(NSPoint(x: 5000, y: 3000), panelSize: size, visibleFrame: visible)
        XCTAssertEqual(clampedHigh.x, 1440 - size.width, accuracy: 0.01)
        XCTAssertEqual(clampedHigh.y, 900 - size.height, accuracy: 0.01)
    }

    func testFloatingNowPlayingProgressAndTimeFormatting() {
        XCTAssertNil(FloatingNowPlayingLayout.progressFraction(position: 10, duration: nil))
        XCTAssertNil(FloatingNowPlayingLayout.progressFraction(position: 10, duration: 0))
        XCTAssertEqual(FloatingNowPlayingLayout.progressFraction(position: 30, duration: 120) ?? -1, 0.25, accuracy: 0.001)
        XCTAssertEqual(FloatingNowPlayingLayout.progressFraction(position: 200, duration: 120) ?? -1, 1.0, accuracy: 0.001)

        XCTAssertEqual(FloatingNowPlayingLayout.timeString(-5), "0:00")
        XCTAssertEqual(FloatingNowPlayingLayout.timeString(65), "1:05")
        XCTAssertEqual(FloatingNowPlayingLayout.timeString(182), "3:02")
    }
}
