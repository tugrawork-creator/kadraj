// Draws Kadraj's app icon (original artwork, Liquid Glass style) into an .iconset folder.
// Usage: swift scripts/make_icon.swift <out.iconset>
//
// The picture: a frosted-glass screen with viewfinder marks ("kadraj" = framing) and, overlapping its
// corner, a glass camera bubble holding a glossy record bead — the two things Kadraj captures —
// floating on a vivid mesh-gradient tile. Each glass layer really refracts what is under it:
// the canvas is snapshotted, blurred and magnified inside the layer's shape.
import Foundation
import CoreGraphics
import CoreImage
import ImageIO
import UniformTypeIdentifiers

let sRGB = CGColorSpace(name: CGColorSpace.sRGB)!
let ciContext = CIContext(options: [.workingColorSpace: sRGB, .outputColorSpace: sRGB])

func rgb(_ hex: UInt32, _ alpha: CGFloat = 1) -> CGColor {
    CGColor(colorSpace: sRGB, components: [CGFloat((hex >> 16) & 0xFF) / 255, CGFloat((hex >> 8) & 0xFF) / 255,
                                           CGFloat(hex & 0xFF) / 255, alpha])!
}
func white(_ alpha: CGFloat) -> CGColor { CGColor(colorSpace: sRGB, components: [1, 1, 1, alpha])! }
func black(_ alpha: CGFloat) -> CGColor { CGColor(colorSpace: sRGB, components: [0, 0, 0, alpha])! }

func gradient(_ stops: [(CGFloat, CGColor)]) -> CGGradient {
    CGGradient(colorsSpace: sRGB, colors: stops.map { $0.1 } as CFArray, locations: stops.map { $0.0 })!
}

/// Rounded rectangle with continuous ("squircle") corners, the shape Apple uses for icons.
func continuousRect(_ rect: CGRect, radius requested: CGFloat) -> CGPath {
    let r = min(requested, min(rect.width, rect.height) / 2 / 1.52866483)
    func tl(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: rect.minX + x * r, y: rect.minY + y * r) }
    func tr(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: rect.maxX - x * r, y: rect.minY + y * r) }
    func br(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: rect.maxX - x * r, y: rect.maxY - y * r) }
    func bl(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: rect.minX + x * r, y: rect.maxY - y * r) }
    let p = CGMutablePath()
    p.move(to: tl(1.52866483, 0))
    p.addLine(to: tr(1.52866471, 0))
    p.addCurve(to: tr(0.66993427, 0.06549600), control1: tr(1.08849323, 0), control2: tr(0.86840689, 0))
    p.addLine(to: tr(0.63149399, 0.07491100))
    p.addCurve(to: tr(0.07491176, 0.63149399), control1: tr(0.37282392, 0.16905899), control2: tr(0.16906013, 0.37282401))
    p.addCurve(to: tr(0, 1.52866483), control1: tr(0, 0.86840701), control2: tr(0, 1.08849299))
    p.addLine(to: br(0, 1.52866471))
    p.addCurve(to: br(0.06549569, 0.66993493), control1: br(0, 1.08849323), control2: br(0, 0.86840689))
    p.addLine(to: br(0.07491111, 0.63149399))
    p.addCurve(to: br(0.63149399, 0.07491111), control1: br(0.16905883, 0.37282392), control2: br(0.37282392, 0.16905883))
    p.addCurve(to: br(1.52866471, 0), control1: br(0.86840689, 0), control2: br(1.08849323, 0))
    p.addLine(to: bl(1.52866483, 0))
    p.addCurve(to: bl(0.66993397, 0.06549569), control1: bl(1.08849299, 0), control2: bl(0.86840701, 0))
    p.addLine(to: bl(0.63149399, 0.07491111))
    p.addCurve(to: bl(0.07491100, 0.63149399), control1: bl(0.37282401, 0.16905883), control2: bl(0.16906001, 0.37282392))
    p.addCurve(to: bl(0, 1.52866471), control1: bl(0, 0.86840689), control2: bl(0, 1.08849323))
    p.addLine(to: tl(0, 1.52866483))
    p.addCurve(to: tl(0.06549600, 0.66993397), control1: tl(0, 1.08849299), control2: tl(0, 0.86840701))
    p.addLine(to: tl(0.07491100, 0.63149399))
    p.addCurve(to: tl(0.63149399, 0.07491100), control1: tl(0.16906001, 0.37282401), control2: tl(0.37282401, 0.16906001))
    p.addCurve(to: tl(1.52866483, 0), control1: tl(0.86840701, 0), control2: tl(1.08849299, 0))
    p.closeSubpath()
    return p
}

struct GlassStyle {
    var blur: CGFloat            // frosting of what lies under the glass
    var magnify: CGFloat         // lens effect
    var tintTop: CGFloat         // white frost where the light enters (top-left)
    var tintBottom: CGFloat
    var bloom: CGFloat           // soft specular bloom
    var edgeGlow: CGFloat        // how far the light creeps in from the edge
    var shadowBlur: CGFloat
    var shadowDY: CGFloat
    var shadowColor: CGColor
}

/// A drawing surface in a 1024 x 1024 design space with the origin in the top-left corner.
final class Canvas {
    let ctx: CGContext
    let k: CGFloat
    let full = CGRect(x: 0, y: 0, width: 1024, height: 1024)

    init?(pixels: Int) {
        guard let ctx = CGContext(data: nil, width: pixels, height: pixels, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: sRGB, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        self.ctx = ctx
        self.k = CGFloat(pixels) / 1024
        ctx.setShouldAntialias(true)
        ctx.setAllowsAntialiasing(true)
        ctx.interpolationQuality = .high
        ctx.translateBy(x: 0, y: CGFloat(pixels))
        ctx.scaleBy(x: k, y: -k)
    }

    /// A length that never gets thinner than `minPixels` device pixels (keeps rims visible at 16 px).
    func line(_ design: CGFloat, minPixels: CGFloat = 0.9) -> CGFloat { max(design, minPixels / k) }

    /// Shadow in design units; `dy` > 0 falls downwards.
    func setShadow(dy: CGFloat, blur: CGFloat, color: CGColor) {
        ctx.setShadow(offset: CGSize(width: 0, height: -dy * k), blur: blur * k, color: color)
    }

    func snapshot() -> CGImage? { ctx.makeImage() }

    func blurred(_ image: CGImage, radius: CGFloat) -> CGImage? {
        let input = CIImage(cgImage: image)
        let extent = input.extent
        let output = input.clampedToExtent()
            .applyingGaussianBlur(sigma: Double(max(radius * k, 0.01)))
            .cropped(to: extent)
        return ciContext.createCGImage(output, from: extent, format: .RGBA8, colorSpace: sRGB)
    }

    /// Draws a full-canvas image (from `snapshot`) in place, optionally magnified around `center`.
    func draw(_ image: CGImage, magnify: CGFloat = 1, around center: CGPoint = .zero) {
        ctx.saveGState()
        ctx.translateBy(x: center.x, y: center.y)
        ctx.scaleBy(x: magnify, y: magnify)
        ctx.translateBy(x: -center.x, y: -center.y)
        ctx.translateBy(x: 0, y: 1024)
        ctx.scaleBy(x: 1, y: -1)
        ctx.draw(image, in: full)
        ctx.restoreGState()
    }

    func linear(_ stops: [(CGFloat, CGColor)], from start: CGPoint, to end: CGPoint) {
        ctx.drawLinearGradient(gradient(stops), start: start, end: end,
                               options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
    }

    func radial(_ stops: [(CGFloat, CGColor)], center: CGPoint, radius: CGFloat, innerRadius: CGFloat = 0) {
        ctx.drawRadialGradient(gradient(stops), startCenter: center, startRadius: innerRadius,
                               endCenter: center, endRadius: radius, options: [])
    }

    /// One layer of Liquid Glass: shadow, refracted + frosted backdrop, frost tint, edge glow and a lit rim.
    func glass(outer: CGPath, inner: CGPath, bounds: CGRect, style: GlassStyle) {
        guard let backdrop = snapshot(), let soft = blurred(backdrop, radius: style.blur) else { return }
        let topLeft = CGPoint(x: bounds.minX, y: bounds.minY)
        let bottomRight = CGPoint(x: bounds.maxX, y: bounds.maxY)

        // Everything but the shape (a little larger than the canvas, so its edges never show).
        let outside = CGMutablePath()
        outside.addRect(full.insetBy(dx: -200, dy: -200))
        outside.addPath(outer)

        // Shadow, painted only outside the shape so the glass itself stays clear.
        ctx.saveGState()
        ctx.addPath(outside)
        ctx.clip(using: .evenOdd)
        setShadow(dy: style.shadowDY, blur: style.shadowBlur, color: style.shadowColor)
        ctx.addPath(outer)
        ctx.setFillColor(black(1))
        ctx.fillPath()
        ctx.restoreGState()

        ctx.saveGState()
        ctx.addPath(outer)
        ctx.clip()
        draw(soft, magnify: style.magnify, around: CGPoint(x: bounds.midX, y: bounds.midY))
        linear([(0, white(style.tintTop)), (1, white(style.tintBottom))], from: topLeft, to: bottomRight)
        // Thickness: light gathers along the inside of the edge (a white shadow cast inwards).
        ctx.saveGState()
        setShadow(dy: 0, blur: style.edgeGlow, color: white(0.55))
        ctx.addPath(outside)
        ctx.setFillColor(white(1))
        ctx.fillPath(using: .evenOdd)
        ctx.restoreGState()
        let bloomCenter = CGPoint(x: bounds.minX + bounds.width * 0.2, y: bounds.minY + bounds.height * 0.1)
        radial([(0, white(style.bloom)), (1, white(0))], center: bloomCenter,
               radius: max(bounds.width, bounds.height) * 0.62)
        ctx.restoreGState()

        // Rim: brightest where the light hits (top-left), with a second glint bottom-right.
        ctx.saveGState()
        let ring = CGMutablePath()
        ring.addPath(outer)
        ring.addPath(inner)
        ctx.addPath(ring)
        ctx.clip(using: .evenOdd)
        linear([(0, white(0.98)), (0.36, white(0.42)), (0.66, white(0.13)), (1, white(0.66))],
               from: topLeft, to: bottomRight)
        ctx.restoreGState()
    }
}

func drawIcon(pixels: Int) -> CGImage? {
    guard let canvas = Canvas(pixels: pixels) else { return nil }
    let ctx = canvas.ctx

    // macOS icon grid: 824 pt body centred in the 1024 canvas.
    let body = CGRect(x: 100, y: 100, width: 824, height: 824)
    let bodyPath = continuousRect(body, radius: 185.4)

    // --- Tile -------------------------------------------------------------------------------------
    ctx.saveGState()
    canvas.setShadow(dy: 14, blur: 30, color: black(0.36))
    ctx.addPath(bodyPath)
    ctx.setFillColor(rgb(0x1A0E5C))
    ctx.fillPath()
    ctx.restoreGState()

    ctx.saveGState()
    ctx.addPath(bodyPath)
    ctx.clip()
    // Mesh gradient: a deep violet wash with four colour blobs.
    canvas.linear([(0, rgb(0x5131F0)), (1, rgb(0x1B0F66))],
                  from: CGPoint(x: body.minX, y: body.minY), to: CGPoint(x: body.maxX, y: body.maxY))
    let blobs: [(CGFloat, CGFloat, CGFloat, UInt32, CGFloat)] = [
        (200, 220, 560, 0x2F8CFF, 0.95),      // azure, top-left
        (860, 180, 540, 0xF0409C, 0.95),      // magenta, top-right
        (150, 900, 560, 0x3320C8, 0.95),      // indigo, bottom-left
        (500, 560, 360, 0x8A4DFF, 0.50),      // violet heart
        (600, 960, 400, 0xA238D8, 0.70),      // orchid and pink bridges, so the orange never
        (900, 640, 430, 0xFF4F9A, 0.80),      // meets the indigo directly (that would turn muddy)
        (900, 930, 400, 0xFF8F3D, 1.00),      // orange, bottom-right
    ]
    for (x, y, radius, hex, alpha) in blobs {
        canvas.radial([(0, rgb(hex, alpha)), (1, rgb(hex, 0))], center: CGPoint(x: x, y: y), radius: radius)
    }
    // Light from above, a little weight at the bottom.
    canvas.linear([(0, white(0.20)), (1, white(0))],
                  from: CGPoint(x: 0, y: body.minY), to: CGPoint(x: 0, y: body.minY + 430))
    canvas.linear([(0, black(0)), (1, black(0.12))],
                  from: CGPoint(x: 0, y: body.maxY - 300), to: CGPoint(x: 0, y: body.maxY))
    ctx.restoreGState()

    // Glass edge of the tile.
    let tileRim = canvas.line(5)
    ctx.saveGState()
    let tileRing = CGMutablePath()
    tileRing.addPath(bodyPath)
    tileRing.addPath(continuousRect(body.insetBy(dx: tileRim, dy: tileRim), radius: 185.4 - tileRim))
    ctx.addPath(tileRing)
    ctx.clip(using: .evenOdd)
    canvas.linear([(0, white(0.70)), (0.4, white(0.16)), (0.7, white(0.06)), (1, white(0.34))],
                  from: CGPoint(x: body.minX, y: body.minY), to: CGPoint(x: body.maxX, y: body.maxY))
    ctx.restoreGState()

    // --- Glass screen -----------------------------------------------------------------------------
    let screen = CGRect(x: 182, y: 256, width: 524, height: 352)
    let screenRadius: CGFloat = 64
    let screenRim = canvas.line(6, minPixels: 1.0)
    canvas.glass(outer: continuousRect(screen, radius: screenRadius),
                 inner: continuousRect(screen.insetBy(dx: screenRim, dy: screenRim), radius: screenRadius - screenRim),
                 bounds: screen,
                 style: GlassStyle(blur: 26, magnify: 1.14, tintTop: 0.34, tintBottom: 0.10, bloom: 0.30,
                                   edgeGlow: 26,
                                   shadowBlur: 38, shadowDY: 20, shadowColor: rgb(0x12063F, 0.50)))

    // Viewfinder marks on the screen.
    let frame = screen.insetBy(dx: 52, dy: 52)
    let arm: CGFloat = 64
    let marks = CGMutablePath()
    let corners: [(CGFloat, CGFloat, CGFloat, CGFloat)] = [
        (frame.minX, frame.minY, 1, 1), (frame.maxX, frame.minY, -1, 1),
        (frame.minX, frame.maxY, 1, -1), (frame.maxX, frame.maxY, -1, -1),
    ]
    for (x, y, dx, dy) in corners {
        marks.move(to: CGPoint(x: x, y: y + dy * arm))
        marks.addArc(tangent1End: CGPoint(x: x, y: y), tangent2End: CGPoint(x: x + dx * arm, y: y), radius: 22)
        marks.addLine(to: CGPoint(x: x + dx * arm, y: y))
    }
    ctx.saveGState()
    canvas.setShadow(dy: 4, blur: 10, color: rgb(0x1B0A55, 0.40))
    ctx.addPath(marks)
    ctx.setStrokeColor(white(0.95))
    ctx.setLineWidth(canvas.line(17, minPixels: 1.1))
    ctx.setLineCap(.round)
    ctx.setLineJoin(.round)
    ctx.strokePath()
    ctx.restoreGState()

    // --- Glass camera bubble ----------------------------------------------------------------------
    let bubbleCenter = CGPoint(x: 686, y: 614)
    let bubbleRadius: CGFloat = 155
    let bubble = CGRect(x: bubbleCenter.x - bubbleRadius, y: bubbleCenter.y - bubbleRadius,
                        width: bubbleRadius * 2, height: bubbleRadius * 2)
    let bubbleRim = canvas.line(6, minPixels: 1.0)
    canvas.glass(outer: CGPath(ellipseIn: bubble, transform: nil),
                 inner: CGPath(ellipseIn: bubble.insetBy(dx: bubbleRim, dy: bubbleRim), transform: nil),
                 bounds: bubble,
                 style: GlassStyle(blur: 14, magnify: 1.30, tintTop: 0.22, tintBottom: 0.05, bloom: 0.32,
                                   edgeGlow: 22,
                                   shadowBlur: 36, shadowDY: 20, shadowColor: rgb(0x12063F, 0.55)))

    // --- Record bead ------------------------------------------------------------------------------
    let beadRadius: CGFloat = 80
    let bead = CGRect(x: bubbleCenter.x - beadRadius, y: bubbleCenter.y - beadRadius,
                      width: beadRadius * 2, height: beadRadius * 2)
    // Its red light spills into the glass around it.
    ctx.saveGState()
    ctx.addEllipse(in: bubble)
    ctx.clip()
    canvas.radial([(0, rgb(0xFF4058, 0.55)), (1, rgb(0xFF4058, 0))], center: bubbleCenter,
                  radius: beadRadius * 1.85, innerRadius: beadRadius * 0.8)
    ctx.restoreGState()

    ctx.saveGState()
    canvas.setShadow(dy: 9, blur: 18, color: rgb(0x55000F, 0.60))
    ctx.addEllipse(in: bead)
    ctx.setFillColor(rgb(0xF03348))
    ctx.fillPath()
    ctx.restoreGState()

    ctx.saveGState()
    ctx.addEllipse(in: bead)
    ctx.clip()
    let lit = CGPoint(x: bubbleCenter.x - beadRadius * 0.32, y: bubbleCenter.y - beadRadius * 0.38)
    ctx.drawRadialGradient(gradient([(0, rgb(0xFF9D8E)), (0.45, rgb(0xF5364A)), (1, rgb(0xAE0C2B))]),
                           startCenter: lit, startRadius: 0,
                           endCenter: bubbleCenter, endRadius: beadRadius * 1.12, options: [.drawsAfterEndLocation])
    let sparkle = CGPoint(x: bubbleCenter.x - beadRadius * 0.30, y: bubbleCenter.y - beadRadius * 0.44)
    canvas.radial([(0, white(0.70)), (1, white(0))], center: sparkle, radius: beadRadius * 0.52)
    ctx.restoreGState()

    let beadRim = canvas.line(4)
    ctx.saveGState()
    let beadRing = CGMutablePath()
    beadRing.addEllipse(in: bead)
    beadRing.addEllipse(in: bead.insetBy(dx: beadRim, dy: beadRim))
    ctx.addPath(beadRing)
    ctx.clip(using: .evenOdd)
    canvas.linear([(0, white(0.60)), (0.5, white(0.04)), (1, white(0.30))],
                  from: CGPoint(x: bead.minX, y: bead.minY), to: CGPoint(x: bead.maxX, y: bead.maxY))
    ctx.restoreGState()

    return ctx.makeImage()
}

func writePNG(_ image: CGImage, to url: URL) -> Bool {
    guard let destination = CGImageDestinationCreateWithURL(url as CFURL, UTType.png.identifier as CFString, 1, nil) else {
        return false
    }
    CGImageDestinationAddImage(destination, image, nil)
    return CGImageDestinationFinalize(destination)
}

guard CommandLine.arguments.count >= 2 else {
    FileHandle.standardError.write(Data("usage: swift make_icon.swift <out.iconset>\n".utf8))
    exit(2)
}
let outDir = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
try? FileManager.default.createDirectory(at: outDir, withIntermediateDirectories: true)

let variants: [(name: String, pixels: Int)] = [
    ("icon_16x16.png", 16), ("icon_16x16@2x.png", 32),
    ("icon_32x32.png", 32), ("icon_32x32@2x.png", 64),
    ("icon_128x128.png", 128), ("icon_128x128@2x.png", 256),
    ("icon_256x256.png", 256), ("icon_256x256@2x.png", 512),
    ("icon_512x512.png", 512), ("icon_512x512@2x.png", 1024),
]
for variant in variants {
    guard let image = drawIcon(pixels: variant.pixels),
          writePNG(image, to: outDir.appendingPathComponent(variant.name)) else {
        FileHandle.standardError.write(Data("failed to write \(variant.name)\n".utf8))
        exit(1)
    }
}
print("icon set written to \(outDir.path)")
