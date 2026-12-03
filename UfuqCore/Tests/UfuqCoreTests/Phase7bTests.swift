import XCTest
@testable import UfuqCore

final class Phase7bTests: XCTestCase {
    private let t0 = Date(timeIntervalSince1970: 1_700_700_000)

    func testHUDReadingClampingIconsAndAccessibility() {
        let high = HUDReading(kind: .volume, level: 1.4, isMuted: false, timestamp: t0)
        XCTAssertEqual(high.level, 1.0)
        XCTAssertEqual(high.percent, 100)
        XCTAssertEqual(high.iconName, "speaker.wave.3.fill")
        XCTAssertEqual(high.accessibilityLabel, "Volume 100 percent")

        let muted = HUDReading(kind: .volume, level: 0.5, isMuted: true, timestamp: t0)
        XCTAssertEqual(muted.percent, 0)
        XCTAssertEqual(muted.iconName, "speaker.slash.fill")
        XCTAssertEqual(muted.accessibilityLabel, "Volume muted")

        let bright = HUDReading(kind: .brightness, level: 0.25, timestamp: t0)
        XCTAssertEqual(bright.iconName, "sun.min.fill")
        XCTAssertEqual(bright.accessibilityLabel, "Brightness 25 percent")

        let kbd = HUDReading(kind: .keyboardBacklight, level: 0.8, timestamp: t0)
        XCTAssertEqual(kbd.iconName, "light.max")
        XCTAssertEqual(kbd.accessibilityLabel, "Keyboard backlight 80 percent")
    }

    func testHUDStateTrackerBaselineDeltaAndExpiry() {
        var tracker = HUDStateTracker(displayDuration: 1.6)

        // Initial baseline never flashes HUD.
        XCTAssertNil(tracker.ingest(HUDReading(kind: .volume, level: 0.50, timestamp: t0)))
        XCTAssertNil(tracker.active)

        // Sub-threshold jitter ignored.
        XCTAssertNil(tracker.ingest(HUDReading(kind: .volume, level: 0.502, timestamp: t0.addingTimeInterval(0.2))))
        XCTAssertNil(tracker.active)

        // Real change triggers active HUD.
        let active = tracker.ingest(HUDReading(kind: .volume, level: 0.56, timestamp: t0.addingTimeInterval(0.4)))
        XCTAssertEqual(active?.percent, 56)
        XCTAssertEqual(tracker.active?.percent, 56)

        // Not expired before 1.6s.
        XCTAssertFalse(tracker.expire(at: t0.addingTimeInterval(1.9)))
        XCTAssertNotNil(tracker.active)

        // Expires at >= 1.6s.
        XCTAssertTrue(tracker.expire(at: t0.addingTimeInterval(2.0)))
        XCTAssertNil(tracker.active)
    }

    func testAutoBrightnessDriftIsFilteredWithoutAccumulatingDelta() {
        var tracker = HUDStateTracker()
        XCTAssertNil(tracker.ingest(HUDReading(kind: .brightness, level: 0.50, timestamp: t0)))

        // Simulate ambient auto-brightness stepping 1% at a time with no user key/drag/click.
        for step in 1...10 {
            let level = 0.50 + Double(step) * 0.01
            let shouldShow = HUDBrightnessGate.shouldShow(delta: 0.01, keyAge: 60, dragAge: 60, clickAge: 60)
            XCTAssertFalse(shouldShow)
            XCTAssertNil(tracker.ingest(
                HUDReading(kind: .brightness, level: level, timestamp: t0.addingTimeInterval(Double(step) * 0.35)),
                userInitiated: shouldShow
            ))
        }
        XCTAssertNil(tracker.active)
        XCTAssertEqual(tracker.baseline(for: .brightness)?.level ?? 0, 0.60, accuracy: 0.001)

        // Pressing a brightness key (even for a tiny Option+Shift 1.5% step) shows immediately.
        XCTAssertTrue(HUDBrightnessGate.shouldShow(delta: 0.015, keyAge: 0.2, dragAge: 60, clickAge: 60))
        let manual = tracker.ingest(
            HUDReading(kind: .brightness, level: 0.615, timestamp: t0.addingTimeInterval(4.0)),
            userInitiated: true
        )
        XCTAssertEqual(manual?.percent, 62)

        // Dragging Control Center brightness slider shows immediately.
        XCTAssertTrue(HUDBrightnessGate.shouldShow(delta: 0.008, keyAge: 60, dragAge: 0.1, clickAge: 60))
        // Full single brightness key jump (>= 5.5%) still shows even if key monitor wasn't delivered.
        XCTAssertTrue(HUDBrightnessGate.shouldShow(delta: 0.0625, keyAge: 60, dragAge: 60, clickAge: 60))
    }

    func testKeyboardBacklightIgnoresIdleDimAndWakeRestore() {
        var tracker = HUDStateTracker()
        XCTAssertNil(tracker.ingest(HUDReading(kind: .keyboardBacklight, level: 0.50, timestamp: t0)))

        // macOS dims keyboard to 0% when idle -> ignored, but baseline updates to 0%.
        let idleDim = HUDBrightnessGate.shouldShow(
            kind: .keyboardBacklight, delta: -0.50, keyAge: 60, dragAge: 60, clickAge: 60
        )
        XCTAssertFalse(idleDim)
        XCTAssertNil(tracker.ingest(
            HUDReading(kind: .keyboardBacklight, level: 0.0, timestamp: t0.addingTimeInterval(30)),
            userInitiated: idleDim
        ))
        XCTAssertEqual(tracker.baseline(for: .keyboardBacklight)?.level ?? -1, 0.0, accuracy: 0.001)

        // User wakes Mac with mouse move, normal typing, or mouse click -> ignored, baseline restores to 50%.
        let wakeClick = HUDBrightnessGate.shouldShow(
            kind: .keyboardBacklight, delta: 0.50, keyAge: 60, dragAge: 60, clickAge: 0.05
        )
        XCTAssertFalse(wakeClick)
        XCTAssertNil(tracker.ingest(
            HUDReading(kind: .keyboardBacklight, level: 0.50, timestamp: t0.addingTimeInterval(31)),
            userInitiated: wakeClick
        ))
        XCTAssertEqual(tracker.baseline(for: .keyboardBacklight)?.level ?? -1, 0.50, accuracy: 0.001)

        // Explicit keyboard brightness key press or Control Center slider drag shows immediately.
        XCTAssertTrue(HUDBrightnessGate.shouldShow(
            kind: .keyboardBacklight, delta: 0.0625, keyAge: 0.2, dragAge: 60, clickAge: 60
        ))
        XCTAssertTrue(HUDBrightnessGate.shouldShow(
            kind: .keyboardBacklight, delta: 0.04, keyAge: 60, dragAge: 0.2, clickAge: 0.2
        ))
    }

    func testClipboardHistoryRecordDedupePinTrimAndIgnore() {
        XCTAssertTrue(ClipboardHistory.shouldIgnore(pasteboardTypes: ["public.utf8-plain-text", "org.nspasteboard.ConcealedType"]))
        XCTAssertTrue(ClipboardHistory.shouldIgnore(pasteboardTypes: ["com.agilebits.onepassword"]))
        XCTAssertFalse(ClipboardHistory.shouldIgnore(pasteboardTypes: ["public.utf8-plain-text"]))

        var history = ClipboardHistory(maxItems: 3)
        XCTAssertFalse(history.record(text: "   \n\t  ", at: t0))

        XCTAssertTrue(history.record(text: "first", sourceApp: "Notes", at: t0))
        XCTAssertTrue(history.record(text: "second", sourceApp: "Safari", at: t0.addingTimeInterval(1)))
        XCTAssertTrue(history.record(text: "third", sourceApp: "Terminal", at: t0.addingTimeInterval(2)))

        // Pin "first" so it stays at the top and is never evicted.
        let firstID = history.items.first(where: { $0.text == "first" })!.id
        history.togglePin(id: firstID)
        XCTAssertEqual(history.items.first?.text, "first")
        XCTAssertTrue(history.items.first?.isPinned == true)

        // Adding "fourth" trims oldest unpinned ("second"), keeping pinned "first".
        XCTAssertTrue(history.record(text: "fourth", sourceApp: "Xcode", at: t0.addingTimeInterval(3)))
        XCTAssertEqual(history.items.map(\.text), ["first", "fourth", "third"])

        // Re-copying "first" preserves pin and updates timestamp.
        XCTAssertTrue(history.record(text: "first", sourceApp: "Notes", at: t0.addingTimeInterval(4)))
        XCTAssertTrue(history.items.first?.isPinned == true)

        // Filtering.
        XCTAssertEqual(history.filtered(query: "xcode").map(\.text), ["fourth"])

        // Clear unpinned leaves only pinned.
        history.clearUnpinned()
        XCTAssertEqual(history.items.map(\.text), ["first"])
    }

    func testClipboardHistoryClampsOversizedTextAndMakesPrefixPreview() {
        let huge = String(repeating: "a", count: ClipboardItem.maxStoredBytes + 4096)
        var history = ClipboardHistory(maxItems: 5)
        XCTAssertTrue(history.record(text: huge, at: t0))
        let item = history.items[0]
        XCTAssertEqual(item.text.utf8.count, ClipboardItem.maxStoredBytes)
        XCTAssertEqual(item.preview.count, 101)
        XCTAssertTrue(item.preview.hasSuffix("…"))
    }
}
