import AppKit
import Foundation
import UfuqCore

/// Spotify through AppleScript (the fallback when the adapter does not work). Scripts run on one
/// serial background queue, never on the main thread.
final class SpotifyNowPlayingSource: NowPlayingSource, @unchecked Sendable {
    let name = "Spotify"

    private let queue = DispatchQueue(label: "app.ufuq.spotify-applescript", qos: .utility)
    private var compiledScripts: [String: NSAppleScript] = [:]

    func selfTest() async -> Bool {
        !NSRunningApplication.runningApplications(withBundleIdentifier: "com.spotify.client").isEmpty
    }

    func snapshot() async throws -> NowPlaying? {
        let output = try await run(SpotifyAppleScriptParser.script, cacheable: true)
        return SpotifyAppleScriptParser.parse(output ?? "")
    }

    func send(_ command: NowPlayingCommand) async throws {
        let line: String
        let cacheable: Bool
        switch command {
        case .playPause:
            line = "playpause"
            cacheable = true
        case .next:
            line = "next track"
            cacheable = true
        case .previous:
            line = "previous track"
            cacheable = true
        case .seek(let seconds):
            line = "set player position to \(Int(max(0, seconds)))"
            cacheable = false
        }
        let script = """
        if application "Spotify" is running then
            tell application "Spotify" to \(line)
        end if
        """
        _ = try await run(script, cacheable: cacheable)
    }

    private struct ScriptError: Error {}

    private func run(_ source: String, cacheable: Bool) async throws -> String? {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<String?, Error>) in
            queue.async {
                let script: NSAppleScript
                if cacheable, let cached = self.compiledScripts[source] {
                    script = cached
                } else {
                    guard let compiled = NSAppleScript(source: source) else {
                        continuation.resume(throwing: ScriptError())
                        return
                    }
                    var compileError: NSDictionary?
                    compiled.compileAndReturnError(&compileError)
                    if compileError != nil {
                        continuation.resume(throwing: ScriptError())
                        return
                    }
                    if cacheable {
                        self.compiledScripts[source] = compiled
                    }
                    script = compiled
                }
                var error: NSDictionary?
                let result = script.executeAndReturnError(&error)
                if error != nil {
                    continuation.resume(throwing: ScriptError())
                } else {
                    continuation.resume(returning: result.stringValue)
                }
            }
        }
    }
}
