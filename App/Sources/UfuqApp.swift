import CryptoKit
import ImageIO
import SwiftUI
import UfuqCore
import UniformTypeIdentifiers

@main
struct UfuqApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @StateObject private var updater = UpdaterController.shared
    @StateObject private var stayAwake = StayAwakeController.shared
    @StateObject private var transcriber = SpeechTranscriber.shared
    @StateObject private var floatingPlayer = FloatingNowPlayingController.shared
    @Environment(\.openWindow) private var openWindow

    var body: some Scene {
        MenuBarExtra("Ufuq", systemImage: "moon.stars") {
            Button("Open panel  ⌥Space") {
                appDelegate.controller?.toggleExpanded()
            }
            Button("Capture Text (OCR)…") {
                TrayController.shared.captureScreenOCR()
            }
            Button(TimerControl.module?.snapshot() == nil ? "Start 25m Focus Timer" : "Stop Timer") {
                if TimerControl.module?.snapshot() == nil {
                    TimerControl.startFocus()
                } else {
                    TimerControl.stop()
                }
            }
            Button(stayAwake.isActive ? "Allow Mac to Sleep" : "Stay Awake") {
                stayAwake.toggle()
            }
            Button(transcriber.isRecording ? "Stop Voice Transcribe" : "Voice Transcribe…") {
                transcriber.toggleRecording()
            }
            Button(floatingPlayer.isShown ? "Hide Floating Now Playing" : "Floating Now Playing") {
                NowPlayingControl.toggleFloating(NowPlayingControl.module?.nowPlaying)
            }
            Divider()
            LaunchAtLoginToggle()
            PairPhoneButton()
            Button("Setup Guide…") {
                NSApp.activate(ignoringOtherApps: true)
                openWindow(id: "onboarding")
            }
            OpenSettingsButton()
            CheckForUpdatesButton(updater: updater)
            Divider()
            Button("Quit") { NSApp.terminate(nil) }
        }
        Window("Pair phone", id: "pair-phone") { PairingView() }
            .windowResizability(.contentSize)
        Window("Welcome to Ufuq", id: "onboarding") { OnboardingView() }
            .windowResizability(.contentSize)
        Settings { SettingsView() }
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, ObservableObject {
    private(set) var controller: NotchController?

    func applicationDidFinishLaunching(_ notification: Notification) {
        // The unit tests are hosted by the app; do not open a panel there.
        if ProcessInfo.processInfo.environment["XCTestConfigurationFilePath"] != nil { return }
        AppSettings.registerDefaults()

        let registry = ModuleRegistry()
        try? registry.register(PrayerModule(
            location: AppSettings.prayerLocation,
            settings: AppSettings.prayerSettings,
            preAdhanLead: AppSettings.prayerPreAdhanLead))
        let aiModule = AIUsageModule(
            claudeDirs: ClaudeAccounts.configDirs(),
            codexSessionsDir: CodexParser.defaultSessionsDir(),
            antigravityDir: AntigravityParser.defaultConfigDir(),
            claudeLimitSource: ClaudeKeychainLimitSource(),
            claudeEstimate: UsageEstimate(sessionBudgetTokens: 45_000_000, weeklyBudgetTokens: 300_000_000))
        try? registry.register(aiModule)
        AIUsageControl.refresh = {
            Task { try? await aiModule.refresh() }
        }
        let agentModule = AgentStatusModule(
            directory: AgentStateStore.resolveDirectory(environment: ProcessInfo.processInfo.environment))
        try? registry.register(agentModule)
        let autoStore = AutoRepoStore(sessions: { agentModule.sessions(at: Date()) })
        GitHubSupport.autoStore = autoStore
        try? registry.register(GitHubActionsModule(
            tokenSource: GitHubSupport.tokenSource(),
            makeClient: GitHubSupport.makeClient,
            autoRepos: { autoStore.repos() },
            manualRepos: { GitHubSupport.manualRepos }))
        let nowPlayingModule = NowPlayingModule(
            sources: [AdapterNowPlayingSource(), SpotifyNowPlayingSource()],
            selfTestCooldown: NowPlayingModule.defaultSelfTestCooldown
        )
        try? registry.register(nowPlayingModule)
        NowPlayingControl.module = nowPlayingModule
        NowPlayingControl.send = { command in
            Task { await nowPlayingModule.send(command); try? await nowPlayingModule.refresh() }
        }
        NowPlayingControl.toggleFloating = { track in
            Task { @MainActor in
                FloatingNowPlayingController.shared.toggle(track: track ?? nowPlayingModule.nowPlaying)
            }
        }
        let calendarModule = CalendarModule(
            source: EventKitCalendarSource.shared,
            isEnabled: AppSettings.calendarEnabled
        )
        try? registry.register(calendarModule)
        CalendarControl.refresh = {
            Task { try? await calendarModule.refresh() }
        }
        let timerModule = TimerModule()
        try? registry.register(timerModule)
        TimerControl.module = timerModule
        try? registry.register(DownloadsModule(
            scanner: { DownloadsMonitor.scanIfReady() },
            isEnabled: AppSettings.downloadsEnabled
        ))
        try? registry.register(AudioAccessoryModule(
            provider: { BluetoothAudioMonitor.connectedDevices() },
            isEnabled: AppSettings.audioAccessoryEnabled
        ))
        SyncService.shared.contentProvider = {
            let now = Date()
            if aiModule.lines(at: now).isEmpty {
                try? await aiModule.refresh()
            }
            let mac = await Self.buildMacStatus(nowPlayingModule: nowPlayingModule)
            return SyncSnapshotContent(
                readings: aiModule.syncReadings(at: now),
                agents: agentModule.syncAgents(at: now),
                mac: mac
            )
        }
        SyncService.shared.onCommand = { command in
            await Self.handleRemoteCommand(command, nowPlayingModule: nowPlayingModule)
        }
        Task.detached(priority: .utility) {
            await MacShortcutsCache.shared.refreshIfNeeded(force: true)
        }
        let controller = NotchController(registry: registry)
        SyncService.shared.onBeamReceived = { [weak controller] payload in
            SyncPeerManager.shared.markInboundBeamSeen(id: payload.id)
            Self.handleIncomingBeam(payload, sourceLabel: "Linked Device", controller: controller)
        }
        SyncPeerManager.shared.onPeerBeamReceived = { [weak controller] payload, peerName in
            Self.handleIncomingBeam(payload, sourceLabel: peerName, controller: controller)
        }
        SyncPeerManager.shared.onPeerPeek = { [weak controller] event in
            controller?.showLocalPeek(event)
        }
        controller.start()
        self.controller = controller
        SyncService.shared.apply()
        if !AppSettings.hasCompletedOnboarding {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) {
                NSApp.activate(ignoringOtherApps: true)
                for window in NSApp.windows where window.title == "Welcome to Ufuq" {
                    window.makeKeyAndOrderFront(nil)
                }
            }
        }
    }

    @MainActor
    private static func buildMacStatus(nowPlayingModule: NowPlayingModule) async -> SyncMacStatus {
        let now = Date()
        let audio = SystemAudioControl.readVolumeAndMute()
        let dndActive = AutoDNDBridge.shared.isDNDActive
        let hasShortcut = AutoDNDBridge.hasShortcutConfigured
        let track = nowPlayingModule.nowPlaying
        let artworkData = track?.artwork
        let thumbBase64: String?
        if let artworkData {
            thumbBase64 = await ArtworkThumbnailCache.shared.base64(for: artworkData, maxSide: 160)
        } else {
            thumbBase64 = nil
        }
        let syncedTrack: SyncNowPlaying? = track.map { t in
            SyncNowPlaying(
                title: t.title,
                artist: t.artist,
                album: t.album,
                durationSeconds: t.duration,
                elapsedSeconds: t.elapsed,
                timestamp: t.timestamp,
                isPlaying: t.isPlaying,
                playbackRate: t.playbackRate,
                appName: t.appName,
                artworkBase64: thumbBase64,
                artworkUrl: t.artworkURL
            )
        }
        let timerStatus: SyncTimerStatus? = TimerControl.module?.snapshot(at: now).map { snap in
            SyncTimerStatus(
                mode: snap.mode.rawValue,
                status: snap.status.rawValue,
                totalSeconds: snap.totalDuration,
                remainingSeconds: snap.remaining,
                targetDate: snap.targetDate,
                cycleCount: snap.cycleCount
            )
        }
        let shortcuts = await MacShortcutsCache.shared.cachedShortcuts()
        return SyncMacStatus(
            volume: audio?.volume,
            isMuted: audio?.isMuted,
            isDndActive: dndActive,
            hasDndShortcut: hasShortcut,
            nowPlaying: syncedTrack,
            timer: timerStatus,
            shortcuts: shortcuts
        )
    }

    private static func handleRemoteCommand(
        _ command: SyncCommand,
        nowPlayingModule: NowPlayingModule
    ) async -> SyncCommandResult {
        var ok = true
        var message: String? = nil

        switch command.kind {
        case .setVolume:
            let level = command.value ?? 0.5
            ok = SystemAudioControl.setVolume(level)
            if !ok { message = "Could not set Mac volume" }
        case .toggleMute:
            if let muted = SystemAudioControl.toggleMute() {
                message = muted ? "Mac muted" : "Mac unmuted"
            } else {
                ok = false
                message = "Could not toggle Mac mute"
            }
        case .toggleDnd:
            let res = await MainActor.run {
                AutoDNDBridge.shared.setManualDND(!AutoDNDBridge.shared.isDNDActive)
            }
            ok = res.ok
            message = res.message
        case .mediaPlayPause:
            await nowPlayingModule.send(.playPause)
            try? await Task.sleep(nanoseconds: 140_000_000)
            try? await nowPlayingModule.refresh()
        case .mediaNext:
            await nowPlayingModule.send(.next)
            try? await Task.sleep(nanoseconds: 180_000_000)
            try? await nowPlayingModule.refresh()
        case .mediaPrevious:
            await nowPlayingModule.send(.previous)
            try? await Task.sleep(nanoseconds: 180_000_000)
            try? await nowPlayingModule.refresh()
        case .mediaSeek:
            let pos = max(0, command.value ?? 0)
            await nowPlayingModule.send(.seek(to: pos))
            try? await Task.sleep(nanoseconds: 120_000_000)
            try? await nowPlayingModule.refresh()
        case .timerToggle:
            if let timer = TimerControl.module {
                let now = Date()
                if let snap = timer.snapshot(at: now), snap.status == .running || snap.status == .paused {
                    timer.togglePause(at: now)
                    message = snap.status == .running ? "Focus paused on Mac" : "Focus resumed on Mac"
                } else {
                    timer.startPomodoroFocus(at: now)
                    message = "Focus started on Mac"
                }
            } else {
                ok = false
                message = "Mac timer unavailable"
            }
        case .timerReset:
            TimerControl.module?.stop()
            message = "Focus timer reset"
        case .lockScreen:
            ok = Self.lockMacScreen()
            message = ok ? "Mac screen locked" : "Could not lock Mac screen"
        case .sleepDisplay:
            ok = await Task.detached(priority: .userInitiated) {
                Self.runProcess("/usr/bin/pmset", args: ["displaysleepnow"])
            }.value
            message = ok ? "Mac display sleeping" : "Could not sleep Mac display"
        case .runShortcut:
            let name = (command.text ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            if name.isEmpty {
                ok = false
                message = "No shortcut name provided"
            } else {
                ok = await Task.detached(priority: .userInitiated) {
                    Self.runProcess("/usr/bin/shortcuts", args: ["run", name])
                }.value
                message = ok ? "Ran \"\(name)\"" : "Shortcut \"\(name)\" failed"
            }
        }

        let status = await buildMacStatus(nowPlayingModule: nowPlayingModule)
        return SyncCommandResult(ok: ok, message: message, mac: status)
    }

    private static func lockMacScreen() -> Bool {
        if let handle = dlopen("/System/Library/PrivateFrameworks/login.framework/Versions/A/login", RTLD_LAZY),
           let sym = dlsym(handle, "SACLockScreenImmediate") {
            typealias LockFn = @convention(c) () -> Void
            let lock = unsafeBitCast(sym, to: LockFn.self)
            lock()
            return true
        }
        return runProcess("/System/Library/CoreServices/Menu Extras/User.menu/Contents/Resources/CGSession", args: ["-suspend"])
    }

    nonisolated private static func runProcess(_ path: String, args: [String]) -> Bool {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        p.standardOutput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        do {
            try p.run()
            p.waitUntilExit()
            return p.terminationStatus == 0
        } catch {
            return false
        }
    }

    nonisolated static func thumbnailBase64(from data: Data, maxSide: CGFloat) -> String? {
        if let source = CGImageSourceCreateWithData(data as CFData, nil) {
            let options: [CFString: Any] = [
                kCGImageSourceCreateThumbnailFromImageAlways: true,
                kCGImageSourceCreateThumbnailWithTransform: true,
                kCGImageSourceThumbnailMaxPixelSize: Int(maxSide.rounded(.up))
            ]
            if let cgImage = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary) {
                let outData = NSMutableData()
                if let dest = CGImageDestinationCreateWithData(outData, UTType.jpeg.identifier as CFString, 1, nil) {
                    let props: [CFString: Any] = [kCGImageDestinationLossyCompressionQuality: 0.72]
                    CGImageDestinationAddImage(dest, cgImage, props as CFDictionary)
                    if CGImageDestinationFinalize(dest) {
                        return (outData as Data).base64EncodedString()
                    }
                }
            }
        }
        guard let image = NSImage(data: data),
              image.size.width > 0, image.size.height > 0 else { return nil }
        let scale = min(1, maxSide / max(image.size.width, image.size.height))
        let targetSize = NSSize(
            width: max(1, (image.size.width * scale).rounded()),
            height: max(1, (image.size.height * scale).rounded())
        )
        let rep = NSBitmapImageRep(
            bitmapDataPlanes: nil,
            pixelsWide: Int(targetSize.width),
            pixelsHigh: Int(targetSize.height),
            bitsPerSample: 8,
            samplesPerPixel: 4,
            hasAlpha: true,
            isPlanar: false,
            colorSpaceName: .deviceRGB,
            bytesPerRow: 0,
            bitsPerPixel: 0
        )
        guard let rep else { return nil }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        image.draw(in: NSRect(origin: .zero, size: targetSize), from: .zero, operation: .copy, fraction: 1)
        NSGraphicsContext.restoreGraphicsState()
        guard let jpeg = rep.representation(using: .jpeg, properties: [.compressionFactor: 0.72]) else {
            return nil
        }
        return jpeg.base64EncodedString()
    }

    @MainActor
    private static func handleIncomingBeam(
        _ payload: SyncBeamPayload,
        sourceLabel: String = "Linked Device",
        controller: NotchController?
    ) {
        switch payload.kind {
        case .file:
            guard let b64 = payload.fileBase64,
                  let data = Data(base64Encoded: b64) else { return }
            let appSupport = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
                ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support")
            let dir = appSupport.appendingPathComponent("Ufuq/Beamed", isDirectory: true)
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            let rawName = (payload.title as NSString).lastPathComponent
            let safeName = rawName.isEmpty || rawName == "." || rawName == ".." ? "beamed-file" : rawName
            let destURL = uniqueFileURL(in: dir, filename: safeName)
            do {
                try data.write(to: destURL, options: .atomic)
                TrayController.shared.add(urls: [destURL])
                FeedbackEngine.shared.trigger(.fileDrop)
                controller?.showLocalPeek(PeekEvent(
                    id: "beam-in-\(payload.id)",
                    moduleID: "beam",
                    title: "Beamed from \(sourceLabel)",
                    message: destURL.lastPathComponent,
                    priority: .normal
                ))
            } catch {
                NSLog("Ufuq beam: failed writing received file: \(error)")
            }
        case .clipboard, .link, .note:
            let content = payload.text ?? payload.title
            if payload.kind == .clipboard {
                ClipboardMonitor.shared.acceptRemoteClipboard(content, sourceLabel: sourceLabel)
            } else {
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(content, forType: .string)
            }
            FeedbackEngine.shared.trigger(.peekAlert)
            let preview = String(content.trimmingCharacters(in: .whitespacesAndNewlines).prefix(80))
            controller?.showLocalPeek(PeekEvent(
                id: "beam-in-\(payload.id)",
                moduleID: "beam",
                title: "Beamed from \(sourceLabel)",
                message: preview,
                priority: .normal
            ))
        }
    }

    private static func uniqueFileURL(in directory: URL, filename: String) -> URL {
        let fm = FileManager.default
        var candidate = directory.appendingPathComponent(filename)
        if !fm.fileExists(atPath: candidate.path) { return candidate }
        let base = (filename as NSString).deletingPathExtension
        let ext = (filename as NSString).pathExtension
        for n in 2...999 {
            let name = ext.isEmpty ? "\(base) \(n)" : "\(base) \(n).\(ext)"
            candidate = directory.appendingPathComponent(name)
            if !fm.fileExists(atPath: candidate.path) { return candidate }
        }
        return directory.appendingPathComponent("\(UUID().uuidString.prefix(8))-\(filename)")
    }
}

private actor ArtworkThumbnailCache {
    static let shared = ArtworkThumbnailCache()

    private let cache: NSCache<NSString, NSString> = {
        let c = NSCache<NSString, NSString>()
        c.countLimit = 8
        return c
    }()

    func base64(for data: Data, maxSide: CGFloat) async -> String? {
        let digest = SHA256.hash(data: data)
        let key = digest.map { String(format: "%02x", $0) }.joined() as NSString
        if let cached = cache.object(forKey: key) {
            return cached as String
        }
        let generated = await Task.detached(priority: .utility) {
            AppDelegate.thumbnailBase64(from: data, maxSide: maxSide)
        }.value
        if let generated {
            cache.setObject(generated as NSString, forKey: key)
        }
        return generated
    }
}

private actor MacShortcutsCache {
    static let shared = MacShortcutsCache()

    private var shortcuts: [String] = []
    private var lastFetched: Date = .distantPast
    private var isFetching = false

    func cachedShortcuts() -> [String] {
        if !isFetching && Date().timeIntervalSince(lastFetched) > 60 {
            Task.detached(priority: .utility) {
                await self.refreshIfNeeded(force: false)
            }
        }
        return shortcuts
    }

    func refreshIfNeeded(force: Bool) {
        guard !isFetching else { return }
        if !force && Date().timeIntervalSince(lastFetched) <= 60 { return }
        isFetching = true
        defer { isFetching = false }

        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/shortcuts")
        p.arguments = ["list"]
        let pipe = Pipe()
        p.standardOutput = pipe
        p.standardError = FileHandle.nullDevice
        do {
            try p.run()
            let outputData = pipe.fileHandleForReading.readDataToEndOfFile()
            p.waitUntilExit()
            if p.terminationStatus == 0 {
                let raw = String(data: outputData, encoding: .utf8) ?? ""
                let list = raw
                    .components(separatedBy: .newlines)
                    .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
                    .filter { !$0.isEmpty }
                shortcuts = Array(list.prefix(12))
            }
            lastFetched = Date()
        } catch {
            lastFetched = Date()
        }
    }
}
