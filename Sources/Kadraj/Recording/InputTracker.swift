import Foundation
import AppKit
import CoreGraphics

/// Samples the cursor at 60 Hz and records mouse clicks (global + local NSEvent monitors,
/// no Accessibility permission needed for mouse events).
/// OWNER: recording-backend agent.
final class InputTracker {
    /// captureRect: global points, TOP-LEFT origin (see ScreenCaptureGeometry.captureRect)
    init(captureRect: CGRect) {
    }

    /// Start recording events. hostSeconds = CACurrentMediaTime() value that corresponds to source time 0.
    func begin(atHostSeconds hostSeconds: Double) {
        fatalError("TODO")
    }

    /// Stop and return everything (times in source seconds, positions normalized top-left).
    func finish() -> RecordingEvents {
        fatalError("TODO")
    }
}
