import UfuqCore
import XCTest
@testable import Ufuq

final class NotchGeometryTests: XCTestCase {
    /// 14-inch MacBook Pro style: 188 pt camera housing, 32 pt tall.
    private let notchScreen = ScreenMetrics(
        frame: CGRect(x: 0, y: 0, width: 1512, height: 982),
        visibleFrame: CGRect(x: 0, y: 0, width: 1512, height: 950),
        safeAreaTop: 32, auxLeftWidth: 662, auxRightWidth: 662)

    private let plainScreen = ScreenMetrics(
        frame: CGRect(x: 0, y: 0, width: 1920, height: 1080),
        visibleFrame: CGRect(x: 0, y: 0, width: 1920, height: 1055),
        safeAreaTop: 0, auxLeftWidth: 0, auxRightWidth: 0)

    func testNotchRect() {
        XCTAssertEqual(NotchGeometry.notchRect(notchScreen), CGRect(x: 662, y: 950, width: 188, height: 32))
        XCTAssertNil(NotchGeometry.notchRect(plainScreen))
    }

    func testNotchCollapsedFrameIsCenteredAndFlushWithTop() {
        let f = NotchGeometry.windowFrame(for: .collapsed, metrics: notchScreen)
        // 188 + 2 * 102 wing width = 392.
        XCTAssertEqual(f, CGRect(x: 560, y: 950, width: 392, height: 32))
        XCTAssertEqual(f.midX, 756)
        XCTAssertEqual(f.maxY, notchScreen.frame.maxY)
    }

    func testNotchPeekAndExpandedFrames() {
        XCTAssertEqual(
            NotchGeometry.windowFrame(for: .peek, metrics: notchScreen),
            CGRect(x: 580, y: 890, width: 352, height: 92))
        XCTAssertEqual(
            NotchGeometry.windowFrame(for: .expanded, metrics: notchScreen),
            CGRect(x: 476, y: 642, width: 560, height: 340))
    }

    func testExpandedPanelIsSizedToItsTiles() {
        let prevShape = UserDefaults.standard.object(forKey: AppSettings.shapeStyleKey)
        UserDefaults.standard.set(UfuqShapeStyle.standard.rawValue, forKey: AppSettings.shapeStyleKey)
        defer {
            if let prevShape { UserDefaults.standard.set(prevShape, forKey: AppSettings.shapeStyleKey) }
            else { UserDefaults.standard.removeObject(forKey: AppSettings.shapeStyleKey) }
        }
        // Prayer + AI only: 16 + 244 + 12 + 272 + 16.
        XCTAssertEqual(BentoLayout.width(smallTiles: 0), 560)
        // One column of small tiles per two tiles.
        XCTAssertEqual(BentoLayout.width(smallTiles: 1), 740)
        XCTAssertEqual(BentoLayout.width(smallTiles: 2), 740)
        XCTAssertEqual(BentoLayout.width(smallTiles: 6), 1100)
        XCTAssertEqual(BentoLayout.bodyHeight, 276)
        XCTAssertEqual(BentoLayout.tileRadius, 22)
        let frame = NotchGeometry.windowFrame(for: .expanded, metrics: notchScreen, smallTiles: 6)
        XCTAssertEqual(frame.midX, 756)
        XCTAssertEqual(frame.maxY, notchScreen.frame.maxY)
        XCTAssertEqual(frame.size, CGSize(width: 1100, height: 340))

        // Compact AI (2x1) stacks 1 small tile below AI, eliminating an extra small column.
        XCTAssertEqual(BentoLayout.width(smallTiles: 1, showPrayer: true, showAI: true, compactAI: true), 560)
        XCTAssertEqual(BentoLayout.width(smallTiles: 3, showPrayer: true, showAI: true, compactAI: true), 740)
        let compactAI = BentoWidgetPreferences(hidden: [.prayer], compactAI: true).normalized()
        XCTAssertTrue(compactAI.compactAI)
        XCTAssertFalse(compactAI.isVisible(.prayer))
    }

    func testPlainScreenIslandIsFlushWithTopOverMenuBar() {
        // Menu bar = 1080 - 1055 = 25 pt.
        let collapsed = NotchGeometry.windowFrame(for: .collapsed, metrics: plainScreen)
        XCTAssertEqual(collapsed, CGRect(x: 802, y: 1055, width: 316, height: 25))
        XCTAssertEqual(collapsed.maxY, plainScreen.frame.maxY)
        XCTAssertEqual(collapsed.minY, plainScreen.visibleFrame.maxY)

        let peek = NotchGeometry.windowFrame(for: .peek, metrics: plainScreen)
        XCTAssertEqual(peek, CGRect(x: 784, y: 988, width: 352, height: 92))

        let expanded = NotchGeometry.windowFrame(for: .expanded, metrics: plainScreen)
        XCTAssertEqual(expanded, CGRect(x: 680, y: 740, width: 560, height: 340))
    }

    func testPlainScreenCollapsedHeightIsClampedWhenMenuBarIsHiddenOrShort() {
        let hidden = ScreenMetrics(
            frame: CGRect(x: 0, y: 0, width: 1920, height: 1080),
            visibleFrame: CGRect(x: 0, y: 0, width: 1920, height: 1080),
            safeAreaTop: 0, auxLeftWidth: 0, auxRightWidth: 0)
        XCTAssertEqual(
            NotchGeometry.windowFrame(for: .collapsed, metrics: hidden),
            CGRect(x: 802, y: 1056, width: 316, height: 24))

        let short = ScreenMetrics(
            frame: CGRect(x: 0, y: 0, width: 1920, height: 1080),
            visibleFrame: CGRect(x: 0, y: 0, width: 1920, height: 1060),
            safeAreaTop: 0, auxLeftWidth: 0, auxRightWidth: 0)
        XCTAssertEqual(NotchGeometry.size(for: .collapsed, metrics: short).height, 24)
    }

    func testPillOnSecondaryDisplayWithOffsetOrigin() {
        let m = ScreenMetrics(
            frame: CGRect(x: 1512, y: 100, width: 1920, height: 1080),
            visibleFrame: CGRect(x: 1512, y: 100, width: 1920, height: 1055),
            safeAreaTop: 0, auxLeftWidth: 0, auxRightWidth: 0)
        let f = NotchGeometry.windowFrame(for: .collapsed, metrics: m)
        XCTAssertEqual(f.midX, 1512 + 960)
        XCTAssertEqual(f.maxY, 100 + 1080)
        XCTAssertEqual(f.height, 25)
    }

    func testNotchWithoutAuxiliaryAreasFallsBack() {
        let m = ScreenMetrics(
            frame: CGRect(x: 0, y: 0, width: 1512, height: 982),
            visibleFrame: CGRect(x: 0, y: 0, width: 1512, height: 950),
            safeAreaTop: 32, auxLeftWidth: 0, auxRightWidth: 0)
        XCTAssertEqual(NotchGeometry.notchWidth(m), NotchGeometry.fallbackNotchWidth)
        XCTAssertEqual(NotchGeometry.windowFrame(for: .collapsed, metrics: m).midX, 756)
    }

    func testCollapsedNeverSmallerThanSpecSize() {
        XCTAssertGreaterThanOrEqual(NotchGeometry.size(for: .collapsed, metrics: notchScreen).width, 316)
        XCTAssertEqual(NotchGeometry.size(for: .collapsed, metrics: plainScreen), CGSize(width: 316, height: 25))
    }
}
