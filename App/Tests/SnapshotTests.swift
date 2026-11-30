import AppKit
import SwiftUI
import XCTest
import UfuqCore
@testable import Ufuq

/// Renders the views with fixed data. PNGs go to `$SNAPSHOT_DIR` when it is set (CI uploads them).
@MainActor
final class SnapshotTests: XCTestCase {
    /// Fixed instant: 2026-11-26 08:00:00 UTC = 15:00 in Jakarta (before Ashar).
    private let fixedNow = Date(timeIntervalSince1970: 1_795_680_000)

    private let wings = WingLayout(
        left: LiveActivity(
            id: "prayer.next", moduleID: "prayer", source: .prayer,
            text: "Ashar 15:12", accessibilityLabel: "Ashar in 12 minutes"),
        right: LiveActivity(
            id: "ai.worst", moduleID: "ai", source: .aiUsage,
            text: "82%", accessibilityLabel: "Claude Work, 82 percent of session",
            usageFraction: 0.82),
        rotating: LiveActivity(
            id: "agent.1", moduleID: "agent", source: .agent,
            text: "ufuq · 4m", accessibilityLabel: "Claude Code, ufuq, running"))

    func testCollapsedNotch() throws {
        try render(CollapsedView(layout: wings, centerGap: 188), size: CGSize(width: 392, height: 32), name: "collapsed-notch")
    }

    func testCollapsedPill() throws {
        try render(CollapsedView(layout: wings, centerGap: 16), size: CGSize(width: 316, height: 32), name: "collapsed-pill")
    }

    func testPeekNormal() throws {
        let event = PeekEvent(id: "p", moduleID: "prayer", title: "Ashar", message: "in 10 minutes, at 15:12")
        try render(PeekView(event: event, topInset: 32), size: CGSize(width: 352, height: 92), name: "peek-normal")
    }

    func testPeekCritical() throws {
        let event = PeekEvent(
            id: "c", moduleID: "prayer", title: "Ashar", message: "Time for Ashar, 15:12", priority: .critical)
        try render(PeekView(event: event, topInset: 32), size: CGSize(width: 352, height: 92), name: "peek-critical")
    }

    /// Design canvas option A with every tile this build has: Prayer, AI (four accounts), Battery.
    func testExpandedBentoAllTiles() throws {
        try renderBento(name: "expanded-bento-all", content: BentoContent(
            snapshot: jakarta, now: fixedNow, ai: Self.aiRows,
            battery: BatteryStatus(percent: 82, isCharging: true, isPluggedIn: true)))
    }

    /// What ships until the usage readers are wired: AI empty state, no battery (desktop Mac).
    func testExpandedBentoPrayerOnly() throws {
        try renderBento(name: "expanded-bento-empty-ai", content: BentoContent(snapshot: jakarta, now: fixedNow))
    }

    /// Claude token counts only (no Codex installed): plain tracks, no percent, never amber or red.
    func testExpandedBentoClaudeTokens() throws {
        let rows = [
            AIUsageRow(id: "c1", provider: .claude, name: "Claude", fraction: 0, detail: "Resets in 2 h 10 min", tokens: 4_200_000),
            AIUsageRow(id: "c2", provider: .claude, name: "Claude · Work", fraction: 0, detail: "No session running", tokens: 0),
        ]
        try renderBento(name: "expanded-bento-claude-tokens", content: BentoContent(snapshot: jakarta, now: fixedNow, ai: rows))
    }

    func testAIUsageRowsMapping() {
        let now = fixedNow
        let lines = [
            AIUsageLine(id: "c1", provider: .claude, name: "Claude",
                        value: .tokens(count: 4_200_000, resetsAt: now.addingTimeInterval(130 * 60))),
            AIUsageLine(id: "c2", provider: .claude, name: "Claude · Work", value: .tokens(count: 0, resetsAt: nil)),
            AIUsageLine(id: "cx", provider: .codex, name: "Codex", value: .limits([
                UsageWindowReading(kind: .session5h, snapshot: UsageSnapshot(fraction: 0.2, capturedAt: now)),
                UsageWindowReading(kind: .weekly, snapshot: UsageSnapshot(
                    fraction: 0.41, capturedAt: now, resetsAt: now.addingTimeInterval(130 * 60)), isEstimated: true),
            ])),
            AIUsageLine(id: "x", provider: .codex, name: "Codex 2", value: .unavailable(reason: "no snapshot")),
        ]
        let rows = AIUsageRows.rows(from: lines, now: now)
        XCTAssertEqual(rows.count, 4)
        XCTAssertEqual(rows[0].tokens, 4_200_000)
        XCTAssertEqual(rows[0].fraction, 0)
        XCTAssertEqual(rows[0].detail, "Resets in 2 h 10 min")
        XCTAssertEqual(rows[0].accessibilityValue, "4.2 million tokens used in this 5-hour session, resets in 2 hours 10 minutes")
        XCTAssertEqual(rows[1].tokens, 0)
        XCTAssertEqual(rows[1].detail, "No session running")
        XCTAssertEqual(rows[2].fraction, 0.41, accuracy: 0.0001)
        XCTAssertNil(rows[2].tokens)
        XCTAssertEqual(rows[2].detail, "5-hour 20%")
        XCTAssertEqual(rows[2].secondaryDetail, "Week 41% est.")
        XCTAssertTrue(rows[3].isUnavailable)
        XCTAssertEqual(rows[3].detail, "Unavailable")
        XCTAssertEqual(AIUsageRows.duration(38 * 60), "38 min")
        XCTAssertEqual(AIUsageRows.duration(20), "under 1 min")

        let paced = AIUsageRows.rows(from: [
            AIUsageLine(
                id: "c3", provider: .claude, name: "Claude",
                value: .tokens(count: 4_200_000, resetsAt: now.addingTimeInterval(130 * 60)),
                paceTokensPerHour: 1_800_000, estimatedCostUSD: 4.20,
                weeklyTokens: 18_400_000, weeklyEstimatedCostUSD: 14.20
            ),
            AIUsageLine(
                id: "c4", provider: .claude, name: "Claude · Idle",
                value: .tokens(count: 0, resetsAt: nil),
                weeklyTokens: 6_200_000, weeklyEstimatedCostUSD: 5.10
            ),
            AIUsageLine(
                id: "ag-ok", provider: .antigravity, name: "Antigravity",
                value: .tokens(count: 1_200_000, resetsAt: now.addingTimeInterval(60 * 60)),
                isBetaSource: true, weeklyTokens: 6_200_000
            ),
            AIUsageLine(
                id: "ag", provider: .antigravity, name: "Antigravity",
                value: .unavailable(reason: "schema changed"), isBetaSource: true
            ),
        ], now: now)
        XCTAssertEqual(paced[0].detail, "Resets in 2 h 10 min")
        XCTAssertEqual(paced[0].secondaryDetail, "Week 18.4M")
        XCTAssertTrue(paced[0].accessibilityValue.contains("weekly total"))
        XCTAssertEqual(paced[1].detail, "No session running")
        XCTAssertEqual(paced[1].secondaryDetail, "Week 6.2M")
        XCTAssertEqual(paced[2].detail, "5h local tokens")
        XCTAssertEqual(paced[2].secondaryDetail, "Week 6.2M")
        XCTAssertTrue(paced[3].isBetaSource)
        XCTAssertTrue(paced[3].isUnavailable)

        let bento = AIUsageRows.bentoRows(from: lines, now: now)
        XCTAssertEqual(bento.count, 3)
        XCTAssertFalse(bento.contains { $0.provider == .codex && $0.isUnavailable })
        XCTAssertTrue(bento.contains { $0.provider == .codex && !$0.isUnavailable })
    }

    func testExpandedBentoUnavailable() throws {
        try renderBento(name: "expanded-bento-unavailable", content: BentoContent(
            snapshot: nil, now: fixedNow,
            battery: BatteryStatus(percent: 8, isCharging: false, isPluggedIn: false)))
    }

    // MARK: - Agents

    /// A waiting and a running session, through the real module and an in-memory directory.
    private func agentSessions() async throws -> (AgentStatusModule, [AgentSession]) {
        let dir = "/agents"
        let waiting = AgentSession(
            id: "s1", title: "ufuq", cwd: "/work/ufuq", state: .waiting,
            updatedAt: fixedNow.addingTimeInterval(-10), appBundleID: "com.apple.Terminal")
        let running = AgentSession(
            id: "s2", title: "adwam", cwd: "/work/adwam", state: .running,
            updatedAt: fixedNow.addingTimeInterval(-20), runningSince: fixedNow.addingTimeInterval(-250),
            appBundleID: "com.googlecode.iterm2")
        let source = InMemoryFileSource(files: [
            "\(dir)/s1.json": try waiting.encoded(),
            "\(dir)/s2.json": try running.encoded(),
        ])
        let module = AgentStatusModule(directory: dir, fileSource: source)
        try await module.refresh()
        return (module, module.sessions(at: fixedNow))
    }

    func testCollapsedAgentWaiting() async throws {
        let (module, _) = try await agentSessions()
        let activity = try XCTUnwrap(try module.collapsedActivity(at: fixedNow))
        XCTAssertTrue(activity.isAlert)
        var layout = wings
        layout.rotating = activity
        try render(CollapsedView(layout: layout, centerGap: 188), size: CGSize(width: 392, height: 32), name: "collapsed-agent-waiting")
    }

    func testExpandedBentoAgents() async throws {
        let (_, sessions) = try await agentSessions()
        XCTAssertEqual(sessions.count, 2)
        try renderBento(name: "expanded-bento-agents", content: BentoContent(
            snapshot: jakarta, now: fixedNow, ai: Self.aiRows, agents: sessions))
    }

    func testPeekAgentWaiting() throws {
        let event = PeekEvent(
            id: "agent.waiting.s1", moduleID: "agent", title: "Claude needs input", message: "ufuq",
            priority: .critical)
        try render(PeekView(event: event, topInset: 32), size: CGSize(width: 352, height: 92), name: "peek-agent-waiting")
    }

    // MARK: - GitHub Actions

    private static let sampleRuns = """
    {"workflow_runs":[
     {"id":1,"name":"Mac app","status":"completed","conclusion":"failure","head_sha":"aaa","head_branch":"main","event":"push","html_url":"https://github.com/o/ufuq/actions/runs/1","run_started_at":"2026-11-26T07:50:00Z","updated_at":"2026-11-26T07:55:00Z","pull_requests":[],"triggering_actor":{"login":"me"}},
     {"id":2,"name":"CI","status":"in_progress","conclusion":null,"head_sha":"bbb","head_branch":"feature","event":"pull_request","html_url":"https://github.com/o/adwam/actions/runs/2","run_started_at":"2026-11-26T07:56:00Z","updated_at":"2026-11-26T07:58:00Z","pull_requests":[{"number":12}],"triggering_actor":{"login":"me"}}
    ]}
    """

    /// Builds through the real module with a fake transport and token: no network, no disk.
    private func githubBuilds() async throws -> (GitHubActionsModule, [GitHubBuild]) {
        let now = fixedNow
        let transport: GitHubClient.Transport = { request in
            let path = request.url?.path ?? ""
            let body = path == "/user" ? #"{"login":"me"}"# : Self.sampleRuns
            let response = HTTPURLResponse(url: request.url!, statusCode: 200, httpVersion: nil, headerFields: nil)!
            return (Data(body.utf8), response)
        }
        let tokenSource = GitHubTokenSource(
            runCommand: { _, _ in nil }, readFile: { _ in "fake-token" }, fileExists: { _ in false }, tokenPath: "/fake")
        let module = GitHubActionsModule(
            tokenSource: tokenSource,
            makeClient: { GitHubClient(token: $0, transport: transport, now: { now }) },
            manualRepos: { ["o/ufuq"] },
            now: { now })
        try await module.refresh()
        return (module, module.builds(at: now))
    }

    /// A running build outranks the failed one in the wing.
    func testCollapsedCIRunning() async throws {
        let (module, builds) = try await githubBuilds()
        XCTAssertFalse(builds.isEmpty)
        let activity = try XCTUnwrap(try module.collapsedActivity(at: fixedNow))
        XCTAssertEqual(activity.text, "CI running")
        var layout = wings
        layout.rotating = activity
        try render(CollapsedView(layout: layout, centerGap: 188), size: CGSize(width: 392, height: 32), name: "collapsed-ci-running")
    }

    func testCollapsedLongTitle() throws {
        var layout = wings
        layout.rotating = LiveActivity(
            id: "agent.long", moduleID: "agent", source: .agent,
            text: "muslimdaily · 12m", accessibilityLabel: "Claude Code, muslimdaily, running")
        try render(CollapsedView(layout: layout, centerGap: 188), size: CGSize(width: 392, height: 32), name: "collapsed-long-title")
    }

    func testExpandedBentoActions() async throws {
        let (_, builds) = try await githubBuilds()
        let (_, sessions) = try await agentSessions()
        XCTAssertEqual(builds.count, 2)
        try renderBento(name: "expanded-bento-actions", content: BentoContent(
            snapshot: jakarta, now: fixedNow, ai: Self.aiRows, agents: sessions, actions: builds))
    }

    func testPhase7bHUDAndClipboard() throws {
        var machine = NotchStateMachine()
        let reading = HUDReading(kind: .volume, level: 0.72, timestamp: fixedNow)
        machine.setHUD(reading)
        XCTAssertEqual(machine.state, .hud(reading))
        XCTAssertEqual(machine.escape(), .dismissedPeek)
        XCTAssertEqual(machine.state, .collapsed)

        let screen = ScreenMetrics(
            frame: CGRect(x: 0, y: 0, width: 1512, height: 982),
            visibleFrame: CGRect(x: 0, y: 0, width: 1512, height: 944),
            safeAreaTop: 38, auxLeftWidth: 660, auxRightWidth: 660)
        let hudSize = NotchGeometry.size(for: .hud, metrics: screen)
        XCTAssertGreaterThanOrEqual(hudSize.width, NotchGeometry.hudSize.width)
        XCTAssertGreaterThanOrEqual(hudSize.height, NotchGeometry.hudSize.height)

        try render(HUDCapsuleView(reading: reading, topInset: 38), size: hudSize, name: "hud-capsule")

        let clips = [
            ClipboardItem(text: "xcodegen generate", copiedAt: fixedNow, sourceApp: "Terminal", isPinned: true),
            ClipboardItem(text: "https://github.com/hystericmoon/ufuq", copiedAt: fixedNow, sourceApp: "Safari"),
        ]
        try renderBento(name: "expanded-bento-clipboard", content: BentoContent(
            snapshot: jakarta, now: fixedNow, ai: Self.aiRows, clipboard: clips))
    }

    func testPhase8MeetingsAndJoinPeek() throws {
        let meet = MeetingEvent(
            id: "meet-1",
            title: "Design Review",
            startDate: fixedNow.addingTimeInterval(4 * 60),
            endDate: fixedNow.addingTimeInterval(34 * 60),
            joinURL: URL(string: "https://meet.google.com/abc-defg-hij")
        )
        let devices = MediaDeviceSnapshot(
            isMicInUse: true,
            isMicMuted: false,
            canMuteMic: true,
            isCameraInUse: true
        )
        try renderBento(name: "expanded-bento-meetings", content: BentoContent(
            snapshot: jakarta,
            now: fixedNow,
            ai: Self.aiRows,
            battery: BatteryStatus(percent: 84, isCharging: false, isPluggedIn: false),
            meeting: meet,
            mediaDevices: devices,
            isDNDActive: true
        ))

        let joinPeek = PeekEvent(
            id: "calendar.join.meet-1",
            moduleID: "calendar",
            title: "Design Review",
            message: "In 4 min · Meet",
            priority: .normal,
            actionTitle: "Join",
            actionURL: "https://meet.google.com/abc-defg-hij"
        )
        try render(PeekView(event: joinPeek, topInset: 32, onAction: { _ in }),
                   size: CGSize(width: 352, height: 92), name: "peek-meeting-join")
    }

    func testPhase9UtilitiesAndOnboarding() throws {
        let stats = SystemStatsSnapshot(
            cpuPercent: 28,
            memoryUsedBytes: 10 * 1024 * 1024 * 1024,
            memoryTotalBytes: 16 * 1024 * 1024 * 1024,
            downloadBytesPerSec: 1_572_864,
            uploadBytesPerSec: 320 * 1024
        )
        let timer = TimerSnapshot(
            mode: .pomodoroFocus,
            status: .running,
            totalDuration: 1500,
            remaining: 1125,
            cycleCount: 1
        )
        try renderBento(name: "expanded-bento-utilities", content: BentoContent(
            snapshot: jakarta,
            now: fixedNow,
            ai: Self.aiRows,
            battery: BatteryStatus(percent: 84, isCharging: false, isPluggedIn: false),
            timer: timer,
            systemStats: stats,
            stayAwakeActive: true,
            transcribeActive: true,
            transcript: "Review Q4 roadmap with design team"
        ))

        try renderBento(name: "expanded-bento-timer", content: BentoContent(
            snapshot: jakarta,
            now: fixedNow,
            ai: Self.aiRows,
            timer: timer,
            systemStats: stats
        ))

        try render(OnboardingView(), size: CGSize(width: 480, height: 500), name: "onboarding-view", backdrop: Color(hex: 0x141416))
    }

    func testDroppyEarsAndCustomizerSnapshot() throws {
        let eared = ZStack(alignment: .top) {
            JellyShape(width: 392, height: 32, bottomRadius: 14, earRadius: NotchGeometry.earRadius)
                .fill(Tokens.notchBg)
            CollapsedView(layout: wings, centerGap: 188)
                .frame(width: 392, height: 32)
        }
        try render(
            eared,
            size: CGSize(width: 392 + 2 * NotchGeometry.jellyMarginX, height: 38),
            name: "collapsed-notch-eared",
            backdrop: Color(hex: 0x33445A)
        )

        let customizerContent = BentoContent(snapshot: jakarta, now: fixedNow, ai: Self.aiRows)
        let customizerSize = BentoLayout.size(
            gridColumns: customizerContent.gridPlan.totalColumns,
            stripHeight: 32,
            customizing: true
        )
        let customizerView = ExpandedView(
            content: customizerContent,
            layout: wings,
            centerGap: 188,
            stripHeight: 32,
            focusedTile: .constant(.prayer),
            focusToken: 0,
            surface: .solid,
            focusable: false,
            earRadius: NotchGeometry.earRadius,
            isCustomizing: .constant(true),
            onUpdateWidgetPreferences: { _ in }
        )
        try render(
            customizerView
                .frame(width: customizerSize.width, height: customizerSize.height, alignment: .top),
            size: CGSize(width: customizerSize.width + 2 * NotchGeometry.jellyMarginX, height: customizerSize.height + 8),
            name: "expanded-bento-customizer",
            backdrop: Color(hex: 0x33445A)
        )
    }

    func testNowPlaying2x2AndSpanLayoutsSnapshot() throws {
        var track = NowPlaying(
            title: "She Appeared Without Music (Extended Version)",
            artist: "Al-Mutawāri",
            album: "Desert Horizons",
            duration: 245,
            elapsed: 92,
            timestamp: fixedNow,
            isPlaying: true,
            appName: "Music",
            source: .mediaRemoteAdapter
        )
        let stats = SystemStatsSnapshot(
            cpuPercent: 18,
            memoryUsedBytes: 11 * 1024 * 1024 * 1024,
            memoryTotalBytes: 16 * 1024 * 1024 * 1024,
            downloadBytesPerSec: 4_096,
            uploadBytesPerSec: 6_144,
            cpuHistory: [10, 14, 22, 18, 29, 36, 26, 20, 16, 21, 18]
        )
        let prefs2x2 = BentoWidgetPreferences(
            order: [.prayer, .ai, .system, .battery, .nowPlaying],
            spans: [
                .ai: BentoWidgetSpan(cols: 2, rows: 1),
                .system: BentoWidgetSpan(cols: 2, rows: 1),
                .nowPlaying: BentoWidgetSpan(cols: 2, rows: 2),
            ]
        )
        let npWings = WingLayout(
            left: wings.left,
            right: wings.right,
            rotating: LiveActivity(
                id: "nowPlaying",
                moduleID: "nowPlaying",
                source: .nowPlaying,
                text: "\(track.title) · \(track.artist ?? "")",
                accessibilityLabel: "Playing \(track.title)"
            )
        )
        let content2x2 = BentoContent(
            snapshot: jakarta,
            now: fixedNow,
            ai: Self.aiRows,
            battery: BatteryStatus(percent: 55, isCharging: false, isPluggedIn: false),
            nowPlaying: track,
            systemStats: stats,
            widgetPreferences: prefs2x2
        )
        let size2x2 = BentoLayout.size(gridColumns: content2x2.gridPlan.totalColumns, stripHeight: 32)
        let view2x2 = ExpandedView(
            content: content2x2,
            layout: npWings,
            centerGap: 188,
            stripHeight: 32,
            focusedTile: .constant(.prayer),
            focusToken: 0,
            surface: .solid,
            focusable: false,
            onUpdateWidgetPreferences: { _ in }
        )
        try render(view2x2, size: size2x2, name: "expanded-bento-nowplaying-2x2", backdrop: Color(hex: 0x33445A))

        track.album = "Live Session"
        let widePrefs = BentoWidgetPreferences(
            order: [.prayer, .ai, .nowPlaying, .battery],
            spans: [
                .prayer: BentoWidgetSpan(cols: 3, rows: 1),
                .ai: BentoWidgetSpan(cols: 3, rows: 1),
                .nowPlaying: BentoWidgetSpan(cols: 3, rows: 1),
                .battery: BentoWidgetSpan(cols: 1, rows: 2),
            ]
        )
        try renderBento(
            name: "expanded-bento-wide-spans",
            content: BentoContent(
                snapshot: jakarta,
                now: fixedNow,
                ai: Self.aiRows,
                battery: BatteryStatus(percent: 78, isCharging: true, isPluggedIn: true),
                nowPlaying: track,
                widgetPreferences: widePrefs
            )
        )

        try render(
            VStack(alignment: .leading) {
                WidgetsSection()
            }
            .padding(16),
            size: CGSize(width: 540, height: 420),
            name: "settings-widgets-boxy",
            backdrop: Color(hex: 0x1C1C1F)
        )

        let dir = FileManager.default.temporaryDirectory
            .appendingPathComponent("ufuq-pairing-snap-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let store = SyncKeyStore(directory: dir)
        let pairedService = SyncService(
            previewConnectedPhone: "Samsung SM-A556E",
            lastSeen: fixedNow,
            isRunning: true,
            keyStore: store
        )
        try render(
            PairingView(service: pairedService, overrideShareEnabled: true),
            size: CGSize(width: 356, height: 380),
            name: "pairing-paired",
            backdrop: Color(hex: 0x1C1C1F)
        )

        let unpairedService = SyncService(
            previewConnectedPhone: nil,
            lastSeen: nil,
            isRunning: false,
            keyStore: store
        )
        try render(
            PairingView(service: unpairedService, overrideShareEnabled: false),
            size: CGSize(width: 356, height: 240),
            name: "pairing-off",
            backdrop: Color(hex: 0x1C1C1F)
        )
    }

    private var jakarta: PrayerSnapshot? { PrayerSnapshots.at(fixedNow, location: AppSettings.defaultLocation) }

    private static let aiRows = [
        AIUsageRow(id: "c1", provider: .claude, name: "Claude · Work", fraction: 0.62, detail: "Week 41% · resets 2 h 10 min"),
        AIUsageRow(id: "c2", provider: .claude, name: "Claude · Personal", fraction: 0.18, detail: "In use by Claude Code"),
        AIUsageRow(id: "cx", provider: .codex, name: "Codex", fraction: 0.84, detail: "High · limit in ~38 min"),
        AIUsageRow(id: "ag", provider: .antigravity, name: "Antigravity", fraction: 0.23, detail: "Pro models", isBetaSource: true),
    ]

    /// Solid surface: ImageRenderer cannot draw glass or materials, and the layout is what is checked.
    private func renderBento(name: String, content: BentoContent) throws {
        let size = BentoLayout.size(gridColumns: content.gridPlan.totalColumns, stripHeight: 32)
        let view = ExpandedView(
            content: content, layout: wings, centerGap: 188, stripHeight: 32,
            focusedTile: .constant(.prayer), focusToken: 0, surface: .solid, focusable: false)
        try render(view, size: size, name: name, backdrop: Color(hex: 0x33445A))
    }

    private func render<V: View>(_ view: V, size: CGSize, name: String, backdrop: Color = .black) throws {
        let content = view
            .frame(width: size.width, height: size.height, alignment: .top)
            .background(backdrop)
            .environment(\.colorScheme, .dark)
        let renderer = ImageRenderer(content: content)
        renderer.scale = 2
        let image = try XCTUnwrap(renderer.nsImage, "\(name): no image")
        XCTAssertGreaterThan(image.size.width, 0)

        guard let dir = ProcessInfo.processInfo.environment["SNAPSHOT_DIR"], !dir.isEmpty else { return }
        let url = URL(fileURLWithPath: dir, isDirectory: true)
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        let tiff = try XCTUnwrap(image.tiffRepresentation, "\(name): no tiff")
        let rep = try XCTUnwrap(NSBitmapImageRep(data: tiff), "\(name): no bitmap")
        let png = try XCTUnwrap(rep.representation(using: .png, properties: [:]), "\(name): no png")
        try png.write(to: url.appendingPathComponent("\(name).png"))
    }
}
