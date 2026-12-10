import Foundation
import CoreGraphics

struct ZoomState: Equatable {
    /// 1 = full view
    var scale: Double
    /// Point to center on, normalized screen coords (TOP-LEFT origin)
    var center: CGPoint
}

/// Precomputes the camera (zoom) path from zoom segments with eased transitions.
/// OWNER: rendering agent.
final class ZoomTimeline {
    init(zooms: [ZoomSegment], settings: ZoomSettings, cursor: CursorTimeline, duration: Double) {
    }

    /// sourceTime in SOURCE seconds. Fast + thread-safe.
    func state(at sourceTime: Double) -> ZoomState {
        fatalError("TODO")
    }
}

/// Generates zoom segments from click activity.
/// OWNER: rendering agent.
enum AutoZoom {
    /// Clusters clicks; returns segments with isAuto = true, focus = .followCursor, scale = scale.
    static func generate(from events: RecordingEvents, duration: Double, scale: Double) -> [ZoomSegment] {
        fatalError("TODO")
    }
}
