// Draws Kadraj's app icon (original artwork) into an .iconset folder.
// Usage: swift scripts/make_icon.swift <out.iconset>
import Foundation
import CoreGraphics
import ImageIO
import UniformTypeIdentifiers

let sRGB = CGColorSpace(name: CGColorSpace.sRGB)!

func color(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat, _ a: CGFloat = 1) -> CGColor {
    CGColor(colorSpace: sRGB, components: [r, g, b, a])!
}

/// A viewfinder ("kadraj" = framing) around a record dot, on a deep violet squircle.
func drawIcon(pixels: Int) -> CGImage? {
    guard let ctx = CGContext(data: nil, width: pixels, height: pixels, bitsPerComponent: 8, bytesPerRow: 0,
                              space: sRGB, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
    let size = CGFloat(pixels)
    let k = size / 1024                      // everything below is laid out on a 1024 grid
    ctx.setShouldAntialias(true)
    ctx.setAllowsAntialiasing(true)
    ctx.interpolationQuality = .high

    // macOS icon grid: 824 pt body centered in the 1024 canvas.
    let body = CGRect(x: 100 * k, y: 100 * k, width: 824 * k, height: 824 * k)
    let bodyPath = CGPath(roundedRect: body, cornerWidth: 186 * k, cornerHeight: 186 * k, transform: nil)

    // Drop shadow under the body.
    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: -12 * k), blur: 28 * k, color: color(0, 0, 0, 0.38))
    ctx.addPath(bodyPath)
    ctx.setFillColor(color(0.10, 0.08, 0.24))
    ctx.fillPath()
    ctx.restoreGState()

    // Body: diagonal gradient + soft light from the top-left.
    ctx.saveGState()
    ctx.addPath(bodyPath)
    ctx.clip()
    let bodyGradient = CGGradient(colorsSpace: sRGB,
                                  colors: [color(0.42, 0.29, 0.98), color(0.22, 0.14, 0.62), color(0.07, 0.05, 0.20)] as CFArray,
                                  locations: [0, 0.52, 1])!
    ctx.drawLinearGradient(bodyGradient,
                           start: CGPoint(x: body.minX, y: body.maxY),
                           end: CGPoint(x: body.maxX, y: body.minY), options: [])
    let glow = CGGradient(colorsSpace: sRGB,
                          colors: [color(1, 1, 1, 0.26), color(1, 1, 1, 0)] as CFArray, locations: [0, 1])!
    ctx.drawRadialGradient(glow,
                           startCenter: CGPoint(x: body.minX + 230 * k, y: body.maxY - 150 * k), startRadius: 0,
                           endCenter: CGPoint(x: body.minX + 230 * k, y: body.maxY - 150 * k), endRadius: 620 * k,
                           options: [])
    ctx.restoreGState()

    // Thin inner highlight along the edge.
    ctx.saveGState()
    ctx.addPath(CGPath(roundedRect: body.insetBy(dx: 3 * k, dy: 3 * k),
                       cornerWidth: 183 * k, cornerHeight: 183 * k, transform: nil))
    ctx.setStrokeColor(color(1, 1, 1, 0.16))
    ctx.setLineWidth(6 * k)
    ctx.strokePath()
    ctx.restoreGState()

    // Viewfinder corner brackets.
    let frame = body.insetBy(dx: 178 * k, dy: 178 * k)
    let arm = 132 * k
    let radius = 58 * k
    let brackets = CGMutablePath()
    let corners: [(CGPoint, CGFloat, CGFloat)] = [
        (CGPoint(x: frame.minX, y: frame.maxY), 1, -1),     // top-left
        (CGPoint(x: frame.maxX, y: frame.maxY), -1, -1),    // top-right
        (CGPoint(x: frame.minX, y: frame.minY), 1, 1),      // bottom-left
        (CGPoint(x: frame.maxX, y: frame.minY), -1, 1),     // bottom-right
    ]
    for (corner, dx, dy) in corners {
        brackets.move(to: CGPoint(x: corner.x, y: corner.y + dy * arm))
        brackets.addArc(tangent1End: corner, tangent2End: CGPoint(x: corner.x + dx * arm, y: corner.y), radius: radius)
        brackets.addLine(to: CGPoint(x: corner.x + dx * arm, y: corner.y))
    }
    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: -6 * k), blur: 16 * k, color: color(0, 0, 0, 0.35))
    ctx.addPath(brackets)
    ctx.setStrokeColor(color(1, 1, 1, 0.97))
    ctx.setLineWidth(44 * k)
    ctx.setLineCap(.round)
    ctx.setLineJoin(.round)
    ctx.strokePath()
    ctx.restoreGState()

    // Record dot with a warm glow.
    let center = CGPoint(x: body.midX, y: body.midY)
    let dotRadius = 122 * k
    ctx.saveGState()
    let halo = CGGradient(colorsSpace: sRGB,
                          colors: [color(1.0, 0.30, 0.32, 0.55), color(1.0, 0.30, 0.32, 0)] as CFArray,
                          locations: [0, 1])!
    ctx.drawRadialGradient(halo, startCenter: center, startRadius: dotRadius * 0.6,
                           endCenter: center, endRadius: dotRadius * 2.1, options: [])
    ctx.restoreGState()

    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: -8 * k), blur: 18 * k, color: color(0.35, 0, 0.05, 0.55))
    ctx.addEllipse(in: CGRect(x: center.x - dotRadius, y: center.y - dotRadius,
                              width: dotRadius * 2, height: dotRadius * 2))
    ctx.setFillColor(color(0.95, 0.20, 0.24))
    ctx.fillPath()
    ctx.restoreGState()

    ctx.saveGState()
    ctx.addEllipse(in: CGRect(x: center.x - dotRadius, y: center.y - dotRadius,
                              width: dotRadius * 2, height: dotRadius * 2))
    ctx.clip()
    let dotGradient = CGGradient(colorsSpace: sRGB,
                                 colors: [color(1.0, 0.52, 0.46), color(0.96, 0.22, 0.26), color(0.78, 0.08, 0.16)] as CFArray,
                                 locations: [0, 0.55, 1])!
    ctx.drawRadialGradient(dotGradient,
                           startCenter: CGPoint(x: center.x - dotRadius * 0.35, y: center.y + dotRadius * 0.4),
                           startRadius: 0, endCenter: center, endRadius: dotRadius * 1.15, options: [])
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
