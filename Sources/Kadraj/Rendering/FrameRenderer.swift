import Foundation
import CoreImage
import CoreGraphics

/// Layout of the canvas (all rects in CI coordinates: origin BOTTOM-LEFT, pixels of the render size).
struct CanvasLayout {
    var canvas: CGRect
    /// Where the (unzoomed) screen recording sits inside the canvas while no camera is beside it (see `Arrangement`)
    var screenRect: CGRect
    /// ref px -> pixels multiplier (canvas short side / 1080)
    var unit: CGFloat
}

/// Composes one output frame: background, shadow, rounded screen, masks, zoom, cursor, clicks, camera, pressed
/// shortcuts, subtitles. Where they lie says the pose of the moment.
final class FrameRenderer {
    let context: RenderContext

    private let layoutInfo: CanvasLayout
    private let style: StyleSettings
    private let cameraStyle: CameraStyle
    /// The camera is a part of the recording: there (see `Project.faceArea`). nil: it has a film of its own, or none.
    private let face: CGRect?
    private let cursorStyle: CursorStyle
    private let keys: KeyOverlay?
    private let subtitles: SubtitleOverlay?
    /// Height of the cursor (before press animation) for each pixel that the shown part of the recording is wide.
    private let cursorScale: CGFloat
    private let hasCursorData: Bool

    /// Last decoded frames, used when a source frame is momentarily unavailable.
    private let frameLock = NSLock()
    private var lastScreen: CIImage?
    private var lastCamera: CIImage?

    init(context: RenderContext) {
        self.context = context
        let project = context.project
        let layout = FrameRenderer.layout(project: project, renderSize: context.renderSize)
        self.layoutInfo = layout
        self.style = project.style
        self.cameraStyle = project.cameraStyle
        self.face = project.isFaceInFilm ? project.faceArea : nil
        self.cursorStyle = project.cursorStyle

        var captureWidth = context.events.captureWidth
        if !(captureWidth.isFinite && captureWidth > 0) {
            captureWidth = Double(project.screen.pixelWidth) / max(project.screen.scale, 1)
        }
        if !(captureWidth.isFinite && captureWidth > 0) { captureWidth = Double(max(layout.screenRect.width, 1)) }
        let size = project.cursorStyle.size.isFinite ? min(max(project.cursorStyle.size, 0.25), 8) : 1.6
        self.cursorScale = 22 / (CGFloat(captureWidth) * context.shownArea.width) * CGFloat(size)
        self.hasCursorData = !context.events.cursor.isEmpty
        let hasSubtitles = context.subtitles?.cues.isEmpty == false
        self.keys = KeyOverlay(events: context.events.keys, style: project.keyStyle, layouts: context.layouts,
                               canvas: layout.canvas, unit: layout.unit,
                               subtitles: hasSubtitles ? project.subtitles : nil,
                               cache: context.layerCache)
        self.subtitles = SubtitleOverlay(context.subtitles, style: project.subtitles, canvas: layout.canvas,
                                         unit: layout.unit, cache: context.layerCache)
    }

    // MARK: - Layout

    /// Layout for the given project + render size (pure).
    static func layout(project: Project, renderSize: CGSize) -> CanvasLayout {
        let size = CGSize(width: renderSize.width.isFinite ? max(0, renderSize.width) : 0,
                          height: renderSize.height.isFinite ? max(0, renderSize.height) : 0)
        let shortSide = min(size.width, size.height)
        return CanvasLayout(canvas: CGRect(origin: .zero, size: size), screenRect: Arrangement.screenRect(project, size),
                            unit: shortSide > 0 ? shortSide / 1080 : 1)
    }

    // MARK: - Rendering

    /// screen/camera: the decoded source frames (nil if unavailable). Without a camera's own film the face may be in
    /// that of the screen.
    /// sourceTime: SOURCE seconds for this frame.
    /// Returns an image whose extent is exactly CGRect(origin: .zero, size: context.renderSize).
    func render(screen: CIImage?, camera: CIImage?, sourceTime: Double) -> CIImage {
        let layout = layoutInfo
        let canvas = layout.canvas
        guard canvas.width >= 1, canvas.height >= 1 else { return CIImage.empty() }
        let t = sourceTime.isFinite ? sourceTime : 0
        let frames = resolveFrames(screen: screen, camera: camera)
        let pose = context.pose(at: t)
        let hidden = hiddenAreas(of: frames.screen, shown: context.shownArea, at: t)

        // 1) Background + shadows (static, cached, unless the recording itself is the background). The zoom is applied
        //    per layer, so that everything stays sharp.
        var out: CIImage
        if style.background.kind == .video {
            out = pose.screen == nil ? backgroundLayer() : filling(frames.screen, hiding: hidden)
            if let still = pose.still { out = shadowLayer(still).composited(over: out) }
        } else {
            out = pose.still.map { baseLayer($0) } ?? backgroundLayer()
        }
        if pose.zoom.scale > 1.0001 { out = out.transformed(by: pose.zoom.transform) }
        if pose.still == nil {
            // While things move their shadows cannot come from a picture that is kept.
            if let place = pose.screen {
                out = screenShadow(place.frame, radius: place.radius, scale: pose.zoom.scale, over: out)
            }
            if let place = pose.camera, place.framing > 0 {
                out = screenShadow(place.rect, radius: place.radius, strength: place.framing * place.opacity, over: out)
            }
        }

        // 2) Screen recording with rounded corners.
        var visible = pose.screen?.frame ?? .zero
        if let place = pose.screen, let frame = frames.screen, Self.isUsable(frame.extent) {
            let ext = Self.part(context.shownArea, of: frame.extent)
            let fit = Self.aspectFit(ext.size, in: place.picture)
            visible = place.frame == place.picture ? fit : place.frame.intersection(fit)
            let transform = CGAffineTransform(translationX: -ext.minX, y: -ext.minY)
                .concatenating(CGAffineTransform(scaleX: fit.width / ext.width, y: fit.height / ext.height))
                .concatenating(CGAffineTransform(translationX: fit.minX, y: fit.minY))
            let shown = ext == frame.extent ? frame : frame.cropped(to: ext.integral.intersection(frame.extent))
            var placed = shown.clampedToExtent()
                .transformed(by: transform, highQualityDownsample: true)
                .cropped(to: visible)
            for area in hidden { placed = hide(area, screen: fit, in: placed) }
            let radius = min(place.radius, min(visible.width, visible.height) / 2)
            if radius > 0.5 {
                let mask = Self.roundedRect(visible, radius: radius, color: CIColor(red: 1, green: 1, blue: 1))
                out = placed.applyingFilter("CIBlendWithMask", parameters: [
                    kCIInputBackgroundImageKey: out,
                    kCIInputMaskImageKey: mask,
                ])
            } else {
                out = placed.composited(over: out)
            }
        }

        // 3) Click ripples + cursor (positions follow the zoom, sizes scale with it). Hiding the cursor hides both.
        if let place = pose.screen, cursorStyle.visible && (hasCursorData || cursorStyle.showClicks) {
            let cursor = context.cursor.state(at: t)
            let height = cursorScale * place.picture.width
            // Beside a camera the cursor does not leave its frame, as on a real screen.
            let slack = 3 * height * (1 - place.cut)
            let limit = visible.insetBy(dx: -slack, dy: -slack)
            let radius = min(place.radius, min(visible.width, visible.height) / 2)
            let window = place.cut <= 0 ? nil
                : Self.roundedRect(limit, radius: radius > 0.5 ? radius : 0, color: CIColor(red: 1, green: 1, blue: 1))
            func inside(_ image: CIImage) -> CIImage {
                guard let window else { return image }
                return image.applyingFilter("CISourceInCompositing", parameters: [kCIInputBackgroundImageKey: window])
            }
            let shown: ClosedRange<CGFloat> = 0...1   // clicks beside it are no part of the picture
            for ripple in cursor.ripples where shown.contains(ripple.position.x) && shown.contains(ripple.position.y) {
                let ring = rippleImage(center: place.point(ripple.position), progress: ripple.progress,
                                       largest: max(6 * place.scale, height * 0.95))
                out = inside(ring).composited(over: out)
            }
            if hasCursorData && cursor.opacity > 0.004 {
                let arrow = cursorImage(tip: place.point(cursor.position), height: height, press: cursor.pressScale,
                                        opacity: cursor.opacity)
                out = inside(arrow).composited(over: out)
            }
        }

        // 4) Camera (never zoomed).
        if let place = pose.camera {
            let film = face != nil ? frames.screen : frames.camera
            let picture = film.flatMap { Self.isUsable($0.extent) ? $0 : nil }
            out = drawCamera(picture, place, isStill: pose.still != nil, at: t, over: out)
        }

        // 5) The pressed shortcut, and above everything what is being said (neither is ever zoomed).
        if let shortcut = keys?.image(at: t) { out = shortcut.composited(over: out) }
        if let said = subtitles?.image(at: t) { out = said.composited(over: out) }

        return out.cropped(to: canvas)
    }

    // MARK: - Frame bookkeeping

    private func resolveFrames(screen: CIImage?, camera: CIImage?) -> (screen: CIImage?, camera: CIImage?) {
        frameLock.lock()
        defer { frameLock.unlock() }
        if let screen, Self.isUsable(screen.extent) { lastScreen = screen }
        if let camera, Self.isUsable(camera.extent) { lastCamera = camera }
        let s = (screen.map { Self.isUsable($0.extent) } ?? false) ? screen : lastScreen
        let c = (camera.map { Self.isUsable($0.extent) } ?? false) ? camera : lastCamera
        return (s, c)
    }

    private static func isUsable(_ r: CGRect) -> Bool {
        !r.isNull && !r.isInfinite && r.width >= 1 && r.height >= 1 && r.width.isFinite && r.height.isFinite
    }

    // MARK: - Geometry

    /// `area` in fractions (TOP-LEFT origin) -> the same part of `rect` (CI, BOTTOM-LEFT origin).
    private static func part(_ area: CGRect, of rect: CGRect) -> CGRect {
        guard area != CropArea.everything else { return rect }
        return CGRect(x: rect.minX + area.minX * rect.width, y: rect.maxY - area.maxY * rect.height,
                      width: area.width * rect.width, height: area.height * rect.height)
    }

    private static func aspectFit(_ size: CGSize, in rect: CGRect) -> CGRect {
        guard size.width > 0, size.height > 0, rect.width > 0, rect.height > 0 else { return rect }
        let k = min(rect.width / size.width, rect.height / size.height)
        let w = size.width * k, h = size.height * k
        // Nearly identical aspect (recorders round sizes): fill the rect exactly.
        if abs(w - rect.width) < 1.5 && abs(h - rect.height) < 1.5 { return rect }
        return CGRect(x: rect.midX - w / 2, y: rect.midY - h / 2, width: w, height: h)
    }

    // MARK: - Masks

    /// A masked area of one frame, reduced to a few cells, each the average of what it covers.
    private final class HiddenArea {
        let kind: MaskKind
        /// In fractions of the shown part of the recording (TOP-LEFT origin)
        let area: CGRect
        let columns: CGFloat
        let rows: CGFloat
        private let reduced: CIImage
        /// In memory of their own: whatever is drawn from them, the original cannot be read. Made when they are first
        /// needed, as a zoom can leave the area outside. Nil: there is no memory.
        private(set) lazy var cells: CIImage? = RenderContext.pixels(
            of: reduced, in: CGRect(x: 0, y: 0, width: columns, height: rows))

        /// Nil if nothing of it is shown.
        init?(_ mask: MaskSegment, of frame: CIImage, shown: CGRect) {
            guard (mask.x + mask.y + mask.width + mask.height).isFinite, mask.width > 0, mask.height > 0 else { return nil }
            let part = mask.rect.intersection(shown)
            guard part.width > 0, part.height > 0 else { return nil }
            let extent = frame.extent
            let source = FrameRenderer.part(part, of: extent)
            let strength = mask.strength.isFinite ? min(max(mask.strength, 0), 1) : 0.5
            let cell = min(extent.width, extent.height) * CGFloat(0.012 + 0.033 * strength)
            // One cell is the average of everything: a plain color that fits the surroundings.
            let most: CGFloat = mask.kind == .cover ? 1 : 200
            let columns = min(max((source.width / cell).rounded(), 1), most)
            let rows = min(max((source.height / cell).rounded(), 1), most)
            self.kind = mask.kind
            self.area = CGRect(x: (part.minX - shown.minX) / shown.width, y: (part.minY - shown.minY) / shown.height,
                               width: part.width / shown.width, height: part.height / shown.height)
            self.columns = columns
            self.rows = rows
            self.reduced = frame.cropped(to: source.integral.intersection(extent)).clampedToExtent()
                .transformed(by: CGAffineTransform(translationX: -source.minX, y: -source.minY)
                    .concatenating(CGAffineTransform(scaleX: columns / source.width, y: rows / source.height)),
                             highQualityDownsample: true)
        }
    }

    /// - shown: the part of the frame that is seen, in fractions of it (TOP-LEFT origin)
    private func hiddenAreas(of frame: CIImage?, shown: CGRect, at time: Double) -> [HiddenArea] {
        guard let frame, Self.isUsable(frame.extent) else { return [] }
        return context.project.masks.compactMap { mask in
            guard time >= mask.start, time < mask.end else { return nil }
            return HiddenArea(mask, of: frame, shown: shown)
        }
    }

    /// Covers a masked area of `picture`, the recording as it lies at `screen`.
    /// - margin: how much farther than its edge, in pixels
    private func hide(_ hidden: HiddenArea, screen: CGRect, margin: CGFloat = 0, in picture: CIImage) -> CIImage {
        let place = Self.part(hidden.area, of: screen).insetBy(dx: -margin, dy: -margin)
        guard place.width > 0, place.height > 0, place.intersects(layoutInfo.canvas), place.intersects(picture.extent) else {
            return picture
        }
        let cover: CIImage
        if let cells = hidden.cells {
            let scaleX = place.width / hidden.columns, scaleY = place.height / hidden.rows
            let enlarged: CIImage
            if hidden.kind == .blur {
                // B = 1, C = 0: the cubic B-spline, soft and without a grid.
                enlarged = cells.clampedToExtent().applyingFilter("CIBicubicScaleTransform", parameters: [
                    kCIInputScaleKey: scaleY, kCIInputAspectRatioKey: scaleX / scaleY, "inputB": 1, "inputC": 0,
                ])
            } else {
                enlarged = cells.clampedToExtent().samplingNearest()
                    .transformed(by: CGAffineTransform(scaleX: scaleX, y: scaleY))
            }
            cover = enlarged.transformed(by: CGAffineTransform(translationX: place.minX, y: place.minY))
        } else {
            cover = CIImage(color: CIColor(red: 0, green: 0, blue: 0))   // no memory: better black than readable
        }
        return cover.cropped(to: place.insetBy(dx: -1, dy: -1).integral).applyingFilter("CIBlendWithMask", parameters: [
            kCIInputBackgroundImageKey: picture,
            kCIInputMaskImageKey: Self.roundedRect(place, radius: 0, color: CIColor(red: 1, green: 1, blue: 1)),
        ]).cropped(to: picture.extent)
    }

    // MARK: - Static layers

    /// Background and shadows of an arrangement: they only change with the settings and with the layout.
    private func baseLayer(_ arrangement: Arrangement) -> CIImage {
        layer(arrangement, among: "base") { BackgroundLibrary.image(for: style.background, size: layoutInfo.canvas.size) }
    }

    /// The shadows alone, for a background that changes with every picture.
    private func shadowLayer(_ arrangement: Arrangement) -> CIImage {
        layer(arrangement, among: "shadows") {
            CIImage(color: CIColor(red: 0, green: 0, blue: 0, alpha: 0)).cropped(to: layoutInfo.canvas)
        }
    }

    private func layer(_ arrangement: Arrangement, among kind: String, over background: () -> CIImage) -> CIImage {
        let canvas = layoutInfo.canvas
        let camera = arrangement.kind == .split ? arrangement.camera : nil
        let key = "\(String(describing: arrangement.screen)) \(arrangement.screenRadius) \(String(describing: camera))"
        return context.layerCache.image(key, among: kind) {
            var image = background()
            if let screen = arrangement.screen { image = screenShadow(screen, radius: arrangement.screenRadius, over: image) }
            if let camera { image = screenShadow(camera, radius: arrangement.cameraRadius, over: image) }
            return RenderContext.rasterize(image.cropped(to: canvas), in: canvas)
        }
    }

    /// The background alone. Only videos whose layout changes need it; black if it is the recording itself.
    private func backgroundLayer() -> CIImage {
        let canvas = layoutInfo.canvas
        return context.layerCache.image("background") {
            let image = BackgroundLibrary.image(for: style.background, size: canvas.size)
            return RenderContext.rasterize(image.cropped(to: canvas), in: canvas)
        }
    }

    /// How much of its light the recording keeps as a background: it has to stand out against itself.
    private static let dimmed: CGFloat = 0.6

    /// The recording itself, filling the canvas, blurred and a little darker. What is masked is so here too, and before
    /// the blur.
    private func filling(_ frame: CIImage?, hiding areas: [HiddenArea]) -> CIImage {
        guard let frame, Self.isUsable(frame.extent) else { return backgroundLayer() }
        let canvas = layoutInfo.canvas, background = style.background
        let wanted = background.videoBlur ?? BackgroundStyle.usualVideoBlur
        let sigma = CGFloat(wanted.isFinite ? min(max(wanted, 10), 60) : BackgroundStyle.usualVideoBlur) * layoutInfo.unit
        // Drawn small and enlarged: after the blur that makes no difference.
        let shrink = max(1, sigma / 5)
        let small = CGRect(x: 0, y: 0, width: max(1, (canvas.width / shrink).rounded()),
                           height: max(1, (canvas.height / shrink).rounded()))
        let source = Self.part(context.shownArea, of: frame.extent)
        let k = max(small.width / source.width, small.height / source.height)
        let all = CGRect(x: small.midX - source.width * k / 2, y: small.midY - source.height * k / 2,
                         width: source.width * k, height: source.height * k)
        let toSmall = CGAffineTransform(translationX: -source.midX, y: -source.midY)
            .concatenating(CGAffineTransform(scaleX: k, y: k))
            .concatenating(CGAffineTransform(translationX: small.midX, y: small.midY))
        let shown = source == frame.extent ? frame : frame.cropped(to: source.integral.intersection(frame.extent))
        var picture = shown.clampedToExtent().transformed(by: toSmall, highQualityDownsample: true).cropped(to: small)
        // Two pixels more on each side: those are mixed from both.
        for area in areas { picture = hide(area, screen: all, margin: 2, in: picture) }
        let light = Self.dimmed
        let filled = picture.clampedToExtent()
            .applyingGaussianBlur(sigma: Double(sigma * small.width / canvas.width))
            .applyingFilter("CIColorMatrix", parameters: [
                "inputRVector": CIVector(x: light, y: 0, z: 0, w: 0),
                "inputGVector": CIVector(x: 0, y: light, z: 0, w: 0),
                "inputBVector": CIVector(x: 0, y: 0, z: light, w: 0),
            ])
            .transformed(by: CGAffineTransform(scaleX: canvas.width / small.width, y: canvas.height / small.height))
            .cropped(to: canvas)
        guard let grain = background.grain, grain.isFinite, grain > 0.004 else { return filled }
        return BackgroundLibrary.grained(filled, amount: min(grain, 1), rect: canvas)
    }

    /// A soft, wide drop shadow slightly below the screen, plus a tight contact shadow that defines the edge.
    /// - scale: that of the whole canvas
    /// - strength: 0 ... 1
    private func screenShadow(_ rect: CGRect, radius: CGFloat, scale: CGFloat = 1, strength: CGFloat = 1,
                              over background: CIImage) -> CIImage {
        let canvas = layoutInfo.canvas, unit = layoutInfo.unit
        let opacity = CGFloat(style.shadowOpacity.isFinite ? min(max(style.shadowOpacity, 0), 1) : 0) * strength
        let blur = CGFloat(style.shadowRadius.isFinite ? min(max(style.shadowRadius, 0), 300) : 0) * unit
        guard opacity > 0.001, rect.width >= 1, rect.height >= 1 else { return background }
        var image = background
        if blur > 0.5 {
            let shape = Self.roundedRect(rect.offsetBy(dx: 0, dy: -blur * 0.3 * scale), radius: radius,
                                         color: CIColor(red: 0, green: 0, blue: 0, alpha: opacity))
            let soft = shape.applyingGaussianBlur(sigma: Double(blur * scale) * 0.5).cropped(to: canvas)
            image = soft.composited(over: image)
        }
        let contact = Self.roundedRect(rect.offsetBy(dx: 0, dy: -unit * scale), radius: radius,
                                       color: CIColor(red: 0, green: 0, blue: 0, alpha: opacity * 0.45))
            .applyingGaussianBlur(sigma: Double(max(1, 2.5 * unit) * scale))
            .cropped(to: canvas)
        return contact.composited(over: image)
    }

    // MARK: - Camera

    /// - frame: nil if there is no picture of it
    private func drawCamera(_ frame: CIImage?, _ place: Pose.Camera, isStill: Bool, at time: Double,
                            over background: CIImage) -> CIImage {
        // Without a picture a bubble is left out, but a place of its own beside the screen must not stay empty.
        if frame == nil && place.framing == 0 { return background }
        var out = background
        let rect = place.rect, radius = min(place.radius, min(rect.width, rect.height) / 2)

        // Over the screen it has a shadow of its own.
        let shadowOpacity = place.framing < 0 ? 0 : 0.42 * (1 - place.framing) * place.opacity
        if cameraStyle.shadow && shadowOpacity > 0 {
            let sigma = max(2, rect.width * 0.045)
            let bounds = rect.insetBy(dx: -sigma * 3.5, dy: -sigma * 3.5).intersection(layoutInfo.canvas)
            func shadow() -> CIImage {
                let shape = Self.roundedRect(rect.offsetBy(dx: 0, dy: -rect.width * 0.022), radius: radius,
                                             color: CIColor(red: 0, green: 0, blue: 0, alpha: shadowOpacity))
                return shape.applyingGaussianBlur(sigma: Double(sigma)).cropped(to: bounds)
            }
            let drawn = !isStill ? shadow() : context.layerCache.image("\(rect) \(radius)", among: "cameraShadow") {
                RenderContext.rasterize(shadow(), in: bounds)
            }
            out = drawn.composited(over: out)
        }

        var picture: CIImage
        if let frame {
            // The middle of the picture, as much of it as its place has room for.
            let ext = face.map { Self.part($0, of: frame.extent) } ?? frame.extent
            let k = max(rect.width / ext.width, rect.height / ext.height)
            // A camera shows its own user as a mirror does. In a film everybody has seen the face as it is.
            let transform = CGAffineTransform(translationX: -ext.midX, y: -ext.midY)
                .concatenating(CGAffineTransform(scaleX: cameraStyle.mirror && face == nil ? -k : k, y: k))
                .concatenating(CGAffineTransform(translationX: rect.midX, y: rect.midY))
            var seen = frame
            var hidden: [HiddenArea] = []
            if face != nil {
                // Nothing of the game beside it gets into its edges, and what is covered in the film stays covered here.
                let w = rect.width / k, h = rect.height / k
                let used = CGRect(x: ext.midX - w / 2, y: ext.midY - h / 2, width: w, height: h)
                seen = frame.cropped(to: used.integral.intersection(frame.extent))
                let all = frame.extent
                hidden = hiddenAreas(of: frame, shown: CGRect(x: (used.minX - all.minX) / all.width,
                                                              y: (all.maxY - used.maxY) / all.height,
                                                              width: used.width / all.width,
                                                              height: used.height / all.height), at: time)
            }
            picture = seen.clampedToExtent()
                .transformed(by: transform, highQualityDownsample: true)
                .cropped(to: rect)
            for area in hidden { picture = hide(area, screen: rect, in: picture) }
        } else {
            picture = CIImage(color: CIColor(red: 0.1, green: 0.1, blue: 0.11)).cropped(to: rect)
        }
        if place.opacity < 0.999 {
            let mask = Self.roundedRect(rect, radius: radius > 0.5 ? radius : 0,
                                        color: CIColor(red: 1, green: 1, blue: 1, alpha: max(0, place.opacity)))
            out = picture.applyingFilter("CIBlendWithAlphaMask", parameters: [
                kCIInputBackgroundImageKey: out,
                kCIInputMaskImageKey: mask,
            ])
        } else if radius > 0.5 {
            let mask = Self.roundedRect(rect, radius: radius, color: CIColor(red: 1, green: 1, blue: 1))
            out = picture.applyingFilter("CIBlendWithMask", parameters: [
                kCIInputBackgroundImageKey: out,
                kCIInputMaskImageKey: mask,
            ])
        } else {
            out = picture.composited(over: out)
        }

        let widest = cameraStyle.borderWidth.isFinite ? min(max(cameraStyle.borderWidth, 0), 60) : 0
        let borderWidth = CGFloat(widest) * layoutInfo.unit * place.border
        guard borderWidth >= 0.5 else { return out }
        var ring = Self.roundedRect(rect, radius: radius, color: cameraStyle.borderColor.ciColor)
        if min(rect.width, rect.height) - 2 * borderWidth > 1 {
            let inner = Self.roundedRect(rect.insetBy(dx: borderWidth, dy: borderWidth), radius: max(0, radius - borderWidth),
                                         color: CIColor(red: 1, green: 1, blue: 1))
            ring = ring.applyingFilter("CISourceOutCompositing", parameters: [kCIInputBackgroundImageKey: inner])
        }
        return Self.faded(ring, to: place.opacity).composited(over: out)
    }

    // MARK: - Cursor & clicks

    private func cursorImage(tip: CGPoint, height: CGFloat, press: Double, opacity: Double) -> CIImage {
        let target = max(4, height * CGFloat(press.isFinite ? min(max(press, 0.5), 1.2) : 1))
        // Rasterize at the next 1/8-octave step and scale down slightly: crisp at every zoom level
        // while keeping the number of distinct cached bitmaps small.
        let quantized = min(1024, pow(2, (log2(target) * 8).rounded(.up) / 8))
        let art = CursorTimeline.cursorImage(height: quantized)
        let k = target / quantized
        let transform = CGAffineTransform(translationX: -art.hotspot.x, y: -art.hotspot.y)
            .concatenating(CGAffineTransform(scaleX: k, y: k))
            .concatenating(CGAffineTransform(translationX: tip.x, y: tip.y))
        return Self.faded(art.image.transformed(by: transform), to: CGFloat(opacity))
    }

    private func rippleImage(center: CGPoint, progress: Double, largest maxRadius: CGFloat) -> CIImage {
        let u = min(max(progress, 0), 1)
        let eased = 1 - pow(1 - u, 3)
        let r = maxRadius * CGFloat(0.28 + 0.72 * eased)
        let color = cursorStyle.clickColor
        let baseAlpha = color.a.isFinite ? min(max(color.a, 0), 1) : 0.55
        let fillAlpha = baseAlpha * 0.6 * pow(1 - u, 1.6)
        let ringAlpha = min(1, baseAlpha * 1.35) * pow(1 - u, 1.15)
        let ringWidth = max(1.5, maxRadius * 0.085)
        let edge: CGFloat = 1.2
        let clear = CIColor(red: 0, green: 0, blue: 0, alpha: 0)

        func tint(_ alpha: Double) -> CIColor {
            CIColor(red: CGFloat(color.r), green: CGFloat(color.g), blue: CGFloat(color.b), alpha: CGFloat(alpha),
                    colorSpace: RenderContext.sRGB) ?? CIColor(red: 0.25, green: 0.55, blue: 1, alpha: CGFloat(alpha))
        }

        let disc = Self.radial(center: center, r0: max(0, r - edge), r1: r, c0: tint(fillAlpha), c1: clear)
        let outer = Self.radial(center: center, r0: max(0, r - edge), r1: r, c0: tint(ringAlpha), c1: clear)
        let innerR = max(0, r - ringWidth)
        let inner = Self.radial(center: center, r0: max(0, innerR - edge), r1: innerR,
                                c0: CIColor(red: 1, green: 1, blue: 1), c1: clear)
        let ring = outer.applyingFilter("CISourceOutCompositing", parameters: [kCIInputBackgroundImageKey: inner])
        let bounds = CGRect(x: center.x - r - 2, y: center.y - r - 2, width: r * 2 + 4, height: r * 2 + 4)
        return ring.composited(over: disc).cropped(to: bounds)
    }

    // MARK: - CI helpers

    private static func faded(_ image: CIImage, to opacity: CGFloat) -> CIImage {
        guard opacity < 0.999 else { return image }
        return image.applyingFilter("CIColorMatrix", parameters: [
            "inputAVector": CIVector(x: 0, y: 0, z: 0, w: max(0, opacity)),
        ])
    }

    private static func roundedRect(_ rect: CGRect, radius: CGFloat, color: CIColor) -> CIImage {
        guard let filter = CIFilter(name: "CIRoundedRectangleGenerator") else {
            return CIImage(color: color).cropped(to: rect)
        }
        filter.setValue(CIVector(cgRect: rect), forKey: "inputExtent")
        filter.setValue(max(0, radius), forKey: "inputRadius")
        filter.setValue(color, forKey: "inputColor")
        return filter.outputImage ?? CIImage(color: color).cropped(to: rect)
    }

    private static func radial(center: CGPoint, r0: CGFloat, r1: CGFloat, c0: CIColor, c1: CIColor) -> CIImage {
        guard let filter = CIFilter(name: "CIRadialGradient") else { return CIImage.empty() }
        filter.setValue(CIVector(cgPoint: center), forKey: "inputCenter")
        filter.setValue(r0, forKey: "inputRadius0")
        filter.setValue(max(r1, r0 + 0.01), forKey: "inputRadius1")
        filter.setValue(c0, forKey: "inputColor0")
        filter.setValue(c1, forKey: "inputColor1")
        return filter.outputImage ?? CIImage.empty()
    }
}
