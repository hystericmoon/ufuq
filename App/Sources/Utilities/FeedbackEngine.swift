import AppKit
import Foundation

enum FeedbackEvent: String, CaseIterable, Sendable {
    case notchOpen
    case notchClose
    case fileDrop
    case peekAlert
    case criticalAlert
    case widgetToggle
    case mediaTap
}

struct FeedbackSpec: Equatable, Sendable {
    let hapticPattern: NSHapticFeedbackManager.FeedbackPattern
    let soundName: String
    let volumeScale: Float
}

/// Subtle trackpad haptics and macOS micro-sounds for notch gestures, drops, and taps.
@MainActor
final class FeedbackEngine {
    static let shared = FeedbackEngine()

    nonisolated static let defaultVolume: Double = 0.35
    nonisolated static let minVolume: Double = 0.1
    nonisolated static let maxVolume: Double = 1.0
    static let minInterval: TimeInterval = 0.045

    private let hapticsEnabledProvider: () -> Bool
    private let soundsEnabledProvider: () -> Bool
    private let volumeProvider: () -> Double
    private let hapticPerformer: (NSHapticFeedbackManager.FeedbackPattern) -> Void
    private let soundPlayer: (String, Float) -> Void
    private let nowProvider: () -> Date

    private var lastFired: [FeedbackEvent: Date] = [:]
    private static var soundCache: [String: NSSound] = [:]

    init(
        hapticsEnabledProvider: @escaping () -> Bool = { AppSettings.hapticsEnabled },
        soundsEnabledProvider: @escaping () -> Bool = { AppSettings.microSoundsEnabled },
        volumeProvider: @escaping () -> Double = { AppSettings.microSoundVolume },
        hapticPerformer: @escaping (NSHapticFeedbackManager.FeedbackPattern) -> Void = FeedbackEngine.defaultPerformHaptic,
        soundPlayer: @escaping (String, Float) -> Void = FeedbackEngine.defaultPlaySound,
        nowProvider: @escaping () -> Date = Date.init
    ) {
        self.hapticsEnabledProvider = hapticsEnabledProvider
        self.soundsEnabledProvider = soundsEnabledProvider
        self.volumeProvider = volumeProvider
        self.hapticPerformer = hapticPerformer
        self.soundPlayer = soundPlayer
        self.nowProvider = nowProvider
    }

    nonisolated static func spec(for event: FeedbackEvent) -> FeedbackSpec {
        switch event {
        case .notchOpen:
            return FeedbackSpec(hapticPattern: .alignment, soundName: "Tink", volumeScale: 0.75)
        case .notchClose:
            return FeedbackSpec(hapticPattern: .generic, soundName: "Pop", volumeScale: 0.65)
        case .fileDrop:
            return FeedbackSpec(hapticPattern: .levelChange, soundName: "Bottle", volumeScale: 0.85)
        case .peekAlert:
            return FeedbackSpec(hapticPattern: .generic, soundName: "Glass", volumeScale: 0.80)
        case .criticalAlert:
            return FeedbackSpec(hapticPattern: .levelChange, soundName: "Ping", volumeScale: 1.0)
        case .widgetToggle:
            return FeedbackSpec(hapticPattern: .alignment, soundName: "Tink", volumeScale: 0.60)
        case .mediaTap:
            return FeedbackSpec(hapticPattern: .generic, soundName: "Pop", volumeScale: 0.55)
        }
    }

    nonisolated static func clampVolume(_ value: Double) -> Double {
        guard value.isFinite else { return defaultVolume }
        return min(maxVolume, max(minVolume, value))
    }

    nonisolated static func effectiveVolume(base: Double, event: FeedbackEvent) -> Float {
        let scaled = Float(clampVolume(base)) * spec(for: event).volumeScale
        return min(1.0, max(0.0, scaled))
    }

    func trigger(_ event: FeedbackEvent, force: Bool = false) {
        let doHaptics = hapticsEnabledProvider()
        let doSounds = soundsEnabledProvider()
        guard doHaptics || doSounds else { return }

        let now = nowProvider()
        if !force, let last = lastFired[event], now.timeIntervalSince(last) < Self.minInterval {
            return
        }
        lastFired[event] = now

        let spec = Self.spec(for: event)
        if doHaptics {
            hapticPerformer(spec.hapticPattern)
        }
        if doSounds {
            let volume = Self.effectiveVolume(base: volumeProvider(), event: event)
            soundPlayer(spec.soundName, volume)
        }
    }

    private static var isUnderTest: Bool {
        ProcessInfo.processInfo.environment["XCTestConfigurationFilePath"] != nil
    }

    private static func defaultPerformHaptic(_ pattern: NSHapticFeedbackManager.FeedbackPattern) {
        guard !isUnderTest else { return }
        NSHapticFeedbackManager.defaultPerformer.perform(pattern, performanceTime: .default)
    }

    private static func defaultPlaySound(named name: String, volume: Float) {
        guard !isUnderTest else { return }
        let sound: NSSound?
        if let cached = soundCache[name] {
            sound = cached.copy() as? NSSound ?? cached
        } else if let fileSound = NSSound(contentsOfFile: "/System/Library/Sounds/\(name).aiff", byReference: true) {
            soundCache[name] = fileSound
            sound = fileSound.copy() as? NSSound ?? fileSound
        } else if let namedSound = NSSound(named: NSSound.Name(name)) {
            soundCache[name] = namedSound
            sound = namedSound.copy() as? NSSound ?? namedSound
        } else {
            sound = nil
        }
        guard let sound else { return }
        sound.volume = volume
        sound.play()
    }
}
