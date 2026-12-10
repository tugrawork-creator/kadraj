import Foundation
import CoreImage
import CoreGraphics

/// Layout of the canvas (all rects in CI coordinates: origin BOTTOM-LEFT, pixels of the render size).
struct CanvasLayout {
    var canvas: CGRect
    /// Where the (unzoomed) screen recording sits inside the canvas
    var screenRect: CGRect
    /// Camera bubble rect (square), nil when hidden / no camera
    var cameraRect: CGRect?
    /// ref px -> pixels multiplier (canvas short side / 1080)
    var unit: CGFloat
}

/// Composes one output frame: background, shadow, rounded screen, zoom, cursor, clicks, camera bubble.
/// OWNER: rendering agent.
final class FrameRenderer {
    let context: RenderContext

    init(context: RenderContext) {
        self.context = context
    }

    /// Layout for the given project + render size (pure; also used by the editor for hit-testing).
    static func layout(project: Project, renderSize: CGSize) -> CanvasLayout {
        fatalError("TODO")
    }

    /// screen/camera: the decoded source frames (nil if unavailable).
    /// sourceTime: SOURCE seconds for this frame.
    /// Returns an image whose extent is exactly CGRect(origin: .zero, size: context.renderSize).
    func render(screen: CIImage?, camera: CIImage?, sourceTime: Double) -> CIImage {
        fatalError("TODO")
    }
}
