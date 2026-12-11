import Foundation
import CoreGraphics
import CoreImage
import CoreVideo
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

    /// Lock-protected cache for static layers (background + shadow, camera decorations ...).
    /// Filled lazily by the renderer on the first frame; lives as long as this context.
    let layerCache = RenderHelperLayerCache()

    init(project: Project, events: RecordingEvents, renderSize: CGSize) {
        self.project = project
        self.events = events
        self.renderSize = renderSize
        self.timeMap = project.timeMap
        self.cursor = CursorTimeline(events: events, style: project.cursorStyle, duration: project.duration)
        // Size of the visible (unzoomed) viewport in screen units, so the zoom dead zone matches what is on screen.
        let layout = FrameRenderer.layout(project: project, renderSize: renderSize)
        var extent = CGSize(width: 1, height: 1)
        if layout.screenRect.width >= 1, layout.screenRect.height >= 1 {
            extent = CGSize(width: layout.canvas.width / layout.screenRect.width,
                            height: layout.canvas.height / layout.screenRect.height)
        }
        self.zoom = ZoomTimeline(zooms: project.zooms, settings: project.zoomSettings, cursor: cursor,
                                 duration: project.duration, viewportExtent: extent)
    }

    /// One Metal-backed CIContext for the whole app.
    static let ciContext: CIContext = {
        if let dev = MTLCreateSystemDefaultDevice() {
            return CIContext(mtlDevice: dev, options: [.cacheIntermediates: false, .name: "Kadraj"])
        }
        return CIContext(options: [.cacheIntermediates: false])
    }()

    /// sRGB, used for every render target in the pipeline. CompositionBuilder labels the frames accordingly.
    static let sRGB: CGColorSpace = CGColorSpace(name: CGColorSpace.sRGB) ?? CGColorSpaceCreateDeviceRGB()

    /// Renders `image` once into an IOSurface-backed BGRA pixel buffer and returns an image backed by those
    /// pixels (positioned at `rect`). Used for static layers so that blurs / generators are evaluated only once
    /// instead of every frame. Falls back to the (lazy) input image if the buffer cannot be created.
    static func rasterize(_ image: CIImage, in rect: CGRect) -> CIImage {
        let r = rect.integral
        guard r.width >= 1, r.height >= 1, r.width < 16_384, r.height < 16_384 else { return image }
        let width = Int(r.width), height = Int(r.height)
        let attrs: [String: Any] = [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
            kCVPixelBufferWidthKey as String: width,
            kCVPixelBufferHeightKey as String: height,
            kCVPixelBufferIOSurfacePropertiesKey as String: [String: Any](),
            kCVPixelBufferMetalCompatibilityKey as String: true,
            kCVPixelBufferCGImageCompatibilityKey as String: true,
        ]
        var buffer: CVPixelBuffer?
        let status = CVPixelBufferCreate(kCFAllocatorDefault, width, height, kCVPixelFormatType_32BGRA,
                                         attrs as CFDictionary, &buffer)
        guard status == kCVReturnSuccess, let pb = buffer else { return image }
        let shifted = image.transformed(by: CGAffineTransform(translationX: -r.minX, y: -r.minY))
        ciContext.render(shifted, to: pb, bounds: CGRect(x: 0, y: 0, width: width, height: height), colorSpace: sRGB)
        return CIImage(cvPixelBuffer: pb, options: [.colorSpace: sRGB])
            .transformed(by: CGAffineTransform(translationX: r.minX, y: r.minY))
    }
}

/// Small thread-safe key/value store for rendered static layers of one RenderContext.
final class RenderHelperLayerCache: @unchecked Sendable {
    private let lock = NSLock()
    private var images: [String: CIImage] = [:]

    /// Returns the cached image for `key`, creating it with `make` on first use.
    /// `make` runs under the lock so concurrent first callers don't render the same layer twice.
    func image(_ key: String, make: () -> CIImage) -> CIImage {
        lock.lock()
        defer { lock.unlock() }
        if let cached = images[key] { return cached }
        let created = make()
        images[key] = created
        return created
    }

    func removeAll() {
        lock.lock()
        images.removeAll()
        lock.unlock()
    }
}
