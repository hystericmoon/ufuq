import Foundation
import UfuqCore

enum AppSettings {
    /// Open the expanded panel when the pointer enters the notch. Default off.
    static let hoverKey = "hoverToOpen"

    static var hoverEnabled: Bool {
        UserDefaults.standard.bool(forKey: hoverKey)
    }

    /// Show an island on every display, not only the notch display. Default on.
    static let allDisplaysKey = "islandOnAllDisplays"

    static var allDisplays: Bool {
        UserDefaults.standard.object(forKey: allDisplaysKey) as? Bool ?? true
    }

    /// Share usage and agent status with a paired phone on the local network. Default off.
    static let syncKey = "shareWithPhone"

    static var syncEnabled: Bool {
        UserDefaults.standard.bool(forKey: syncKey)
    }

    /// Automatically beam non-sensitive Mac clipboard text to the paired phone. Default on when sync is on.
    static let autoSyncClipboardKey = "autoSyncClipboard"

    static var autoSyncClipboard: Bool {
        UserDefaults.standard.object(forKey: autoSyncClipboardKey) as? Bool ?? true
    }

    /// Show system HUDs (volume, brightness, keyboard backlight) as a notch capsule. Default on.
    static let hudKey = "systemHUDsEnabled"

    static var hudEnabled: Bool {
        UserDefaults.standard.object(forKey: hudKey) as? Bool ?? true
    }

    /// Intercept volume and brightness keys so the native macOS HUD stays hidden. Default off (opt-in Accessibility).
    static let replaceMacOSHUDKey = "replaceMacOSHUDEnabled"

    static var replaceMacOSHUD: Bool {
        UserDefaults.standard.bool(forKey: replaceMacOSHUDKey)
    }

    /// Keep recent text copies in memory in the Clipboard tile. Default on.
    static let clipboardKey = "clipboardHistoryEnabled"

    static var clipboardEnabled: Bool {
        UserDefaults.standard.object(forKey: clipboardKey) as? Bool ?? true
    }

    /// Show upcoming Calendar meetings and Join links. Default on (reads only once permission is granted).
    static let calendarKey = "calendarMeetingsEnabled"

    static var calendarEnabled: Bool {
        UserDefaults.standard.object(forKey: calendarKey) as? Bool ?? true
    }

    /// Show live mic and camera indicators in the Meetings tile. Default on.
    static let meetingDevicesKey = "meetingDeviceStatusEnabled"

    static var meetingDevicesEnabled: Bool {
        UserDefaults.standard.object(forKey: meetingDevicesKey) as? Bool ?? true
    }

    /// Automatically run the configured Focus Shortcut during active video meetings. Default off.
    static let autoDNDKey = "autoDNDEnabled"

    static var autoDNDEnabled: Bool {
        UserDefaults.standard.bool(forKey: autoDNDKey)
    }

    static let autoDNDShortcutKey = "autoDNDShortcutName"

    static var autoDNDShortcutName: String {
        UserDefaults.standard.string(forKey: autoDNDShortcutKey) ?? ""
    }

    static let accentKey = "appearanceAccent"
    static let glassStyleKey = "appearanceGlassStyle"
    static let glassAmountKey = "appearanceGlassAmount"
    static let shapeStyleKey = "appearanceShapeStyle"
    static let widgetPreferencesKey = "bentoWidgetPreferences"
    static let prayerLocationKey = "prayerLocationRecord"
    static let prayerSettingsKey = "prayerCalculationSettings"
    static let prayerPreAdhanMinutesKey = "prayerPreAdhanMinutes"

    static var accent: UfuqAccent {
        let raw = UserDefaults.standard.string(forKey: accentKey) ?? ""
        return UfuqAccent(rawValue: raw) ?? .emerald
    }

    static var glassStyle: UfuqGlassStyle {
        let raw = UserDefaults.standard.string(forKey: glassStyleKey) ?? ""
        return UfuqGlassStyle(rawValue: raw) ?? .automatic
    }

    /// Registers defaults at app launch and migrates legacy `appearanceGlassStyle` once so
    /// SwiftUI views can read `@AppStorage(glassAmountKey)` without probing `UserDefaults` on every body evaluation.
    static func registerDefaults() {
        let defaults = UserDefaults.standard
        if defaults.object(forKey: glassAmountKey) == nil,
           defaults.object(forKey: glassStyleKey) != nil {
            defaults.set(UfuqGlassMix.defaultAmount(for: glassStyle), forKey: glassAmountKey)
        }
        defaults.register(defaults: [
            glassAmountKey: UfuqGlassMix.defaultAmount
        ])
    }

    /// Continuous Black (0.0) ↔ Liquid Glass (1.0) surface level.
    /// Falls back to migrating any legacy `appearanceGlassStyle` setting if unset.
    static var glassAmount: Double {
        get {
            if let value = UserDefaults.standard.object(forKey: glassAmountKey) as? Double {
                return UfuqGlassMix.clamp(value)
            }
            if UserDefaults.standard.object(forKey: glassStyleKey) != nil {
                return UfuqGlassMix.defaultAmount(for: glassStyle)
            }
            return UfuqGlassMix.defaultAmount
        }
        set {
            let clamped = UfuqGlassMix.clamp(newValue)
            UserDefaults.standard.set(clamped, forKey: glassAmountKey)
            let legacy: UfuqGlassStyle
            if UfuqGlassMix.isSolid(clamped) {
                legacy = .solid
            } else if clamped < 0.55 {
                legacy = .frosted
            } else {
                legacy = .automatic
            }
            UserDefaults.standard.set(legacy.rawValue, forKey: glassStyleKey)
        }
    }

    static var shapeStyle: UfuqShapeStyle {
        let raw = UserDefaults.standard.string(forKey: shapeStyleKey) ?? ""
        return UfuqShapeStyle(rawValue: raw) ?? .standard
    }

    static var widgetPreferences: BentoWidgetPreferences {
        get {
            guard let data = UserDefaults.standard.data(forKey: widgetPreferencesKey),
                  let decoded = BentoWidgetPreferences.decodeJSON(data) else {
                return .default
            }
            return decoded
        }
        set {
            if let data = newValue.encodeJSON() {
                UserDefaults.standard.set(data, forKey: widgetPreferencesKey)
            }
        }
    }

    static var prayerLocationRecord: PrayerLocationRecord {
        get {
            guard let data = UserDefaults.standard.data(forKey: prayerLocationKey),
                  let decoded = try? JSONDecoder().decode(PrayerLocationRecord.self, from: data) else {
                return PrayerLocationRecord(from: defaultLocation)
            }
            return decoded
        }
        set {
            if let data = try? JSONEncoder().encode(newValue) {
                UserDefaults.standard.set(data, forKey: prayerLocationKey)
            }
        }
    }

    static var prayerLocation: PrayerLocation {
        prayerLocationRecord.toLocation()
    }

    static var prayerSettings: CalculationSettings {
        get {
            guard let data = UserDefaults.standard.data(forKey: prayerSettingsKey),
                  let decoded = try? JSONDecoder().decode(CalculationSettings.self, from: data) else {
                return CalculationSettings()
            }
            return decoded
        }
        set {
            if let data = try? JSONEncoder().encode(newValue) {
                UserDefaults.standard.set(data, forKey: prayerSettingsKey)
            }
        }
    }

    static var prayerPreAdhanMinutes: Int {
        get {
            if let value = UserDefaults.standard.object(forKey: prayerPreAdhanMinutesKey) as? Int {
                return max(0, min(60, value))
            }
            return Int(PrayerPeeks.defaultLead / 60)
        }
        set {
            UserDefaults.standard.set(max(0, min(60, newValue)), forKey: prayerPreAdhanMinutesKey)
        }
    }

    static var prayerPreAdhanLead: TimeInterval {
        TimeInterval(prayerPreAdhanMinutes * 60)
    }

    static let systemStatsKey = "systemStatsEnabled"
    static var systemStatsEnabled: Bool {
        UserDefaults.standard.object(forKey: systemStatsKey) as? Bool ?? true
    }

    static let downloadsKey = "downloadsMonitorEnabled"
    static var downloadsEnabled: Bool {
        UserDefaults.standard.object(forKey: downloadsKey) as? Bool ?? true
    }

    static let audioAccessoryKey = "audioAccessoryEnabled"
    static var audioAccessoryEnabled: Bool {
        UserDefaults.standard.object(forKey: audioAccessoryKey) as? Bool ?? true
    }

    static let onboardingDoneKey = "hasCompletedOnboarding"
    static var hasCompletedOnboarding: Bool {
        get { UserDefaults.standard.bool(forKey: onboardingDoneKey) }
        set { UserDefaults.standard.set(newValue, forKey: onboardingDoneKey) }
    }

    /// Opt-in live Claude 5h/Weekly % limits using a privately stored token (never prompts Keychain in background).
    static let claudeLiveLimitsKey = "claudeLiveLimitsEnabled"
    static var claudeLiveLimitsEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: claudeLiveLimitsKey) }
        set { UserDefaults.standard.set(newValue, forKey: claudeLiveLimitsKey) }
    }

    static let claudeLiveLimitsStatusKey = "claudeLiveLimitsStatus"
    static var claudeLiveLimitsStatus: String? {
        get { UserDefaults.standard.string(forKey: claudeLiveLimitsStatusKey) }
        set {
            if let newValue {
                UserDefaults.standard.set(newValue, forKey: claudeLiveLimitsStatusKey)
            } else {
                UserDefaults.standard.removeObject(forKey: claudeLiveLimitsStatusKey)
            }
        }
    }

    static let hapticsKey = "hapticsEnabled"
    static var hapticsEnabled: Bool {
        get { UserDefaults.standard.object(forKey: hapticsKey) as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: hapticsKey) }
    }

    static let microSoundsKey = "microSoundsEnabled"
    static var microSoundsEnabled: Bool {
        get { UserDefaults.standard.bool(forKey: microSoundsKey) }
        set { UserDefaults.standard.set(newValue, forKey: microSoundsKey) }
    }

    static let microSoundVolumeKey = "microSoundVolume"
    static var microSoundVolume: Double {
        get {
            guard let raw = UserDefaults.standard.object(forKey: microSoundVolumeKey) as? Double else {
                return FeedbackEngine.defaultVolume
            }
            return FeedbackEngine.clampVolume(raw)
        }
        set {
            UserDefaults.standard.set(FeedbackEngine.clampVolume(newValue), forKey: microSoundVolumeKey)
        }
    }

    /// Sparkle keeps its own automatic-check preference; this only names the feed host
    /// shown in the privacy line in Settings.
    static let updateDisclosure = "Ufuq contacts GitHub to check for new versions."

    /// Jakarta, the default until the prayer settings arrive.
    static let defaultLocation = PrayerLocation(
        name: "Jakarta", latitude: -6.2088, longitude: 106.8456,
        timeZone: TimeZone(identifier: "Asia/Jakarta") ?? TimeZone(secondsFromGMT: 7 * 3600) ?? .current)
}
