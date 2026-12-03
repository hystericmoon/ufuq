import AppKit
import Combine
import Darwin
import EventKit
import SwiftUI
import UfuqCore

/// Hosting view that reports the pointer over the body (for optional hover and the jelly's lean
/// and squash). The window is a little larger than the body, so "inside" is the body rect only.
final class NotchHostingView: NSHostingView<NotchRootView> {
    var onMouseEntered: (() -> Void)?
    var onMouseExited: (() -> Void)?
    var onPointer: ((JellyPointer) -> Void)?
    var onSwipeSkew: ((CGFloat) -> Void)?
    var onSwipeCollapsed: ((Int) -> Void)?
    /// The black body's size; set by the controller. Zero means the whole view.
    var bodySize: CGSize = .zero
    /// Horizontal swipe-to-cycle only applies while collapsed; expanded views own their scroll events.
    var allowsCollapsedSwipe = true
    private var tracking: NSTrackingArea?
    private var inside = false
    private var pressed = false
    private var lastX: CGFloat = 0
    private var swipeDeltaX: CGFloat = 0
    private var swipingHorizontally = false
    private var lastPublishedPointer: JellyPointer?

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(
            rect: .zero,
            options: [.mouseEnteredAndExited, .mouseMoved, .activeAlways, .inVisibleRect],
            owner: self,
            userInfo: nil)
        addTrackingArea(area)
        tracking = area
    }

    override func mouseEntered(with event: NSEvent) {
        super.mouseEntered(with: event)
        update(with: event)
    }

    override func mouseMoved(with event: NSEvent) {
        super.mouseMoved(with: event)
        update(with: event)
    }

    override func mouseExited(with event: NSEvent) {
        super.mouseExited(with: event)
        pressed = false
        // Rebuilding NSTrackingAreas when the panel resizes can emit a spurious mouseExited
        // even while the pointer sits inside the expanded notch.
        if isScreenPointInsideBody(NSEvent.mouseLocation, margin: 6) {
            publish()
            return
        }
        if inside {
            inside = false
            lastX = 0
            onMouseExited?()
        }
        publish()
    }

    override func mouseDown(with event: NSEvent) {
        pressed = true
        if allowsCollapsedSwipe { publish() }
        super.mouseDown(with: event)
    }

    override func mouseUp(with event: NSEvent) {
        pressed = false
        if allowsCollapsedSwipe || lastPublishedPointer?.pressed == true { publish() }
        super.mouseUp(with: event)
    }

    override func scrollWheel(with event: NSEvent) {
        guard allowsCollapsedSwipe, inside, event.hasPreciseScrollingDeltas, event.momentumPhase == [] else {
            super.scrollWheel(with: event)
            return
        }
        let reduceMotion = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        switch event.phase {
        case .began:
            swipeDeltaX = 0
            swipingHorizontally = abs(event.scrollingDeltaX) > abs(event.scrollingDeltaY)
            if !swipingHorizontally { super.scrollWheel(with: event) }
        case .changed:
            if !swipingHorizontally && swipeDeltaX == 0 {
                swipingHorizontally = abs(event.scrollingDeltaX) > abs(event.scrollingDeltaY)
            }
            guard swipingHorizontally else {
                super.scrollWheel(with: event)
                return
            }
            swipeDeltaX += event.scrollingDeltaX
            onSwipeSkew?(Jelly.swipeSkew(deltaX: swipeDeltaX, reduceMotion: reduceMotion))
        case .ended, .cancelled:
            let total = swipeDeltaX
            let wasHorizontal = swipingHorizontally
            swipeDeltaX = 0
            swipingHorizontally = false
            onSwipeSkew?(0)
            if wasHorizontal {
                if event.phase == .ended, abs(total) >= Jelly.swipeTriggerDistance {
                    onSwipeCollapsed?(total > 0 ? 1 : -1)
                }
            } else {
                super.scrollWheel(with: event)
            }
        default:
            super.scrollWheel(with: event)
        }
    }

    /// Window coordinates start bottom-left; the body hangs from the top, centered.
    private func update(with event: NSEvent) {
        let point = event.locationInWindow
        let width = bounds.width
        let height = bounds.height
        let bodyWidth = bodySize.width > 0 ? bodySize.width : width
        let bodyHeight = bodySize.height > 0 ? bodySize.height : height
        let dx = point.x - width / 2
        let earReach = point.y >= height - 14 ? NotchGeometry.earRadius : 0
        // 6 pt exit hysteresis once inside prevents edge flicker while swelling or moving along the bezel.
        let edgeMargin: CGFloat = inside ? 6 : 0
        let isInside = abs(dx) <= (bodyWidth / 2 + earReach + edgeMargin) && point.y >= height - bodyHeight - edgeMargin
        if isInside {
            // Quantize to 4 pt steps so 1 px cursor movement doesn't restart the touch spring every frame.
            let quantized = (dx / 4).rounded() * 4
            if abs(quantized - lastX) >= 4 || !inside {
                lastX = quantized
            }
        } else {
            lastX = 0
        }
        let wasInside = inside
        if isInside != inside {
            inside = isInside
            if isInside { onMouseEntered?() } else { onMouseExited?() }
        }
        if allowsCollapsedSwipe || (wasInside && !isInside) {
            publish()
        }
    }

    func isScreenPointInsideBody(_ screenPoint: NSPoint, margin: CGFloat = 0) -> Bool {
        guard let win = window else { return false }
        let frame = win.frame
        let bodyWidth = bodySize.width > 0 ? bodySize.width : frame.width
        let bodyHeight = bodySize.height > 0 ? bodySize.height : frame.height
        let dx = screenPoint.x - frame.midX
        let earReach = screenPoint.y >= frame.maxY - 14 ? NotchGeometry.earRadius : 0
        return abs(dx) <= (bodyWidth / 2 + earReach + margin)
            && screenPoint.y <= frame.maxY
            && screenPoint.y >= frame.maxY - bodyHeight - margin
    }

    private func publish() {
        let next = JellyPointer(hovering: inside, x: lastX, pressed: pressed && inside)
        guard next != lastPublishedPointer else { return }
        lastPublishedPointer = next
        onPointer?(next)
    }
}

/// One display's island: its own panel and view model; content is shared through the controller.
@MainActor
private final class ScreenIsland {
    let displayID: CGDirectDisplayID
    let panel: NotchPanel
    let hostingView: NotchHostingView
    let model = NotchModel()
    var metrics: ScreenMetrics
    var shrinkTask: Task<Void, Never>?
    var cancellables = Set<AnyCancellable>()

    init(displayID: CGDirectDisplayID, metrics: ScreenMetrics) {
        self.displayID = displayID
        self.metrics = metrics
        panel = NotchPanel(contentRect: NotchGeometry.paddedWindowFrame(for: .collapsed, metrics: metrics))
        let container = NSView(frame: panel.contentRect(forFrameRect: panel.frame))
        container.autoresizingMask = [.width, .height]
        hostingView = NotchHostingView(rootView: NotchRootView(model: model))
        hostingView.sizingOptions = []
        hostingView.translatesAutoresizingMaskIntoConstraints = true
        hostingView.frame = container.bounds
        hostingView.autoresizingMask = [.width, .height]
        container.addSubview(hostingView)
        panel.contentView = container
    }

    func close() {
        shrinkTask?.cancel()
        panel.orderOut(nil)
        panel.close()
    }
}

/// Owns the panels (one per display, or only the notch display), the state machine, the arbiter
/// and the peek queue. Every island shows the same wings and peeks; the expanded panel opens on
/// one display only: the one with the pointer for the hotkey, the touched one for click or hover.
@MainActor
final class NotchController: NSObject {
    let registry: ModuleRegistry

    private var machine = NotchStateMachine()
    private var arbiter = ActivityArbiter()
    private var queue = PeekQueue()

    private var islands: [ScreenIsland] = []
    /// The display the expanded panel uses.
    private var activeID: CGDirectDisplayID?
    private var hotkey: Hotkey?
    private var timer: Timer?
    private var peekTasks: [Task<Void, Never>] = []
    private var screenObserver: NSObjectProtocol?
    private var defaultsObserver: NSObjectProtocol?
    private var calendarObserver: NSObjectProtocol?
    private var clickMonitor: Any?
    private var trayHotkey: Hotkey?
    private var trayDrag: TrayDragMonitor?
    private var floatingTray: FloatingTrayController?
    private var hudMonitor: SystemHUDMonitor?
    private var hudDismissTask: Task<Void, Never>?
    private var hoverOpenTask: Task<Void, Never>?
    private var hoverCloseTask: Task<Void, Never>?

    private var layout = WingLayout()
    private var snapshot: PrayerSnapshot?
    private var focusedTile: BentoTileID = .prayer

    private var previousApp: NSRunningApplication?
    private var lastAnnouncedPeekID: String?
    private var lastEscape = Date.distantPast
    private var tickCount = 0
    private var lastGitHubPoll = Date.distantPast
    private var lastNowPlayingPoll = Date.distantPast
    private var lastUtilityPoll = Date.distantPast
    private var lastStatsPoll = Date.distantPast
    private var nowPlayingPausedSince: Date?
    private var allDisplays = AppSettings.allDisplays
    private var lastCalendarEnabled = AppSettings.calendarEnabled
    private var lastDownloadsEnabled = AppSettings.downloadsEnabled
    private var lastAudioAccessoryEnabled = AppSettings.audioAccessoryEnabled
    private var lastWidgetPrefsData = UserDefaults.standard.data(forKey: AppSettings.widgetPreferencesKey)
    private var lastPrayerLocationData = UserDefaults.standard.data(forKey: AppSettings.prayerLocationKey)
    private var lastPrayerSettingsData = UserDefaults.standard.data(forKey: AppSettings.prayerSettingsKey)
    private var lastPrayerPreAdhanMinutes = AppSettings.prayerPreAdhanMinutes
    private var agentWatcherSource: DispatchSourceFileSystemObject?
    private var agentRefreshTask: Task<Void, Never>?

    init(registry: ModuleRegistry) {
        self.registry = registry
        super.init()
    }

    deinit {
        agentWatcherSource?.cancel()
        agentRefreshTask?.cancel()
    }

    // MARK: - Start

    func start() {
        rebuildIslands()

        screenObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification,
            object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.rebuildIslands() }
        }
        // The "every display" setting can change while running.
        defaultsObserver = NotificationCenter.default.addObserver(
            forName: UserDefaults.didChangeNotification, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.handleUserDefaultsChanged()
            }
        }
        TimerControl.onChanged = { [weak self] in self?.tick() }
        StayAwakeController.shared.onChanged = { [weak self] in self?.tick() }
        SpeechTranscriber.shared.onChanged = { [weak self] in self?.tick() }
        calendarObserver = NotificationCenter.default.addObserver(
            forName: .EKEventStoreChanged, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.refreshCalendarNow()
            }
        }

        clickMonitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] _ in
            MainActor.assumeIsolated { self?.clickedOutside() }
        }

        hotkey = Hotkey { [weak self] in
            MainActor.assumeIsolated { self?.toggleExpanded() }
        }
        if hotkey == nil { NSLog("Ufuq: could not register the Option+Space hotkey") }
        startTray()

        let hud = SystemHUDMonitor()
        hud.onReading = { [weak self] reading in self?.showHUD(reading) }
        hud.start()
        self.hudMonitor = hud
        ClipboardMonitor.shared.start()

        for module in registry.enabledModules {
            let stream = module.peekEvents()
            peekTasks.append(Task { [weak self] in
                for await event in stream {
                    self?.enqueuePeek(event)
                }
            })
        }

        attachAgentWatcherIfNeeded()

        Task { [weak self] in
            await self?.registry.refreshAll()
            self?.tick()
        }

        let timer = Timer(timeInterval: 1, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.tick() }
        }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
        tick()
    }

    // MARK: - Public actions

    func toggleExpanded() {
        if machine.isExpanded {
            machine.collapse()
        } else {
            activeID = pointerDisplayID() ?? islands.first?.displayID
            machine.open(origin: .hotkey)
        }
        applyState(restoreFocus: true)
    }

    // MARK: - Events

    private func open(origin: ExpandOrigin, on displayID: CGDirectDisplayID) {
        activeID = displayID
        machine.open(origin: origin)
        applyState(restoreFocus: false)
    }

    private func handleEscape() {
        // The panel and the SwiftUI view can both report the same key press.
        let now = Date()
        guard now.timeIntervalSince(lastEscape) > 0.15 else { return }
        lastEscape = now

        switch machine.escape() {
        case .ignored:
            break
        case .collapsed:
            applyState(restoreFocus: true)
        case .dismissedPeek:
            queue.dismissCurrent(at: now)
            machine.setPeek(queue.current)
            machine.setHUD(nil)
            announceIfNew()
            applyState(restoreFocus: false)
        }
    }

    private func showHUD(_ reading: HUDReading) {
        machine.setHUD(reading)
        applyState(restoreFocus: false)
        if NSWorkspace.shared.isVoiceOverEnabled {
            NSAccessibility.post(
                element: NSApp as Any,
                notification: .announcementRequested,
                userInfo: [.announcement: reading.accessibilityLabel])
        }
        hudDismissTask?.cancel()
        hudDismissTask = Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: 1_600_000_000)
            guard !Task.isCancelled, let self else { return }
            self.machine.setHUD(nil)
            self.applyState(restoreFocus: false)
        }
    }

    private func handleCollapsedSwipe(direction: Int) {
        guard !machine.isExpanded else { return }
        FeedbackEngine.shared.trigger(.mediaTap)
        if let nowPlaying = registry.module(id: "nowPlaying") as? NowPlayingModule,
           nowPlaying.nowPlaying?.isPlaying == true {
            NowPlayingControl.send(direction > 0 ? .next : .previous)
        } else {
            arbiter.advanceRotation()
            tick()
        }
    }

    private func pointerEntered(_ displayID: CGDirectDisplayID) {
        hoverCloseTask?.cancel()
        hoverCloseTask = nil
        queue.setHovering(true, at: Date())
        if !machine.isExpanded { activeID = displayID }
        guard AppSettings.hoverEnabled, !machine.isExpanded else { return }
        hoverOpenTask?.cancel()
        hoverOpenTask = Task { @MainActor [weak self] in
            // Dwell 0.20 s (matching docs/motion.md feel) so accidental bezel brushes don't pop open.
            try? await Task.sleep(nanoseconds: 200_000_000)
            guard !Task.isCancelled, let self else { return }
            guard let island = self.islands.first(where: { $0.displayID == displayID }),
                  island.hostingView.isScreenPointInsideBody(NSEvent.mouseLocation, margin: 6) else {
                return
            }
            self.activeID = displayID
            self.machine.mouseEntered(hoverEnabled: AppSettings.hoverEnabled)
            self.applyState(restoreFocus: false)
        }
    }

    private func pointerExited(_ displayID: CGDirectDisplayID) {
        hoverOpenTask?.cancel()
        hoverOpenTask = nil
        queue.setHovering(false, at: Date())
        // Leaving a collapsed island on another display must not close the open panel.
        guard displayID == activeID || !machine.isExpanded else { return }
        guard machine.isExpanded, machine.origin == .hover else { return }
        // Don't auto-close on hover exit while the user is actively customizing widgets or opening span menus.
        if islands.contains(where: { $0.model.isCustomizingWidgets }) { return }
        hoverCloseTask?.cancel()
        hoverCloseTask = Task { @MainActor [weak self] in
            // Brief grace window so crossing the panel rim or a corner doesn't snap shut.
            try? await Task.sleep(nanoseconds: 180_000_000)
            guard !Task.isCancelled, let self else { return }
            if let island = self.islands.first(where: { $0.displayID == displayID }),
               island.hostingView.isScreenPointInsideBody(NSEvent.mouseLocation, margin: 6) {
                return
            }
            self.machine.mouseExited()
            self.applyState(restoreFocus: false)
        }
    }

    private func clickedOutside() {
        guard machine.isExpanded else { return }
        machine.collapse()
        applyState(restoreFocus: false)
    }

    func showLocalPeek(_ event: PeekEvent) {
        queue.enqueue(event, at: Date())
        machine.setPeek(queue.current)
        announceIfNew()
        applyState(restoreFocus: false)
    }

    private func enqueuePeek(_ event: PeekEvent) {
        SyncService.shared.publish(event)
        showLocalPeek(event)
    }

    // MARK: - Tick

    private func tick() {
        let now = Date()
        // Watch Ufuq/agents via DispatchSource; poll at 15 s as fallback for directory creation or stale expiry.
        if tickCount % 15 == 0 {
            attachAgentWatcherIfNeeded()
            refreshAgentsFromDisk()
        }
        pollGitHub(at: now)
        pollNowPlaying(at: now)
        pollUtilities(at: now)
        StayAwakeController.shared.tick(at: now)
        if let timerModule = registry.module(id: "timer") as? TimerModule {
            timerModule.tick(at: now)
        }
        if let calendar = registry.module(id: "calendar") as? CalendarModule {
            calendar.checkPeeks(at: now)
            AutoDNDBridge.shared.update(ongoingMeeting: calendar.ongoingMeeting(at: now))
        }
        if AppSettings.meetingDevicesEnabled, machine.isExpanded || tickCount % 5 == 0 {
            MediaDeviceMonitor.shared.refresh()
        }
        queue.tick(at: now)
        machine.setPeek(queue.current)
        announceIfNew()

        let newLayout = arbiter.layout(for: registry.activities(at: now), at: now)
        if newLayout != layout { layout = newLayout }
        if machine.isExpanded {
            snapshot = (registry.module(id: "prayer") as? PrayerModule)?.snapshot(at: now)
        }
        for island in islands {
            if island.model.layout != layout { island.model.layout = layout }
            if island.displayID == activeID, machine.isExpanded {
                island.model.now = now
                island.model.snapshot = snapshot
                updateAIRows(island, now: now)
                refreshAgents(island, now: now)
                refreshActions(island, now: now)
                refreshMeetings(island, now: now)
                refreshUtilities(island, now: now)
                refreshNowPlaying(island)
                refreshClipboard(island)
                // The battery moves slowly; a reading every 30 s keeps the tile honest.
                if tickCount % 30 == 0 { refreshBattery(island) }
            }
        }
        applyState(restoreFocus: false)

        tickCount += 1
        if tickCount % 60 == 0 {
            Task { [weak self] in await self?.registry.refreshAll() }
        }
    }

    // MARK: - State to windows

    private var activeIsland: ScreenIsland? {
        islands.first { $0.displayID == activeID } ?? islands.first
    }

    private func applyState(restoreFocus: Bool) {
        let wasExpanded = islands.contains { $0.model.state.kind == .expanded }
        if machine.isExpanded, activeIsland?.displayID != activeID { activeID = activeIsland?.displayID }

        for island in islands {
            let newState = NotchState.shown(
                machine.state, onActiveDisplay: island.displayID == activeID,
                peek: machine.currentPeek, hud: machine.currentHUD)
            let oldState = island.model.state
            guard newState != oldState else { continue }
            if oldState.kind == .expanded {
                focusedTile = island.model.focusedTile
                island.model.isCustomizingWidgets = false
            }
            if oldState.kind != newState.kind, newState.kind == .expanded {
                let expandNow = Date()
                island.model.now = expandNow
                snapshot = (registry.module(id: "prayer") as? PrayerModule)?.snapshot(at: expandNow)
                island.model.snapshot = snapshot
                updateAIRows(island, now: expandNow)
                island.model.agents = (registry.module(id: "agent") as? AgentStatusModule)?.sessions(at: expandNow) ?? []
                island.model.actions = githubBuilds(at: expandNow)
                refreshMeetings(island, now: expandNow, updateLayout: false)
                refreshUtilities(island, now: expandNow, forceStats: true, updateLayout: false)
                island.model.battery = BatteryReader.read()
                refreshNowPlaying(island, updateLayout: false)
                island.model.clipboard = AppSettings.clipboardEnabled ? ClipboardMonitor.shared.items : []
                island.model.focusedTile = focusedTile
            }
            island.model.state = newState
            if oldState.kind != newState.kind {
                updateFrame(island, for: newState.kind)
            }
        }

        let isExpanded = islands.contains { $0.model.state.kind == .expanded }
        if isExpanded, !wasExpanded {
            FeedbackEngine.shared.trigger(.notchOpen)
            becameExpanded()
        } else if wasExpanded, !isExpanded {
            FeedbackEngine.shared.trigger(.notchClose)
            leftExpanded(restoreFocus: restoreFocus)
        }
    }

    /// Rows for the AI tile from the module's last refresh; assigned only when they changed.
    private func updateAIRows(_ island: ScreenIsland, now: Date) {
        guard let module = registry.module(id: "ai") as? AIUsageModule else { return }
        let rows = AIUsageRows.bentoRows(from: module.lines(at: now), now: now)
        if island.model.ai != rows { island.model.ai = rows }
    }

    /// A first or last session appearing changes the open panel's width.
    private func refreshAgents(_ island: ScreenIsland, now: Date) {
        guard let module = registry.module(id: "agent") as? AgentStatusModule else { return }
        let sessions = module.sessions(at: now)
        guard sessions != island.model.agents else { return }
        let resized = sessions.isEmpty != island.model.agents.isEmpty
        island.model.agents = sessions
        if resized { updateFrame(island, for: island.model.state.kind) }
    }

    /// The GitHub module polls on its own schedule: 15 s while a build runs, else 60 s.
    private func pollGitHub(at now: Date) {
        guard let module = registry.module(id: "github") as? GitHubActionsModule else { return }
        guard now.timeIntervalSince(lastGitHubPoll) >= module.pollInterval(at: now) else { return }
        lastGitHubPoll = now
        Task { try? await module.refresh() }
    }

    /// Now Playing polls every 2 s while something plays, every 10 s otherwise.
    private func pollNowPlaying(at now: Date) {
        guard let module = registry.module(id: "nowPlaying") as? NowPlayingModule, module.isEnabled else { return }
        let interval: TimeInterval = module.nowPlaying?.isPlaying == true ? 2 : 10
        guard now.timeIntervalSince(lastNowPlayingPoll) >= interval else { return }
        lastNowPlayingPoll = now
        Task { try? await module.refresh() }
    }

    /// Copies the module's state into the model. A track appearing or leaving changes the panel width.
    private func refreshNowPlaying(_ island: ScreenIsland, updateLayout: Bool = true) {
        guard let module = registry.module(id: "nowPlaying") as? NowPlayingModule else { return }
        let track = module.nowPlaying
        FloatingNowPlayingController.shared.update(track: track)
        let now = Date()
        if let track, !track.isPlaying {
            if nowPlayingPausedSince == nil { nowPlayingPausedSince = now }
        } else {
            nowPlayingPausedSince = nil
        }
        let before = island.model.content.showsNowPlaying
        if island.model.nowPlaying != track { island.model.nowPlaying = track }
        if island.model.nowPlayingPausedSince != nowPlayingPausedSince {
            island.model.nowPlayingPausedSince = nowPlayingPausedSince
        }
        if updateLayout, before != island.model.content.showsNowPlaying { updateFrame(island, for: island.model.state.kind) }
    }

    private func githubBuilds(at now: Date) -> [GitHubBuild] {
        guard let module = registry.module(id: "github") as? GitHubActionsModule,
              module.status.isAvailable else { return [] }
        return module.builds(at: now)
    }

    /// A first or last build appearing changes the open panel's width.
    private func refreshActions(_ island: ScreenIsland, now: Date) {
        let builds = githubBuilds(at: now)
        guard builds != island.model.actions else { return }
        let resized = builds.isEmpty != island.model.actions.isEmpty
        island.model.actions = builds
        if resized { updateFrame(island, for: island.model.state.kind) }
    }

    private func refreshClipboard(_ island: ScreenIsland) {
        let items = AppSettings.clipboardEnabled ? ClipboardMonitor.shared.items : []
        guard items != island.model.clipboard else { return }
        let resized = items.isEmpty != island.model.clipboard.isEmpty
        island.model.clipboard = items
        if resized { updateFrame(island, for: island.model.state.kind) }
    }

    private func refreshMeetings(_ island: ScreenIsland, now: Date, updateLayout: Bool = true) {
        let before = island.model.content.showsMeetings
        let meeting = AppSettings.calendarEnabled
            ? (registry.module(id: "calendar") as? CalendarModule)?.nextMeeting(at: now)
            : nil
        let devices = AppSettings.meetingDevicesEnabled
            ? MediaDeviceMonitor.shared.snapshot
            : MediaDeviceSnapshot()
        let dnd = AutoDNDBridge.shared.isDNDActive

        if island.model.meeting != meeting { island.model.meeting = meeting }
        if island.model.mediaDevices != devices { island.model.mediaDevices = devices }
        if island.model.isDNDActive != dnd { island.model.isDNDActive = dnd }
        if updateLayout, before != island.model.content.showsMeetings {
            updateFrame(island, for: island.model.state.kind)
        }
    }

    private func refreshCalendarNow() {
        guard let calendar = registry.module(id: "calendar") as? CalendarModule else { return }
        Task { [weak self] in
            try? await calendar.refresh()
            self?.tick()
        }
    }

    private func pollUtilities(at now: Date) {
        guard now.timeIntervalSince(lastUtilityPoll) >= 5 else { return }
        lastUtilityPoll = now
        if let downloads = registry.module(id: "downloads") as? DownloadsModule, downloads.isEnabled {
            Task { try? await downloads.refresh() }
        }
        if let audio = registry.module(id: "audioAccessory") as? AudioAccessoryModule, audio.isEnabled {
            Task { try? await audio.refresh() }
        }
    }

    private func refreshUtilities(_ island: ScreenIsland, now: Date, forceStats: Bool = false, updateLayout: Bool = true) {
        let beforeTimer = island.model.timer != nil
        let beforeTranscribe = island.model.content.showsTranscribe
        let beforeSystem = island.model.systemStats != nil

        let timerSnap = (registry.module(id: "timer") as? TimerModule)?.snapshot(at: now)
        if island.model.timer != timerSnap { island.model.timer = timerSnap }

        let stayAwake = StayAwakeController.shared.isActive
        if island.model.stayAwakeActive != stayAwake { island.model.stayAwakeActive = stayAwake }

        let transcriber = SpeechTranscriber.shared
        if island.model.transcribeActive != transcriber.isRecording {
            island.model.transcribeActive = transcriber.isRecording
        }
        if island.model.transcript != transcriber.transcript {
            island.model.transcript = transcriber.transcript
        }

        if AppSettings.systemStatsEnabled {
            if forceStats || island.model.systemStats == nil || now.timeIntervalSince(lastStatsPoll) >= 2 {
                lastStatsPoll = now
                island.model.systemStats = SystemStatsReader.shared.read(at: now)
            }
        } else if island.model.systemStats != nil {
            island.model.systemStats = nil
        }

        let afterTimer = island.model.timer != nil
        let afterTranscribe = island.model.content.showsTranscribe
        let afterSystem = island.model.systemStats != nil
        if updateLayout, (beforeTimer != afterTimer || beforeTranscribe != afterTranscribe || beforeSystem != afterSystem) {
            updateFrame(island, for: island.model.state.kind)
        }
    }

    private func handlePeekAction(_ url: URL) {
        NSWorkspace.shared.open(url)
        queue.dismissCurrent(at: Date())
        machine.setPeek(queue.current)
        announceIfNew()
        applyState(restoreFocus: false)
    }

    private func becameExpanded() {
        // A drag-opened panel must not take focus from the app the drag comes from.
        guard machine.origin != .hover, machine.origin != .drag, let island = activeIsland else { return }
        if let front = NSWorkspace.shared.frontmostApplication,
           front.processIdentifier != ProcessInfo.processInfo.processIdentifier {
            previousApp = front
        }
        NSApp.activate(ignoringOtherApps: true)
        island.panel.makeKeyAndOrderFront(nil)
        island.panel.makeFirstResponder(island.hostingView)
        island.model.focusToken += 1
        // Give SwiftUI a moment to lay out, then tell VoiceOver where focus is.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { [weak self, weak island] in
            MainActor.assumeIsolated {
                guard let self, let island, self.machine.isExpanded else { return }
                island.model.focusToken += 1
                NSAccessibility.post(element: island.panel as Any, notification: .focusedUIElementChanged)
            }
        }
    }

    private func leftExpanded(restoreFocus: Bool) {
        let wasKey = islands.contains { $0.panel.isKeyWindow }
        if restoreFocus || wasKey {
            if let app = previousApp {
                app.activate(options: [])
            } else {
                NSApp.deactivate()
            }
        }
        previousApp = nil
    }

    private func announceIfNew() {
        guard let event = queue.current, event.id != lastAnnouncedPeekID else {
            if queue.current == nil { lastAnnouncedPeekID = nil }
            return
        }
        // One announcement, however many displays show the peek.
        lastAnnouncedPeekID = event.id
        FeedbackEngine.shared.trigger(event.priority == .critical ? .criticalAlert : .peekAlert)
        var userInfo: [NSAccessibility.NotificationUserInfoKey: Any] = [.announcement: event.announcement]
        let priority: NSAccessibilityPriorityLevel = event.priority == .critical ? .high : .medium
        userInfo[.priority] = priority.rawValue
        NSAccessibility.post(element: NSApp as Any, notification: .announcementRequested, userInfo: userInfo)
    }

    // MARK: - Screens

    private static func displayID(of screen: NSScreen) -> CGDirectDisplayID? {
        (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber).map { CGDirectDisplayID($0.uint32Value) }
    }

    private static func metrics(of screen: NSScreen) -> ScreenMetrics {
        ScreenMetrics(
            frame: screen.frame,
            visibleFrame: screen.visibleFrame,
            safeAreaTop: screen.safeAreaInsets.top,
            auxLeftWidth: screen.auxiliaryTopLeftArea?.width ?? 0,
            auxRightWidth: screen.auxiliaryTopRightArea?.width ?? 0)
    }

    /// Every display, or (setting off) the notch display, else the main one.
    private func chosenScreens() -> [NSScreen] {
        if allDisplays { return NSScreen.screens }
        let one = NSScreen.screens.first { $0.safeAreaInsets.top > 0 } ?? NSScreen.main ?? NSScreen.screens.first
        return one.map { [$0] } ?? []
    }

    private func pointerDisplayID() -> CGDirectDisplayID? {
        let point = NSEvent.mouseLocation
        let ids = Set(islands.map(\.displayID))
        return NSScreen.screens.first { NSMouseInRect(point, $0.frame, false) }
            .flatMap(Self.displayID(of:))
            .flatMap { ids.contains($0) ? $0 : nil }
    }

    /// Adds, keeps or removes islands to match the displays; keeps state on displays that stay.
    private func rebuildIslands() {
        var kept: [ScreenIsland] = []
        for screen in chosenScreens() {
            guard let id = Self.displayID(of: screen) else { continue }
            let metrics = Self.metrics(of: screen)
            if let existing = islands.first(where: { $0.displayID == id }) {
                existing.metrics = metrics
                kept.append(existing)
            } else {
                kept.append(makeIsland(id: id, metrics: metrics))
            }
        }
        for old in islands where !kept.contains(where: { $0 === old }) { old.close() }
        islands = kept
        if let activeID, !islands.contains(where: { $0.displayID == activeID }) { self.activeID = nil }
        for island in islands {
            island.model.layout = layout
            applyMetrics(island)
            island.shrinkTask?.cancel()
            island.panel.setFrame(
                NotchGeometry.paddedWindowFrame(
                    for: island.model.state.kind, metrics: island.metrics,
                    smallTiles: island.model.content.smallTiles.count,
                    trayRow: TrayController.shared.isRowShown,
                    showPrayer: island.model.content.showsPrayerTile,
                    showAI: island.model.content.showsAITile,
                    compactAI: island.model.content.isCompactAI,
                    gridColumns: island.model.content.gridPlan.totalColumns,
                    customizing: island.model.isCustomizingWidgets),
                display: true)
            island.panel.orderFrontRegardless()
        }
        applyState(restoreFocus: false)
    }

    private func makeIsland(id: CGDirectDisplayID, metrics: ScreenMetrics) -> ScreenIsland {
        let island = ScreenIsland(displayID: id, metrics: metrics)
        island.model.onEscape = { [weak self] in self?.handleEscape() }
        island.model.onTapCollapsed = { [weak self] in self?.open(origin: .click, on: id) }
        island.model.onPeekAction = { [weak self] url in self?.handlePeekAction(url) }
        island.panel.onCancel = { [weak self] in self?.handleEscape() }
        island.hostingView.onMouseEntered = { [weak self] in self?.pointerEntered(id) }
        island.hostingView.onMouseExited = { [weak self] in self?.pointerExited(id) }
        island.hostingView.onPointer = { [weak island] pointer in
            guard let island, island.model.pointer != pointer else { return }
            island.model.pointer = pointer
        }
        island.hostingView.onSwipeSkew = { [weak island] skew in
            guard let island else { return }
            let resolved = island.model.state.kind == .collapsed ? skew : 0
            if island.model.swipeSkew != resolved { island.model.swipeSkew = resolved }
        }
        island.hostingView.onSwipeCollapsed = { [weak self] direction in
            self?.handleCollapsedSwipe(direction: direction)
        }
        // A file drag near the notch needs room below the body for the neck.
        island.model.$fileDrag
            .map { $0 != nil }
            .removeDuplicates()
            .sink { [weak self, weak island] active in
                MainActor.assumeIsolated {
                    guard let self, let island else { return }
                    self.updateFrame(island, for: island.model.state.kind, neck: active)
                }
            }
            .store(in: &island.cancellables)
        island.model.onCustomizingChanged = { [weak self, weak island] customizing in
            guard let self, let island, island.model.state.kind == .expanded else { return }
            if customizing {
                island.panel.makeKeyAndOrderFront(nil)
            }
            self.updateFrame(island, for: .expanded)
        }
        island.model.onWidgetPreferencesChanged = { [weak self, weak island] _ in
            guard let self, let island, island.model.state.kind == .expanded else { return }
            self.updateFrame(island, for: .expanded)
        }
        return island
    }

    private func handleUserDefaultsChanged() {
        let nextCalendar = AppSettings.calendarEnabled
        if nextCalendar != lastCalendarEnabled {
            lastCalendarEnabled = nextCalendar
            if let calendar = registry.module(id: "calendar") as? CalendarModule {
                calendar.isEnabled = nextCalendar
            }
        }
        let nextDownloads = AppSettings.downloadsEnabled
        if nextDownloads != lastDownloadsEnabled {
            lastDownloadsEnabled = nextDownloads
            if let downloads = registry.module(id: "downloads") as? DownloadsModule {
                downloads.isEnabled = nextDownloads
            }
        }
        let nextAudio = AppSettings.audioAccessoryEnabled
        if nextAudio != lastAudioAccessoryEnabled {
            lastAudioAccessoryEnabled = nextAudio
            if let audio = registry.module(id: "audioAccessory") as? AudioAccessoryModule {
                audio.isEnabled = nextAudio
            }
        }

        syncPrayerAndWidgetSettings()

        let nextAllDisplays = AppSettings.allDisplays
        if allDisplays != nextAllDisplays {
            allDisplays = nextAllDisplays
            rebuildIslands()
        }
    }

    private func attachAgentWatcherIfNeeded() {
        guard agentWatcherSource == nil,
              let agent = registry.module(id: "agent") as? AgentStatusModule else { return }
        let dirPath = agent.directoryPath
        var isDir: ObjCBool = false
        guard FileManager.default.fileExists(atPath: dirPath, isDirectory: &isDir), isDir.boolValue else {
            return
        }
        let fd = Darwin.open(dirPath, O_EVTONLY)
        guard fd >= 0 else { return }
        let source = DispatchSource.makeFileSystemObjectSource(
            fileDescriptor: fd,
            eventMask: [.write, .delete, .rename],
            queue: DispatchQueue.main
        )
        source.setEventHandler { [weak self] in
            MainActor.assumeIsolated {
                self?.refreshAgentsFromDisk(updateUI: true)
            }
        }
        source.setCancelHandler {
            Darwin.close(fd)
        }
        source.resume()
        agentWatcherSource = source
    }

    private func refreshAgentsFromDisk(updateUI: Bool = false) {
        guard let agent = registry.module(id: "agent") as? AgentStatusModule else { return }
        agentRefreshTask?.cancel()
        agentRefreshTask = Task { [weak self] in
            try? await agent.refresh()
            guard !Task.isCancelled, updateUI, let self else { return }
            let now = Date()
            let newLayout = self.arbiter.layout(for: self.registry.activities(at: now), at: now)
            if newLayout != self.layout { self.layout = newLayout }
            for island in self.islands {
                if island.model.layout != self.layout { island.model.layout = self.layout }
                if island.displayID == self.activeID, self.machine.isExpanded {
                    self.refreshAgents(island, now: now)
                }
            }
        }
    }

    private func syncPrayerAndWidgetSettings() {
        let defaults = UserDefaults.standard
        let widgetData = defaults.data(forKey: AppSettings.widgetPreferencesKey)
        if widgetData != lastWidgetPrefsData {
            lastWidgetPrefsData = widgetData
            let prefs = AppSettings.widgetPreferences
            for island in islands {
                if island.model.widgetPreferences != prefs {
                    island.model.widgetPreferences = prefs
                }
            }
        }

        let locationData = defaults.data(forKey: AppSettings.prayerLocationKey)
        let settingsData = defaults.data(forKey: AppSettings.prayerSettingsKey)
        let preAdhanMinutes = AppSettings.prayerPreAdhanMinutes
        guard locationData != lastPrayerLocationData
            || settingsData != lastPrayerSettingsData
            || preAdhanMinutes != lastPrayerPreAdhanMinutes else {
            return
        }
        lastPrayerLocationData = locationData
        lastPrayerSettingsData = settingsData
        lastPrayerPreAdhanMinutes = preAdhanMinutes

        guard let prayer = registry.module(id: "prayer") as? PrayerModule else { return }
        let nextLocation = AppSettings.prayerLocation
        let nextSettings = AppSettings.prayerSettings
        let nextLead = AppSettings.prayerPreAdhanLead
        guard prayer.location != nextLocation || prayer.settings != nextSettings || prayer.preAdhanLead != nextLead else {
            return
        }
        prayer.location = nextLocation
        prayer.settings = nextSettings
        prayer.preAdhanLead = nextLead
        let now = Date()
        snapshot = prayer.snapshot(at: now)
        let newLayout = arbiter.layout(for: registry.activities(at: now), at: now)
        if newLayout != layout { layout = newLayout }
        for island in islands {
            island.model.layout = layout
            if island.displayID == activeID, machine.isExpanded {
                island.model.snapshot = snapshot
            }
        }
    }

    private func applyMetrics(_ island: ScreenIsland, for kind: NotchState.Kind? = nil) {
        let m = island.metrics
        let targetKind = kind ?? island.model.state.kind
        island.model.topInset = m.hasNotch ? m.safeAreaTop : 0
        island.model.centerGap = m.hasNotch ? NotchGeometry.notchWidth(m) : 16
        island.model.stripHeight = NotchGeometry.stripHeight(m)
        island.model.maxExpandedBodyWidth = m.visibleFrame.width > 0
            ? max(460, m.visibleFrame.width - 2 * NotchGeometry.jellyMarginX - 16) - 2 * BentoLayout.padding
            : nil
        if targetKind == .expanded {
            let content = island.model.content
            island.model.shapeSize = NotchGeometry.size(
                for: targetKind, metrics: m, smallTiles: content.smallTiles.count,
                trayRow: TrayController.shared.isRowShown,
                showPrayer: content.showsPrayerTile,
                showAI: content.showsAITile,
                compactAI: content.isCompactAI,
                gridColumns: content.gridPlan.totalColumns,
                customizing: island.model.isCustomizingWidgets)
        } else {
            island.model.shapeSize = NotchGeometry.size(for: targetKind, metrics: m)
        }
        island.hostingView.bodySize = island.model.shapeSize
        island.hostingView.allowsCollapsedSwipe = (targetKind == .collapsed)
    }

    /// A battery appearing or going away changes the open panel's width.
    private func refreshBattery(_ island: ScreenIsland) {
        let battery = BatteryReader.read()
        guard battery != island.model.battery else { return }
        let resized = (battery == nil) != (island.model.battery == nil)
        island.model.battery = battery
        if resized { updateFrame(island, for: island.model.state.kind) }
    }

    /// Grow the window first, then let the shape morph; on shrink wait for the morph to finish.
    private func updateFrame(_ island: ScreenIsland, for kind: NotchState.Kind, neck: Bool? = nil) {
        applyMetrics(island, for: kind)
        let content = island.model.content
        let smallTiles = content.smallTiles.count
        let trayRow = TrayController.shared.isRowShown
        let target = NotchGeometry.paddedWindowFrame(
            for: kind, metrics: island.metrics, smallTiles: smallTiles, trayRow: trayRow,
            neck: neck ?? (island.model.fileDrag != nil),
            showPrayer: content.showsPrayerTile,
            showAI: content.showsAITile,
            compactAI: content.isCompactAI,
            gridColumns: content.gridPlan.totalColumns,
            customizing: island.model.isCustomizingWidgets)
        let current = island.panel.frame
        island.shrinkTask?.cancel()
        guard target != current else { return }
        let growingWidth = target.width > current.width
        let growingHeight = target.height > current.height
        let shrinkingWidth = target.width < current.width
        let shrinkingHeight = target.height < current.height
        if shrinkingWidth || shrinkingHeight {
            if growingWidth || growingHeight {
                // Grow any expanding axis immediately (e.g. HUD -> collapsed widens while shortening)
                // so the window never clips the wider or taller morphing shape into a rectangle.
                let bridgeW = max(current.width, target.width)
                let bridgeH = max(current.height, target.height)
                let bridge = CGRect(
                    x: target.midX - bridgeW / 2,
                    y: target.maxY - bridgeH,
                    width: bridgeW,
                    height: bridgeH
                )
                if bridge != current {
                    island.panel.setFrame(bridge, display: true)
                }
            }
            island.shrinkTask = Task { [weak island] in
                try? await Task.sleep(nanoseconds: 460_000_000)
                guard !Task.isCancelled, let island else { return }
                island.panel.setFrame(target, display: true)
            }
        } else {
            island.panel.setFrame(target, display: true)
        }
    }
}

// MARK: - File tray

extension NotchController {
    /// Wires the tray: ⌥⇧T, the Services item, drag monitoring and the shake tray.
    fileprivate func startTray() {
        let tray = TrayController.shared
        tray.onRowShownChanged = { [weak self] in self?.resizeForTray() }
        tray.onItemsChanged = { [weak self] swallowed in self?.publishTray(swallowed: swallowed) }
        tray.onRequestOpen = { [weak self] in self?.openTray() }
        publishTray(swallowed: false)
        NSApp.servicesProvider = TrayServicesProvider.shared

        trayHotkey = Hotkey(keyCode: Hotkey.trayKeyCode, modifiers: Hotkey.trayModifiers, id: 2) { [weak self] in
            MainActor.assumeIsolated { self?.openTray() }
        }
        if trayHotkey == nil { NSLog("Ufuq: could not register the Option+Shift+T hotkey") }

        let floating = FloatingTrayController(tray: tray)
        floatingTray = floating
        let monitor = TrayDragMonitor()
        monitor.onFileDrag = { [weak self] point in self?.trayDragMoved(to: point) }
        monitor.onShake = { [weak self] point in self?.floatingTray?.show(at: point) }
        monitor.onDragEnded = { [weak self] in self?.trayDragEnded() }
        monitor.start()
        trayDrag = monitor
    }

    /// ⌥⇧T and the Services item: open the panel with focus on the tray row.
    fileprivate func openTray() {
        let tray = TrayController.shared
        tray.revealed = true
        tray.wantsFocus = true
        if machine.isExpanded {
            activeIsland?.model.focusToken += 1
        } else {
            activeID = pointerDisplayID() ?? islands.first?.displayID
            machine.open(origin: .hotkey)
            applyState(restoreFocus: true)
        }
    }

    /// The row appeared or went away: the open panel changes height.
    fileprivate func resizeForTray() {
        for island in islands where island.model.state.kind == .expanded {
            updateFrame(island, for: .expanded)
        }
    }

    /// Mirrors the tray into every island's model; a drop also bumps the swallow token.
    fileprivate func publishTray(swallowed: Bool) {
        let items = TrayController.shared.items
        if swallowed {
            FeedbackEngine.shared.trigger(.fileDrop)
        }
        for island in islands {
            island.model.tray = items
            if swallowed { island.model.swallowToken += 1 }
        }
    }

    /// A file drag moved. The island under the pointer gets `fileDrag`; the drop zone opens the panel.
    /// Coordinates: `NSEvent.mouseLocation` and `NSScreen.frame` share the screen space (origin
    /// bottom-left); x is made relative to the collapsed body's centre.
    fileprivate func trayDragMoved(to point: NSPoint) {
        let tray = TrayController.shared
        var current: FileDragState?
        var currentID: CGDirectDisplayID?
        for island in islands {
            guard let screen = NSScreen.screens.first(where: { Self.displayID(of: $0) == island.displayID }),
                  NSMouseInRect(point, screen.frame, false) || point.y >= screen.frame.maxY
                    && point.x >= screen.frame.minX && point.x <= screen.frame.maxX else { continue }
            let midX = NotchGeometry.windowFrame(for: .collapsed, metrics: island.metrics).midX
            current = FileDragState.make(pointer: point, screenFrame: screen.frame, bodyMidX: midX)
            currentID = island.displayID
            break
        }
        for island in islands {
            let value = island.displayID == currentID ? current : nil
            if island.model.fileDrag != value { island.model.fileDrag = value }
        }

        if let current, current.overDropZone, let currentID {
            tray.dragActive = true
            if !machine.isExpanded {
                activeID = currentID
                machine.dragEntered()
                applyState(restoreFocus: false)
            }
        } else if machine.isExpanded, machine.origin == .drag {
            let inside = activeIsland?.panel.frame.insetBy(dx: -12, dy: -12).contains(point) ?? false
            if !inside {
                tray.dragActive = false
                machine.dragLeft(hasItems: !tray.items.isEmpty)
                applyState(restoreFocus: false)
            }
        }
    }

    /// The drag ended (dropped or not). A short delay lets an accepted drop finish loading first.
    fileprivate func trayDragEnded() {
        for island in islands where island.model.fileDrag != nil { island.model.fileDrag = nil }
        floatingTray?.dragEnded()
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) { [weak self] in
            MainActor.assumeIsolated {
                guard let self else { return }
                let tray = TrayController.shared
                tray.dragActive = false
                tray.dropTargeted = false
                self.machine.dragLeft(hasItems: !tray.items.isEmpty)
                self.applyState(restoreFocus: false)
            }
        }
    }
}
