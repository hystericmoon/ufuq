import AppKit
import ApplicationServices
import AudioToolbox
import CoreAudio
import CoreGraphics
import Foundation
import ObjectiveC
import UfuqCore

/// Monitors system volume (CoreAudio), display brightness (DisplayServices), and keyboard
/// backlight (CoreBrightness) without requiring Accessibility permissions.
@MainActor
final class SystemHUDMonitor {
    var onReading: ((HUDReading) -> Void)?

    private var tracker = HUDStateTracker()
    private var timer: Timer?
    private var systemEventMonitor: Any?
    private var keyTap: CFMachPort?
    private var keyTapSource: CFRunLoopSource?
    private var defaultsObserver: NSObjectProtocol?
    private var wakeObserver: NSObjectProtocol?
    private var lastBrightnessKeyAt: Date = .distantPast
    private var lastKeyboardKeyAt: Date = .distantPast
    private var defaultDeviceID: AudioDeviceID = kAudioObjectUnknown
    private var defaultDeviceListener: AudioObjectPropertyListenerBlock?
    private var devicePropertyListener: AudioObjectPropertyListenerBlock?
    private var hasActiveVolumeListener = false

    private static let fastPollWindow: TimeInterval = 2.5

    private typealias DisplayServicesGetBrightnessFn = @convention(c) (CGDirectDisplayID, UnsafeMutablePointer<Float>) -> Int32
    private typealias DisplayServicesSetBrightnessFn = @convention(c) (CGDirectDisplayID, Float) -> Int32
    private typealias KeyboardBrightnessGetterIMP = @convention(c) (AnyObject, Selector, UInt64) -> Float
    private typealias KeyboardBrightnessSetterIMP = @convention(c) (AnyObject, Selector, Float, UInt64) -> Bool

    private lazy var displayServicesHandle: UnsafeMutableRawPointer? = {
        dlopen("/System/Library/PrivateFrameworks/DisplayServices.framework/DisplayServices", RTLD_LAZY)
    }()

    private lazy var displayServicesGetBrightness: DisplayServicesGetBrightnessFn? = {
        guard let handle = displayServicesHandle,
              let sym = dlsym(handle, "DisplayServicesGetBrightness") else { return nil }
        return unsafeBitCast(sym, to: DisplayServicesGetBrightnessFn.self)
    }()

    private lazy var displayServicesSetBrightness: DisplayServicesSetBrightnessFn? = {
        guard let handle = displayServicesHandle,
              let sym = dlsym(handle, "DisplayServicesSetBrightness") else { return nil }
        return unsafeBitCast(sym, to: DisplayServicesSetBrightnessFn.self)
    }()

    private lazy var keyboardBrightnessClient: AnyObject? = {
        dlopen("/System/Library/PrivateFrameworks/CoreBrightness.framework/CoreBrightness", RTLD_LAZY)
        guard let cls = NSClassFromString("KeyboardBrightnessClient") as? NSObject.Type else { return nil }
        return cls.init()
    }()

    private static let keyboardBrightnessGetterSelector = NSSelectorFromString("brightnessForKeyboard:")
    private static let keyboardBrightnessSetterSelector = NSSelectorFromString("setBrightness:forKeyboard:")

    private lazy var keyboardBrightnessGetterIMP: KeyboardBrightnessGetterIMP? = {
        guard let client = keyboardBrightnessClient,
              client.responds(to: Self.keyboardBrightnessGetterSelector),
              let cls: AnyClass = object_getClass(client),
              let method = class_getInstanceMethod(cls, Self.keyboardBrightnessGetterSelector) else {
            return nil
        }
        return unsafeBitCast(method_getImplementation(method), to: KeyboardBrightnessGetterIMP.self)
    }()

    private lazy var keyboardBrightnessSetterIMP: KeyboardBrightnessSetterIMP? = {
        guard let client = keyboardBrightnessClient,
              client.responds(to: Self.keyboardBrightnessSetterSelector),
              let cls: AnyClass = object_getClass(client),
              let method = class_getInstanceMethod(cls, Self.keyboardBrightnessSetterSelector) else {
            return nil
        }
        return unsafeBitCast(method_getImplementation(method), to: KeyboardBrightnessSetterIMP.self)
    }()

    static var isAccessibilityTrusted: Bool {
        AXIsProcessTrusted()
    }

    static func requestAccessibilityPrompt() {
        let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(options)
    }

    static func openAccessibilitySettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
            NSWorkspace.shared.open(url)
        }
    }

    func start() {
        stop()
        let now = Date()
        if let vol = readVolume(at: now) { _ = tracker.ingest(vol) }
        if let bright = readBrightness(at: now) { _ = tracker.ingest(bright) }
        if let kbd = readKeyboardBacklight(at: now) { _ = tracker.ingest(kbd) }

        registerCoreAudioListeners()
        registerSystemKeyMonitor()
        defaultsObserver = NotificationCenter.default.addObserver(
            forName: UserDefaults.didChangeNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.handleSettingsOrWake() }
        }
        wakeObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didWakeNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.handleSettingsOrWake() }
        }
        syncKeyInterceptor()
    }

    func stop() {
        stopFastPollTimer()
        if let defaultsObserver {
            NotificationCenter.default.removeObserver(defaultsObserver)
            self.defaultsObserver = nil
        }
        if let wakeObserver {
            NSWorkspace.shared.notificationCenter.removeObserver(wakeObserver)
            self.wakeObserver = nil
        }
        disableKeyInterceptor()
        if let systemEventMonitor {
            NSEvent.removeMonitor(systemEventMonitor)
            self.systemEventMonitor = nil
        }
        unregisterCoreAudioListeners()
    }

    private func handleSettingsOrWake() {
        syncKeyInterceptor()
        if !AppSettings.hudEnabled {
            stopFastPollTimer()
        }
    }

    private func startFastPollTimerIfNeeded() {
        guard AppSettings.hudEnabled, timer == nil else { return }
        let timer = Timer(timeInterval: 0.35, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.poll() }
        }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    private func stopFastPollTimer() {
        timer?.invalidate()
        timer = nil
    }

    private func poll() {
        guard AppSettings.hudEnabled else {
            stopFastPollTimer()
            return
        }
        let now = Date()
        if !hasActiveVolumeListener, let vol = readVolume(at: now), let event = tracker.ingest(vol) {
            onReading?(event)
        }
        let brightnessAge = now.timeIntervalSince(lastBrightnessKeyAt)
        let keyboardAge = now.timeIntervalSince(lastKeyboardKeyAt)
        let inFastWindow = brightnessAge <= Self.fastPollWindow || keyboardAge <= Self.fastPollWindow
        if inFastWindow {
            let dragAge = CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: .leftMouseDragged)
            let clickAge = CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: .leftMouseDown)
            if brightnessAge <= Self.fastPollWindow, let bright = readBrightness(at: now) {
                let delta = bright.level - (tracker.baseline(for: .brightness)?.level ?? bright.level)
                let userInitiated = HUDBrightnessGate.shouldShow(
                    delta: delta,
                    keyAge: brightnessAge,
                    dragAge: dragAge,
                    clickAge: clickAge
                )
                if let event = tracker.ingest(bright, userInitiated: userInitiated) {
                    onReading?(event)
                }
            }
            if keyboardAge <= Self.fastPollWindow, let kbd = readKeyboardBacklight(at: now) {
                let delta = kbd.level - (tracker.baseline(for: .keyboardBacklight)?.level ?? kbd.level)
                let userInitiated = HUDBrightnessGate.shouldShow(
                    kind: .keyboardBacklight,
                    delta: delta,
                    keyAge: keyboardAge,
                    dragAge: dragAge,
                    clickAge: clickAge
                )
                if let event = tracker.ingest(kbd, userInitiated: userInitiated) {
                    onReading?(event)
                }
            }
        } else if hasActiveVolumeListener {
            stopFastPollTimer()
        }
    }

    private func registerSystemKeyMonitor() {
        systemEventMonitor = NSEvent.addGlobalMonitorForEvents(matching: .systemDefined) { [weak self] event in
            // NX_SUBTYPE_AUX_CONTROL_BUTTONS == 8
            guard event.subtype.rawValue == 8 else { return }
            let keyCode = (event.data1 & 0xFFFF0000) >> 16
            let keyState = (event.data1 & 0x0000FF00) >> 8
            guard keyState == 0x0A || keyState == 0x0B else { return }
            Task { @MainActor [weak self] in
                guard let self, AppSettings.hudEnabled else { return }
                let now = Date()
                // NX_KEYTYPE_BRIGHTNESS_UP = 2, DOWN = 3; ILLUMINATION_UP = 21, DOWN = 22
                if keyCode == 2 || keyCode == 3 {
                    self.lastBrightnessKeyAt = now
                    self.startFastPollTimerIfNeeded()
                } else if keyCode == 21 || keyCode == 22 {
                    self.lastKeyboardKeyAt = now
                    self.startFastPollTimerIfNeeded()
                }
            }
        }
    }

    private func handleVolumeCallback() {
        guard AppSettings.hudEnabled else { return }
        if let vol = readVolume(at: Date()), let event = tracker.ingest(vol) {
            onReading?(event)
        }
    }

    // MARK: - Native HUD Replacement (CGEventTap)

    private func syncKeyInterceptor() {
        let wantsTap = AppSettings.hudEnabled && AppSettings.replaceMacOSHUD && Self.isAccessibilityTrusted
        if wantsTap {
            if keyTap == nil {
                enableKeyInterceptor()
            } else if let keyTap, !CGEvent.tapIsEnabled(tap: keyTap) {
                CGEvent.tapEnable(tap: keyTap, enable: true)
            }
        } else if keyTap != nil {
            disableKeyInterceptor()
        }
    }

    private func enableKeyInterceptor() {
        guard keyTap == nil else { return }
        let mask = CGEventMask(1 << 14) // NX_SYSDEFINED
        let userInfo = Unmanaged.passUnretained(self).toOpaque()
        guard let tap = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: .defaultTap,
            eventsOfInterest: mask,
            callback: { _, type, event, refcon in
                guard let refcon else { return Unmanaged.passUnretained(event) }
                let monitor = Unmanaged<SystemHUDMonitor>.fromOpaque(refcon).takeUnretainedValue()
                if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
                    MainActor.assumeIsolated {
                        monitor.syncKeyInterceptor()
                    }
                    return Unmanaged.passUnretained(event)
                }
                guard type.rawValue == 14 else { return Unmanaged.passUnretained(event) }
                return MainActor.assumeIsolated {
                    monitor.processSystemDefinedEvent(event)
                }
            },
            userInfo: userInfo
        ) else {
            return
        }
        let source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
        keyTap = tap
        keyTapSource = source
    }

    private func disableKeyInterceptor() {
        if let tap = keyTap {
            CGEvent.tapEnable(tap: tap, enable: false)
            CFMachPortInvalidate(tap)
            keyTap = nil
        }
        if let source = keyTapSource {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes)
            keyTapSource = nil
        }
    }

    private func processSystemDefinedEvent(_ cgEvent: CGEvent) -> Unmanaged<CGEvent>? {
        guard AppSettings.hudEnabled,
              AppSettings.replaceMacOSHUD,
              let nsEvent = NSEvent(cgEvent: cgEvent),
              nsEvent.subtype.rawValue == 8 else {
            return Unmanaged.passUnretained(cgEvent)
        }
        let data1 = nsEvent.data1
        let keyCode = (data1 & 0xFFFF0000) >> 16
        let keyFlags = data1 & 0x0000FFFF
        let keyState = (keyFlags & 0xFF00) >> 8
        let isRepeat = (keyFlags & 0x1) != 0

        guard keyState == 0x0A || keyState == 0x0B else {
            return Unmanaged.passUnretained(cgEvent)
        }
        guard canInterceptKey(keyCode: keyCode) else {
            return Unmanaged.passUnretained(cgEvent)
        }
        if keyState == 0x0A {
            let fine = nsEvent.modifierFlags.contains([.option, .shift])
            if !handleInterceptedKey(keyCode: keyCode, isRepeat: isRepeat, fine: fine) {
                return Unmanaged.passUnretained(cgEvent)
            }
        }
        return nil
    }

    private func canInterceptKey(keyCode: Int) -> Bool {
        switch keyCode {
        case 0, 1, 7: // Sound up, down, mute
            return SystemAudioControl.readVolumeAndMute() != nil
        case 2, 3: // Display brightness up, down
            return displayServicesGetBrightness != nil && displayServicesSetBrightness != nil
                && readBrightness(at: Date()) != nil
        case 21, 22: // Keyboard illumination up, down
            return readKeyboardBacklight(at: Date()) != nil
        default:
            return false
        }
    }

    private func handleInterceptedKey(keyCode: Int, isRepeat: Bool, fine: Bool) -> Bool {
        let step = fine ? (1.0 / 64.0) : (1.0 / 16.0)
        let now = Date()
        switch keyCode {
        case 0, 1:
            guard let current = SystemAudioControl.readVolumeAndMute() else { return false }
            let delta = keyCode == 0 ? step : -step
            let next = min(1.0, max(0.0, current.volume + delta))
            guard SystemAudioControl.setVolume(next) else { return false }
            if let reading = readVolume(at: now), let event = tracker.ingest(reading) {
                onReading?(event)
            }
            return true
        case 7:
            if isRepeat { return true }
            guard SystemAudioControl.toggleMute() != nil else { return false }
            if let reading = readVolume(at: now), let event = tracker.ingest(reading) {
                onReading?(event)
            }
            return true
        case 2, 3:
            lastBrightnessKeyAt = now
            guard let current = readBrightness(at: now),
                  let setFn = displayServicesSetBrightness else { return false }
            let delta = keyCode == 2 ? step : -step
            let next = Float(min(1.0, max(0.0, current.level + delta)))
            guard setFn(CGMainDisplayID(), next) == 0 else { return false }
            if let reading = readBrightness(at: now),
               let event = tracker.ingest(reading, userInitiated: true) {
                onReading?(event)
            }
            return true
        case 21, 22:
            lastKeyboardKeyAt = now
            guard let current = readKeyboardBacklight(at: now) else { return false }
            let delta = keyCode == 21 ? step : -step
            let next = Float(min(1.0, max(0.0, current.level + delta)))
            guard setKeyboardBacklight(next) else { return false }
            if let reading = readKeyboardBacklight(at: now),
               let event = tracker.ingest(reading, userInitiated: true) {
                onReading?(event)
            }
            return true
        default:
            return false
        }
    }

    private func setKeyboardBacklight(_ level: Float) -> Bool {
        guard let client = keyboardBrightnessClient,
              let imp = keyboardBrightnessSetterIMP else {
            return false
        }
        return imp(client, Self.keyboardBrightnessSetterSelector, level, 1)
    }

    // MARK: - Readers

    private func readVolume(at now: Date) -> HUDReading? {
        let device = currentDefaultOutputDevice()
        guard device != kAudioObjectUnknown else { return nil }

        var volume: Float32 = 0
        var volSize = UInt32(MemoryLayout<Float32>.size)
        var volAddr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwareServiceDeviceProperty_VirtualMainVolume,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        guard AudioObjectHasProperty(device, &volAddr),
              AudioObjectGetPropertyData(device, &volAddr, 0, nil, &volSize, &volume) == noErr else {
            return nil
        }

        var muted: UInt32 = 0
        var muteSize = UInt32(MemoryLayout<UInt32>.size)
        var muteAddr = AudioObjectPropertyAddress(
            mSelector: kAudioDevicePropertyMute,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        let hasMute = AudioObjectHasProperty(device, &muteAddr)
            && AudioObjectGetPropertyData(device, &muteAddr, 0, nil, &muteSize, &muted) == noErr

        return HUDReading(
            kind: .volume,
            level: Double(volume),
            isMuted: hasMute && muted != 0,
            timestamp: now
        )
    }

    private func readBrightness(at now: Date) -> HUDReading? {
        guard let fn = displayServicesGetBrightness else { return nil }
        var level: Float = 0
        let status = fn(CGMainDisplayID(), &level)
        guard status == 0, level.isFinite else { return nil }
        return HUDReading(kind: .brightness, level: Double(level), timestamp: now)
    }

    private func readKeyboardBacklight(at now: Date) -> HUDReading? {
        guard let client = keyboardBrightnessClient,
              let imp = keyboardBrightnessGetterIMP else {
            return nil
        }
        let level = imp(client, Self.keyboardBrightnessGetterSelector, 1)
        guard level.isFinite, level >= 0 else { return nil }
        return HUDReading(kind: .keyboardBacklight, level: Double(level), timestamp: now)
    }

    // MARK: - CoreAudio Listeners

    private func currentDefaultOutputDevice() -> AudioDeviceID {
        var device = kAudioObjectUnknown
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDefaultOutputDevice,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: kAudioObjectPropertyElementMain
        )
        let status = AudioObjectGetPropertyData(
            AudioObjectID(kAudioObjectSystemObject),
            &addr, 0, nil, &size, &device
        )
        return status == noErr ? device : kAudioObjectUnknown
    }

    private func registerCoreAudioListeners() {
        var defaultAddr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDefaultOutputDevice,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: kAudioObjectPropertyElementMain
        )
        let defaultBlock: AudioObjectPropertyListenerBlock = { [weak self] _, _ in
            Task { @MainActor [weak self] in
                self?.rebindDeviceListeners()
                self?.handleVolumeCallback()
            }
        }
        defaultDeviceListener = defaultBlock
        AudioObjectAddPropertyListenerBlock(
            AudioObjectID(kAudioObjectSystemObject),
            &defaultAddr,
            DispatchQueue.main,
            defaultBlock
        )
        rebindDeviceListeners()
    }

    private func rebindDeviceListeners() {
        unregisterDeviceListeners()
        let device = currentDefaultOutputDevice()
        guard device != kAudioObjectUnknown else {
            hasActiveVolumeListener = false
            return
        }
        defaultDeviceID = device

        let block: AudioObjectPropertyListenerBlock = { [weak self] _, _ in
            Task { @MainActor [weak self] in
                self?.handleVolumeCallback()
            }
        }
        devicePropertyListener = block

        var volAddr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwareServiceDeviceProperty_VirtualMainVolume,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        let volStatus = AudioObjectAddPropertyListenerBlock(device, &volAddr, DispatchQueue.main, block)

        var muteAddr = AudioObjectPropertyAddress(
            mSelector: kAudioDevicePropertyMute,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        _ = AudioObjectAddPropertyListenerBlock(device, &muteAddr, DispatchQueue.main, block)
        hasActiveVolumeListener = (volStatus == noErr)
    }

    private func unregisterCoreAudioListeners() {
        unregisterDeviceListeners()
        if let block = defaultDeviceListener {
            var defaultAddr = AudioObjectPropertyAddress(
                mSelector: kAudioHardwarePropertyDefaultOutputDevice,
                mScope: kAudioObjectPropertyScopeGlobal,
                mElement: kAudioObjectPropertyElementMain
            )
            AudioObjectRemovePropertyListenerBlock(
                AudioObjectID(kAudioObjectSystemObject),
                &defaultAddr,
                DispatchQueue.main,
                block
            )
            defaultDeviceListener = nil
        }
    }

    private func unregisterDeviceListeners() {
        hasActiveVolumeListener = false
        guard defaultDeviceID != kAudioObjectUnknown, let block = devicePropertyListener else { return }
        var volAddr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwareServiceDeviceProperty_VirtualMainVolume,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        AudioObjectRemovePropertyListenerBlock(defaultDeviceID, &volAddr, DispatchQueue.main, block)

        var muteAddr = AudioObjectPropertyAddress(
            mSelector: kAudioDevicePropertyMute,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        AudioObjectRemovePropertyListenerBlock(defaultDeviceID, &muteAddr, DispatchQueue.main, block)
        defaultDeviceID = kAudioObjectUnknown
        devicePropertyListener = nil
    }
}

/// Reads and updates macOS default output volume and mute state via CoreAudio.
enum SystemAudioControl {
    private static var lastNonZeroVolume: Float32 = 0.5

    static func defaultOutputDevice() -> AudioDeviceID {
        var device = kAudioObjectUnknown
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDefaultOutputDevice,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: kAudioObjectPropertyElementMain
        )
        let status = AudioObjectGetPropertyData(
            AudioObjectID(kAudioObjectSystemObject),
            &addr, 0, nil, &size, &device
        )
        return status == noErr ? device : kAudioObjectUnknown
    }

    static func readVolumeAndMute() -> (volume: Double, isMuted: Bool)? {
        let device = defaultOutputDevice()
        guard device != kAudioObjectUnknown else { return nil }

        var volume: Float32 = 0
        var volSize = UInt32(MemoryLayout<Float32>.size)
        var volAddr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwareServiceDeviceProperty_VirtualMainVolume,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        guard AudioObjectHasProperty(device, &volAddr),
              AudioObjectGetPropertyData(device, &volAddr, 0, nil, &volSize, &volume) == noErr else {
            return nil
        }

        var muted: UInt32 = 0
        var muteSize = UInt32(MemoryLayout<UInt32>.size)
        var muteAddr = AudioObjectPropertyAddress(
            mSelector: kAudioDevicePropertyMute,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        let hasMute = AudioObjectHasProperty(device, &muteAddr)
            && AudioObjectGetPropertyData(device, &muteAddr, 0, nil, &muteSize, &muted) == noErr

        let isMuted = hasMute ? (muted != 0) : (volume <= 0.001)
        if volume > 0.01 { lastNonZeroVolume = volume }
        return (Double(min(max(volume, 0), 1)), isMuted)
    }

    @discardableResult
    static func setVolume(_ level: Double) -> Bool {
        let device = defaultOutputDevice()
        guard device != kAudioObjectUnknown else { return false }

        var clamped = Float32(min(max(level, 0), 1))
        if clamped > 0.01 { lastNonZeroVolume = clamped }

        var volAddr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwareServiceDeviceProperty_VirtualMainVolume,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        guard AudioObjectHasProperty(device, &volAddr) else { return false }
        let volStatus = AudioObjectSetPropertyData(
            device, &volAddr, 0, nil, UInt32(MemoryLayout<Float32>.size), &clamped
        )

        var muteAddr = AudioObjectPropertyAddress(
            mSelector: kAudioDevicePropertyMute,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        if AudioObjectHasProperty(device, &muteAddr) {
            var muteVal: UInt32 = clamped <= 0.001 ? 1 : 0
            AudioObjectSetPropertyData(
                device, &muteAddr, 0, nil, UInt32(MemoryLayout<UInt32>.size), &muteVal
            )
        }
        return volStatus == noErr
    }

    @discardableResult
    static func toggleMute() -> Bool? {
        let device = defaultOutputDevice()
        guard device != kAudioObjectUnknown else { return nil }

        var muteAddr = AudioObjectPropertyAddress(
            mSelector: kAudioDevicePropertyMute,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
        var muted: UInt32 = 0
        var muteSize = UInt32(MemoryLayout<UInt32>.size)
        if AudioObjectHasProperty(device, &muteAddr),
           AudioObjectGetPropertyData(device, &muteAddr, 0, nil, &muteSize, &muted) == noErr {
            var next: UInt32 = muted == 0 ? 1 : 0
            let status = AudioObjectSetPropertyData(
                device, &muteAddr, 0, nil, UInt32(MemoryLayout<UInt32>.size), &next
            )
            return status == noErr ? (next != 0) : nil
        }

        // Fallback when output device exposes volume without a separate mute flag.
        guard let current = readVolumeAndMute() else { return nil }
        if current.volume > 0.001 {
            return setVolume(0) ? true : nil
        } else {
            return setVolume(Double(lastNonZeroVolume)) ? false : nil
        }
    }
}
