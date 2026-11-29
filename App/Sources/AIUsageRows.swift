import Foundation
import Security
import UfuqCore

/// Reads Claude Code's OAuth token from the macOS Keychain (`Claude Code-credentials`)
/// and fetches real 5-hour and 7-day utilization percentages from Anthropic's usage endpoint.
struct ClaudeKeychainLimitSource: ClaudeLimitSource {
    enum SourceError: Error {
        case missingCredentials
        case invalidCredentials
        case httpError(Int)
        case emptyWindows
    }

    private struct CredentialsFile: Decodable {
        struct OAuth: Decodable {
            let accessToken: String?
        }
        let claudeAiOauth: OAuth?
    }

    private struct UsageResponse: Decodable {
        struct Window: Decodable {
            let utilization: Double
            let resets_at: String?
        }
        let five_hour: Window?
        let seven_day: Window?
    }

    func fetchLimits(for account: UsageAccount) async throws -> [UsageWindowReading] {
        guard let token = readAccessToken(), !token.isEmpty else {
            throw SourceError.missingCredentials
        }
        var req = URLRequest(url: URL(string: "https://api.anthropic.com/api/oauth/usage")!)
        req.timeoutInterval = 8
        req.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        req.setValue("oauth-2025-04-20", forHTTPHeaderField: "anthropic-beta")
        req.setValue("claude-code/2.1.0", forHTTPHeaderField: "User-Agent")

        let (data, response) = try await URLSession.shared.data(for: req)
        if let http = response as? HTTPURLResponse, !(200..<300).contains(http.statusCode) {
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

    private func readAccessToken() -> String? {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: "Claude Code-credentials",
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]
        var result: AnyObject?
        guard SecItemCopyMatching(query as CFDictionary, &result) == errSecSuccess,
              let data = result as? Data,
              let creds = try? JSONDecoder().decode(CredentialsFile.self, from: data) else {
            return nil
        }
        return creds.claudeAiOauth?.accessToken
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

    private static func row(from line: AIUsageLine, now: Date) -> AIUsageRow {
        var row = AIUsageRow(id: line.id, provider: line.provider, name: line.name, fraction: 0, detail: "",
                             isBetaSource: line.isBetaSource)
        switch line.value {
        case .tokens(let count, let resetsAt):
            row.tokens = count
            let future = resetsAt.flatMap { $0 > now ? $0 : nil }
            if let future {
                row.detail = "Resets in \(duration(future.timeIntervalSince(now)))"
            } else {
                row.detail = "No session running"
            }
            let spoken = TokenFormat.spoken(count)
            var a11y = "\(spoken) used in this 5-hour session"
            if let future {
                a11y += ", resets in \(PrayerFormat.spoken(future.timeIntervalSince(now)))"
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
