import Foundation
import AVFoundation
import Observation

/// Renders the edited project to MP4 (H.264/HEVC) or GIF using CompositionBuilder at export resolution.
/// OWNER: inspector-export agent.
@MainActor
@Observable
final class Exporter {
    enum State: Equatable {
        case idle
        case exporting(progress: Double)
        case finished(URL)
        case failed(String)
        case cancelled
    }

    var state: State = .idle

    init() {}

    /// Uses project.export settings. Overwrites `url` if it exists.
    func export(project: Project, events: RecordingEvents, folder: URL, to url: URL) async {
        fatalError("TODO")
    }

    func cancel() {
        fatalError("TODO")
    }
}
