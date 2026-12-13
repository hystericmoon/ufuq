import AppKit
import EventKit
import SwiftUI
import UfuqCore

struct LaunchAtLoginToggle: View {
    @State private var enabled = LaunchAtLogin.isEnabled

    var body: some View {
        Toggle("Launch at login", isOn: Binding(
            get: { enabled },
            set: { newValue in
                do {
                    try LaunchAtLogin.setEnabled(newValue)
                } catch {
                    NSLog("Ufuq: launch at login failed: \(error)")
                }
                enabled = LaunchAtLogin.isEnabled
            }))
    }
}

/// "Settings…" in the menu-bar menu. A menu-bar app is not frontmost, so the Settings window
/// opened behind other apps (or only after a delay); bring Ufuq forward first, then open it.
struct OpenSettingsButton: View {
    @Environment(\.openSettings) private var openSettings

    var body: some View {
        Button("Settings…") {
            NSApp.activate(ignoringOtherApps: true)
            openSettings()
        }
        .keyboardShortcut(",")
    }
}

/// Categories in the Droppy-style Sidebar Settings window.
enum SettingsPane: String, CaseIterable, Identifiable, Hashable {
    case general
    case appearance
    case widgets
    case prayer
    case ai
    case calendarMedia
    case utilities
    case updates

    var id: String { rawValue }

    var title: String {
        switch self {
        case .general: return "General"
        case .appearance: return "Appearance"
        case .widgets: return "Notch & Widgets"
        case .prayer: return "Prayer Times"
        case .ai: return "AI & Agents"
        case .calendarMedia: return "Calendar & Media"
        case .utilities: return "Utilities"
        case .updates: return "Updates & About"
        }
    }

    var subtitle: String {
        switch self {
        case .general: return "Notch behavior, displays, HUDs, and phone sync"
        case .appearance: return "Accent color, Black ↔ Glass surface, and notch shape"
        case .widgets: return "Show, hide, and reorder Bento tiles in the open notch"
        case .prayer: return "City, calculation method, madhab, and pre-adhan alerts"
        case .ai: return "Claude live limits, Claude Code hooks, and GitHub Actions"
        case .calendarMedia: return "Upcoming meetings, Auto DND, and Now Playing"
        case .utilities: return "System stats, Downloads, Bluetooth audio, and Setup Guide"
        case .updates: return "Automatic updates and app version"
        }
    }

    var symbolName: String {
        switch self {
        case .general: return "gearshape.fill"
        case .appearance: return "paintbrush.fill"
        case .widgets: return "square.grid.2x2.fill"
        case .prayer: return "moon.stars.fill"
        case .ai: return "sparkles"
        case .calendarMedia: return "calendar.badge.clock"
        case .utilities: return "wrench.and.screwdriver.fill"
        case .updates: return "arrow.down.circle.fill"
        }
    }

    var tint: Color {
        switch self {
        case .general: return .gray
        case .appearance: return .purple
        case .widgets: return .indigo
        case .prayer: return .green
        case .ai: return .orange
        case .calendarMedia: return .pink
        case .utilities: return .teal
        case .updates: return .blue
        }
    }
}

struct SettingsView: View {
    @AppStorage("settingsSelectedPane") private var selectedPaneRaw = SettingsPane.general.rawValue
    @AppStorage(AppSettings.accentKey) private var accentRaw = UfuqAccent.emerald.rawValue
    @AppStorage(AppSettings.hoverKey) private var hoverToOpen = false
    @AppStorage(AppSettings.syncKey) private var shareWithPhone = false
    @AppStorage(AppSettings.autoSyncClipboardKey) private var autoSyncClipboard = true
    @AppStorage(AppSettings.allDisplaysKey) private var allDisplays = true
    @AppStorage(AppSettings.hudKey) private var systemHUDs = true
    @AppStorage(AppSettings.replaceMacOSHUDKey) private var replaceMacOSHUD = false
    @AppStorage(AppSettings.clipboardKey) private var clipboardHistory = true
    @State private var accessibilityTrusted = SystemHUDMonitor.isAccessibilityTrusted

    @ObservedObject private var updater = UpdaterController.shared
    @ObservedObject private var sync = SyncService.shared
    @Environment(\.openWindow) private var openWindow

    private var selectedPane: SettingsPane {
        SettingsPane(rawValue: selectedPaneRaw) ?? .general
    }

    private var resolvedAccent: Color {
        Color(hex: (UfuqAccent(rawValue: accentRaw) ?? .emerald).hex)
    }

    var body: some View {
        HStack(spacing: 0) {
            sidebar
            Rectangle()
                .fill(Color.white.opacity(0.08))
                .frame(width: 1)
            detailPane
        }
        .background(Tokens.shellBg)
        .preferredColorScheme(.dark)
        .tint(resolvedAccent)
        .frame(minWidth: 740, idealWidth: 800, maxWidth: 920, minHeight: 540, idealHeight: 600, maxHeight: 780)
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            accessibilityTrusted = SystemHUDMonitor.isAccessibilityTrusted
        }
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 12) {
                Image(nsImage: NSApp.applicationIconImage ?? NSImage())
                    .resizable()
                    .frame(width: 34, height: 34)
                    .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 10, style: .continuous)
                            .stroke(Tokens.Border.hairline, lineWidth: 0.75)
                    )
                VStack(alignment: .leading, spacing: 3) {
                    Text("Ufuq")
                        .font(.system(size: 16, weight: .bold, design: .rounded))
                        .foregroundStyle(Tokens.textPrimary)
                    Text("v\(updater.versionText)")
                        .font(Tokens.Typography.monoBadge)
                        .foregroundStyle(Tokens.textMuted)
                        .monospacedDigit()
                        .padding(.horizontal, 6)
                        .padding(.vertical, 1.5)
                        .background(Capsule().fill(Color.white.opacity(0.07)))
                }
            }
            .padding(.horizontal, 16)
            .padding(.top, 18)
            .padding(.bottom, 16)

            ScrollView(showsIndicators: false) {
                VStack(spacing: 4) {
                    ForEach(SettingsPane.allCases) { pane in
                        sidebarRow(for: pane)
                    }
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 2)
            }

            Spacer(minLength: 0)

            OpticalDivider()
                .padding(.horizontal, 12)

            VStack(spacing: 8) {
                Button {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    NSApp.activate(ignoringOtherApps: true)
                    openWindow(id: "onboarding")
                } label: {
                    HStack(spacing: 9) {
                        Image(systemName: "sparkles")
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(Tokens.textSecondary)
                        Text("Setup Guide…")
                            .font(.system(size: 13, weight: .medium))
                            .foregroundStyle(Tokens.textSecondary)
                        Spacer()
                        KbdChip(text: "⌥Space")
                    }
                    .padding(.horizontal, 11)
                    .frame(height: 34)
                    .background(
                        RoundedRectangle(cornerRadius: 11, style: .continuous)
                            .fill(Color.white.opacity(0.04))
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 11, style: .continuous)
                            .stroke(Tokens.Border.hairline, lineWidth: 0.65)
                    )
                    .contentShape(RoundedRectangle(cornerRadius: 11, style: .continuous))
                }
                .buttonStyle(TactileButtonStyle(scale: 0.98))
                .accessibilityLabel("Open Setup Guide")
            }
            .padding(12)
        }
        .frame(width: 232)
        .background(Color(hex: 0x0E0E12))
    }

    private func sidebarRow(for pane: SettingsPane) -> some View {
        let isSelected = selectedPane == pane
        let shape = RoundedRectangle(cornerRadius: 12, style: .continuous)
        return Button {
            FeedbackEngine.shared.trigger(.widgetToggle)
            withAnimation(.easeOut(duration: 0.16)) {
                selectedPaneRaw = pane.rawValue
            }
        } label: {
            HStack(spacing: 10) {
                Capsule()
                    .fill(isSelected ? resolvedAccent : Color.clear)
                    .frame(width: 3, height: 16)

                Image(systemName: pane.symbolName)
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundStyle(isSelected ? Tokens.textPrimary : Tokens.textMuted)
                    .frame(width: 26, height: 26)
                    .background(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .fill(isSelected ? Color.white.opacity(0.11) : Color.white.opacity(0.04))
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .stroke(isSelected ? Color.white.opacity(0.18) : Color.white.opacity(0.06), lineWidth: 0.65)
                    )

                Text(pane.title)
                    .font(.system(size: 13.5, weight: isSelected ? .semibold : .medium, design: .rounded))
                    .foregroundStyle(isSelected ? Tokens.textPrimary : Tokens.textSecondary)
                    .lineLimit(1)
                Spacer(minLength: 0)
            }
            .padding(.leading, 6)
            .padding(.trailing, 10)
            .frame(minHeight: 38)
            .background(
                shape.fill(isSelected ? Color(hex: 0x17171D) : Color.clear)
            )
            .overlay(
                shape.stroke(
                    isSelected ? OpticalRim.tileStroke(hovered: true, isGlass: false, glassAmount: 1) : OpticalRim.tileStroke(hovered: false, isGlass: false, glassAmount: 0),
                    lineWidth: isSelected ? 0.85 : 0
                )
            )
            .contentShape(shape)
        }
        .buttonStyle(TactileButtonStyle(scale: 0.985))
        .accessibilityLabel(pane.title)
        .accessibilityAddTraits(isSelected ? .isSelected : [])
    }

    private var detailPane: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 14) {
                Image(systemName: selectedPane.symbolName)
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(Tokens.textPrimary)
                    .frame(width: 38, height: 38)
                    .background(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .fill(Color(hex: 0x16161C))
                    )
                    .overlay(
                        RoundedRectangle(cornerRadius: 12, style: .continuous)
                            .stroke(OpticalRim.tileStroke(hovered: true, isGlass: false, glassAmount: 1), lineWidth: 0.85)
                    )
                VStack(alignment: .leading, spacing: 3) {
                    Text(selectedPane.title)
                        .font(.system(size: 22, weight: .bold, design: .rounded))
                        .foregroundStyle(Tokens.textPrimary)
                    Text(selectedPane.subtitle)
                        .font(.system(size: 13))
                        .foregroundStyle(Tokens.textSecondary)
                }
                Spacer()
            }
            .padding(.horizontal, 28)
            .padding(.top, 22)
            .padding(.bottom, 16)

            OpticalDivider()

            ScrollView {
                VStack(alignment: .leading, spacing: 20) {
                    paneContent(selectedPane)
                }
                .padding(.horizontal, 28)
                .padding(.vertical, 22)
                .frame(maxWidth: .infinity, alignment: .leading)
                .id(selectedPane)
                .transition(.opacity.combined(with: .scale(scale: 0.99)))
            }
            .toggleStyle(OpticalToggleStyle(accent: resolvedAccent))
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(Tokens.shellBg)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    @ViewBuilder
    private func paneContent(_ pane: SettingsPane) -> some View {
        switch pane {
        case .general:
            OpticalSettingsCard("Notch Behavior") {
                Toggle("Open the panel when the pointer enters the notch", isOn: $hoverToOpen)
                OpticalDivider()
                Toggle("Show the island on every display", isOn: $allDisplays)
                OpticalDivider()
                HStack(spacing: 8) {
                    Text("The hotkey")
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textSecondary)
                    KbdChip(text: "⌥Space")
                    Text("always opens the panel.")
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textSecondary)
                }
            }
            OpticalSettingsCard("Features") {
                Toggle("System HUDs (volume, brightness, keyboard)", isOn: $systemHUDs)
                if systemHUDs {
                    OpticalDivider()
                    Toggle("Hide macOS indicator (replace system HUD)", isOn: $replaceMacOSHUD)
                        .onChange(of: replaceMacOSHUD) { _, enabled in
                            accessibilityTrusted = SystemHUDMonitor.isAccessibilityTrusted
                            if enabled && !accessibilityTrusted {
                                SystemHUDMonitor.requestAccessibilityPrompt()
                            }
                        }
                    if replaceMacOSHUD {
                        if accessibilityTrusted {
                            Text("Intercepts volume & brightness keys so only Ufuq's notch HUD appears.")
                                .font(Tokens.Typography.caption)
                                .foregroundStyle(Tokens.textSecondary)
                        } else {
                            HStack(spacing: 10) {
                                Circle()
                                    .fill(Tokens.stateWarning)
                                    .frame(width: 7, height: 7)
                                Text("Accessibility permission is required to hide the macOS indicator.")
                                    .font(Tokens.Typography.caption)
                                    .foregroundStyle(Tokens.stateWarning)
                                Spacer(minLength: 8)
                                Button("Grant…") {
                                    SystemHUDMonitor.requestAccessibilityPrompt()
                                    SystemHUDMonitor.openAccessibilitySettings()
                                }
                                .buttonStyle(OpticalPillButtonStyle(prominent: true))
                            }
                            .padding(12)
                            .background(
                                RoundedRectangle(cornerRadius: 12, style: .continuous)
                                    .fill(Tokens.stateWarning.opacity(0.10))
                            )
                            .overlay(
                                RoundedRectangle(cornerRadius: 12, style: .continuous)
                                    .stroke(Tokens.stateWarning.opacity(0.30), lineWidth: 0.75)
                            )
                        }
                    }
                }
                OpticalDivider()
                VStack(alignment: .leading, spacing: 6) {
                    Toggle("Clipboard history", isOn: $clipboardHistory)
                    Text("Keeps recent text copies in memory only; skips passwords.")
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textMuted)
                }
                OpticalDivider()
                LaunchAtLoginToggle()
            }
            FeedbackSection()
            OpticalSettingsCard("Phone & Device Sync") {
                Toggle("Share on local network", isOn: $shareWithPhone)
                    .onChange(of: shareWithPhone) { _, _ in SyncService.shared.apply() }
                if shareWithPhone {
                    OpticalDivider()
                    Toggle("Auto-sync clipboard with linked devices", isOn: $autoSyncClipboard)
                    OpticalDivider()
                    PhoneStatusRow(service: sync)
                }
                OpticalDivider()
                LinkedComputersSummaryRow()
                Text("Off by default. Choose Pair Phone & PCs in the menu bar to link your phone or another Mac/PC; data stays encrypted on your Wi-Fi.")
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(Tokens.textMuted)
            }

        case .appearance:
            AppearanceSection()

        case .widgets:
            WidgetsSection()

        case .prayer:
            PrayerSection()

        case .ai:
            ClaudeLiveLimitsSection()
            AgentStatusSection()
            GitHubActionsSection()

        case .calendarMedia:
            CalendarMeetingsSection()
            NowPlayingSection()

        case .utilities:
            UtilitiesSection()

        case .updates:
            UpdateSettingsSection(updater: updater)
            OpticalSettingsCard {
                HStack {
                    Text("Check GitHub Releases for the latest macOS build.")
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textSecondary)
                    Spacer()
                    CheckForUpdatesButton(updater: updater)
                        .buttonStyle(OpticalPillButtonStyle(prominent: true))
                }
            }
        }
    }
}

/// Opt-in live Claude 5h & Weekly % limits stored in a private 0600 file so background refreshes never prompt Keychain.
struct ClaudeLiveLimitsSection: View {
    @AppStorage(AppSettings.claudeLiveLimitsKey) private var enabled = false
    @AppStorage(AppSettings.claudeLiveLimitsStatusKey) private var statusNote: String = ""
    @State private var hasSavedToken = false
    @State private var isConnecting = false
    @State private var feedback: String?
    @State private var feedbackIsError = false

    private let source = ClaudeKeychainLimitSource()

    var body: some View {
        OpticalSettingsCard("Claude Live % Limits") {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text(statusTitle)
                        .fontWeight(.medium)
                    Text(statusDetail)
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                if isConnecting {
                    ProgressView()
                        .controlSize(.small)
                }
                if enabled && hasSavedToken {
                    Button("Refresh Token…") { connectFromKeychain() }
                        .disabled(isConnecting)
                    Button("Disconnect") { disconnect() }
                        .disabled(isConnecting)
                } else {
                    Button("Connect from Keychain…") { connectFromKeychain() }
                        .disabled(isConnecting)
                }
            }
            if let feedback {
                Text(feedback)
                    .font(.callout)
                    .foregroundStyle(feedbackIsError ? Color.orange : Color.green)
            }
            Text("Uses local estimates by default with zero Keychain prompts. Connect once to save your Claude OAuth token privately for exact 5h & Weekly % limits.")
                .font(.callout)
                .foregroundStyle(.secondary)
        }
        .onAppear { refreshState() }
    }

    private var statusTitle: String {
        if enabled && hasSavedToken {
            return statusNote.isEmpty ? "Connected — saved privately" : statusNote
        }
        return "Off — using local estimates"
    }

    private var statusDetail: String {
        if enabled && hasSavedToken {
            return "No background Keychain password prompts."
        }
        return "Zero Keychain prompts until you click Connect."
    }

    private func refreshState() {
        hasSavedToken = source.readSavedToken() != nil
        if enabled && !hasSavedToken {
            enabled = false
        }
    }

    private func connectFromKeychain() {
        isConnecting = true
        feedbackIsError = false
        feedback = "Waiting for macOS Keychain…"
        let tokenSource = source
        Task.detached {
            let result = tokenSource.importTokenFromKeychainDetailed()
            await MainActor.run {
                isConnecting = false
                switch result {
                case .success:
                    enabled = true
                    hasSavedToken = true
                    statusNote = ""
                    feedbackIsError = false
                    feedback = "Connected & saved privately. Refreshing live Claude %…"
                    AIUsageControl.refresh?()
                case .failure(let error):
                    feedbackIsError = true
                    feedback = error.localizedDescription
                }
            }
        }
    }

    private func disconnect() {
        source.deleteSavedToken()
        enabled = false
        hasSavedToken = false
        statusNote = ""
        feedbackIsError = false
        feedback = "Disconnected. Using local token estimates."
        AIUsageControl.refresh?()
    }
}

/// Haptics & Micro-Sounds controls in the General pane.
struct FeedbackSection: View {
    @AppStorage(AppSettings.hapticsKey) private var hapticsEnabled = true
    @AppStorage(AppSettings.microSoundsKey) private var microSoundsEnabled = false
    @AppStorage(AppSettings.microSoundVolumeKey) private var microSoundVolume = FeedbackEngine.defaultVolume

    private var clampedVolume: Double {
        FeedbackEngine.clampVolume(microSoundVolume)
    }

    var body: some View {
        OpticalSettingsCard("Haptics & Micro-Sounds") {
            Toggle("Trackpad haptics", isOn: $hapticsEnabled)
            Toggle("Micro-sounds", isOn: $microSoundsEnabled)
            if microSoundsEnabled {
                HStack(spacing: 10) {
                    Text("Volume")
                    Slider(
                        value: Binding(
                            get: { clampedVolume },
                            set: { microSoundVolume = FeedbackEngine.clampVolume($0) }
                        ),
                        in: FeedbackEngine.minVolume...FeedbackEngine.maxVolume
                    )
                    .accessibilityLabel("Micro-sounds volume")
                    Text("\(Int((clampedVolume * 100).rounded()))%")
                        .font(.caption)
                        .monospacedDigit()
                        .foregroundStyle(.secondary)
                        .frame(width: 36, alignment: .trailing)
                }
            }
            HStack {
                Text("Subtle tactile clicks on notch open, file drops, and taps.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                Spacer()
                Button("Test Feel") {
                    FeedbackEngine.shared.trigger(.fileDrop, force: true)
                }
                .controlSize(.small)
                .accessibilityLabel("Test haptics and micro-sounds")
            }
        }
    }
}

/// Installs or removes the Claude Code hooks that feed agent status, one button per account.
struct AgentStatusSection: View {
    @State private var dirs = ClaudeAccounts.configDirs()
    @State private var installed: [String: Bool] = [:]
    @State private var results: [String: String] = [:]

    private static var hookPath: String { Bundle.main.bundlePath + "/Contents/MacOS/ufuq-hook" }

    var body: some View {
        OpticalSettingsCard("Agent status") {
            if dirs.isEmpty {
                Text("No Claude Code account found.")
                    .foregroundStyle(.secondary)
            }
            ForEach(dirs, id: \.self) { dir in
                VStack(alignment: .leading, spacing: 4) {
                    HStack {
                        VStack(alignment: .leading) {
                            Text(ClaudeAccounts.label(forConfigDir: dir))
                            Text(installed[dir] == true ? "Hooks installed" : "Hooks not installed")
                                .font(.callout)
                                .foregroundStyle(.secondary)
                        }
                        Spacer()
                        if installed[dir] == true {
                            Button("Remove") { remove(dir) }
                        } else {
                            Button("Install") { install(dir) }
                        }
                    }
                    if let result = results[dir] {
                        Text(result).font(.callout).foregroundStyle(.secondary)
                    }
                }
                .accessibilityElement(children: .contain)
            }
            Text("Shows Claude Code sessions in the notch. Ufuq edits settings.json only when you press Install, and keeps a backup.")
                .font(.callout)
                .foregroundStyle(.secondary)
        }
        .onAppear { refresh() }
    }

    /// Resolved so a symlinked settings.json (dotfile managers) is written through, not replaced.
    private func settingsURL(_ dir: String) -> URL {
        URL(fileURLWithPath: dir).appendingPathComponent("settings.json").resolvingSymlinksInPath()
    }

    /// Run from the DMG or Downloads, macOS moves the app to a random path that disappears;
    /// hooks pointing there would silently stop working.
    private static var isTranslocated: Bool { Bundle.main.bundlePath.contains("/AppTranslocation/") }

    private func refresh() {
        dirs = ClaudeAccounts.configDirs()
        for dir in dirs {
            let data = try? Data(contentsOf: settingsURL(dir))
            installed[dir] = data.map(ClaudeHookInstaller.isInstalled(in:)) ?? false
        }
    }

    private func install(_ dir: String) {
        guard !Self.isTranslocated else {
            results[dir] = "Move Ufuq to the Applications folder and reopen it first; nothing changed."
            return
        }
        let url = settingsURL(dir)
        let existing = try? Data(contentsOf: url)
        do {
            let backup = url.deletingLastPathComponent().appendingPathComponent("settings.json.ufuq-backup")
            if let existing, !FileManager.default.fileExists(atPath: backup.path) {
                try existing.write(to: backup, options: .atomic)
            }
            let updated = try ClaudeHookInstaller.install(into: existing, hookPath: Self.hookPath)
            try updated.write(to: url, options: .atomic)
            results[dir] = "Hooks installed. Restart running Claude Code sessions to pick them up."
        } catch let error as ClaudeHookInstallerError {
            results[dir] = message(for: error)
        } catch {
            results[dir] = "Could not write settings.json: \(error.localizedDescription)"
        }
        refresh()
    }

    private func remove(_ dir: String) {
        let url = settingsURL(dir)
        do {
            let existing = try Data(contentsOf: url)
            try ClaudeHookInstaller.uninstall(from: existing).write(to: url, options: .atomic)
            results[dir] = "Hooks removed."
        } catch let error as ClaudeHookInstallerError {
            results[dir] = message(for: error)
        } catch {
            results[dir] = "Could not update settings.json: \(error.localizedDescription)"
        }
        refresh()
    }

    private func message(for error: ClaudeHookInstallerError) -> String {
        switch error {
        case .invalidSettings: return "settings.json isn't valid JSON; nothing changed."
        case .invalidHookPath: return "The hook helper path is unexpected; nothing changed."
        }
    }
}

/// Token and watched repos for the GitHub Actions tile. The token is never displayed.
struct GitHubActionsSection: View {
    private enum Source: Equatable { case gh(login: String?), saved(login: String?), none }

    @State private var source: Source?
    @State private var tokenInput = ""
    @State private var saveError = false
    @State private var manual = GitHubSupport.manualRepos
    @State private var auto: [String] = []
    @State private var newRepo = ""
    @State private var addMessage: String?
    @State private var adding = false

    private static let tokenURL = URL(string: "https://github.com/settings/personal-access-tokens/new")!

    private var statusText: String {
        switch source {
        case nil: return "Checking…"
        case .gh(let login)?: return login.map { "Using gh (\($0))" } ?? "Using gh"
        case .saved(let login)?: return login.map { "Using saved token (\($0))" } ?? "Using saved token"
        case .none?: return "No token"
        }
    }

    private var repoRows: [(repo: String, fromSession: Bool)] {
        var seen = Set<String>()
        var rows: [(String, Bool)] = []
        for repo in manual where seen.insert(repo.lowercased()).inserted { rows.append((repo, false)) }
        for repo in auto where seen.insert(repo.lowercased()).inserted { rows.append((repo, true)) }
        return rows
    }

    var body: some View {
        OpticalSettingsCard("GitHub Actions") {
            Text(statusText)
            HStack {
                SecureField("Personal access token", text: $tokenInput)
                    .textContentType(.password)
                Button("Save") { saveToken() }
                    .disabled(tokenInput.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                if case .saved? = source {
                    Button("Remove") { removeToken() }
                }
            }
            if saveError {
                Text("Could not save the token.").font(.callout).foregroundStyle(.secondary)
            }
            Link("Create a fine-grained token (Actions: read)", destination: Self.tokenURL)
            Text("Ufuq uses the gh command when it is logged in. Otherwise paste a token; it is kept in a private file in Application Support and never shown again.")
                .font(.callout)
                .foregroundStyle(.secondary)

            ForEach(repoRows, id: \.repo) { row in
                HStack {
                    VStack(alignment: .leading) {
                        Text(row.repo)
                        Text(row.fromSession ? "from a Claude session" : "added")
                            .font(.callout)
                            .foregroundStyle(.secondary)
                    }
                    Spacer()
                    if !row.fromSession {
                        Button("Remove") { removeRepo(row.repo) }
                            .accessibilityLabel("Remove \(row.repo)")
                    }
                }
                .accessibilityElement(children: .contain)
            }
            HStack {
                TextField("owner/repo", text: $newRepo)
                    .onSubmit { addRepo() }
                Button("Add") { addRepo() }
                    .disabled(adding || newRepo.trimmingCharacters(in: .whitespaces).isEmpty)
            }
            if let addMessage {
                Text(addMessage).font(.callout).foregroundStyle(.secondary)
            }
        }
        .onAppear {
            auto = GitHubSupport.autoStore?.repos() ?? []
            Task { await loadSource() }
        }
    }

    private func loadSource() async {
        let found = await Task.detached { GitHubSupport.tokenSource().token() }.value
        guard let found else { source = Source.none; return }
        source = found.origin == .gh ? .gh(login: nil) : .saved(login: nil)
        let login = try? await GitHubSupport.makeClient(found.value).user()
        source = found.origin == .gh ? .gh(login: login) : .saved(login: login)
    }

    private func saveToken() {
        saveError = !GitHubSupport.saveToken(tokenInput)
        if !saveError { tokenInput = "" }
        Task { await loadSource() }
    }

    private func removeToken() {
        GitHubSupport.removeToken()
        Task { await loadSource() }
    }

    private func removeRepo(_ repo: String) {
        manual.removeAll { $0 == repo }
        UserDefaults.standard.set(manual, forKey: GitHubSupport.manualReposKey)
    }

    private func addRepo() {
        let repo = newRepo.trimmingCharacters(in: .whitespacesAndNewlines)
        guard repo.range(of: #"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"#, options: .regularExpression) != nil else {
            addMessage = "Use the form owner/repo."
            return
        }
        guard !manual.contains(where: { $0.caseInsensitiveCompare(repo) == .orderedSame }) else {
            addMessage = "Already added."
            return
        }
        adding = true
        addMessage = "Checking…"
        Task {
            defer { adding = false }
            guard let token = await Task.detached(operation: { GitHubSupport.tokenSource().token() }).value else {
                addMessage = "Add a token first."
                return
            }
            do {
                if try await GitHubSupport.makeClient(token.value).repoExists(repo) {
                    manual.append(repo)
                    UserDefaults.standard.set(manual, forKey: GitHubSupport.manualReposKey)
                    newRepo = ""
                    addMessage = nil
                } else {
                    addMessage = "Not found or the token can't see it"
                }
            } catch GitHubError.unauthorized {
                addMessage = "GitHub rejected the token."
            } catch {
                addMessage = "Could not reach GitHub."
            }
        }
    }
}

/// Calendar, meeting join links, mic/camera status, and optional Focus Shortcut automation.
struct CalendarMeetingsSection: View {
    @AppStorage(AppSettings.calendarKey) private var calendarEnabled = true
    @AppStorage(AppSettings.meetingDevicesKey) private var meetingDevicesEnabled = true
    @AppStorage(AppSettings.autoDNDKey) private var autoDNDEnabled = false
    @AppStorage(AppSettings.autoDNDShortcutKey) private var shortcutName = ""

    @ObservedObject private var dndBridge = AutoDNDBridge.shared
    @State private var authorized = EventKitCalendarSource.isAuthorized
    @State private var denied = EventKitCalendarSource.isDenied

    var body: some View {
        OpticalSettingsCard("Calendar & Meetings") {
            Toggle("Show upcoming meetings & Join links", isOn: $calendarEnabled)
            HStack {
                Text(statusText)
                    .foregroundStyle(.secondary)
                Spacer()
                if !authorized {
                    if denied {
                        Button("Open Settings") {
                            if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Calendars") {
                                NSWorkspace.shared.open(url)
                            }
                        }
                    } else {
                        Button("Allow Calendar") {
                            Task {
                                let ok = await EventKitCalendarSource.shared.requestAccess()
                                refreshAuth()
                                if ok { CalendarControl.refresh() }
                            }
                        }
                    }
                }
            }
            Toggle("Show mic & camera status", isOn: $meetingDevicesEnabled)
            Toggle("Auto Do Not Disturb during meetings", isOn: $autoDNDEnabled)
            if autoDNDEnabled {
                HStack {
                    TextField("Focus Shortcut name (optional)", text: $shortcutName)
                    Button("Test") { dndBridge.testShortcut(on: true) }
                        .disabled(shortcutName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }
                Text("Create a Shortcut that turns Focus On/Off from input (\"on\" / \"off\") and enter its name here.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                if let status = dndBridge.lastStatus {
                    Text(status)
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }
            }
        }
        .onAppear { refreshAuth() }
    }

    private var statusText: String {
        if authorized { return "Calendar access granted" }
        if denied { return "Calendar access denied in System Settings" }
        return "Calendar permission not requested yet"
    }

    private func refreshAuth() {
        authorized = EventKitCalendarSource.isAuthorized
        denied = EventKitCalendarSource.isDenied
    }
}

/// Which Now Playing source works: the MediaRemote adapter, else Spotify.
struct NowPlayingSection: View {
    @State private var text = "Checking…"
    @ObservedObject private var floatingPlayer = FloatingNowPlayingController.shared

    var body: some View {
        OpticalSettingsCard("Now Playing") {
            Text(text)
                .task { await load() }
            HStack {
                Text("Pop out a compact mini player that floats above windows.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                Spacer()
                Button(floatingPlayer.isShown ? "Close Floating Player" : "Open Floating Player") {
                    NowPlayingControl.toggleFloating(NowPlayingControl.module?.nowPlaying)
                }
                .controlSize(.small)
            }
        }
    }

    private func load() async {
        while !Task.isCancelled {
            text = NowPlayingControl.module?.activeSourceDescription ?? "Unavailable"
            try? await Task.sleep(nanoseconds: 2_000_000_000)
        }
    }
}

/// Prayer times location, calculation method, madhab, pre-adhan peek, and offsets.
struct PrayerSection: View {
    @State private var locationRecord = AppSettings.prayerLocationRecord
    @State private var calcSettings = AppSettings.prayerSettings
    @State private var preAdhanMinutes = AppSettings.prayerPreAdhanMinutes
    @State private var showCustomCoords = false
    @State private var showOffsets = false
    @StateObject private var locationHelper = PrayerLocationHelper()

    private static let customTag = "__custom__"
    private static let preAdhanOptions = [0, 5, 10, 15, 20]

    private var selectedCityID: String {
        PrayerCityPreset.matching(locationRecord.toLocation())?.id ?? Self.customTag
    }

    var body: some View {
        OpticalSettingsCard("Prayer Times") {
            Picker("City", selection: Binding(
                get: { selectedCityID },
                set: { newID in
                    if newID == Self.customTag {
                        showCustomCoords = true
                    } else if let preset = PrayerCityPreset.all.first(where: { $0.id == newID }) {
                        locationRecord = preset.location
                        if calcSettings.method != .custom {
                            calcSettings.method = preset.recommendedMethod
                        }
                        saveLocation()
                        saveSettings()
                    }
                }
            )) {
                ForEach(PrayerCityPreset.all) { preset in
                    Text(preset.location.name).tag(preset.id)
                }
                Divider()
                Text("Custom coordinates…").tag(Self.customTag)
            }

            HStack(spacing: 8) {
                Text(String(format: "%.3f°, %.3f° · %dm · %@",
                            locationRecord.latitude, locationRecord.longitude,
                            locationRecord.elevation, locationRecord.timeZoneIdentifier))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .truncationMode(.middle)
                Spacer()
                if locationHelper.isFetching {
                    ProgressView().controlSize(.small)
                } else {
                    Button("Use Current Location") {
                        locationHelper.fetchCurrentLocation { result in
                            if case .success(let record) = result {
                                locationRecord = record
                                saveLocation()
                            }
                        }
                    }
                    .controlSize(.small)
                }
            }

            if let status = locationHelper.statusMessage {
                Text(status)
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }

            DisclosureGroup("Edit coordinates & time zone", isExpanded: $showCustomCoords) {
                TextField("City name", text: $locationRecord.name)
                    .onChange(of: locationRecord.name) { _, _ in saveLocation() }
                HStack {
                    Text("Latitude")
                    Spacer()
                    TextField("Lat", value: $locationRecord.latitude, format: .number.precision(.fractionLength(4)))
                        .frame(width: 90)
                        .multilineTextAlignment(.trailing)
                        .onChange(of: locationRecord.latitude) { _, _ in saveLocation() }
                }
                HStack {
                    Text("Longitude")
                    Spacer()
                    TextField("Lon", value: $locationRecord.longitude, format: .number.precision(.fractionLength(4)))
                        .frame(width: 90)
                        .multilineTextAlignment(.trailing)
                        .onChange(of: locationRecord.longitude) { _, _ in saveLocation() }
                }
                Stepper("Elevation: \(locationRecord.elevation) m", value: $locationRecord.elevation, in: 0...4000, step: 10)
                    .onChange(of: locationRecord.elevation) { _, _ in saveLocation() }
                Picker("Time zone", selection: $locationRecord.timeZoneIdentifier) {
                    ForEach(TimeZone.knownTimeZoneIdentifiers, id: \.self) { tz in
                        Text(tz).tag(tz)
                    }
                }
                .onChange(of: locationRecord.timeZoneIdentifier) { _, _ in saveLocation() }
            }

            Picker("Calculation method", selection: $calcSettings.method) {
                ForEach(CalcMethod.allCases, id: \.self) { method in
                    Text(method.displayName).tag(method)
                }
            }
            .onChange(of: calcSettings.method) { _, _ in saveSettings() }

            if calcSettings.method == .custom {
                HStack {
                    Text("Fajr angle (°)")
                    Spacer()
                    TextField("20.0", value: $calcSettings.customFajrAngle, format: .number.precision(.fractionLength(1)))
                        .frame(width: 72)
                        .multilineTextAlignment(.trailing)
                        .onChange(of: calcSettings.customFajrAngle) { _, _ in saveSettings() }
                }
                HStack {
                    Text("Isha angle (°)")
                    Spacer()
                    TextField("18.0", value: $calcSettings.customIshaAngle, format: .number.precision(.fractionLength(1)))
                        .frame(width: 72)
                        .multilineTextAlignment(.trailing)
                        .onChange(of: calcSettings.customIshaAngle) { _, _ in saveSettings() }
                }
            }

            Picker("Asr juristic method", selection: $calcSettings.asr) {
                ForEach(AsrMethod.allCases, id: \.self) { asr in
                    Text(asr.displayName).tag(asr)
                }
            }
            .onChange(of: calcSettings.asr) { _, _ in saveSettings() }

            Picker("Pre-adhan peek alert", selection: $preAdhanMinutes) {
                ForEach(Self.preAdhanOptions, id: \.self) { minutes in
                    Text(minutes == 0 ? "Off" : "\(minutes) min before").tag(minutes)
                }
            }
            .onChange(of: preAdhanMinutes) { _, newValue in
                AppSettings.prayerPreAdhanMinutes = newValue
            }

            DisclosureGroup("Fine-tune offsets (minutes)", isExpanded: $showOffsets) {
                offsetStepper("Subuh", value: $calcSettings.offsets.subuh)
                offsetStepper("Terbit", value: $calcSettings.offsets.terbit)
                offsetStepper("Dzuhur", value: $calcSettings.offsets.dzuhur)
                offsetStepper("Ashar", value: $calcSettings.offsets.ashar)
                offsetStepper("Maghrib", value: $calcSettings.offsets.maghrib)
                offsetStepper("Isya", value: $calcSettings.offsets.isya)
                Button("Reset offsets") {
                    calcSettings.offsets = PrayerOffsets()
                    saveSettings()
                }
                .controlSize(.small)
            }
        }
        .onAppear {
            showCustomCoords = selectedCityID == Self.customTag
        }
    }

    private func offsetStepper(_ label: String, value: Binding<Int>) -> some View {
        Stepper("\(label): \(value.wrappedValue >= 0 ? "+" : "")\(value.wrappedValue) min", value: value, in: -30...30)
            .onChange(of: value.wrappedValue) { _, _ in saveSettings() }
    }

    private func saveLocation() {
        AppSettings.prayerLocationRecord = locationRecord
    }

    private func saveSettings() {
        AppSettings.prayerSettings = calcSettings
    }
}

/// Make It Yours: accent color, continuous Black↔Glass surface slider, and notch corner shape.
struct AppearanceSection: View {
    @AppStorage(AppSettings.accentKey) private var accent = UfuqAccent.emerald.rawValue
    @AppStorage(AppSettings.glassAmountKey) private var glassAmount = UfuqGlassMix.defaultAmount
    @AppStorage(AppSettings.shapeStyleKey) private var shape = UfuqShapeStyle.standard.rawValue

    private var clampedGlass: Double {
        UfuqGlassMix.clamp(glassAmount)
    }

    private var resolvedAccent: Color {
        Color(hex: (UfuqAccent(rawValue: accent) ?? .emerald).hex)
    }

    private var resolvedShape: UfuqShapeStyle {
        UfuqShapeStyle(rawValue: shape) ?? .standard
    }

    var body: some View {
        OpticalSettingsCard("Preview") {
            liveNotchPreview
        }
        OpticalSettingsCard("Make It Yours") {
            Picker("Accent", selection: $accent) {
                ForEach(UfuqAccent.allCases, id: \.rawValue) { item in
                    HStack(spacing: 6) {
                        Circle()
                            .fill(Color(hex: item.hex))
                            .frame(width: 8, height: 8)
                        Text(item.displayName)
                    }
                    .tag(item.rawValue)
                }
            }

            VStack(alignment: .leading, spacing: 6) {
                HStack {
                    Text("Surface: Black ↔ Glass")
                    Spacer()
                    Text("\(UfuqGlassMix.percentage(clampedGlass))% · \(UfuqGlassMix.styleName(for: clampedGlass))")
                        .font(.caption)
                        .monospacedDigit()
                        .foregroundStyle(.secondary)
                }
                HStack(spacing: 8) {
                    Image(systemName: "circle.fill")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .accessibilityHidden(true)
                    Slider(
                        value: Binding(
                            get: { clampedGlass },
                            set: { newValue in
                                glassAmount = UfuqGlassMix.clamp(newValue)
                                AppSettings.glassAmount = newValue
                            }
                        ),
                        in: 0...1
                    )
                    .accessibilityLabel("Panel surface from solid black to liquid glass")
                    Image(systemName: "sparkles")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .accessibilityHidden(true)
                }
                HStack(spacing: 6) {
                    glassPresetButton("Black", value: 0.0)
                    glassPresetButton("Smoked", value: 0.45)
                    glassPresetButton("Glass", value: 0.85)
                }
            }

            Picker("Notch shape", selection: $shape) {
                ForEach(UfuqShapeStyle.allCases, id: \.rawValue) { item in
                    Text(item.displayName).tag(item.rawValue)
                }
            }
        }
    }

    private var liveNotchPreview: some View {
        let previewShape = EaredNotchShape(
            bottomRadius: CGFloat(resolvedShape.expandedRadius) * 0.72,
            earRadius: 8
        )
        let isSolid = UfuqGlassMix.isSolid(clampedGlass)
        let blackOpacity = UfuqGlassMix.overlayBlackOpacity(for: clampedGlass)

        return ZStack(alignment: .top) {
            LinearGradient(
                colors: [resolvedAccent.opacity(0.45), Color.indigo.opacity(0.42), Color.black.opacity(0.85)],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
            .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))

            VStack(spacing: 6) {
                HStack {
                    HStack(spacing: 5) {
                        Circle()
                            .fill(resolvedAccent)
                            .frame(width: 7, height: 7)
                        Text("Asr · 18m")
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(.white)
                    }
                    Spacer()
                    Text("42%")
                        .font(.system(size: 11, weight: .semibold))
                        .monospacedDigit()
                        .foregroundStyle(resolvedAccent)
                }
                HStack(spacing: 6) {
                    RoundedRectangle(cornerRadius: 6, style: .continuous)
                        .fill(Color.white.opacity(0.08))
                        .frame(height: 22)
                        .overlay(alignment: .leading) {
                            RoundedRectangle(cornerRadius: 6, style: .continuous)
                                .fill(resolvedAccent.opacity(0.35))
                                .frame(width: 56, height: 22)
                        }
                    RoundedRectangle(cornerRadius: 6, style: .continuous)
                        .fill(Color.white.opacity(0.08))
                        .frame(width: 64, height: 22)
                }
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)
            .frame(width: 240)
            .background {
                if isSolid {
                    previewShape.fill(Color.black)
                } else {
                    previewShape.fill(.regularMaterial)
                        .overlay(previewShape.fill(Color.black.opacity(blackOpacity)))
                }
            }
            .overlay(previewShape.stroke(Color.white.opacity(0.14), lineWidth: 1))
        }
        .frame(height: 92)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Live notch preview, \(resolvedAccent.description), \(UfuqGlassMix.styleName(for: clampedGlass)), \(resolvedShape.displayName) corners")
    }

    private func glassPresetButton(_ title: String, value: Double) -> some View {
        Button(title) {
            glassAmount = value
            AppSettings.glassAmount = value
        }
        .buttonStyle(.bordered)
        .controlSize(.mini)
    }
}

/// Bento widget visibility, size, and order (synced with the in-notch widget customizer).
struct WidgetsSection: View {
    @AppStorage(AppSettings.accentKey) private var accentRaw = UfuqAccent.emerald.rawValue
    @State private var prefs = AppSettings.widgetPreferences.normalized()

    private var accent: Color {
        Color(hex: (UfuqAccent(rawValue: accentRaw) ?? .emerald).hex)
    }

    private var activeCount: Int {
        BentoWidgetID.allCases.filter { prefs.isVisible($0) }.count
    }

    var body: some View {
        OpticalSettingsCard("Widgets & Layout") {
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 8) {
                    Text("\(activeCount) of \(BentoWidgetID.allCases.count) active")
                        .font(.caption.weight(.semibold))
                        .monospacedDigit()
                        .foregroundStyle(accent)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(Capsule().fill(accent.opacity(0.14)))
                    Text("Click a card to toggle, resize (1×1 to 4×2), or reorder.")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                    Spacer(minLength: 4)
                    if !prefs.hidden.isEmpty {
                        Button("Show All") {
                            prefs.hidden.removeAll()
                            save()
                        }
                        .controlSize(.small)
                    }
                    Button("Reset") {
                        prefs = .default
                        save()
                    }
                    .controlSize(.small)
                }

                let order = prefs.order
                LazyVGrid(
                    columns: Array(repeating: GridItem(.flexible(), spacing: 8), count: 3),
                    spacing: 8
                ) {
                    ForEach(Array(order.enumerated()), id: \.element) { index, widget in
                        widgetBoxCard(widget: widget, index: index, total: order.count)
                    }
                }
            }
            .padding(.vertical, 4)
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            let latest = AppSettings.widgetPreferences.normalized()
            if latest != prefs { prefs = latest }
        }
    }

    private func widgetBoxCard(widget: BentoWidgetID, index: Int, total: Int) -> some View {
        let visible = prefs.isVisible(widget)
        let currentSpan = prefs.span(for: widget)
        let shape = RoundedRectangle(cornerRadius: 10, style: .continuous)

        return VStack(alignment: .leading, spacing: 8) {
            Button {
                prefs.toggle(widget)
                save()
            } label: {
                HStack(spacing: 6) {
                    Image(systemName: visible ? "checkmark.circle.fill" : "circle")
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(visible ? accent : .secondary)
                    Image(systemName: widget.symbolName)
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(visible ? .primary : .secondary)
                        .frame(width: 14)
                    Text(widget.displayName)
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(visible ? .primary : .secondary)
                        .lineLimit(1)
                        .minimumScaleFactor(0.85)
                    Spacer(minLength: 0)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel("\(widget.displayName), \(visible ? "active" : "hidden")")

            HStack(spacing: 4) {
                Menu {
                    ForEach(BentoWidgetSpan.allChoices, id: \.self) { choice in
                        Button {
                            prefs.setSpan(widget, to: choice)
                            save()
                        } label: {
                            if choice == currentSpan {
                                Label(choice.label, systemImage: "checkmark")
                            } else {
                                Text(choice.label)
                            }
                        }
                    }
                } label: {
                    HStack(spacing: 3) {
                        Text(currentSpan.label)
                            .font(.system(size: 11, weight: .semibold))
                            .monospacedDigit()
                        Image(systemName: "chevron.down")
                            .font(.system(size: 8, weight: .bold))
                    }
                    .foregroundStyle(accent)
                    .padding(.horizontal, 7)
                    .frame(height: 22)
                    .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(accent.opacity(0.14)))
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .accessibilityLabel("\(widget.displayName) size \(currentSpan.label)")

                Spacer(minLength: 0)

                Button {
                    prefs.move(widget, by: -1)
                    save()
                } label: {
                    Image(systemName: "chevron.left")
                        .font(.system(size: 10, weight: .semibold))
                        .frame(width: 22, height: 22)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .foregroundStyle(index > 0 ? .secondary : .quaternary)
                .disabled(index == 0)
                .accessibilityLabel("Move \(widget.displayName) earlier")

                Button {
                    prefs.move(widget, by: 1)
                    save()
                } label: {
                    Image(systemName: "chevron.right")
                        .font(.system(size: 10, weight: .semibold))
                        .frame(width: 22, height: 22)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .foregroundStyle(index < total - 1 ? .secondary : .quaternary)
                .disabled(index == total - 1)
                .accessibilityLabel("Move \(widget.displayName) later")
            }
        }
        .padding(9)
        .background(
            shape.fill(Color.primary.opacity(visible ? 0.05 : 0.02))
        )
        .overlay(
            shape.strokeBorder(
                visible ? accent.opacity(0.38) : Color.secondary.opacity(0.25),
                style: visible ? StrokeStyle(lineWidth: 1) : StrokeStyle(lineWidth: 1, dash: [3, 3])
            )
        )
        .opacity(visible ? 1 : 0.72)
    }

    private func save() {
        prefs = prefs.normalized()
        AppSettings.widgetPreferences = prefs
    }
}

/// Utilities: system stats tile, Downloads live activity, Bluetooth audio devices, and Setup Guide.
struct UtilitiesSection: View {
    @AppStorage(AppSettings.systemStatsKey) private var systemStatsEnabled = true
    @AppStorage(AppSettings.downloadsKey) private var downloadsEnabled = true
    @AppStorage(AppSettings.audioAccessoryKey) private var audioAccessoryEnabled = true
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        OpticalSettingsCard("Utilities") {
            Toggle("Show System stats & quick actions tile", isOn: $systemStatsEnabled)
            Toggle("Downloads live activity & ready alerts", isOn: $downloadsEnabled)
            Toggle("AirPods & Bluetooth connect alerts", isOn: $audioAccessoryEnabled)
            Button("Open Setup Guide…") {
                NSApp.activate(ignoringOtherApps: true)
                openWindow(id: "onboarding")
            }
        }
    }
}
