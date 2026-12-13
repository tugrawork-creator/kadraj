import Foundation
import AppKit
import CoreImage
import CoreText

/// What is being said, on top of everything else in the video. Zooms leave it alone.
final class SubtitleOverlay {
    private struct Line {
        let letters: CTLine
        let width: CGFloat
    }

    /// From one line to the next, for each pixel that the letters are high.
    private static let lineHeight: CGFloat = 1.25
    /// From the middle of a line down to where its letters stand. Kadraj for Windows has another font, but the letters
    /// are at the same place.
    private static let foot: CGFloat = 0.41
    /// Around letters that lie directly on the picture: a wide edge that can be seen through, and a narrow one on it.
    private static let edges: [(opacity: CGFloat, width: CGFloat)] = [(64 / 255, 0.3), (240 / 255, 0.15)]
    private static let color = NSAttributedString.Key(kCTForegroundColorAttributeName as String)
    /// What tells the fonts of emoji apart (kCTFontTraitColorGlyphs).
    private static let pictures = CTFontSymbolicTraits(rawValue: 1 << 13)

    private let subtitles: Subtitles
    private let style: SubtitleStyle
    private let canvas: CGRect
    /// Height of the letters in pixels of the canvas.
    private let size: CGFloat
    private let cache: RenderHelperLayerCache

    /// nil when there is nothing to show at any time.
    init?(_ subtitles: Subtitles?, style: SubtitleStyle, canvas: CGRect, unit: CGFloat, cache: RenderHelperLayerCache) {
        guard let subtitles, !subtitles.cues.isEmpty, canvas.width >= 1, canvas.height >= 1 else { return nil }
        self.subtitles = subtitles
        self.style = style
        self.canvas = canvas
        self.size = CGFloat(Subtitles.fontSize(style)) * unit
        self.cache = cache
    }

    /// The subtitle where it belongs on the canvas; nil = none at this moment. sourceTime: SOURCE seconds.
    func image(at sourceTime: Double) -> CIImage? {
        let time = subtitles.videoTime(atSource: sourceTime)
        guard let cue = subtitles.cue(at: time) else { return nil }
        let spoken = style.highlightsWord ? subtitles.spokenWord(of: cue, at: time) : -1
        // Text, size and colors stay the same as long as this cache exists.
        let drawn = cache.image("\(cue.first) \(spoken)", among: "subtitles") { paint(cue, spoken: spoken) }
        let picture = drawn.extent.size
        // Counted from the top, like in Kadraj for Windows: the same pixels there.
        let left = ((canvas.width - picture.width) / 2).rounded()
        let top = Subtitles.top(style.position, aspect: Double(canvas.width / canvas.height),
                                canvas: Double(canvas.height), height: Double(picture.height)).rounded()
        return drawn.transformed(by: CGAffineTransform(translationX: left,
                                                       y: canvas.height - CGFloat(top) - picture.height))
    }

    // MARK: - Drawing

    /// spoken: which word of the subtitle has the other color; -1 = none
    private func paint(_ cue: Cue, spoken: Int) -> CIImage {
        let isBox = style.look == .box
        let beside: CGFloat = isBox ? 0.42 : 0.2, above: CGFloat = isBox ? 0.2 : 0.12
        var size = self.size
        var lines = typeset(cue, spoken: spoken, size: size)
        var widest = lines.map(\.width).max() ?? 0
        // A word that is too long for the picture makes the letters smaller.
        let room = canvas.width * 0.94, needed = widest + 2 * beside * size
        if needed > room {
            size *= room / needed
            lines = typeset(cue, spoken: spoken, size: size)
            widest = lines.map(\.width).max() ?? 0
        }
        let width = widest + 2 * beside * size
        let height = (CGFloat(lines.count) * Self.lineHeight + 2 * above) * size
        guard let context = CGContext(data: nil, width: max(1, Int(width.rounded(.up))),
                                      height: max(1, Int(height.rounded(.up))), bitsPerComponent: 8, bytesPerRow: 0,
                                      space: RenderContext.sRGB,
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return CIImage.empty() }
        // The bitmap is a little higher than what is in it, and that begins at the top.
        let top = CGFloat(context.height)
        let feet = lines.indices.map { n -> CGPoint in
            let middle = (above + (CGFloat(n) + 0.5) * Self.lineHeight) * size
            return CGPoint(x: (width - lines[n].width) / 2, y: top - middle - Self.foot * size)
        }
        if isBox {
            context.addPath(CGPath(roundedRect: CGRect(x: 0, y: top - height, width: width, height: height),
                                   cornerWidth: size * 0.3, cornerHeight: size * 0.3, transform: nil))
            context.setFillColor(CGColor(srgbRed: 14 / 255, green: 14 / 255, blue: 18 / 255, alpha: 235 / 255))
            context.fillPath()
        } else {
            // The edges of both lines first: none of them may cover a letter.
            for (line, foot) in zip(lines, feet) { Self.drawEdges(of: line.letters, at: foot, size: size, in: context) }
        }
        for (line, foot) in zip(lines, feet) {
            context.textPosition = foot
            CTLineDraw(line.letters, context)
        }
        guard let image = context.makeImage() else { return CIImage.empty() }
        return CIImage(cgImage: image)
    }

    private func typeset(_ cue: Cue, spoken: Int, size: CGFloat) -> [Line] {
        var attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: size, weight: style.look == .box ? .semibold : .bold),
            Self.color: style.textColor.cgColor,
        ]
        if subtitles.isFromRight {
            attributes[NSAttributedString.Key(kCTParagraphStyleAttributeName as String)] = Self.fromRight
        }
        var lines: [Line] = []
        var first = 0
        for isLower in cue.upper < cue.count ? [false, true] : [false] {
            let (text, places) = subtitles.line(of: cue, isLower: isLower)
            let string = NSMutableAttributedString(string: text, attributes: attributes)
            let word = spoken - first
            if word >= 0, word + 1 < places.count {
                string.addAttribute(Self.color, value: style.highlightColor.cgColor,
                                    range: NSRange(location: places[word], length: places[word + 1] - places[word]))
            }
            first += places.count - 1
            let letters = CTLineCreateWithAttributedString(string as NSAttributedString)
            lines.append(Line(letters: letters, width: CGFloat(CTLineGetTypographicBounds(letters, nil, nil, nil))))
        }
        return lines
    }

    /// Marks and emoji lie where the direction of the line puts them, also if it begins with a Latin word.
    private static let fromRight: CTParagraphStyle =
        withUnsafePointer(to: CTWritingDirection.rightToLeft) { direction in
            CTParagraphStyleCreate([CTParagraphStyleSetting(spec: .baseWritingDirection,
                                                            valueSize: MemoryLayout<CTWritingDirection>.size,
                                                            value: direction)], 1)
        }

    private static func drawEdges(of line: CTLine, at foot: CGPoint, size: CGFloat, in context: CGContext) {
        let shapes = outlines(of: line, at: foot)
        context.setLineJoin(.round)
        for edge in edges {
            context.addPath(shapes)
            context.setStrokeColor(CGColor(srgbRed: 10 / 255, green: 10 / 255, blue: 14 / 255, alpha: edge.opacity))
            context.setLineWidth(edge.width * size)
            context.strokePath()
        }
    }

    /// The letters of a line as shapes. Emoji are pictures without one; they can be seen without an edge.
    private static func outlines(of line: CTLine, at foot: CGPoint) -> CGPath {
        let path = CGMutablePath()
        for run in CTLineGetGlyphRuns(line) as! [CTRun] {
            // Not the font of the line: the one that has these characters.
            let attributes = CTRunGetAttributes(run) as NSDictionary
            let font = attributes[kCTFontAttributeName as String] as! CTFont
            if CTFontGetSymbolicTraits(font).contains(pictures) { continue }
            let count = CTRunGetGlyphCount(run), all = CFRange(location: 0, length: 0)
            var glyphs = [CGGlyph](repeating: 0, count: count)
            var places = [CGPoint](repeating: .zero, count: count)
            CTRunGetGlyphs(run, all, &glyphs)
            CTRunGetPositions(run, all, &places)
            for (glyph, place) in zip(glyphs, places) {
                guard let shape = CTFontCreatePathForGlyph(font, glyph, nil) else { continue }
                path.addPath(shape, transform: CGAffineTransform(translationX: foot.x + place.x, y: foot.y + place.y))
            }
        }
        return path
    }
}
