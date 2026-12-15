#if KADRAJ_TOOLS
import CoreGraphics
import Foundation

/// Pictures of a stream that never was, for tests: a game that keeps changing and, in a corner, somebody who plays it.
/// Drawn like those of the Windows app (StreamPictures.cs). All places count from the top left.
struct StreamPictures {
    var width = 1920
    var height = 1080
    /// Where the camera is, in pixels.
    var camera = CGRect.zero
    /// Width of a line around the camera, as many streams have it.
    var border: CGFloat = 0
    /// The person was cut out, so there is no edge.
    var isCutOut = false
    var hasCamera = true
    /// Somebody in the game has a face, too, and walks around.
    var hasOtherFace = false
    /// The game shows its hero in a corner, always the same picture.
    var hasPortrait = false
    var seed = 1

    /// The same numbers every time, so that every test finds the same.
    private struct Dice {
        var state: UInt64

        init(_ seed: Int) { state = UInt64(truncatingIfNeeded: seed) }

        /// At least `least` and less than `most`
        mutating func roll(_ least: Int, _ most: Int) -> Int {
            state &+= 0x9E37_79B9_7F4A_7C15
            var z = state
            z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
            z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
            z ^= z >> 31
            return least + Int(z % UInt64(max(1, most - least)))
        }

        mutating func color(_ least: Int, _ most: Int) -> CGColor {
            StreamPictures.color(roll(least, most), roll(least, most), roll(least, most))
        }
    }

    private static func color(_ red: Int, _ green: Int, _ blue: Int, by light: Double = 1) -> CGColor {
        func part(_ value: Int) -> CGFloat { CGFloat(min(255, Double(value) * light) / 255) }
        return CGColor(srgbRed: part(red), green: part(green), blue: part(blue), alpha: 1)
    }

    /// The camera as it should be found, in fractions.
    var place: CGRect {
        CGRect(x: camera.minX / CGFloat(width), y: camera.minY / CGFloat(height),
               width: camera.width / CGFloat(width), height: camera.height / CGFloat(height))
    }

    /// One picture, and where the face of the player is in it (pixels).
    func draw(_ number: Int) -> (picture: CGImage, face: CGRect)? {
        let layout = CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue
        guard let g = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                space: RenderContext.sRGB, bitmapInfo: layout) else { return nil }
        g.translateBy(x: 0, y: CGFloat(height))
        g.scaleBy(x: 1, y: -1)
        var game = Dice(seed * 1000 + number), dice = Dice(seed * 777 + number + 500_000)
        drawGame(g, &game)
        let w = CGFloat(width), h = CGFloat(height)
        if hasOtherFace {
            let x = dice.roll(width / 4, width * 3 / 4), y = dice.roll(0, height / 2)
            drawPerson(g, CGRect(x: CGFloat(x), y: CGFloat(y), width: w / 7, height: w / 8), skin: 2)
        }
        let face = hasCamera ? drawRoom(g, &dice) : .zero
        if hasPortrait { drawPerson(g, CGRect(x: w / 2 - w / 14, y: h - w / 7, width: w / 7, height: w / 7), skin: 3) }
        // What is always there in a game: a map, where the camera is not, and the health.
        g.setFillColor(Self.color(47, 79, 79))
        g.fill(CGRect(x: camera.minX < w / 2 ? w - w / 8 : 24, y: 24, width: w / 8 - 24, height: w / 9))
        g.setFillColor(Self.color(178, 34, 34))
        g.fill(CGRect(x: w * 2 / 5, y: h - 60, width: w / 5, height: 22))
        guard let picture = g.makeImage() else { return nil }
        return (picture, face)
    }

    private func drawGradient(_ g: CGContext, _ from: CGColor, _ to: CGColor, in place: CGRect) {
        guard let colors = CGGradient(colorsSpace: RenderContext.sRGB, colors: [from, to] as CFArray,
                                      locations: nil) else { return }
        g.saveGState()
        g.clip(to: place)
        g.drawLinearGradient(colors, start: place.origin, end: CGPoint(x: place.minX + place.width * 0.3, y: place.maxY),
                             options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
        g.restoreGState()
    }

    private func drawGame(_ g: CGContext, _ dice: inout Dice) {
        let top = dice.color(40, 200), bottom = dice.color(20, 120)
        drawGradient(g, top, bottom, in: CGRect(x: 0, y: 0, width: width, height: height))
        for i in 0..<70 {
            g.setFillColor(dice.color(10, 240))
            let w = dice.roll(20, width / 4), h = dice.roll(20, height / 3)
            let x = dice.roll(-w, width), y = dice.roll(-h, height)
            let thing = CGRect(x: x, y: y, width: w, height: h)
            if i % 3 == 0 { g.fillEllipse(in: thing) } else { g.fill(thing) }
        }
    }

    private func drawRoom(_ g: CGContext, _ dice: inout Dice) -> CGRect {
        let c = camera, wide = Int(c.width) / 24, high = Int(c.height) / 30
        let x = CGFloat(dice.roll(-wide, wide + 1)), y = CGFloat(dice.roll(-high, high + 1))
        if isCutOut { return drawPerson(g, c.offsetBy(dx: x, dy: y), skin: seed) }
        if border > 0 {
            g.setFillColor(Self.color(147, 112, 219))
            g.fill(c.insetBy(dx: -border, dy: -border))
        }
        g.saveGState()
        g.clip(to: c)
        drawGradient(g, Self.color(96, 104, 118), Self.color(58, 62, 74), in: c)
        // A door and a shelf: straight lines that do not move either.
        g.setFillColor(Self.color(105, 105, 105))
        g.fill(CGRect(x: c.minX + c.width * 0.08, y: c.minY, width: c.width * 0.12, height: c.height))
        g.setFillColor(Self.color(139, 69, 19))
        g.fill(CGRect(x: c.minX + c.width * 0.72, y: c.minY + c.height * 0.3, width: c.width * 0.28,
                      height: max(3, c.height / 40)))
        let side = min(c.width, c.height * 1.15)
        let body = CGRect(x: c.midX - side / 2, y: c.maxY - side, width: side, height: side)
        let face = drawPerson(g, body.offsetBy(dx: x, dy: y), skin: seed)
        g.restoreGState()
        return face
    }

    private static let skins = [(224, 178, 150), (198, 146, 112), (141, 96, 70), (238, 200, 176)]

    /// Head and shoulders, with everything where people have it. Gives back where the face is.
    @discardableResult
    private func drawPerson(_ g: CGContext, _ place: CGRect, skin number: Int) -> CGRect {
        let s: CGFloat = 480, x: CGFloat = 240, y: CGFloat = 220.8, w: CGFloat = 91.2, h: CGFloat = 120
        let skin = Self.skins[number % Self.skins.count]
        func shade(_ light: Double) -> CGColor { Self.color(skin.0, skin.1, skin.2, by: light) }
        let hair = Self.color(60, 42, 34), face = shade(1), dark = shade(0.74)
        func oval(_ color: CGColor, _ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat) {
            g.setFillColor(color)
            g.fillEllipse(in: CGRect(x: x - w, y: y - h, width: w * 2, height: h * 2))
        }
        func box(_ color: CGColor, _ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat) {
            g.setFillColor(color)
            g.fill(CGRect(x: x, y: y, width: width, height: height))
        }
        g.saveGState()
        g.translateBy(x: place.minX, y: place.minY)
        g.scaleBy(x: place.width / s, y: place.height / s)
        g.clip(to: CGRect(x: 0, y: 0, width: s, height: s))
        oval(hair, x, y - h * 0.22, w * 1.16, h * 1.02)
        box(dark, x - w * 0.42, y + h * 0.7, w * 0.84, h * 0.8)
        oval(Self.color(52, 70, 120), x, y + h * 2.1, w * 2.2, h * 0.95)
        oval(face, x, y, w, h)
        // The hair above the forehead: the upper half of an oval
        g.saveGState()
        g.clip(to: CGRect(x: x - w * 1.05, y: y - h * 1.12, width: w * 2.1, height: h * 0.51))
        oval(hair, x, y - h * 0.61, w * 1.05, h * 0.51)
        g.restoreGState()
        oval(face, x, y - h * 0.26, w * 0.9, h * 0.5)
        for side in [CGFloat(-1), 1] {
            let ex = x + side * w * 0.42, ey = y - h * 0.12
            oval(dark, ex, ey, w * 0.31, h * 0.135)
            oval(Self.color(238, 236, 232), ex, ey, w * 0.21, h * 0.066)
            oval(Self.color(46, 34, 28), ex, ey, w * 0.1, h * 0.072)
            box(hair, ex - w * 0.29, ey - h * 0.235, w * 0.58, h * 0.06)
            oval(shade(0.5), x + side * w * 0.12, y + h * 0.27, w * 0.07, h * 0.03)
        }
        g.setFillColor(shade(1.06))
        g.move(to: CGPoint(x: x - w * 0.05, y: y - h * 0.1))
        g.addLine(to: CGPoint(x: x + w * 0.05, y: y - h * 0.1))
        g.addLine(to: CGPoint(x: x + w * 0.16, y: y + h * 0.25))
        g.addLine(to: CGPoint(x: x - w * 0.16, y: y + h * 0.25))
        g.fillPath()
        oval(Self.color(168, 84, 80), x, y + h * 0.54, w * 0.36, h * 0.08)
        g.restoreGState()
        let k = place.width / s, l = place.height / s
        return CGRect(x: place.minX + (x - w) * k, y: place.minY + (y - h) * l, width: 2 * w * k, height: 2 * h * l)
    }
}
#endif
