import Foundation
import CoreGraphics
import CoreImage
import Metal

/// Shared, immutable per-composition rendering state. Thread-safe for reading.
/// OWNER: rendering agent.
final class RenderContext {
    let project: Project
    let events: RecordingEvents
    let renderSize: CGSize
    let timeMap: TimeMap
    let cursor: CursorTimeline
    let zoom: ZoomTimeline

    init(project: Project, events: RecordingEvents, renderSize: CGSize) {
        self.project = project
        self.events = events
        self.renderSize = renderSize
        self.timeMap = project.timeMap
        self.cursor = CursorTimeline(events: events, style: project.cursorStyle, duration: project.duration)
        self.zoom = ZoomTimeline(zooms: project.zooms, settings: project.zoomSettings, cursor: cursor, duration: project.duration)
    }

    /// One Metal-backed CIContext for the whole app.
    static let ciContext: CIContext = {
        if let dev = MTLCreateSystemDefaultDevice() {
            return CIContext(mtlDevice: dev, options: [.cacheIntermediates: false])
        }
        return CIContext()
    }()
}
