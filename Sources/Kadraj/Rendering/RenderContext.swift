import Foundation
import CoreGraphics
import CoreImage
import CoreVideo
import Metal

/// Shared, immutable per-composition rendering state. Thread-safe for reading.
/// OWNER: rendering agent.
final class RenderContext {
    let project: Project
    /// As recorded: places are fractions of the WHOLE recording. `cursor` and `zoom` go by its shown part.
    let events: RecordingEvents
    /// The shown part of the recording (see `Project.shownArea`).
    let shownArea: CGRect
    let renderSize: CGSize
    let timeMap: TimeMap
    let cursor: CursorTimeline
    let layouts: LayoutTimeline
    let zoom: ZoomTimeline
    /// nil if none are shown in the video.
    let subtitles: Subtitles?
    /// The same zooms inside of a frame beside the camera; nil if there is none.
    private let zoomInside: ZoomTimeline?
    /// Where the recording lies while nothing is zoomed and no camera beside it.
    private let screenRect: CGRect

    /// Lock-protected cache for static layers (background + shadow, camera decorations ...).
    /// Filled lazily by the renderer on the first frame; lives as long as this context.
    let layerCache = RenderHelperLayerCache()

    init(project: Project, events: RecordingEvents, renderSize: CGSize) {
        self.project = project
        self.events = events
        self.renderSize = renderSize
        self.timeMap = project.timeMap
        let area = project.shownArea
        self.shownArea = area
        self.cursor = CursorTimeline(events: events.seen(in: area), style: project.cursorStyle,
                                     duration: project.duration)
        // Size of the visible (unzoomed) viewport in screen units, so the zoom dead zone matches what is on screen.
        let layout = FrameRenderer.layout(project: project, renderSize: renderSize)
        var extent = CGSize(width: 1, height: 1)
        if layout.screenRect.width >= 1, layout.screenRect.height >= 1 {
            extent = CGSize(width: layout.canvas.width / layout.screenRect.width,
                            height: layout.canvas.height / layout.screenRect.height)
        }
        self.screenRect = layout.screenRect
        let zooms = project.zooms.map { $0.seen(in: area) }
        self.zoom = ZoomTimeline(zooms: zooms, settings: project.zoomSettings,
                                 cursor: cursor, duration: project.duration, viewportExtent: extent)
        let layouts = LayoutTimeline(project: project, canvas: layout.canvas.size)
        self.layouts = layouts
        self.zoomInside = !layouts.contains(where: { $0.kind == .split }) ? nil
            : ZoomTimeline(zooms: zooms, settings: project.zoomSettings, cursor: cursor, duration: project.duration)
        self.subtitles = Self.subtitles(of: project, text: events.spoken)
    }

    /// What was divided into subtitles last. Every step of a slider makes a new context, and dividing an hour of speech
    /// anew each time would take too long.
    private struct Divided {
        let project: Project
        let text: SpokenText
        let subtitles: Subtitles
    }
    private static let dividedLock = NSLock()
    private static var lastDivided: Divided?

    private static func subtitles(of project: Project, text: SpokenText?) -> Subtitles? {
        guard project.subtitles.visible, let text else { return nil }
        dividedLock.lock()
        defer { dividedLock.unlock() }
        if let last = lastDivided, last.text === text, Subtitles.areSame(last.project, project) {
            return last.subtitles
        }
        let made = Subtitles(project: project, text: text)
        lastDivided = Divided(project: project, text: text, subtitles: made)
        return made
    }

    /// Where everything lies at a moment (SOURCE seconds).
    func pose(at time: Double) -> Pose {
        let state = layouts.state(at: time)
        let pose = still(state.arrangement, at: time)
        guard let before = state.before else { return pose }
        return .between(still(before, at: time), pose, state.progress)
    }

    private func still(_ arrangement: Arrangement, at time: Double) -> Pose {
        if arrangement.kind == .split { return Pose(arrangement, inside: zoomInside?.state(at: time)) }
        return Pose(arrangement, zoom: CanvasZoom(zoom.state(at: time), screen: screenRect, canvas: renderSize))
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
        pixels(of: image, in: rect) ?? image
    }

    /// The same without a way out: nil if the buffer cannot be created. What it returns holds nothing but these
    /// pixels, while a lazy image still leads to everything it was made from.
    static func pixels(of image: CIImage, in rect: CGRect) -> CIImage? {
        let r = rect.integral
        guard r.width >= 1, r.height >= 1, r.width < 16_384, r.height < 16_384 else { return nil }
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
        guard status == kCVReturnSuccess, let pb = buffer else { return nil }
        let shifted = image.transformed(by: CGAffineTransform(translationX: -r.minX, y: -r.minY))
        ciContext.render(shifted, to: pb, bounds: CGRect(x: 0, y: 0, width: width, height: height), colorSpace: sRGB)
        return CIImage(cvPixelBuffer: pb, options: [.colorSpace: sRGB])
            .transformed(by: CGAffineTransform(translationX: r.minX, y: r.minY))
    }
}

// MARK: - From the whole recording to its shown part

extension RecordingEvents {
    /// The same events with places and size relative to `area` (fractions of the recording).
    func seen(in area: CGRect) -> RecordingEvents {
        guard area != CropArea.everything else { return self }
        var events = self
        events.captureWidth *= area.width
        events.captureHeight *= area.height
        for i in events.cursor.indices {
            events.cursor[i].x = (events.cursor[i].x - area.minX) / area.width
            events.cursor[i].y = (events.cursor[i].y - area.minY) / area.height
        }
        for i in events.clicks.indices {
            events.clicks[i].x = (events.clicks[i].x - area.minX) / area.width
            events.clicks[i].y = (events.clicks[i].y - area.minY) / area.height
        }
        return events
    }
}

extension ZoomSegment {
    /// The same zoom with a fixed center relative to `area` (fractions of the recording).
    func seen(in area: CGRect) -> ZoomSegment {
        guard area != CropArea.everything, case let .manual(x, y) = focus else { return self }
        var zoom = self
        zoom.focus = .manual(x: min(max((x - area.minX) / area.width, 0), 1),
                             y: min(max((y - area.minY) / area.height, 0), 1))
        return zoom
    }
}

/// Small thread-safe key/value store for rendered static layers of one RenderContext.
final class RenderHelperLayerCache: @unchecked Sendable {
    private let lock = NSLock()
    private var images: [String: CIImage] = [:]
    /// Of the layers that change in the course of the video: their names, the one used last at the end.
    private var recent: [String: [String]] = [:]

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

    /// The same for layers of which a video can have many, each as big as the canvas: only the last few are kept.
    func image(_ key: String, among kind: String, make: () -> CIImage) -> CIImage {
        lock.lock()
        defer { lock.unlock() }
        var names = recent[kind] ?? []
        names.removeAll { $0 == key }
        names.append(key)
        let name = kind + "|" + key
        let image = images[name] ?? make()
        images[name] = image
        if names.count > 3 { images[kind + "|" + names.removeFirst()] = nil }
        recent[kind] = names
        return image
    }

    func removeAll() {
        lock.lock()
        images.removeAll()
        recent.removeAll()
        lock.unlock()
    }
}
