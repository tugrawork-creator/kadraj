import AppKit
import AVFoundation

/// A message or a question of the recording code.
struct RecAlert: Equatable {
    var title: String
    var text: String
    /// The first is the default button; the last of several means "never mind" (Esc).
    var buttons = [String(localized: "Tamam")]

    /// Shows the alert (after `delay` seconds) and returns the index of the button that was pressed.
    ///
    /// The run loop starts it, not the main queue: NSAlert.runModal() inside a main-actor task blocks the main
    /// queue, and with it everything else on the main actor, until the alert is closed.
    @MainActor
    func run(after delay: TimeInterval = 0) async -> Int {
        await withCheckedContinuation { continuation in
            let timer = Timer(timeInterval: delay, repeats: false) { _ in
                MainActor.assumeIsolated { continuation.resume(returning: runModal()) }
            }
            RunLoop.main.add(timer, forMode: .common)
        }
    }

    @MainActor
    private func runModal() -> Int {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = title
        alert.informativeText = text
        for button in buttons {
            alert.addButton(withTitle: button)
        }
        if buttons.count > 1 { alert.buttons.last?.keyEquivalent = "\u{1b}" }

        // The app in front may be the one that is about to be recorded, so it gets the focus back.
        let front = NSWorkspace.shared.frontmostApplication
        NSApp.activate(ignoringOtherApps: true)
        let response = alert.runModal()
        if let front, front != NSRunningApplication.current {
            NSApp.yieldActivation(to: front)
            front.activate(from: .current)
        }
        return response.rawValue - NSApplication.ModalResponse.alertFirstButtonReturn.rawValue
    }
}

/// Chosen devices that can't be recorded right now. Kadraj asks before it leaves one out.
struct RecMissingDevices: Equatable {
    enum Reason {
        case noPermission
        case notConnected
    }

    enum Answer: Equatable {
        case recordWithout
        case openSettings(CaptureSources.PrivacyPane)
        case cancel
    }

    var camera: Reason?
    var microphone: Reason?

    /// macOS asks the user for permission here if it never has.
    @MainActor
    static func find(cameraID: String?, microphoneID: String?) async -> RecMissingDevices {
        var missing = RecMissingDevices()
        if let cameraID {
            if !isConnected(cameraID) {
                missing.camera = .notConnected
            } else if !(await CaptureSources.requestCameraAccess()) {
                missing.camera = .noPermission
            }
        }
        if let microphoneID {
            if !isConnected(microphoneID) {
                missing.microphone = .notConnected
            } else if !(await CaptureSources.requestMicrophoneAccess()) {
                missing.microphone = .noPermission
            }
        }
        return missing
    }

    private static func isConnected(_ deviceID: String) -> Bool {
        AVCaptureDevice(uniqueID: deviceID)?.isConnected == true
    }

    /// For a recording of the camera alone that has no camera: there is nothing to go on with.
    var refusal: (alert: RecAlert, answers: [Answer]) {
        var buttons: [String] = [], answers: [Answer] = []
        if camera == .noPermission {
            buttons = [String(localized: "Ayarları Aç"), String(localized: "Vazgeç")]
            answers = [.openSettings(.camera)]
        } else {
            buttons = [String(localized: "Tamam")]
        }
        answers.append(.cancel)
        let title = camera == .noPermission ? String(localized: "Kamera izni yok") : String(localized: "Kamera bağlı değil")
        let text = String(localized: "Bu kayıt yalnızca kameradan olacaktı; kamera olmadan yapılamaz.")
        return (RecAlert(title: title, text: text, buttons: buttons), answers)
    }

    /// The question to ask, with what each of its buttons means. nil = nothing is missing.
    var question: (alert: RecAlert, answers: [Answer])? {
        let title: String
        switch (camera, microphone) {
        case (nil, nil): return nil
        case (.noPermission?, nil): title = String(localized: "Kamera izni yok")
        case (.notConnected?, nil): title = String(localized: "Kamera bağlı değil")
        case (nil, .noPermission?): title = String(localized: "Mikrofon izni yok")
        case (nil, .notConnected?): title = String(localized: "Mikrofon bağlı değil")
        case (.noPermission?, .noPermission?): title = String(localized: "Kamera ve mikrofon izni yok")
        case (.notConnected?, .notConnected?): title = String(localized: "Kamera ve mikrofon bağlı değil")
        case (.noPermission?, .notConnected?): title = String(localized: "Kamera izni yok, mikrofon bağlı değil")
        case (.notConnected?, .noPermission?): title = String(localized: "Kamera bağlı değil, mikrofon izni yok")
        }

        let lost: String, goOn: String
        if camera != nil, microphone != nil {
            lost = String(localized: "kamera görüntün ve sesin")
            goOn = String(localized: "Yalnızca Ekranı Kaydet")
        } else if camera != nil {
            lost = String(localized: "kamera görüntün")
            goOn = String(localized: "Kamerasız Kaydet")
        } else {
            lost = String(localized: "sesin")
            goOn = String(localized: "Mikrofonsuz Kaydet")
        }

        var buttons = [goOn]
        var answers = [Answer.recordWithout]
        if microphone == .noPermission || camera == .noPermission {
            buttons.append(String(localized: "Ayarları Aç"))
            answers.append(.openSettings(microphone == .noPermission ? .microphone : .camera))
        }
        buttons.append(String(localized: "Vazgeç"))
        answers.append(.cancel)
        return (RecAlert(title: title, text: String(localized: "Böyle devam edersen \(lost) kaydedilmez."), buttons: buttons), answers)
    }
}
