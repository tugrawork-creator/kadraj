import Foundation
import CoreGraphics
import AVFoundation
import ScreenCaptureKit
import AppKit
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

/// Lists displays / windows / cameras / microphones and handles permissions.
/// OWNER: recording-backend agent.
@MainActor
@Observable
final class CaptureSources {
    var displays: [DisplayOption] = []
    var windows: [WindowOption] = []
    var cameras: [DeviceOption] = []
    var microphones: [DeviceOption] = []
    /// false when SCShareableContent failed (no Screen Recording permission)
    var screenPermissionGranted: Bool = true

    init() {}

    /// Re-enumerates everything. Windows: only normal, on-screen, titled windows of other apps.
    func refresh() async {
        // Capture devices can be listed without any permission.
        cameras = Self.discoverCameras()
        microphones = Self.discoverMicrophones()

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

    /// Opens System Settings > Privacy & Security > Screen Recording.
    static func openScreenRecordingSettings() {
        let candidates = [
            "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture",
            "x-apple.systempreferences:com.apple.preference.security",
        ]
        for string in candidates {
            if let url = URL(string: string), NSWorkspace.shared.open(url) { return }
        }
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
            return DisplayOption(id: id, name: names[id] ?? "Ekran", width: display.width, height: display.height)
        }
    }

    private static func fallbackDisplayOptions() -> [DisplayOption] {
        let ids = RecDisplayNames.activeDisplayIDs()
        let names = RecDisplayNames.names(for: ids)
        return RecDisplayNames.ordered(ids).map { id in
            let bounds = CGDisplayBounds(id)
            return DisplayOption(id: id, name: names[id] ?? "Ekran",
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
            options.append(DeviceOption(id: device.uniqueID, name: name.isEmpty ? "Aygıt" : name))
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
                base = CGDisplayIsBuiltin(id) != 0 ? "Yerleşik Ekran" : "Ekran \(index + 1)"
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
        return names(for: ids)[id] ?? "Ekran"
    }

    nonisolated static func activeDisplayIDs() -> [CGDirectDisplayID] {
        var count: UInt32 = 0
        guard CGGetActiveDisplayList(0, nil, &count) == .success, count > 0 else { return [] }
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        guard CGGetActiveDisplayList(count, &ids, &count) == .success else { return [] }
        return Array(ids.prefix(Int(count)))
    }
}
