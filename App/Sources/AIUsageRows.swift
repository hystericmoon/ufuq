import Foundation
import Security
import UfuqCore

enum AIUsageControl {
    static var refresh: (() -> Void)?
}

/// Reads Claude Code's OAuth token from a private `0600` file (`claude-oauth-token`)
/// and fetches real 5-hour and 7-day utilization percentages from Anthropic's usage endpoint.
/// Never reads macOS Keychain during background refreshes; `importTokenFromKeychain()` is
/// called only when the user explicitly clicks Connect/Refresh in Settings.
struct ClaudeKeychainLimitSource: ClaudeLimitSource {
    static let tokenFileName = "claude-oauth-token"

    enum SourceError: Error {
        case missingCredentials
        case invalidCredentials
        case httpError(Int)
        case emptyWindows
    }

    enum ImportError: Error, LocalizedError, Equatable {
        case notFound
        case denied(OSStatus)
        case invalidFormat
        case saveFailed

        var errorDescription: String? {
            switch self {
            case .notFound:
                return "No Claude Code login found in Keychain. Sign in to Claude Code first."
            case .denied(let status):
                return "Keychain access was denied (code \(status)). Click Connect and choose Allow."
            case .invalidFormat:
                return "Found Claude Code credentials in Keychain, but could not read the OAuth token."
            case .saveFailed:
                return "Could not save token to private Ufuq storage."
            }
        }
    }

    private struct CredentialsFile: Decodable {
        struct OAuth: Decodable {
            let accessToken: String?
        }
        let claudeAiOauth: OAuth?
        let accessToken: String?
        let oauth_token: String?
    }

    private struct UsageResponse: Decodable {
        struct Window: Decodable {
            let utilization: Double
            let resets_at: String?
        }
        let five_hour: Window?
        let seven_day: Window?
    }

    let tokenDirectory: URL
    let isEnabled: @Sendable () -> Bool
    let onAuthExpired: @Sendable () -> Void

    init(
        tokenDirectory: URL = SyncKeyStore.defaultDirectory,
        isEnabled: @escaping @Sendable () -> Bool = { AppSettings.claudeLiveLimitsEnabled },
        onAuthExpired: @escaping @Sendable () -> Void = {
            AppSettings.claudeLiveLimitsStatus = "Session expired — click Refresh Token in Settings"
        }
    ) {
        self.tokenDirectory = tokenDirectory
        self.isEnabled = isEnabled
        self.onAuthExpired = onAuthExpired
    }

    var tokenFileURL: URL {
        tokenDirectory.appendingPathComponent(Self.tokenFileName)
    }

    func fetchLimits(for account: UsageAccount) async throws -> [UsageWindowReading] {
        guard isEnabled(),
              let token = readSavedToken(), !token.isEmpty else {
            throw SourceError.missingCredentials
        }
        var req = URLRequest(url: URL(string: "https://api.anthropic.com/api/oauth/usage")!)
        req.timeoutInterval = 8
        req.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        req.setValue("oauth-2025-04-20", forHTTPHeaderField: "anthropic-beta")
        req.setValue("claude-code/2.1.0", forHTTPHeaderField: "User-Agent")

        let (data, response) = try await URLSession.shared.data(for: req)
        if let http = response as? HTTPURLResponse, !(200..<300).contains(http.statusCode) {
            if http.statusCode == 401 || http.statusCode == 403 {
                onAuthExpired()
            }
            throw SourceError.httpError(http.statusCode)
        }
        let decoded = try JSONDecoder().decode(UsageResponse.self, from: data)
        let now = Date()
        var readings: [UsageWindowReading] = []
        if let five = decoded.five_hour {
            readings.append(UsageWindowReading(
                kind: .session5h,
                snapshot: UsageSnapshot(
                    fraction: min(1, max(0, five.utilization / 100.0)),
                    capturedAt: now,
                    resetsAt: five.resets_at.flatMap(parseISO)
                ),
                isEstimated: false
            ))
        }
        if let seven = decoded.seven_day {
            readings.append(UsageWindowReading(
                kind: .weekly,
                snapshot: UsageSnapshot(
                    fraction: min(1, max(0, seven.utilization / 100.0)),
                    capturedAt: now,
                    resetsAt: seven.resets_at.flatMap(parseISO)
                ),
                isEstimated: false
            ))
        }
        guard !readings.isEmpty else { throw SourceError.emptyWindows }
        return readings
    }

    func readSavedToken() -> String? {
        guard let raw = try? String(contentsOf: tokenFileURL, encoding: .utf8) else { return nil }
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? nil : trimmed
    }

    @discardableResult
    func saveToken(_ token: String) -> Bool {
        let trimmed = token.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return false }
        let fm = FileManager.default
        do {
            try fm.createDirectory(at: tokenDirectory, withIntermediateDirectories: true,
                                   attributes: [.posixPermissions: 0o700])
            try Data(trimmed.utf8).write(to: tokenFileURL, options: .atomic)
            try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: tokenFileURL.path)
            return true
        } catch {
            NSLog("Ufuq: could not save Claude OAuth token: \(error)")
            return false
        }
    }

    func deleteSavedToken() {
        try? FileManager.default.removeItem(at: tokenFileURL)
    }

    /// Reads `Claude Code-credentials` from the login Keychain on explicit user action only,
    /// and saves the token to the private `0600` file so background refreshes never prompt again.
    @discardableResult
    func importTokenFromKeychain() -> Bool {
        if case .success = importTokenFromKeychainDetailed() {
            return true
        }
        return false
    }

    func importTokenFromKeychainDetailed() -> Result<Void, ImportError> {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: "Claude Code-credentials",
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]
        var result: AnyObject?
        let status = SecItemCopyMatching(query as CFDictionary, &result)

        var rawData: Data?
        var lastError: ImportError = .notFound

        if status == errSecSuccess, let data = result as? Data {
            rawData = data
        } else {
            if status == errSecAuthFailed || status == errSecUserCanceled {
                lastError = .denied(status)
            } else if status != errSecItemNotFound {
                lastError = .denied(status)
            }
            // Ad-hoc signed builds can fail SecItemCopyMatching ACL checks; fall back to
            // `/usr/bin/security` ONLY during this explicit user-triggered Settings action.
            switch readWithSecurityCLI() {
            case .success(let cliData):
                rawData = cliData
            case .failure(let cliError):
                lastError = cliError
            }
        }

        if rawData == nil {
            let localCreds = FileManager.default.homeDirectoryForCurrentUser
                .appendingPathComponent(".claude/.credentials.json")
            if let fileData = try? Data(contentsOf: localCreds), !fileData.isEmpty {
                rawData = fileData
            }
        }

        guard let data = rawData else {
            return .failure(lastError)
        }
        guard let token = Self.extractAccessToken(from: data) else {
            return .failure(.invalidFormat)
        }
        guard saveToken(token) else {
            return .failure(.saveFailed)
        }
        AppSettings.claudeLiveLimitsStatus = nil
        return .success(())
    }

    private func readWithSecurityCLI() -> Result<Data, ImportError> {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/security")
        process.arguments = ["find-generic-password", "-s", "Claude Code-credentials", "-w"]
        let stdout = Pipe()
        let stderr = Pipe()
        process.standardOutput = stdout
        process.standardError = stderr
        do {
            try process.run()
        } catch {
            return .failure(.notFound)
        }
        let outData = stdout.fileHandleForReading.readDataToEndOfFile()
        let errData = stderr.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        if process.terminationStatus == 0, !outData.isEmpty {
            return .success(outData)
        }
        let errText = String(data: errData, encoding: .utf8)?.lowercased() ?? ""
        if errText.contains("user canceled") || errText.contains("denied") || process.terminationStatus == 51 {
            return .failure(.denied(errSecAuthFailed))
        }
        return .failure(.notFound)
    }

    static func extractAccessToken(from rawData: Data) -> String? {
        if let token = decodeTokenFromJSON(rawData) {
            return token
        }
        guard let text = String(data: rawData, encoding: .utf8)?
            .trimmingCharacters(in: .whitespacesAndNewlines),
            !text.isEmpty else {
            return nil
        }
        if let hexData = decodeHexString(text), let token = decodeTokenFromJSON(hexData) {
            return token
        }
        if text.hasPrefix("sk-ant-"),
           text.rangeOfCharacter(from: .whitespacesAndNewlines) == nil {
            return text
        }
        return nil
    }

    private static func decodeTokenFromJSON(_ data: Data) -> String? {
        guard let creds = try? JSONDecoder().decode(CredentialsFile.self, from: data) else {
            return nil
        }
        let candidate = creds.claudeAiOauth?.accessToken ?? creds.accessToken ?? creds.oauth_token
        let trimmed = candidate?.trimmingCharacters(in: .whitespacesAndNewlines)
        return (trimmed?.isEmpty == false) ? trimmed : nil
    }

    private static func decodeHexString(_ text: String) -> Data? {
        let stripped = text.hasPrefix("0x") || text.hasPrefix("0X")
            ? String(text.dropFirst(2))
            : text
        guard !stripped.isEmpty, stripped.count % 2 == 0 else { return nil }
        var data = Data(capacity: stripped.count / 2)
        var idx = stripped.startIndex
        while idx < stripped.endIndex {
            let next = stripped.index(idx, offsetBy: 2)
            guard let byte = UInt8(stripped[idx..<next], radix: 16) else { return nil }
            data.append(byte)
            idx = next
        }
        return data
    }

    private func parseISO(_ raw: String) -> Date? {
        let iso = ISO8601DateFormatter()
        iso.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let d = iso.date(from: raw) { return d }
        iso.formatOptions = [.withInternetDateTime]
        return iso.date(from: raw)
    }
}

/// Turns the AI module's lines into rows for the open panel's AI tile. Pure, so it is unit tested.
enum AIUsageRows {
    static func rows(from lines: [AIUsageLine], now: Date) -> [AIUsageRow] {
        lines.map { row(from: $0, now: now) }
    }

    /// Rows shown in the expanded Bento AI tile: hides Codex when unavailable so it does not
    /// clutter the card or crowd out active providers such as Antigravity.
    static func bentoRows(from lines: [AIUsageLine], now: Date) -> [AIUsageRow] {
        rows(from: lines, now: now).filter { !($0.provider == .codex && $0.isUnavailable) }
    }

    private static func row(from line: AIUsageLine, now: Date) -> AIUsageRow {
        var row = AIUsageRow(id: line.id, provider: line.provider, name: line.name, fraction: 0, detail: "",
                             isBetaSource: line.isBetaSource)
        switch line.value {
        case .tokens(let count, let resetsAt):
            row.tokens = count
            let spoken = TokenFormat.spoken(count)
            var a11y: String
            if line.provider == .antigravity {
                row.detail = count > 0 ? "5h local tokens" : "No recent local activity"
                a11y = "\(spoken) in local Antigravity chats over 5 hours"
            } else {
                let future = resetsAt.flatMap { $0 > now ? $0 : nil }
                if let future {
                    row.detail = "Resets in \(duration(future.timeIntervalSince(now)))"
                } else {
                    row.detail = "No session running"
                }
                a11y = "\(spoken) used in this 5-hour session"
                if let future {
                    a11y += ", resets in \(PrayerFormat.spoken(future.timeIntervalSince(now)))"
                }
            }
            if let weekly = line.weeklyTokens, weekly > 0 {
                row.secondaryDetail = "Week \(TokenFormat.compact(weekly))"
                a11y += ", weekly total \(TokenFormat.spoken(weekly))"
            }
            row.accessibilityValue = a11y
        case .limits(let readings):
            guard let worst = UsageSummary.worst(of: readings),
                  let fraction = UsageSummary.worstFraction(of: readings) else {
                row.isUnavailable = true
                row.detail = "Unavailable"
                row.accessibilityValue = "unavailable"
                return row
            }
            row.fraction = fraction
            let primary = readings.first(where: { $0.kind == .session5h }) ?? worst
            let primaryFraction = min(max(primary.snapshot.fraction, 0), 1)
            let primaryPercent = Int((primaryFraction * 100).rounded(.down))
            let primaryWindow = windowName(primary.kind)
            let reset = primary.snapshot.resetsAt.flatMap { $0 > now ? $0 : nil }
            var detail = "\(primaryWindow) \(primaryPercent)%" + (primary.isEstimated ? " est." : "")
            if let reset { detail += " · resets in \(duration(reset.timeIntervalSince(now)))" }
            row.detail = detail
            var a11y = "\(primaryPercent) percent of the \(primaryWindow.lowercased()) limit used"
                + (primary.isEstimated ? ", estimated" : "")
                + (reset.map { ", resets in \(PrayerFormat.spoken($0.timeIntervalSince(now)))" } ?? "")
            if let other = readings.first(where: { $0.kind == .weekly && $0.kind != primary.kind })
                ?? readings.filter({ $0.kind != primary.kind }).max(by: { $0.snapshot.fraction < $1.snapshot.fraction }) {
                let otherPercent = Int((min(max(other.snapshot.fraction, 0), 1) * 100).rounded(.down))
                let otherWindow = windowName(other.kind)
                row.secondaryDetail = "\(otherWindow) \(otherPercent)%" + (other.isEstimated ? " est." : "")
                a11y += ", \(otherWindow.lowercased()) \(otherPercent) percent"
            }
            row.accessibilityValue = a11y
        case .unavailable:
            row.isUnavailable = true
            row.detail = "Unavailable"
            row.accessibilityValue = "unavailable"
        }
        return row
    }

    private static func windowName(_ kind: UsageWindowKind) -> String {
        switch kind {
        case .session5h: return "5-hour"
        case .weekly: return "Week"
        case .modelGroup(let name): return name
        }
    }

    /// "2 h 10 min", "38 min", "2 h", "under 1 min". Rounds up to the minute.
    static func duration(_ interval: TimeInterval) -> String {
        if interval < 60 { return "under 1 min" }
        let minutes = Int((interval / 60).rounded(.up))
        let h = minutes / 60, m = minutes % 60
        if h == 0 { return "\(m) min" }
        return m == 0 ? "\(h) h" : "\(h) h \(m) min"
    }

    /// Compact reset suffix when paired with pace/cost: "2 h 10 m", "38 m", "2 h", "<1 m".
    static func shortDuration(_ interval: TimeInterval) -> String {
        if interval < 60 { return "<1 m" }
        let minutes = Int((interval / 60).rounded(.up))
        let h = minutes / 60, m = minutes % 60
        if h == 0 { return "\(m) m" }
        return m == 0 ? "\(h) h" : "\(h) h \(m) m"
    }
}
