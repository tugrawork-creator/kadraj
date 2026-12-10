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
        fatalError("TODO")
    }

    static func requestCameraAccess() async -> Bool { fatalError("TODO") }
    static func requestMicrophoneAccess() async -> Bool { fatalError("TODO") }
    /// Triggers the system prompt (CGRequestScreenCaptureAccess) and returns current state.
    @discardableResult static func requestScreenAccess() -> Bool { fatalError("TODO") }
    /// Opens System Settings > Privacy & Security > Screen Recording.
    static func openScreenRecordingSettings() { fatalError("TODO") }
}
