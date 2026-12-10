import Foundation
import CoreMedia
import AVFoundation

/// Records webcam video and/or microphone audio into camera.mov (H.264 + AAC) using AVCaptureSession.
/// OWNER: recording-backend agent.
final class CameraRecorder: NSObject {
    let outputURL: URL
    /// The running capture session (for live preview bubbles). nil until prepare().
    private(set) var session: AVCaptureSession?

    init(outputURL: URL) {
        self.outputURL = outputURL
        super.init()
    }

    /// Configures and starts the capture session. Either id may be nil (but not both).
    /// Returns the camera's pixel size (nil if no camera).
    func prepare(cameraID: String?, microphoneID: String?) async throws -> CGSize? {
        fatalError("TODO")
    }

    /// Start writing; same semantics as ScreenRecorder.begin(at:).
    func begin(at hostTime: CMTime) {
        fatalError("TODO")
    }

    /// Stops the session and finalizes the file.
    func finish() async throws -> (hasVideo: Bool, hasAudio: Bool, pixelSize: CGSize) {
        fatalError("TODO")
    }

    func cancel() async {
        fatalError("TODO")
    }
}
