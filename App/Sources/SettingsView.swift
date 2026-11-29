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

struct SettingsView: View {
    @AppStorage(AppSettings.hoverKey) private var hoverToOpen = false
    @AppStorage(AppSettings.syncKey) private var shareWithPhone = false
    @AppStorage(AppSettings.allDisplaysKey) private var allDisplays = true
    @AppStorage(AppSettings.hudKey) private var systemHUDs = true
    @AppStorage(AppSettings.clipboardKey) private var clipboardHistory = true

    @ObservedObject private var updater = UpdaterController.shared
    @ObservedObject private var sync = SyncService.shared

    var body: some View {
        Form {
            Toggle("Open the panel when the pointer enters the notch", isOn: $hoverToOpen)
            Toggle("Show the island on every display", isOn: $allDisplays)
            Toggle("System HUDs (volume, brightness, keyboard)", isOn: $systemHUDs)
            Toggle("Clipboard history", isOn: $clipboardHistory)
            Text("Keeps recent text copies in memory only; skips passwords.")
                .font(.callout)
                .foregroundStyle(.secondary)
            LaunchAtLoginToggle()
            Toggle("Share with phone on this network", isOn: $shareWithPhone)
                .onChange(of: shareWithPhone) { _, _ in SyncService.shared.apply() }
            if shareWithPhone {
                PhoneStatusRow(service: sync)
            }
            Text("Off by default. Choose Pair phone… in the menu bar to link a phone; data is encrypted and never leaves your network.")
                .font(.callout)
                .foregroundStyle(.secondary)
            Text("The hotkey ⌥Space always opens the panel.")
                .foregroundStyle(.secondary)
            PrayerSection()
            AppearanceSection()
            WidgetsSection()
            AgentStatusSection()
            GitHubActionsSection()
            CalendarMeetingsSection()
            NowPlayingSection()
            UtilitiesSection()
            UpdateSettingsSection(updater: updater)
        }
        .formStyle(.grouped)
        .frame(width: 440)
        .padding()
    }
}

/// Installs or removes the Claude Code hooks that feed agent status, one button per account.
struct AgentStatusSection: View {
    @State private var dirs = ClaudeAccounts.configDirs()
    @State private var installed: [String: Bool] = [:]
    @State private var results: [String: String] = [:]

    private static var hookPath: String { Bundle.main.bundlePath + "/Contents/MacOS/ufuq-hook" }

    var body: some View {
        Section("Agent status") {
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
        Section("GitHub Actions") {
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
        Section("Calendar & Meetings") {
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

    var body: some View {
        Section("Now Playing") {
            Text(text)
                .task { await load() }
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
        Section("Prayer Times") {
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
        if UserDefaults.standard.object(forKey: AppSettings.glassAmountKey) != nil {
            return UfuqGlassMix.clamp(glassAmount)
        }
        return AppSettings.glassAmount
    }

    var body: some View {
        Section("Make It Yours") {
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

    private func glassPresetButton(_ title: String, value: Double) -> some View {
        Button(title) {
            glassAmount = value
            AppSettings.glassAmount = value
        }
        .buttonStyle(.bordered)
        .controlSize(.mini)
    }
}

/// Bento widget visibility & order (synced with the in-notch widget customizer).
struct WidgetsSection: View {
    @State private var prefs = AppSettings.widgetPreferences.normalized()

    var body: some View {
        Section("Widgets & Layout") {
            Text("Tip: Click the sliders icon in the top-right of the open notch to customize widgets live.")
                .font(.caption)
                .foregroundStyle(.secondary)

            Toggle("Prayer Times (tall tile)", isOn: visibilityBinding(for: .prayer))
            Toggle("AI Usage (tall tile)", isOn: visibilityBinding(for: .ai))

            let order = prefs.smallOrder
            ForEach(Array(order.enumerated()), id: \.element) { index, widget in
                HStack(spacing: 8) {
                    Toggle(isOn: visibilityBinding(for: widget)) {
                        Label(widget.displayName, systemImage: widget.symbolName)
                    }
                    Spacer()
                    Button {
                        prefs.moveSmall(widget, by: -1)
                        save()
                    } label: {
                        Image(systemName: "arrow.up")
                    }
                    .buttonStyle(.borderless)
                    .disabled(index == 0)
                    .accessibilityLabel("Move \(widget.displayName) earlier")

                    Button {
                        prefs.moveSmall(widget, by: 1)
                        save()
                    } label: {
                        Image(systemName: "arrow.down")
                    }
                    .buttonStyle(.borderless)
                    .disabled(index == order.count - 1)
                    .accessibilityLabel("Move \(widget.displayName) later")
                }
            }

            Button("Reset Widget Layout") {
                prefs = .default
                save()
            }
            .controlSize(.small)
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            let latest = AppSettings.widgetPreferences.normalized()
            if latest != prefs { prefs = latest }
        }
    }

    private func visibilityBinding(for widget: BentoWidgetID) -> Binding<Bool> {
        Binding(
            get: { prefs.isVisible(widget) },
            set: { isVisible in
                if isVisible {
                    prefs.hidden.remove(widget)
                } else {
                    prefs.hidden.insert(widget)
                }
                save()
            }
        )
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
        Section("Utilities") {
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
