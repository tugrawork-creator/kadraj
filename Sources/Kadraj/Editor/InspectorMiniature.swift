import SwiftUI

/// A made-up window and somebody in front of the camera: what small pictures of a look consist of. The same drawing as
/// on Windows (Miniature.cs).
@MainActor
enum InsMiniature {
    /// The numbers of a look are for a picture twenty times as large: corners and shadows would not be seen.
    static let exaggeration: CGFloat = 2.4

    private static let paper = RGBAColor(hex: 0xF1F3F7).color
    private static let bar = RGBAColor(hex: 0xD9DEE7).color
    private static let line = RGBAColor(hex: 0xC3CAD6).color
    private static let room = Gradient(colors: [RGBAColor(hex: 0x6E7BFF).color, RGBAColor(hex: 0xB65CF2).color])

    /// The largest rectangle of this ratio (width / height) in the middle of another.
    static func fitted(_ ratio: CGFloat, in r: CGRect) -> CGRect {
        let width = min(r.width, r.height * ratio), height = min(r.height, r.width / ratio)
        return CGRect(x: r.midX - width / 2, y: r.midY - height / 2, width: width, height: height)
    }

    /// The smallest one that covers it.
    private static func filling(_ ratio: CGFloat, _ r: CGRect) -> CGRect {
        let width = max(r.width, r.height * ratio), height = max(r.height, r.width / ratio)
        return CGRect(x: r.midX - width / 2, y: r.midY - height / 2, width: width, height: height)
    }

    /// - photo: the picture of the background, if it is one and could be read
    static func drawBackground(_ context: GraphicsContext, _ background: BackgroundStyle, photo: NSImage?, in video: CGRect) {
        let area = Path(video)
        switch background.kind {
        case .none:
            context.fill(area, with: .color(.black))
        case .solid:
            context.fill(area, with: .color(background.solid.color))
        case .video:
            let grays = Gradient(colors: [RGBAColor(hex: 0x8B909A).color, RGBAColor(hex: 0x62676F).color])
            context.fill(area, with: .linearGradient(grays, startPoint: video.origin,
                                                     endPoint: CGPoint(x: video.maxX, y: video.maxY)))
        case .gradient, .image:
            if let photo, background.kind == .image, photo.size.height > 0 {
                context.draw(Image(nsImage: photo), in: filling(photo.size.width / photo.size.height, video))
            } else if let preset = BackgroundLibrary.gradient(at: background.gradientIndex),
                      let swatch = BackgroundLibrary.swatch(for: preset) {
                context.draw(Image(decorative: swatch, scale: 2), in: filling(1, video))
            }
        }
    }

    static func drawScreen(_ context: GraphicsContext, _ window: CGRect, corner: CGFloat, style: StyleSettings) {
        guard window.width > 1, window.height > 1 else { return }
        let outline = Path(roundedRect: window, cornerRadius: corner)
        fillShaded(context, outline, style)
        var inside = context
        inside.clip(to: outline)
        inside.fill(Path(CGRect(x: window.minX, y: window.minY, width: window.width, height: window.height * 0.17)),
                    with: .color(bar))
        let height = max(1, window.height * 0.07)
        let lengths: [CGFloat] = [0.5, 0.36, 0.43]
        for (i, length) in lengths.enumerated() {
            inside.fill(Path(CGRect(x: window.minX + window.width * 0.1,
                                    y: window.minY + window.height * 0.32 + CGFloat(i) * height * 2.2,
                                    width: window.width * length, height: height)), with: .color(line))
        }
    }

    /// With the shadow that the screen has.
    private static func fillShaded(_ context: GraphicsContext, _ outline: Path, _ style: StyleSettings) {
        var shaded = context
        if style.shadowOpacity > 0.01 {
            shaded.addFilter(.shadow(color: .black.opacity(min(1, style.shadowOpacity)),
                                     radius: 1.5 + CGFloat(style.shadowRadius) / 20, y: 1))
        }
        shaded.fill(outline, with: .color(paper))
    }

    static func drawCamera(_ context: GraphicsContext, _ r: CGRect, corner: CGFloat) {
        var inside = context
        inside.clip(to: Path(roundedRect: r, cornerRadius: corner))
        inside.fill(Path(r), with: .linearGradient(room, startPoint: CGPoint(x: r.midX, y: r.minY),
                                                   endPoint: CGPoint(x: r.midX, y: r.maxY)))
        let size = min(r.height, r.width * 1.6)
        /// `up`: from the lower edge to its middle; all in parts of the size
        func ellipse(up: CGFloat, width: CGFloat, height: CGFloat) -> Path {
            Path(ellipseIn: CGRect(x: r.midX - size * width, y: r.maxY - size * (up + height),
                                   width: size * width * 2, height: size * height * 2))
        }
        inside.fill(ellipse(up: 0.58, width: 0.17, height: 0.19), with: .color(.white.opacity(0.7)))
        inside.fill(ellipse(up: 0, width: 0.34, height: 0.32), with: .color(.white.opacity(0.7)))
    }

    /// - unit: the short side of the video
    static func drawBorder(_ context: GraphicsContext, _ camera: CameraStyle, _ r: CGRect, corner: CGFloat, unit: CGFloat) {
        guard camera.borderWidth > 0.1 else { return }
        let width = max(0.8, CGFloat(camera.borderWidth) / 1080 * unit * exaggeration)
        context.fill(Path(roundedRect: r.insetBy(dx: -width, dy: -width), cornerRadius: corner + width),
                     with: .color(camera.borderColor.color))
    }

    /// Screen and camera where an arrangement puts them, in this part of the picture.
    static func draw(_ context: GraphicsContext, _ project: Project, _ placement: any CameraPlacement, in video: CGRect) {
        guard video.width > 1, video.height > 1 else { return }
        // Worked out on a large canvas, because everything lies on whole pixels there.
        let scale = max(video.width, video.height) / 2000
        let canvas = CGSize(width: video.width / scale, height: video.height / scale)
        let arrangement = Arrangement(project: project, placement: placement, canvas: canvas)
        func place(_ r: CGRect) -> CGRect {
            CGRect(x: video.minX + r.minX * scale, y: video.minY + (canvas.height - r.maxY) * scale,
                   width: r.width * scale, height: r.height * scale)
        }
        if let screen = arrangement.screen {
            let r = place(screen)
            let corner = min(arrangement.screenRadius * scale * exaggeration, min(r.width, r.height) / 2)
            drawScreen(context, r, corner: corner, style: project.style)
        }
        if let camera = arrangement.camera {
            let r = place(camera), isFrame = arrangement.kind == .split
            let corner = min(arrangement.cameraRadius * scale * (isFrame ? exaggeration : 1), min(r.width, r.height) / 2)
            if isFrame { fillShaded(context, Path(roundedRect: r, cornerRadius: corner), project.style) }
            if arrangement.kind != .camera {
                drawBorder(context, project.cameraStyle, r, corner: corner, unit: min(video.width, video.height))
            }
            drawCamera(context, r, corner: corner)
        }
    }
}

/// The video that is being edited, in small and with another layout.
struct InsLayoutPicture: View {
    let project: Project
    let placement: any CameraPlacement
    /// That of the background
    let photo: NSImage?

    var body: some View {
        Canvas { context, size in
            let all = CGRect(origin: .zero, size: size)
            guard all.width >= 18, all.height >= 18 else { return }
            context.fill(Path(roundedRect: all, cornerRadius: 7), with: .color(.primary.opacity(0.07)))
            let canvas = CompositionBuilder.renderSize(for: project, longSide: 1000)
            let video = InsMiniature.fitted(canvas.width / canvas.height, in: all.insetBy(dx: 5, dy: 5))
            var picture = context
            picture.clip(to: Path(roundedRect: video, cornerRadius: 4))
            InsMiniature.drawBackground(picture, project.style.background, photo: photo, in: video)
            InsMiniature.draw(picture, project, placement, in: video)
        }
        .frame(height: 62)
        .accessibilityHidden(true)
    }
}

/// A layout as a sign in the colour of the text: the picture with the camera's part of it filled.
struct InsLayoutSign: View {
    let placement: any CameraPlacement

    var body: some View {
        Canvas { context, size in
            let all = CGRect(origin: .zero, size: size)
            if placement.kind == .camera {
                context.fill(Path(roundedRect: all, cornerRadius: 2.5), with: .foreground)
                return
            }
            context.stroke(Path(roundedRect: all.insetBy(dx: 0.6, dy: 0.6), cornerRadius: 2), with: .foreground, lineWidth: 1.2)
            if placement.kind == .split {
                let side = placement.side
                let width = side.isBeside ? 5 : all.width - 5, height = side.isBeside ? all.height - 5 : 3
                context.fill(Path(CGRect(x: side == .right ? all.maxX - 2.5 - width : 2.5,
                                         y: side == .bottom ? all.maxY - 2.5 - height : 2.5, width: width, height: height)),
                             with: .foreground)
            } else if placement.kind == .bubble {
                let place = placement.bubblePlace, side: CGFloat = 4, gap: CGFloat = 2.4
                context.fill(Path(ellipseIn: CGRect(x: gap + place.x * (all.width - 2 * gap - side),
                                                    y: gap + place.y * (all.height - 2 * gap - side), width: side, height: side)),
                             with: .foreground)
            }
        }
        .frame(width: 16, height: 11)
        .accessibilityHidden(true)
    }
}
