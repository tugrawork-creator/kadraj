import Foundation
import CoreGraphics
import CoreImage

struct CursorState {
    /// Smoothed position, normalized screen coords (TOP-LEFT origin)
    var position: CGPoint
    /// 0 ... 1 (fades when hidden by hideWhenIdle or when outside capture area)
    var opacity: Double
    /// 1 while idle, briefly < 1 right after a click (press-down "squish")
    var pressScale: Double
    /// Active click ripples: normalized position + progress 0 ... 1
    var ripples: [(position: CGPoint, progress: Double)]
}

/// Precomputes a smoothed cursor path (spring-damped, ~120 Hz table) from raw samples.
/// OWNER: rendering agent.
final class CursorTimeline {
    init(events: RecordingEvents, style: CursorStyle, duration: Double) {
    }

    /// sourceTime in SOURCE seconds. Must be fast (called per frame) and thread-safe (read only).
    func state(at sourceTime: Double) -> CursorState {
        fatalError("TODO")
    }

    /// Extra-smoothed (slow, camera-like) cursor position — used by ZoomTimeline for follow-cursor focus.
    func smoothedPosition(at sourceTime: Double) -> CGPoint {
        fatalError("TODO")
    }

    /// A crisp macOS-like arrow cursor (white fill, black outline, soft shadow) rendered at `height` pixels tall.
    /// Image origin (0,0) is bottom-left as usual in CI; `hotspot` is the tip location in image pixels.
    static func cursorImage(height: CGFloat) -> (image: CIImage, hotspot: CGPoint) {
        fatalError("TODO")
    }
}
