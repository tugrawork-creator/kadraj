import Foundation
import CoreGraphics
import CoreMedia
import AVFoundation
import ScreenCaptureKit

/// Geometry of what is being captured.
struct ScreenCaptureGeometry {
    /// Captured area in GLOBAL screen points with TOP-LEFT origin (Quartz/CG display coordinates),
    /// i.e. the same space as CGEvent locations / CGDisplayBounds.
    var captureRect: CGRect
    /// Pixel size of the frames written to screen.mov
    var pixelSize: CGSize
    /// Backing scale factor
    var scale: Double
    /// Human readable ("Yerleşik Retina Ekran", window title ...)
    var title: String
    /// "display" or "window"
    var kind: String
}

/// Records the screen (and optionally system audio) with ScreenCaptureKit into a .mov file (HEVC + AAC).
/// The system cursor is NOT captured (Kadraj draws its own smoothed cursor).
/// Kadraj's own windows are excluded from capture.
/// OWNER: recording-backend agent.
final class ScreenRecorder: NSObject {
    let outputURL: URL

    init(outputURL: URL) {
        self.outputURL = outputURL
        super.init()
    }

    /// Starts the SCStream (frames arrive but are NOT written yet).
    func prepare(target: CaptureTarget, captureSystemAudio: Bool, fps: Int) async throws -> ScreenCaptureGeometry {
        fatalError("TODO")
    }

    /// Start writing. hostTime is on the host clock (CMClockGetHostTimeClock / CACurrentMediaTime).
    /// Samples with PTS < hostTime are dropped; file time 0 == hostTime.
    func begin(at hostTime: CMTime) {
        fatalError("TODO")
    }

    /// Stops the stream and finalizes the file. Returns whether an audio track was written.
    func finish() async throws -> (hasAudio: Bool, pixelSize: CGSize) {
        fatalError("TODO")
    }

    /// Stops everything and deletes the partial file.
    func cancel() async {
        fatalError("TODO")
    }
}
