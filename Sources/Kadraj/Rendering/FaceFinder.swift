import AVFoundation
import CoreGraphics
import Vision

/// One picture of a film, also in shades of gray, and the faces in it (pixels, counted from the top left).
struct FaceShot {
    let picture: CGImage
    let gray: [UInt8]
    let width: Int
    let height: Int
    var faces: [CGRect] = []

    init?(_ picture: CGImage) {
        let width = picture.width, height = picture.height
        // Nobody is seen in less, and whoever looks for lines needs some room.
        guard width >= 64, height >= 64 else { return nil }
        var gray = [UInt8](repeating: 0, count: width * height)
        let isDrawn = gray.withUnsafeMutableBytes { bytes -> Bool in
            guard let context = CGContext(data: bytes.baseAddress, width: width, height: height, bitsPerComponent: 8,
                                          bytesPerRow: width, space: CGColorSpaceCreateDeviceGray(),
                                          bitmapInfo: CGImageAlphaInfo.none.rawValue) else { return false }
            context.draw(picture, in: CGRect(x: 0, y: 0, width: width, height: height))
            return true
        }
        guard isDrawn else { return nil }
        self.picture = picture
        self.gray = gray
        self.width = width
        self.height = height
    }
}

/// Finds the camera that a streamer has in a corner of the film. macOS knows faces in single pictures. The one of the
/// player stays in its place in most of them, those of a game do not. Around it, the camera ends at a straight line that
/// is there in every picture, and beyond which everything keeps changing. Nothing of this leaves the computer. The same
/// rules as on Windows (FaceFinder.cs).
enum FaceFinder {
    private static let shots = 12, longSide = 1920.0
    /// A face that is wider than this part of the film belongs to somebody who fills it.
    private static let widestFace: CGFloat = 0.2
    /// So much is left out beside a line that was found: there the pixels of both sides are mixed.
    private static let seam = 2.0
    /// What is looked at from close by is so many times as wide and as high as the face in it, the likeliest first.
    private static let closerSizes: [CGFloat] = [8, 12, 5, 16, 3]

    /// When to look: spread over what is left of the recording (SOURCE seconds).
    static func moments(in project: Project) -> [Double] {
        let map = project.timeMap, part = map.outputDuration / Double(shots)
        return (0..<shots).map { map.sourceTime(atOutput: (Double($0) + 0.5) * part) }
    }

    /// Where the camera seems to be, in fractions of the film (origin TOP-LEFT). nil: there is none, or the task was
    /// cancelled.
    static func find(in film: URL, at moments: [Double]) async -> CGRect? {
        var shots = await take(from: film, at: moments)
        guard !shots.isEmpty else { return nil }
        recognize(&shots)
        return Task.isCancelled ? nil : locate(shots)
    }

    /// The pictures of the film at these moments. None if the task was cancelled.
    static func take(from film: URL, at moments: [Double]) async -> [FaceShot] {
        let generator = AVAssetImageGenerator(asset: AVURLAsset(url: film))
        generator.appliesPreferredTrackTransform = true
        generator.maximumSize = CGSize(width: longSide, height: longSide)
        // A picture nearby will do as well, if it is there sooner.
        let sorted = moments.sorted()
        let nearest = zip(sorted, sorted.dropFirst()).map { $1 - $0 }.min() ?? 0
        let slack = CMTime(seconds: min(max(nearest / 3, 0), 2), preferredTimescale: 600)
        generator.requestedTimeToleranceBefore = slack
        generator.requestedTimeToleranceAfter = slack

        var shots: [FaceShot] = []
        for moment in moments {
            guard !Task.isCancelled else { return [] }
            let time = CMTime(seconds: moment, preferredTimescale: 60_000)
            guard let picture = try? await generator.image(at: time).image, let shot = FaceShot(picture) else { continue }
            if let first = shots.first, first.width != shot.width || first.height != shot.height { continue }
            shots.append(shot)
        }
        return shots
    }

    // MARK: - Faces in single pictures

    /// Looks for the faces in every picture.
    static func recognize(_ shots: inout [FaceShot]) {
        for i in shots.indices {
            guard !Task.isCancelled else { return }
            look(at: CGRect(x: 0, y: 0, width: shots[i].width, height: shots[i].height), of: &shots[i])
        }
        if isSure(shots) { return }
        // Every picture is made small before it is looked at, and then a small camera has no face any more, however many
        // pixels the film has. So the parts of the picture are looked at as well.
        for i in shots.indices {
            let width = shots[i].width, height = shots[i].height
            for part in 0..<9 {
                guard !Task.isCancelled else { return }
                look(at: CGRect(x: part % 3 * width / 4, y: part / 3 * height / 4, width: width / 2, height: height / 2),
                     of: &shots[i])
            }
        }
        if !isSure(shots) { lookAgain(&shots) }
    }

    /// The same face is in most of the pictures.
    private static func isSure(_ shots: [FaceShot]) -> Bool {
        guard let found = steady(shots) else { return false }
        return Double(found.shots.count) >= Double(shots.count) * 0.7
    }

    /// Looks from close by wherever a face has been seen, be it in a single picture. Which ones the system knows changes
    /// with their size and with how the head is turned. The few pictures in which it sees one can look all the same, so
    /// whether it is alive shows only when the others have been looked at from close by, too.
    static func lookAgain(_ shots: inout [FaceShot]) {
        var places: [(face: CGRect, count: Int)] = []
        for shot in shots {
            for face in shot.faces where face.width <= CGFloat(shot.width) * widestFace {
                if places.contains(where: { isSame(face, as: $0.face) }) { continue }
                let count = shots.filter { other in other.faces.contains { isSame($0, as: face) } }.count
                places.append((face: face, count: count))
            }
        }
        // What was seen more rarely than four others is most likely no face at all.
        places.sort { $0.count > $1.count }
        for place in places.prefix(4) {
            for i in shots.indices {
                guard !Task.isCancelled else { return }
                lookCloser(at: place.face, of: &shots[i])
            }
        }
    }

    /// Looks only around this place (pixels), unless the picture has its face there already. The system makes every
    /// picture small before it looks at it, so more pixels do not help. What matters is how much of the picture the face
    /// takes up.
    private static func lookCloser(at place: CGRect, of shot: inout FaceShot) {
        for size in closerSizes {
            if shot.faces.contains(where: { isSame($0, as: place) }) { return }
            let around = part(around: place, size, of: shot)
            // All of the picture has been looked at before.
            if around.width >= CGFloat(shot.width) && around.height >= CGFloat(shot.height) { continue }
            look(at: around, of: &shot)
        }
    }

    /// The part of a picture that is so many times as wide and as high as this face, as far as the picture goes.
    static func part(around face: CGRect, _ size: CGFloat, of shot: FaceShot) -> CGRect {
        let whole = CGRect(x: 0, y: 0, width: shot.width, height: shot.height)
        let width = min(face.width * size, whole.width), height = min(face.height * size, whole.height)
        let left = min(max(face.midX - width / 2, 0), whole.width - width)
        let top = min(max(face.midY - height / 2, 0), whole.height - height)
        return CGRect(x: left, y: top, width: width, height: height).integral.intersection(whole)
    }

    /// Shows the system a part of a picture (pixels).
    private static func look(at part: CGRect, of shot: inout FaceShot) {
        let isWhole = part.width >= CGFloat(shot.width) && part.height >= CGFloat(shot.height)
        guard let picture = isWhole ? shot.picture : shot.picture.cropping(to: part),
              let found = try? faces(in: picture) else { return }
        for face in found {
            let box = CGRect(x: part.minX + face.minX * part.width, y: part.minY + face.minY * part.height,
                             width: face.width * part.width, height: face.height * part.height)
            // Half a face at the edge of a part: the next part shows all of it.
            if box.width < box.height * 0.55 { continue }
            shot.faces.append(box)
        }
    }

    /// In fractions of the picture, origin TOP-LEFT
    static func faces(in picture: CGImage) throws -> [CGRect] {
        let request = VNDetectFaceRectanglesRequest()
        try VNImageRequestHandler(cgImage: picture, options: [:]).perform([request])
        return (request.results ?? []).map { face in
            // Vision counts from the bottom.
            let box = face.boundingBox
            return CGRect(x: box.minX, y: 1 - box.maxY, width: box.width, height: box.height)
        }
    }

    // MARK: - The camera around a face

    /// The camera in pictures whose faces are known, in fractions.
    static func locate(_ all: [FaceShot]) -> CGRect? {
        guard let (face, shots) = steady(all) else { return nil }
        let width = CGFloat(shots[0].width), height = CGFloat(shots[0].height)
        func area(_ left: CGFloat, _ top: CGFloat, _ right: CGFloat, _ bottom: CGFloat) -> CGRect {
            CGRect(x: left, y: top, width: right - left, height: bottom - top)
        }

        // What is seen of a person in most cameras, for the sides at which nothing is found.
        let usual = area(face.midX - face.width * 1.6, face.minY - face.height * 0.6,
                         face.midX + face.width * 1.6, face.maxY + face.height * 0.8)
        var camera = usual
        // First along the face, then along all of what was found: the longer a line is, the surer.
        var along = area(face.minX, face.minY, face.maxX, face.maxY + face.height * 0.3)
        for _ in 0..<2 {
            let across = face.width * 3.5, down = face.height * 2.5
            let left = side(shots, isUpright: true, step: -1, from: face.minX, reach: across, along.minY, along.maxY)
            let top = side(shots, isUpright: false, step: -1, from: face.minY, reach: down, along.minX, along.maxX)
            let right = side(shots, isUpright: true, step: 1, from: face.maxX, reach: across, along.minY, along.maxY)
            let bottom = side(shots, isUpright: false, step: 1, from: face.maxY, reach: down, along.minX, along.maxX)
            camera = area(left ?? usual.minX, top ?? usual.minY, right ?? usual.maxX, bottom ?? usual.maxY)
            along = camera.insetBy(dx: face.width * 0.12, dy: face.width * 0.12)
        }
        let aspect = camera.width / camera.height
        if aspect < 0.5 || aspect > 2.6 || camera.width < face.width * 1.2 || camera.height < face.height * 1.2 {
            camera = usual
        }
        camera = camera.intersection(CGRect(x: 0, y: 0, width: width, height: height))
        return CGRect(x: camera.minX / width, y: camera.minY / height,
                      width: camera.width / width, height: camera.height / height)
    }

    /// The face that is at the same place in most pictures (its middle, in pixels), and the pictures that have it.
    private static func steady(_ all: [FaceShot]) -> (face: CGRect, shots: [FaceShot])? {
        var best: [CGRect] = [], shots: [FaceShot] = []
        for shot in all {
            for face in shot.faces where face.width <= CGFloat(shot.width) * widestFace {
                var same: [CGRect] = [], with: [FaceShot] = []
                for other in all {
                    guard let found = other.faces.first(where: { isSame($0, as: face) }) else { continue }
                    same.append(found)
                    with.append(other)
                }
                if same.count <= best.count || !isAlive(with, face) { continue }
                best = same
                shots = with
            }
        }
        // Nobody looks into the camera all the time.
        guard best.count >= 3, Double(best.count) >= Double(all.count) * 0.3 else { return nil }
        func middle(_ edge: (CGRect) -> CGFloat) -> CGFloat { best.map(edge).sorted()[best.count / 2] }
        let left = middle { $0.minX }, top = middle { $0.minY }
        return (CGRect(x: left, y: top, width: middle { $0.maxX } - left, height: middle { $0.maxY } - top), shots)
    }

    private static func isSame(_ a: CGRect, as b: CGRect) -> Bool {
        abs(a.midX - b.midX) < b.width * 0.7 && abs(a.midY - b.midY) < b.height * 0.6
            && a.width < b.width * 1.5 && a.width > b.width / 1.5
    }

    /// The picture of a hero beside the map of a game is a face, too, but it never moves. Around it, the game does.
    private static func isAlive(_ shots: [FaceShot], _ box: CGRect) -> Bool {
        guard let first = shots.first else { return false }
        let face = box.insetBy(dx: box.width * 0.28, dy: box.width * 0.28)
        let width = first.width, left = max(0, Int(face.minX)), right = min(width, Int(face.maxX.rounded(.up)))
        let top = max(0, Int(face.minY)), bottom = min(first.height, Int(face.maxY.rounded(.up)))
        var change = 0, count = 0
        for (now, next) in zip(shots, shots.dropFirst()) {
            for y in stride(from: top, to: bottom, by: 2) {
                for x in stride(from: left, to: right, by: 2) {
                    let i = y * width + x
                    change += abs(Int(now.gray[i]) - Int(next.gray[i]))
                    count += 1
                }
            }
        }
        return count > 0 && change > count * 2
    }

    /// Where the camera ends on one side of the face (pixels). nil: there is no such line.
    /// - isUpright: the line goes from top to bottom
    /// - step: -1: to the left or up, 1: to the right or down
    /// - from: where the face ends on that side
    /// - reach: how far away the line may be
    /// - first, last: the part of the line that is looked at
    private static func side(_ shots: [FaceShot], isUpright: Bool, step: Int, from: CGFloat, reach: CGFloat,
                             _ first: CGFloat, _ last: CGFloat) -> CGFloat? {
        let difference = 9, row = shots[0].width
        let size = isUpright ? shots[0].width : shots[0].height, across = isUpright ? shots[0].height : shots[0].width
        let begin = Int(min(max(from, 2), CGFloat(size - 3)))
        let room = step < 0 ? begin : size - 1 - begin
        let count = max(0, Int(min(reach, CGFloat(room - 1))))
        let low = Int(min(max(first, 0), CGFloat(across - 1)))
        let high = Int(min(max(last, CGFloat(low + 1)), CGFloat(across)))
        let isBorderNear = CGFloat(room) <= reach
        let beside = isUpright ? 1 : row
        // For every place: how much of the line is there in how many pictures, and how much changes from one picture to
        // the next.
        var lines = [Double](repeating: 0, count: count), changes = lines
        for i in 0..<count {
            let at = begin + step * i
            var there = 0, change = 0, total = 0
            for n in shots.indices {
                let next = shots[(n + 1) % shots.count]
                for k in stride(from: low, to: high, by: 2) {
                    let here = isUpright ? k * row + at : at * row + k
                    let edge = Int(shots[n].gray[here + beside]) - Int(shots[n].gray[here - beside])
                    if abs(edge) > difference { there += 1 }
                    change += abs(Int(shots[n].gray[here]) - Int(next.gray[here]))
                    total += 1
                }
            }
            lines[i] = Double(there) / Double(total)
            changes[i] = Double(change) / Double(total)
        }
        var best = 0.12, place: Int?
        for i in stride(from: 2, to: count, by: 1) {
            let around = (mean(lines, i - 10, i - 4) + mean(lines, i + 4, i + 10)) / 2
            let outside = mean(changes, i + 4, i + 20), inside = mean(changes, i - 20, i - 4)
            // A door behind somebody is a line, too. But what is beside it stands still, in a game hardly anything does.
            let score = max(0, lines[i] - around) * max(0, outside - inside - 2) / (outside + 10)
            if score <= best { continue }
            best = score
            place = i
        }
        if let place { return CGFloat(Double(begin) + Double(step) * (Double(place) - seam) + (step < 0 ? 1 : 0)) }
        guard isBorderNear else { return nil }
        return step < 0 ? 0 : CGFloat(size)
    }

    private static func mean(_ values: [Double], _ first: Int, _ last: Int) -> Double {
        let first = max(0, first), last = min(values.count - 1, last)
        guard last >= first else { return 0 }
        return values[first...last].reduce(0, +) / Double(last - first + 1)
    }
}
