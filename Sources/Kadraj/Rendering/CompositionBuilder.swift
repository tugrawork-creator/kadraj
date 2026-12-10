import Foundation
import AVFoundation
import CoreGraphics

struct BuiltComposition {
    let composition: AVMutableComposition
    let videoComposition: AVMutableVideoComposition
    let audioMix: AVMutableAudioMix?
    let renderContext: RenderContext
}

/// Builds the AVComposition (cuts + speed for every track) and the video composition / audio mix.
/// Track IDs in the composition are fixed: see the constants below.
/// OWNER: rendering agent.
enum CompositionBuilder {
    static let screenTrackID: CMPersistentTrackID = 1
    static let cameraTrackID: CMPersistentTrackID = 2
    static let systemAudioTrackID: CMPersistentTrackID = 3
    static let micAudioTrackID: CMPersistentTrackID = 4

    /// Canvas size for a project when the canvas long side is `longSide` pixels (even integers).
    static func renderSize(for project: Project, longSide: Double) -> CGSize {
        fatalError("TODO")
    }

    /// Full build (use when clips changed or on first load).
    /// folder: project folder containing screen.mov / camera.mov.
    static func build(project: Project, events: RecordingEvents, folder: URL, renderSize: CGSize, fps: Int) async throws -> BuiltComposition {
        fatalError("TODO")
    }

    /// Cheap rebuild of only the video composition (style / zoom / cursor / camera-style changes).
    static func makeVideoComposition(for composition: AVComposition, project: Project, events: RecordingEvents,
                                     renderSize: CGSize, fps: Int) -> (AVMutableVideoComposition, RenderContext) {
        fatalError("TODO")
    }

    /// Volume / mute settings. nil when the composition has no audio tracks.
    static func makeAudioMix(for composition: AVComposition, project: Project) -> AVMutableAudioMix? {
        fatalError("TODO")
    }
}
