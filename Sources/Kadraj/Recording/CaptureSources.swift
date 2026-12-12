import Foundation
import CoreGraphics
import AVFoundation
import ScreenCaptureKit
import AppKit
import Combine
import Observation

/// What to record.
enum CaptureTarget: Hashable {
    case display(CGDirectDisplayID)
    case window(CGWindowID)
}

struct DisplayOption: Identifiable, Hashable {
    var id: CGDirectDisplayID
    var name: String          // e.g. "Yerleşik Ekran" / localized screen name
    var width: Int            // points
    var height: Int           // points
}

struct WindowOption: Identifiable, Hashable {
    var id: CGWindowID
    var title: String
    var appName: String
}

struct DeviceOption: Identifiable, Hashable {
    var id: String            // AVCaptureDevice.uniqueID
    var name: String
}

/// The camera or microphone chosen in the recorder panel. The choice stays while the device is not connected:
/// dropping it would make the next recording silent without a word. Once the device is back, it is simply used again.
struct DeviceChoice {
    /// AVCaptureDevice.uniqueID; empty = deliberately off.
    var id: String
    /// The device's name when it was last connected, to show it while it is absent.
    var lastKnownName: String
    /// The devices connected right now; nil while nobody has looked yet.
    var connected: [DeviceOption]?

    /// The chosen device, if it is connected.
    var device: DeviceOption? { connected?.first { $0.id == id } }

    var isMissing: Bool { !id.isEmpty && connected != nil && device == nil }

    /// The rows of the picker. The chosen device is always one of them, connected or not.
    func rows(unnamed: String) -> [DeviceOption] {
        var rows = connected ?? []
        if !id.isEmpty, device == nil {
            let name = lastKnownName.isEmpty ? unnamed : lastKnownName
            rows.append(DeviceOption(id: id, name: isMissing ? Self.missingTitle(name) : name))
        }
        return rows
    }

    /// "AirPods (bağlı değil)". The menu cuts off what does not fit, and that must not be the part that matters.
    private static func missingTitle(_ name: String) -> String {
        let short = name.count > 17 ? name.prefix(16).trimmingCharacters(in: .whitespaces) + "…" : name
        return String(localized: "\(short) (bağlı değil)")
    }

    /// What a recording is started with, missing or not: RecordingCoordinator asks before it goes on without it.
    var idForRecording: String? { id.isEmpty ? nil : id }

    /// The microphone to preselect on the very first launch; nil once a choice has been saved, which may be "off".
    /// There is no counterpart for the camera: its light must not come on before somebody has asked for it.
    static func firstLaunchMicrophone(hasSavedChoice: Bool, connected: [DeviceOption]) -> String? {
        hasSavedChoice ? nil : connected.first?.id ?? ""
    }
}

/// Lists displays / windows / cameras / microphones and handles permissions.
/// OWNER: recording-backend agent.
@MainActor
@Observable
final class CaptureSources {
    var displays: [DisplayOption] = []
    var windows: [WindowOption] = []
    var cameras: [DeviceOption] = []
    var microphones: [DeviceOption] = []
    /// false until `refreshDevices()` has run: up to then the two lists above say nothing.
    var devicesListed = false
    /// The user has refused Kadraj the microphone (or a policy on this Mac has).
    var microphoneDenied = false
    /// false when SCShareableContent failed (no Screen Recording permission)
    var screenPermissionGranted: Bool = true

    init() {}

    /// The cameras and microphones may have changed: one was plugged in or out, or the user comes back from
    /// System Settings, where the permissions are. RunLoop.main delivers in its default mode only, so never while
    /// a menu is open — its rows must not move under the pointer.
    static let deviceChanges = Publishers.MergeMany(
        [AVCaptureDevice.wasConnectedNotification, AVCaptureDevice.wasDisconnectedNotification,
         NSApplication.didBecomeActiveNotification].map { NotificationCenter.default.publisher(for: $0) }
    ).receive(on: RunLoop.main)

    /// Re-enumerates cameras and microphones (they can be listed without any permission).
    func refreshDevices() {
        cameras = Self.discoverCameras()
        microphones = Self.discoverMicrophones()
        devicesListed = true
        let access = AVCaptureDevice.authorizationStatus(for: .audio)
        microphoneDenied = access == .denied || access == .restricted
    }

    /// Re-enumerates displays and windows. Windows: only normal, on-screen, titled windows of other apps.
    func refresh() async {
        do {
            let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
            displays = Self.displayOptions(from: content.displays)
            windows = Self.windowOptions(from: content.windows)
            screenPermissionGranted = true
        } catch {
            // Most likely the Screen Recording permission is missing. Still show the connected screens
            // (from CoreGraphics) so the picker isn't empty; recording itself will explain the problem.
            screenPermissionGranted = false
            displays = Self.fallbackDisplayOptions()
            windows = []
        }
    }

    static func requestCameraAccess() async -> Bool {
        await requestAccess(for: .video, usageDescriptionKey: "NSCameraUsageDescription")
    }

    static func requestMicrophoneAccess() async -> Bool {
        await requestAccess(for: .audio, usageDescriptionKey: "NSMicrophoneUsageDescription")
    }

    /// Triggers the system prompt (CGRequestScreenCaptureAccess) and returns current state.
    @discardableResult static func requestScreenAccess() -> Bool {
        if CGPreflightScreenCaptureAccess() { return true }
        return CGRequestScreenCaptureAccess()
    }

    /// The pages of System Settings > Privacy & Security that Kadraj sends people to.
    enum PrivacyPane: String {
        case screenRecording = "Privacy_ScreenCapture"
        case camera = "Privacy_Camera"
        case microphone = "Privacy_Microphone"
        case keyboard = "Privacy_ListenEvent"
    }

    /// Opens System Settings > Privacy & Security at `pane`.
    static func openPrivacySettings(_ pane: PrivacyPane) {
        let candidates = [
            "x-apple.systempreferences:com.apple.preference.security?\(pane.rawValue)",
            "x-apple.systempreferences:com.apple.preference.security",
        ]
        for string in candidates {
            if let url = URL(string: string), NSWorkspace.shared.open(url) { return }
        }
    }

    /// Opens System Settings > Privacy & Security > Screen Recording.
    static func openScreenRecordingSettings() {
        openPrivacySettings(.screenRecording)
    }

    // MARK: - Permissions

    private static func requestAccess(for mediaType: AVMediaType, usageDescriptionKey: String) async -> Bool {
        switch AVCaptureDevice.authorizationStatus(for: mediaType) {
        case .authorized:
            return true
        case .notDetermined:
            // Without a usage description macOS terminates the process instead of asking,
            // e.g. when the binary runs outside of the Kadraj.app bundle.
            guard Bundle.main.object(forInfoDictionaryKey: usageDescriptionKey) != nil else { return false }
            return await AVCaptureDevice.requestAccess(for: mediaType)
        case .denied, .restricted:
            return false
        @unknown default:
            return false
        }
    }

    // MARK: - Displays

    private static func displayOptions(from scDisplays: [SCDisplay]) -> [DisplayOption] {
        let ids = scDisplays.map(\.displayID)
        let names = RecDisplayNames.names(for: ids)
        let byID = Dictionary(scDisplays.map { ($0.displayID, $0) }, uniquingKeysWith: { first, _ in first })
        return RecDisplayNames.ordered(ids).compactMap { id in
            guard let display = byID[id] else { return nil }
            return DisplayOption(id: id, name: names[id] ?? String(localized: "Ekran"), width: display.width, height: display.height)
        }
    }

    private static func fallbackDisplayOptions() -> [DisplayOption] {
        let ids = RecDisplayNames.activeDisplayIDs()
        let names = RecDisplayNames.names(for: ids)
        return RecDisplayNames.ordered(ids).map { id in
            let bounds = CGDisplayBounds(id)
            return DisplayOption(id: id, name: names[id] ?? String(localized: "Ekran"),
                                 width: Int(bounds.width.rounded()), height: Int(bounds.height.rounded()))
        }
    }

    // MARK: - Windows

    /// System UI processes whose layer-0 windows are not useful recording targets.
    private static let ignoredBundleIDs: Set<String> = [
        "com.apple.dock", "com.apple.WindowManager", "com.apple.controlcenter",
        "com.apple.notificationcenterui", "com.apple.systemuiserver", "com.apple.Spotlight",
        "com.apple.screencaptureui", "com.apple.wallpaper.agent", "com.apple.loginwindow",
    ]

    private static func windowOptions(from scWindows: [SCWindow]) -> [WindowOption] {
        let ownPID = getpid()
        let ownBundleID = Bundle.main.bundleIdentifier
        var seen = Set<CGWindowID>()
        var options: [WindowOption] = []
        for window in scWindows {
            guard window.windowLayer == 0, window.isOnScreen else { continue }
            guard window.frame.width >= 100, window.frame.height >= 100 else { continue }
            let title = (window.title ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            guard !title.isEmpty else { continue }
            guard let app = window.owningApplication else { continue }
            if app.processID == ownPID { continue }
            if let ownBundleID, app.bundleIdentifier == ownBundleID { continue }
            if ignoredBundleIDs.contains(app.bundleIdentifier) { continue }
            guard seen.insert(window.windowID).inserted else { continue }
            let appName = app.applicationName.trimmingCharacters(in: .whitespacesAndNewlines)
            options.append(WindowOption(id: window.windowID, title: title,
                                        appName: appName.isEmpty ? app.bundleIdentifier : appName))
        }
        return options.sorted { a, b in
            let byApp = a.appName.localizedStandardCompare(b.appName)
            if byApp != .orderedSame { return byApp == .orderedAscending }
            let byTitle = a.title.localizedStandardCompare(b.title)
            if byTitle != .orderedSame { return byTitle == .orderedAscending }
            return a.id < b.id
        }
    }

    // MARK: - Capture devices

    private static func discoverCameras() -> [DeviceOption] {
        var types: [AVCaptureDevice.DeviceType] = [.builtInWideAngleCamera, .external]
        // Continuity Camera devices only report their own type when the app opts in via Info.plist;
        // otherwise they show up as built-in / external cameras above.
        if Bundle.main.object(forInfoDictionaryKey: "NSCameraUseContinuityCameraDeviceType") as? Bool == true {
            types.append(.continuityCamera)
        }
        let devices = AVCaptureDevice.DiscoverySession(deviceTypes: types, mediaType: .video,
                                                       position: .unspecified).devices
        return deviceOptions(from: devices, preferred: AVCaptureDevice.default(for: .video))
    }

    private static func discoverMicrophones() -> [DeviceOption] {
        let devices = AVCaptureDevice.DiscoverySession(deviceTypes: [.microphone, .external], mediaType: .audio,
                                                       position: .unspecified).devices
        return deviceOptions(from: devices, preferred: AVCaptureDevice.default(for: .audio))
    }

    /// Unique, connected devices; the system default device first.
    private static func deviceOptions(from devices: [AVCaptureDevice], preferred: AVCaptureDevice?) -> [DeviceOption] {
        var seen = Set<String>()
        var options: [DeviceOption] = []
        for device in devices where device.isConnected {
            guard seen.insert(device.uniqueID).inserted else { continue }
            let name = device.localizedName.trimmingCharacters(in: .whitespacesAndNewlines)
            options.append(DeviceOption(id: device.uniqueID, name: name.isEmpty ? String(localized: "Aygıt") : name))
        }
        if let preferred, let index = options.firstIndex(where: { $0.id == preferred.uniqueID }), index > 0 {
            options.insert(options.remove(at: index), at: 0)
        }
        return options
    }
}

/// Human readable, unique display names ("Yerleşik Retina Ekran", "DELL U2720Q (2)" ...).
/// Shared by CaptureSources (picker) and ScreenRecorder (project title) so both use the same wording.
@MainActor
enum RecDisplayNames {
    /// Main display first, then left-to-right / top-to-bottom.
    static func ordered(_ ids: [CGDirectDisplayID]) -> [CGDirectDisplayID] {
        let main = CGMainDisplayID()
        return ids.sorted { a, b in
            if (a == main) != (b == main) { return a == main }
            let ra = CGDisplayBounds(a), rb = CGDisplayBounds(b)
            if ra.minX != rb.minX { return ra.minX < rb.minX }
            if ra.minY != rb.minY { return ra.minY < rb.minY }
            return a < b
        }
    }

    /// Names keyed by display id, matched to NSScreen.localizedName via "NSScreenNumber".
    static func names(for ids: [CGDirectDisplayID]) -> [CGDirectDisplayID: String] {
        var screenNames: [CGDirectDisplayID: String] = [:]
        for screen in NSScreen.screens {
            guard let number = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber else {
                continue
            }
            screenNames[CGDirectDisplayID(number.uint32Value)] = screen.localizedName
        }
        var result: [CGDirectDisplayID: String] = [:]
        var usage: [String: Int] = [:]
        for (index, id) in ordered(ids).enumerated() {
            var base = (screenNames[id] ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            if base.isEmpty {
                base = CGDisplayIsBuiltin(id) != 0 ? String(localized: "Yerleşik Ekran") : String(localized: "Ekran \(index + 1)")
            }
            let count = (usage[base] ?? 0) + 1
            usage[base] = count
            result[id] = count == 1 ? base : "\(base) (\(count))"
        }
        return result
    }

    static func name(for id: CGDirectDisplayID) -> String {
        var ids = activeDisplayIDs()
        if !ids.contains(id) { ids.append(id) }
        return names(for: ids)[id] ?? String(localized: "Ekran")
    }

    nonisolated static func activeDisplayIDs() -> [CGDirectDisplayID] {
        var count: UInt32 = 0
        guard CGGetActiveDisplayList(0, nil, &count) == .success, count > 0 else { return [] }
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        guard CGGetActiveDisplayList(count, &ids, &count) == .success else { return [] }
        return Array(ids.prefix(Int(count)))
    }
}
