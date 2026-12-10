import Foundation
import AVFoundation
import Observation
import AppKit

struct RecordingOptions: Hashable {
    var target: CaptureTarget
    var cameraID: String?
    var microphoneID: String?
    var systemAudio: Bool = true
    var countdown: Bool = true
    var fps: Int = 60
}

/// Orchestrates a recording: prepare recorders -> countdown -> begin -> stop -> build Project.
/// OWNER: recording-backend agent.
@MainActor
@Observable
final class RecordingCoordinator {
    static let shared = RecordingCoordinator()

    enum Phase: Equatable {
        case idle
        case preparing
        case countdown(Int)
        case recording
        case finishing
        case failed(String)
    }

    var phase: Phase = .idle
    /// Seconds since recording began (updated ~10x per second while recording)
    var elapsed: TimeInterval = 0
    var isBusy: Bool { phase != .idle && !{ if case .failed = phase { return true } else { return false } }() }
    /// Running camera session while preparing/recording (for preview bubble), else nil.
    var cameraSession: AVCaptureSession?
    /// Called on the main actor when a finished recording became a saved Project.
    var onProjectCreated: ((Project) -> Void)?

    init() {}

    /// Full flow. Shows countdown + recording overlays (RecordingOverlays) and returns once recording has begun
    /// (or failed). Errors are reported through `phase = .failed(message)`.
    func start(_ options: RecordingOptions) async {
        fatalError("TODO")
    }

    /// Stops, finalizes files, creates + saves the Project (with auto zooms and thumbnail),
    /// then calls onProjectCreated.
    @discardableResult
    func stop() async -> Project? {
        fatalError("TODO")
    }

    /// Aborts and deletes partial files.
    func cancel() async {
        fatalError("TODO")
    }

    /// Start if idle (using `lastOptions`), stop if recording. Used by the global hotkey.
    func toggle() {
        fatalError("TODO")
    }

    var lastOptions: RecordingOptions?
}
