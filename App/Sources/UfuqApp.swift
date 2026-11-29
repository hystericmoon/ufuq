import SwiftUI
import UfuqCore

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
        let nowPlayingModule = NowPlayingModule(sources: [AdapterNowPlayingSource(), SpotifyNowPlayingSource()])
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
            return SyncSnapshotContent(
                readings: aiModule.syncReadings(at: now),
                agents: agentModule.syncAgents(at: now)
            )
        }
        let controller = NotchController(registry: registry)
        SyncService.shared.onBeamReceived = { [weak controller] payload in
            Self.handleIncomingBeam(payload, controller: controller)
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
    private static func handleIncomingBeam(_ payload: SyncBeamPayload, controller: NotchController?) {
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
                    title: "Beamed from Phone",
                    message: destURL.lastPathComponent,
                    priority: .normal
                ))
            } catch {
                NSLog("Ufuq beam: failed writing received file: \(error)")
            }
        case .clipboard, .link, .note:
            let content = payload.text ?? payload.title
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(content, forType: .string)
            FeedbackEngine.shared.trigger(.peekAlert)
            let preview = String(content.trimmingCharacters(in: .whitespacesAndNewlines).prefix(80))
            controller?.showLocalPeek(PeekEvent(
                id: "beam-in-\(payload.id)",
                moduleID: "beam",
                title: "Beamed from Phone",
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
