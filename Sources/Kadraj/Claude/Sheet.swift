import Foundation
import AppKit
import AVFoundation
import CoreGraphics
import CoreText
import ImageIO
import UniformTypeIdentifiers

/// Draws single moments of a project. For one task at a time.
private struct Painter {
    /// Pictures in a second
    private static let rate = 60

    private let map: TimeMap
    private let generator: AVAssetImageGenerator

    /// - longSide: of the pictures, in pixels
    init(_ p: Project, _ events: RecordingEvents, folder: URL, longSide: Double) async throws {
        let size = CompositionBuilder.renderSize(for: p, longSide: longSide)
        let built = try await CompositionBuilder.build(project: p, events: events, folder: folder, renderSize: size,
                                                       fps: Self.rate)
        map = built.renderContext.timeMap
        generator = AVAssetImageGenerator(asset: built.composition)
        generator.videoComposition = built.videoComposition
        generator.requestedTimeToleranceBefore = .zero
        generator.requestedTimeToleranceAfter = .zero
    }

    /// - source: SOURCE seconds
    func picture(at source: Double) async throws -> CGImage {
        let time = CMTime(seconds: place(of: source), preferredTimescale: 60_000)
        do {
            return try await generator.image(at: time).image
        } catch {
            try Task.checkCancellation()
            // The very first picture can miss with zero tolerance.
            let slack = CMTime(value: 1, timescale: CMTimeScale(Self.rate))
            generator.requestedTimeToleranceBefore = slack
            generator.requestedTimeToleranceAfter = slack
            defer {
                generator.requestedTimeToleranceBefore = .zero
                generator.requestedTimeToleranceAfter = .zero
            }
            return try await generator.image(at: time).image
        }
    }

    /// When a moment of the recording is in the video. It stays a picture away from the cuts: on the other side of
    /// them is another moment.
    private func place(of source: Double) -> Double {
        let edge = 1 / Double(Self.rate)
        guard let entry = map.entries.first(where: { source >= $0.clip.sourceStart && source <= $0.clip.sourceEnd }) else {
            return min(map.nearestOutputTime(atSource: source), max(0, map.outputDuration - edge))
        }
        let time = entry.outputStart + (source - entry.clip.sourceStart) / entry.clip.speed
        let distance = min(edge, entry.clip.outputDuration / 2)
        return min(max(time, entry.outputStart + distance), entry.outputEnd - distance)
    }
}

/// Several moments of a recording in one picture, each with its time.
enum Sheet {
    /// So many moments fit into one picture and can still be made out.
    static let most: Int = 16
    /// Larger pictures would only be made smaller again before Claude sees them (pixels).
    private static let largest = 1568.0
    private static let gap = 8.0
    /// The line above each picture that says its time. On the picture it would cover what is in the corner.
    private static let caption = 24.0
    /// Programs refuse answers that are too large. In text form a picture grows by a third (bytes).
    private static let heaviest = 700_000

    private static var failure: ToolProblem { ToolProblem("The pictures could not be drawn.") }

    /// The recording itself, without anything that was made of it. Only what the user has covered stays covered.
    /// - area: the part of it that is wanted; nil = all of it
    static func screenOnly(_ p: Project, _ area: CropArea?) -> Project {
        var p = plain(p)
        p.cameraStyle.visible = false
        p.crop = area
        p.style.aspect = .auto
        return p
    }

    /// What the camera saw, all of it.
    static func cameraOnly(_ p: Project) -> Project {
        var p = plain(p)
        p.cameraStyle.visible = true
        p.cameraStyle.layout = .camera
        // A camera with a film of its own has nothing to do with what is covered on the screen.
        if !p.isFaceInFilm { p.masks = [] }
        let aspect = p.cameraAspect
        var nearest = Double.infinity
        for shape in AspectRatio.allCases {
            guard let ratio = shape.ratio else { continue }
            let distance = abs(log(ratio / aspect))
            if distance >= nearest { continue }
            nearest = distance
            p.style.aspect = shape
        }
        return p
    }

    private static func plain(_ p: Project) -> Project {
        var p = p
        // Also what was cut out can be looked at.
        p.clips = [ClipSegment(sourceStart: 0, sourceEnd: p.duration)]
        p.layouts = []
        p.zooms = []
        p.subtitles.visible = false
        p.keyStyle.visible = false
        p.style.background.kind = .none
        p.style.padding = 0
        p.style.cornerRadius = 0
        p.style.shadowOpacity = 0
        p.cursorStyle.size = 1
        return p
    }

    /// - times: SOURCE seconds; .nan: there is nothing to see at that moment
    /// - labels: what is written above each of them
    /// Returns a JPEG file.
    static func draw(_ p: Project, _ events: RecordingEvents, folder: URL, times: [Double], labels: [String],
                     _ progress: @escaping @Sendable (Double) -> Void) async throws -> Data {
        let aspect = p.canvasAspect
        let (columns, width) = grid(of: times.count, aspect: aspect)
        let painter = try await Painter(p, events, folder: folder,
                                        longSide: max(width, width / aspect).rounded(.down))
        var pictures: [CGImage?] = []
        for time in times {
            try Task.checkCancellation()
            if time.isNaN {
                pictures.append(nil)
            } else {
                let picture = try await painter.picture(at: time)
                pictures.append(picture)
            }
            progress(Double(pictures.count) / Double(times.count))
        }
        let size = CGSize(width: width.rounded(.down), height: (width / aspect).rounded(.down))
        return try encode(arrange(pictures, labels, columns: columns, size))
    }

    /// One moment as it is in the video.
    static func picture(_ p: Project, _ events: RecordingEvents, folder: URL, at sourceTime: Double,
                        longSide: Double) async throws -> CGImage {
        let painter = try await Painter(p, events, folder: folder, longSide: longSide)
        return try await painter.picture(at: sourceTime)
    }

    /// In how many columns the pictures are largest, and how wide they are then.
    private static func grid(of count: Int, aspect: Double) -> (columns: Int, width: Double) {
        var columns = 1, width = 0.0
        for c in stride(from: count, through: 1, by: -1) {
            let rows = Double((count + c - 1) / c), across = Double(c)
            let byWidth = (largest - gap * (across - 1)) / across
            let high = (largest - gap * (rows - 1)) / rows - caption
            let w = min(byWidth, high * aspect)
            // Fewer columns make a larger picture, which has to be worth it.
            if w < width * 1.1 { continue }
            width = w
            columns = c
        }
        return (columns: columns, width: width)
    }

    private static func arrange(_ pictures: [CGImage?], _ labels: [String], columns: Int, _ size: CGSize) throws -> CGImage {
        let rows = (pictures.count + columns - 1) / columns
        let gap = CGFloat(Self.gap), caption = CGFloat(Self.caption)
        let right = size.width + gap, down = size.height + caption + gap
        let width = CGFloat(columns) * right - gap, height = CGFloat(rows) * down - gap
        let layout = CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue
        guard width >= 1, height >= 1,
              let context = CGContext(data: nil, width: Int(width), height: Int(height), bitsPerComponent: 8, bytesPerRow: 0,
                                      space: RenderContext.sRGB, bitmapInfo: layout) else { throw failure }
        context.setFillColor(CGColor(srgbRed: 0, green: 0, blue: 0, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        context.interpolationQuality = .high
        let font = NSFont.systemFont(ofSize: 17, weight: .semibold), white = CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1)
        for (i, picture) in pictures.enumerated() {
            // The places are counted from the top, the context counts from the bottom.
            let x = CGFloat(i % columns) * right, top = height - CGFloat(i / columns) * down
            let place = CGRect(x: x, y: top - caption - size.height, width: size.width, height: size.height)
            if let picture {
                context.draw(picture, in: place)
            } else {
                context.setFillColor(CGColor(srgbRed: 40 / 255, green: 40 / 255, blue: 44 / 255, alpha: 1))
                context.fill(place)
            }
            let label = CTLineCreateWithAttributedString(NSAttributedString(string: labels[i], attributes: [
                .font: font,
                NSAttributedString.Key(kCTForegroundColorAttributeName as String): white,
            ]))
            context.textPosition = CGPoint(x: x + 4, y: (top - (caption + font.capHeight) / 2).rounded())
            CTLineDraw(label, context)
        }
        guard let image = context.makeImage() else { throw failure }
        return image
    }

    private static func encode(_ picture: CGImage) throws -> Data {
        var quality = 0.86
        while true {
            let file = NSMutableData()
            guard let destination = CGImageDestinationCreateWithData(file, UTType.jpeg.identifier as CFString, 1, nil) else {
                throw failure
            }
            CGImageDestinationAddImage(destination, picture,
                                       [kCGImageDestinationLossyCompressionQuality: quality] as CFDictionary)
            guard CGImageDestinationFinalize(destination) else { throw failure }
            if file.length <= heaviest || quality <= 0.3 { return file as Data }
            quality -= 0.12
        }
    }
}
