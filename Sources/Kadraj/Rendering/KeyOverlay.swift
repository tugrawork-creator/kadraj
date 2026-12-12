import Foundation
import AppKit
import CoreImage
import CoreText

/// The pressed keyboard shortcut, as key caps at the bottom of the video.
final class KeyOverlay {
    /// Seconds a shortcut stays after it was pressed.
    private static let stay = 1.4
    private static let fadeIn = 0.1
    private static let fadeOut = 0.3

    private let events: [ShortcutEvent]
    private let canvas: CGRect
    private let unit: CGFloat
    /// Height of the panel in pixels of the canvas.
    private let height: CGFloat
    private let cache: RenderHelperLayerCache

    /// nil when there is nothing to show at any time.
    init?(events: [ShortcutEvent], style: KeyStyle, canvas: CGRect, unit: CGFloat, cache: RenderHelperLayerCache) {
        guard style.visible, !events.isEmpty, canvas.width >= 1, canvas.height >= 1 else { return nil }
        self.events = events.filter { $0.t.isFinite }.sorted { $0.t < $1.t }
        self.canvas = canvas
        self.unit = unit
        self.height = 64 * unit * CGFloat(style.size.isFinite ? min(max(style.size, 0.5), 3) : 1)
        self.cache = cache
    }

    /// The shortcut shown at a moment and how visible it is.
    static func shortcut(in events: [ShortcutEvent], at time: Double) -> (event: ShortcutEvent, opacity: Double)? {
        // The last one that was pressed before.
        var low = 0, high = events.count
        while low < high {
            let middle = (low + high) / 2
            if events[middle].t <= time { low = middle + 1 } else { high = middle }
        }
        guard low > 0 else { return nil }
        let event = events[low - 1]
        let age = time - event.t
        guard age < stay, !event.keys.isEmpty else { return nil }
        // One that follows directly replaces the last one without fading in again.
        let follows = low > 1 && event.t - events[low - 2].t < stay - fadeOut
        let appearing = follows ? 1 : min(max(age / fadeIn, 0), 1)
        return (event, min(appearing, min(max((stay - age) / fadeOut, 0), 1)))
    }

    /// The panel where it belongs on the canvas; nil = none at this moment. sourceTime: SOURCE seconds.
    func image(at sourceTime: Double) -> CIImage? {
        guard let (event, opacity) = Self.shortcut(in: events, at: sourceTime), opacity > 0.004 else { return nil }
        let panel = cache.image("keys|" + event.keys.joined(separator: "|")) {
            let drawn = Self.paint(event.keys, height: height)
            let size = drawn.extent.size
            // Counted from the top, like in Kadraj for Windows: the same pixels there.
            let top = (canvas.height - 60 * unit - size.height).rounded()
            return drawn.transformed(by: CGAffineTransform(translationX: ((canvas.width - size.width) / 2).rounded(),
                                                           y: canvas.height - top - size.height))
        }
        guard opacity < 0.999 else { return panel }
        return panel.applyingFilter("CIColorMatrix", parameters: [
            "inputAVector": CIVector(x: 0, y: 0, z: 0, w: CGFloat(opacity)),
        ])
    }

    private static func paint(_ keys: [String], height: CGFloat) -> CIImage {
        let around = height * 0.15, gap = height * 0.12
        let font = NSFont.systemFont(ofSize: height * 0.36, weight: .semibold)
        let lines = keys.map { key in
            CTLineCreateWithAttributedString(NSAttributedString(string: key, attributes: [
                .font: font,
                NSAttributedString.Key(kCTForegroundColorAttributeName as String): CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1),
            ]))
        }
        let widths = lines.map { line in
            max(height - 2 * around, CGFloat(CTLineGetTypographicBounds(line, nil, nil, nil)) + height * 0.36)
        }
        let width = widths.reduce(2 * around - gap) { $0 + $1 + gap }
        guard let context = CGContext(data: nil, width: max(1, Int(width.rounded(.up))), height: max(1, Int(height.rounded(.up))),
                                      bitsPerComponent: 8, bytesPerRow: 0, space: RenderContext.sRGB,
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return CIImage.empty() }
        func box(_ rect: CGRect, radius: CGFloat, _ color: CGColor) {
            context.addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
            context.setFillColor(color)
            context.fillPath()
        }
        box(CGRect(x: 0, y: 0, width: width, height: height), radius: height * 0.28,
            CGColor(srgbRed: 18 / 255, green: 18 / 255, blue: 22 / 255, alpha: 205 / 255))
        var x = around
        for (line, cap) in zip(lines, widths) {
            box(CGRect(x: x, y: around, width: cap, height: height - 2 * around), radius: height * 0.16,
                CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 46 / 255))
            let text = CGFloat(CTLineGetTypographicBounds(line, nil, nil, nil))
            context.textPosition = CGPoint(x: x + (cap - text) / 2, y: (height - font.capHeight) / 2)
            CTLineDraw(line, context)
            x += cap + gap
        }
        guard let image = context.makeImage() else { return CIImage.empty() }
        return CIImage(cgImage: image)
    }
}
