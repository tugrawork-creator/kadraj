import Foundation
import AppKit
import AVFoundation
import SwiftUI

/// Floating windows shown during recording. All of them belong to Kadraj, so they are excluded
/// from the screen capture automatically.
/// OWNER: recording-ui agent.
@MainActor
final class RecordingOverlays {
    static let shared = RecordingOverlays()

    /// Large centered "3, 2, 1" countdown on the screen that contains `rect` (global CG top-left points).
    /// Returns when the countdown finished; returns false if the user pressed Esc / clicked cancel.
    func runCountdown(seconds: Int, over rect: CGRect) async -> Bool {
        fatalError("TODO")
    }

    /// Draggable circular live camera preview (bottom-right of the captured screen by default).
    func showCameraBubble(session: AVCaptureSession, over rect: CGRect) {
        fatalError("TODO")
    }

    /// Small floating pill: red dot, elapsed time, Stop button, Cancel (trash) button.
    func showControlBar(coordinator: RecordingCoordinator, over rect: CGRect) {
        fatalError("TODO")
    }

    func hideAll() {
        fatalError("TODO")
    }
}
