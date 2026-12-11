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

    private let layoutInfo: CanvasLayout
    private let style: StyleSettings
    private let cameraStyle: CameraStyle
    private let cursorStyle: CursorStyle
    /// Cursor height in canvas pixels at zoom 1 (before press animation).
    private let cursorBaseHeight: CGFloat
    /// Screen corner radius in canvas pixels at zoom 1.
    private let cornerRadius: CGFloat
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
        self.cursorStyle = project.cursorStyle

        var captureWidth = context.events.captureWidth
        if !(captureWidth.isFinite && captureWidth > 0) {
            captureWidth = Double(project.screen.pixelWidth) / max(project.screen.scale, 1)
        }
        if !(captureWidth.isFinite && captureWidth > 0) { captureWidth = Double(max(layout.screenRect.width, 1)) }
        let size = project.cursorStyle.size.isFinite ? min(max(project.cursorStyle.size, 0.25), 8) : 1.6
        self.cursorBaseHeight = 22 * layout.screenRect.width / CGFloat(captureWidth) * CGFloat(size)

        let radius = project.style.cornerRadius.isFinite ? max(0, project.style.cornerRadius) : 0
        self.cornerRadius = min(CGFloat(radius) * layout.unit,
                                min(layout.screenRect.width, layout.screenRect.height) / 2)
        self.hasCursorData = !context.events.cursor.isEmpty
    }

    // MARK: - Layout

    /// Layout for the given project + render size (pure; also used by the editor for hit-testing).
    static func layout(project: Project, renderSize: CGSize) -> CanvasLayout {
        let width = renderSize.width.isFinite ? max(0, renderSize.width) : 0
        let height = renderSize.height.isFinite ? max(0, renderSize.height) : 0
        let canvas = CGRect(x: 0, y: 0, width: width, height: height)
        let shortSide = min(width, height)
        let unit = shortSide > 0 ? shortSide / 1080 : 1

        let paddingFraction = project.style.padding.isFinite ? min(max(project.style.padding, 0), 0.45) : 0.08
        let padding = CGFloat(paddingFraction) * shortSide
        let available = CGRect(x: padding, y: padding,
                               width: max(0, width - padding * 2), height: max(0, height - padding * 2))

        var aspect = Double(project.screen.pixelWidth) / Double(max(project.screen.pixelHeight, 1))
        if !(aspect.isFinite && aspect > 0) || project.screen.pixelWidth <= 0 { aspect = 16.0 / 10.0 }
        var screenW = available.width
        var screenH = screenW / CGFloat(aspect)
        if screenH > available.height {
            screenH = available.height
            screenW = screenH * CGFloat(aspect)
        }
        let roundedW = screenW.rounded(), roundedH = screenH.rounded()
        let screenRect = CGRect(x: (available.midX - roundedW / 2).rounded(),
                                y: (available.midY - roundedH / 2).rounded(),
                                width: roundedW, height: roundedH)

        var cameraRect: CGRect?
        let cam = project.cameraStyle
        if project.hasCameraVideo && cam.visible && shortSide > 0 {
            let sizeFraction = cam.size.isFinite ? min(max(cam.size, 0.05), 0.9) : 0.24
            let marginFraction = cam.margin.isFinite ? min(max(cam.margin, 0), 0.3) : 0.04
            let side = max(2, (CGFloat(sizeFraction) * shortSide).rounded())
            let margin = (CGFloat(marginFraction) * shortSide).rounded()
            let left = margin
            let right = width - margin - side
            let bottom = margin
            let top = height - margin - side
            switch cam.corner {
            case .topLeft: cameraRect = CGRect(x: left, y: top, width: side, height: side)
            case .topRight: cameraRect = CGRect(x: right, y: top, width: side, height: side)
            case .bottomLeft: cameraRect = CGRect(x: left, y: bottom, width: side, height: side)
            case .bottomRight: cameraRect = CGRect(x: right, y: bottom, width: side, height: side)
            }
        }
        return CanvasLayout(canvas: canvas, screenRect: screenRect, cameraRect: cameraRect, unit: unit)
    }

    // MARK: - Rendering

    /// screen/camera: the decoded source frames (nil if unavailable).
    /// sourceTime: SOURCE seconds for this frame.
    /// Returns an image whose extent is exactly CGRect(origin: .zero, size: context.renderSize).
    func render(screen: CIImage?, camera: CIImage?, sourceTime: Double) -> CIImage {
        let layout = layoutInfo
        let canvas = layout.canvas
        guard canvas.width >= 1, canvas.height >= 1 else { return CIImage.empty() }
        let t = sourceTime.isFinite ? sourceTime : 0
        let frames = resolveFrames(screen: screen, camera: camera)

        // Zoom: one transform for the whole scene (applied per layer so that everything stays sharp).
        let zoomState = context.zoom.state(at: t)
        let (zoom, s) = zoomTransform(zoomState, layout: layout)

        // 1) Background + shadow (static, cached).
        var out = baseLayer()
        if s > 1.0001 { out = out.transformed(by: zoom) }

        // 2) Screen recording with rounded corners.
        let screenDest = layout.screenRect.applying(zoom)
        if let frame = frames.screen, Self.isUsable(frame.extent) {
            let ext = frame.extent
            let fit = Self.aspectFit(ext.size, in: screenDest)
            let transform = CGAffineTransform(translationX: -ext.minX, y: -ext.minY)
                .concatenating(CGAffineTransform(scaleX: fit.width / ext.width, y: fit.height / ext.height))
                .concatenating(CGAffineTransform(translationX: fit.minX, y: fit.minY))
            let placed = frame.clampedToExtent()
                .transformed(by: transform, highQualityDownsample: true)
                .cropped(to: fit)
            let radius = min(cornerRadius * s, min(fit.width, fit.height) / 2)
            if radius > 0.5 {
                let mask = Self.roundedRect(fit, radius: radius, color: CIColor(red: 1, green: 1, blue: 1))
                out = placed.applyingFilter("CIBlendWithMask", parameters: [
                    kCIInputBackgroundImageKey: out,
                    kCIInputMaskImageKey: mask,
                ])
            } else {
                out = placed.composited(over: out)
            }
        }

        // 3) Click ripples + cursor (positions follow the zoom, sizes scale with it). Hiding the cursor hides both.
        if cursorStyle.visible && (hasCursorData || cursorStyle.showClicks) {
            let cursor = context.cursor.state(at: t)
            for ripple in cursor.ripples {
                let center = screenPoint(ripple.position, layout: layout).applying(zoom)
                out = rippleImage(center: center, progress: ripple.progress, zoom: s).composited(over: out)
            }
            if hasCursorData && cursor.opacity > 0.004 {
                let tip = screenPoint(cursor.position, layout: layout).applying(zoom)
                out = cursorImage(tip: tip, zoom: s, press: cursor.pressScale, opacity: cursor.opacity)
                    .composited(over: out)
            }
        }

        // 4) Camera bubble (never zoomed).
        if let rect = layout.cameraRect, let cam = frames.camera, Self.isUsable(cam.extent) {
            out = drawCamera(cam, in: rect, over: out)
        }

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

    /// Normalized screen point (TOP-LEFT origin) -> canvas point (CI, BOTTOM-LEFT origin), unzoomed.
    private func screenPoint(_ p: CGPoint, layout: CanvasLayout) -> CGPoint {
        let r = layout.screenRect
        return CGPoint(x: r.minX + p.x * r.width, y: r.maxY - p.y * r.height)
    }

    /// Viewport = canvas / scale centered on the focus point, clamped inside the canvas;
    /// returns the transform mapping that viewport onto the full canvas.
    private func zoomTransform(_ state: ZoomState, layout: CanvasLayout) -> (CGAffineTransform, CGFloat) {
        let s = CGFloat(state.scale.isFinite ? min(max(state.scale, 1), 20) : 1)
        guard s > 1.0001 else { return (.identity, 1) }
        let canvas = layout.canvas
        let focus = screenPoint(CGPoint(x: state.center.x.isFinite ? state.center.x : 0.5,
                                        y: state.center.y.isFinite ? state.center.y : 0.5), layout: layout)
        let vw = canvas.width / s, vh = canvas.height / s
        let vx = min(max(focus.x - vw / 2, canvas.minX), canvas.maxX - vw)
        let vy = min(max(focus.y - vh / 2, canvas.minY), canvas.maxY - vh)
        return (CGAffineTransform(a: s, b: 0, c: 0, d: s, tx: -vx * s, ty: -vy * s), s)
    }

    private static func aspectFit(_ size: CGSize, in rect: CGRect) -> CGRect {
        guard size.width > 0, size.height > 0, rect.width > 0, rect.height > 0 else { return rect }
        let k = min(rect.width / size.width, rect.height / size.height)
        let w = size.width * k, h = size.height * k
        // Nearly identical aspect (recorders round sizes): fill the rect exactly.
        if abs(w - rect.width) < 1.5 && abs(h - rect.height) < 1.5 { return rect }
        return CGRect(x: rect.midX - w / 2, y: rect.midY - h / 2, width: w, height: h)
    }

    // MARK: - Static layers

    private func baseLayer() -> CIImage {
        let layout = layoutInfo
        return context.layerCache.image("base") {
            let canvas = layout.canvas
            var image = BackgroundLibrary.image(for: style.background, size: canvas.size)
            let opacity = style.shadowOpacity.isFinite ? min(max(style.shadowOpacity, 0), 1) : 0
            let blur = CGFloat(style.shadowRadius.isFinite ? min(max(style.shadowRadius, 0), 300) : 0) * layout.unit
            let rect = layout.screenRect
            if opacity > 0.001 && rect.width >= 1 && rect.height >= 1 {
                // Soft, wide drop shadow slightly below the screen ...
                if blur > 0.5 {
                    let shape = Self.roundedRect(rect.offsetBy(dx: 0, dy: -blur * 0.3), radius: cornerRadius,
                                                 color: CIColor(red: 0, green: 0, blue: 0, alpha: CGFloat(opacity)))
                    let soft = shape.applyingGaussianBlur(sigma: Double(blur) * 0.5).cropped(to: canvas)
                    image = soft.composited(over: image)
                }
                // ... plus a tight contact shadow that defines the edge.
                let contact = Self.roundedRect(rect.offsetBy(dx: 0, dy: -layout.unit), radius: cornerRadius,
                                               color: CIColor(red: 0, green: 0, blue: 0, alpha: CGFloat(opacity * 0.45)))
                    .applyingGaussianBlur(sigma: Double(max(1, 2.5 * layout.unit)))
                    .cropped(to: canvas)
                image = contact.composited(over: image)
            }
            return RenderContext.rasterize(image.cropped(to: canvas), in: canvas)
        }
    }

    private func cameraRadius(_ rect: CGRect) -> CGFloat {
        switch cameraStyle.shape {
        case .circle: return rect.width / 2
        case .roundedRect:
            let r = cameraStyle.roundness.isFinite ? min(max(cameraStyle.roundness, 0), 0.5) : 0.22
            return CGFloat(r) * rect.width
        case .square: return 0
        }
    }

    private func drawCamera(_ frame: CIImage, in rect: CGRect, over background: CIImage) -> CIImage {
        var out = background
        let ext = frame.extent
        let side = min(ext.width, ext.height)
        let k = rect.width / side
        let transform = CGAffineTransform(translationX: -ext.midX, y: -ext.midY)
            .concatenating(CGAffineTransform(scaleX: cameraStyle.mirror ? -k : k, y: k))
            .concatenating(CGAffineTransform(translationX: rect.midX, y: rect.midY))
        let placed = frame.clampedToExtent()
            .transformed(by: transform, highQualityDownsample: true)
            .cropped(to: rect)
        let radius = cameraRadius(rect)
        let unit = layoutInfo.unit
        let canvas = layoutInfo.canvas

        if cameraStyle.shadow {
            let shadow = context.layerCache.image("cameraShadow") {
                let sigma = Double(max(2, rect.width * 0.045))
                let shape = Self.roundedRect(rect.offsetBy(dx: 0, dy: -rect.width * 0.022), radius: radius,
                                             color: CIColor(red: 0, green: 0, blue: 0, alpha: 0.42))
                let bounds = rect.insetBy(dx: -CGFloat(sigma) * 3.5, dy: -CGFloat(sigma) * 3.5)
                    .intersection(canvas)
                let blurred = shape.applyingGaussianBlur(sigma: sigma).cropped(to: bounds)
                return RenderContext.rasterize(blurred, in: bounds)
            }
            out = shadow.composited(over: out)
        }

        if radius > 0.5 {
            let mask = context.layerCache.image("cameraMask") {
                Self.roundedRect(rect, radius: radius, color: CIColor(red: 1, green: 1, blue: 1))
            }
            out = placed.applyingFilter("CIBlendWithMask", parameters: [
                kCIInputBackgroundImageKey: out,
                kCIInputMaskImageKey: mask,
            ])
        } else {
            out = placed.composited(over: out)
        }

        let borderWidth = CGFloat(cameraStyle.borderWidth.isFinite ? min(max(cameraStyle.borderWidth, 0), 60) : 0) * unit
        if borderWidth >= 0.5 {
            let ring = context.layerCache.image("cameraBorder") {
                let outer = Self.roundedRect(rect, radius: radius, color: cameraStyle.borderColor.ciColor)
                let innerRect = rect.insetBy(dx: borderWidth, dy: borderWidth)
                guard innerRect.width > 1, innerRect.height > 1 else { return outer }
                let inner = Self.roundedRect(innerRect, radius: max(0, radius - borderWidth),
                                             color: CIColor(red: 1, green: 1, blue: 1))
                return outer.applyingFilter("CISourceOutCompositing", parameters: [kCIInputBackgroundImageKey: inner])
            }
            out = ring.composited(over: out)
        }
        return out
    }

    // MARK: - Cursor & clicks

    private func cursorImage(tip: CGPoint, zoom s: CGFloat, press: Double, opacity: Double) -> CIImage {
        let target = max(4, cursorBaseHeight * s * CGFloat(press.isFinite ? min(max(press, 0.5), 1.2) : 1))
        // Rasterize at the next 1/8-octave step and scale down slightly: crisp at every zoom level
        // while keeping the number of distinct cached bitmaps small.
        let quantized = min(1024, pow(2, (log2(target) * 8).rounded(.up) / 8))
        let art = CursorTimeline.cursorImage(height: quantized)
        let k = target / quantized
        let transform = CGAffineTransform(translationX: -art.hotspot.x, y: -art.hotspot.y)
            .concatenating(CGAffineTransform(scaleX: k, y: k))
            .concatenating(CGAffineTransform(translationX: tip.x, y: tip.y))
        var image = art.image.transformed(by: transform)
        if opacity < 0.999 {
            image = image.applyingFilter("CIColorMatrix", parameters: [
                "inputAVector": CIVector(x: 0, y: 0, z: 0, w: CGFloat(max(0, opacity))),
            ])
        }
        return image
    }

    private func rippleImage(center: CGPoint, progress: Double, zoom s: CGFloat) -> CIImage {
        let u = min(max(progress, 0), 1)
        let eased = 1 - pow(1 - u, 3)
        let maxRadius = max(6, cursorBaseHeight * 0.95) * s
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
