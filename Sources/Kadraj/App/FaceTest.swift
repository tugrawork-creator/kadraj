#if KADRAJ_TOOLS
import AVFoundation
import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

/// `--face-test <folder>`: the face above, the game below. First the rules, then a film that has a "camera" in its corner,
/// as streams do, drawn and looked at pixel by pixel, the search for such a camera, the editor with one, and what Claude
/// can do with it. The same answers as on Windows (FaceTest.cs). It leaves a library with a stream behind, for pictures.
@MainActor
final class FaceTest {
    /// Where the film has its camera: red on the left, yellow on the right.
    private static let corner = CGRect(x: 0.01, y: 0.72, width: 0.18, height: 0.24)
    private static let width = 1280, height = 720
    /// All of an area, except for where the edges of the film's colours have become soft.
    private static let all = 0.96

    /// A film in which the camera changes its place after four seconds.
    private static let streamName = "yayın.mov"
    private static let firstStream = StreamPictures(width: width, height: height,
                                                    camera: CGRect(x: 0, y: 540, width: 320, height: 180), seed: 6)
    private static let thenStream = StreamPictures(width: width, height: height,
                                                   camera: CGRect(x: 930, y: 20, width: 330, height: 220), seed: 6)

    private let folder: URL
    private var failures = 0

    static func run(in folder: URL) async -> Int32 {
        let test = FaceTest(folder)
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try test.rules()
            test.frames()
            try await test.drawn()
            try await test.search()
            try await test.editor()
            try await test.plans()
        } catch {
            test.check(false, "\(error)")
        }
        let count = test.failures
        DevTools.log(count == 0 ? "Yüz üstte, oyun altta: TÜMÜ GEÇTİ" : "Yüz üstte, oyun altta: \(count) HATA")
        return count == 0 ? 0 : 1
    }

    private init(_ folder: URL) { self.folder = folder }

    private func check(_ ok: Bool, _ what: String) {
        DevTools.log("  \(ok ? "✓" : "✗ HATA:") \(what)")
        if !ok { failures += 1 }
    }

    private func near(_ a: Double, _ b: Double, _ tolerance: Double = 1e-6) -> Bool { abs(a - b) <= tolerance }

    private func say(_ crop: CropArea?) -> String {
        guard let crop else { return "tamamı" }
        return String(format: "%.4f %.4f %.4f %.4f", crop.x, crop.y, crop.width, crop.height)
    }

    private func say(place: CGRect?) -> String { place.map { say(CropArea($0)) } ?? "yok" }

    private func isSame(_ a: CropArea?, _ b: CropArea?) -> Bool {
        guard let a, let b else { return false }
        return near(a.x, b.x) && near(a.y, b.y) && near(a.width, b.width) && near(a.height, b.height)
    }

    private func withCamera(_ width: Int, _ height: Int) -> Project {
        var p = Project(name: "Deneme", duration: 4,
                        screen: ScreenSource(pixelWidth: 1920, pixelHeight: 1080, scale: 1, kind: "display", title: "Deneme",
                                             hasSystemAudio: false),
                        camera: CameraSource(hasVideo: true, hasAudio: false, pixelWidth: width, pixelHeight: height))
        p.style.padding = 0.08
        p.style.cornerRadius = 18
        return p
    }

    private func film(_ file: String, duration: Double) -> Project {
        var p = Project(name: "Yayın", duration: duration,
                        screen: ScreenSource(file: file, pixelWidth: Self.width, pixelHeight: Self.height, scale: 1,
                                             kind: ScreenSource.filmKind, title: "Yayın", hasSystemAudio: false),
                        camera: nil)
        p.cameraStyle.visible = false
        p.style.padding = 0
        p.style.cornerRadius = 0
        return p
    }

    /// What an edit does after each change.
    private func change(_ p: inout Project, _ edit: (inout Project) -> Void) {
        let before = p
        edit(&p)
        p = EditorViewModel.normalized(p, fallback: before)
    }

    /// Camera and screen cover the whole canvas, one above the other or beside each other.
    private func isFull(_ p: Project, _ width: CGFloat, _ height: CGFloat) -> Bool {
        let a = Arrangement(project: p, placement: p.cameraStyle, canvas: CGSize(width: width, height: height))
        guard let screen = a.screen, let camera = a.camera else { return false }
        let covered = Double(screen.width * screen.height + camera.width * camera.height)
        let both = screen.intersection(camera)
        return near(covered, Double(width * height), Double(width + height)) && both.width * both.height < 1
    }

    // MARK: - Rules

    private func rules() throws {
        DevTools.log("Kurallar")
        var p = withCamera(1280, 720)
        check(!Arrangement.isStacked(p) && Arrangement.placeAspect(p) == nil,
              "baştan: kaydın biçimi, doldurulacak bir yer yok")
        change(&p, Arrangement.stack)
        check(Arrangement.isStacked(p) && isFull(p, 1080, 1920) && near(p.cameraStyle.share, 0.35) && p.style.padding == 0,
              "yüz üstte, oyun altta: tuval dolu, kırpma \(say(p.crop))")
        let first = p.crop ?? CropArea()
        check(near(first.height, 1) && near(first.x + first.width / 2, 0.5)
              && near(first.width * 1920 / 1080, 1080 / 1248.0, 1e-4), "oyunun ortası, bütün yüksekliğiyle")

        // The camera gets more, less and more again: no gap ever, and nothing is lost on the way.
        var isAlways = true
        for share in [0.36, 0.45, 0.6, 0.33, 0.4, 0.35] {
            change(&p) { $0.cameraStyle.share = share }
            isAlways = isAlways && isFull(p, 1080, 1920) && isFull(p, 405, 720) && Arrangement.isStacked(p)
        }
        check(isAlways && near(p.crop?.width ?? 1, first.width),
              "kameranın payı değiştikçe oyun yerini dolduruyor; geri gelince kırpma eskisi gibi: \(say(p.crop))")
        change(&p) { Arrangement.setAspect(&$0, .square) }
        // There the camera would be a strip if it went from edge to edge; the game does.
        let square = Arrangement(project: p, placement: p.cameraStyle, canvas: CGSize(width: 1080, height: 1080))
        check(Arrangement.isFilled(p) && near(Double(square.screen?.width ?? 0), 1080, 0.01) && p.cameraStyle.side == .top,
              "kare tuvalde oyun yerini yine dolduruyor: \(say(p.crop))")
        change(&p) { Arrangement.setAspect(&$0, .landscape16x9) }
        check(isFull(p, 1920, 1080) && p.cameraStyle.side == .left, "yatayda kamera yana geçti, yine dolu: \(say(p.crop))")
        change(&p) { Arrangement.setAspect(&$0, .portrait9x16) }
        change(&p) { $0.cameraStyle.visible = false }
        check(Arrangement.isFilled(p) && near(p.crop?.width ?? 1, 0.31640625),
              "kamera kapanınca oyun tuvalin tamamını dolduruyor: \(say(p.crop))")

        // A wide video shows everything, so nothing is left of what was chosen; whoever turns back wants it again.
        var picked = p
        picked.crop = CropArea(x: 0.65, y: 0, width: p.crop?.width ?? 1, height: 1)
        var wide = picked
        Arrangement.setAspect(&wide, .landscape16x9)
        wide = EditorViewModel.normalized(wide, fallback: picked, chosen: picked)
        var back = wide
        Arrangement.setAspect(&back, .portrait9x16)
        back = EditorViewModel.normalized(back, fallback: wide, chosen: picked)
        check(wide.crop == nil && isSame(picked.crop, back.crop),
              "yataya çevirip geri dönünce seçilen yer yine orada: \(say(back.crop))")

        // A part that the user has chosen stays the middle, and as large as it was.
        p = withCamera(1280, 720)
        change(&p, Arrangement.stack)
        change(&p) { $0.crop = CropArea(x: 0.6, y: 0.3, width: first.width / 2, height: 0.5) }
        check(Arrangement.isFilled(p), "seçilen yarı boy bölüm de dolduruyor")
        change(&p) { $0.cameraStyle.share = 0.5 }
        let chosen = p.crop ?? CropArea()
        check(isFull(p, 1080, 1920) && near(chosen.height, 0.5) && near(chosen.x + chosen.width / 2, 0.6 + first.width / 4),
              "pay değişince ortası ve büyütmesi aynı: \(say(p.crop))")
        change(&p) { $0.crop = CropArea(x: 0, y: 0, width: 0.5, height: 1) }
        let own = p.crop
        change(&p) { $0.cameraStyle.share = 0.4 }
        check(own == p.crop && !Arrangement.isFilled(p), "başka biçimde kırpılmış kayda dokunulmuyor")
        change(&p, Arrangement.stack)
        let inner = p.crop ?? CropArea()
        check(isFull(p, 1080, 1920) && inner.x >= 0 && inner.x + inner.width <= 0.5 + 1e-9,
              "dizilince kırpılmış bölümün içinden: \(say(p.crop))")

        for (width, height, share) in [(1280, 720, 0.35), (640, 480, 0.42), (720, 720, 0.45), (720, 1280, 0.45)] {
            p = withCamera(width, height)
            change(&p, Arrangement.stack)
            check(isFull(p, 1080, 1920) && near(p.cameraStyle.share, share, 0.003),
                  "\(width)x\(height) kamera: payı " + String(format: "%.3f", p.cameraStyle.share))
        }

        // Looks that were saved like this do the same to the next recording.
        p = withCamera(1280, 720)
        change(&p, Arrangement.stack)
        let look = try JSONDecoder().decode(SavedStyle.self, from: JSONEncoder().encode(SavedStyle(of: p, name: "Klip")))
        var next = withCamera(1280, 720)
        change(&next) { look.apply(to: &$0) }
        check(look.isFilled && Arrangement.isStacked(next) && next.crop == p.crop, "kaydedilen stil yeni kaydı da aynı diziyor")
        var again = next
        change(&again) { look.apply(to: &$0) }
        next = withCamera(1280, 720)
        next.cameraStyle.visible = false
        change(&next) { Arrangement.setAspect(&$0, .portrait9x16) }
        change(&next) { $0.crop = Arrangement.cropToCanvas($0) }
        let narrow = next.crop?.width ?? 1
        change(&next) { look.apply(to: &$0) }
        check(again.crop == p.crop && narrow < 0.32 && isSame(next.crop, p.crop),
              "aynı stil bir daha uygulanınca ya da dar bir kırpmanın üstüne gelince daha fazla kırpmıyor: \(say(next.crop))")
        check(!SavedStyle(of: withCamera(1280, 720), name: "Düz").isFilled, "kırpılmamış kaydın stilinde kırpma yok")
    }

    // MARK: - The frame

    /// Whatever the mouse does to a frame that keeps its shape: it stays inside, and the opposite edge stays where it is.
    private func frames() {
        DevTools.log("Biçimini koruyan çerçeve")
        let ratio: CGFloat = 0.6, smallest = CGFloat(EditorViewModel.smallestCrop), tiny: CGFloat = 1e-9
        let everything = CropArea.everything.insetBy(dx: -tiny, dy: -tiny)
        var dice = StreamPictures.Dice(5)
        func part() -> CGFloat { CGFloat(dice.roll(0, 1_000_000)) / 1_000_000 }
        var isInside = true, isShaped = true, isHeld = true, isLarge = true
        for _ in 0..<20_000 {
            let w = 0.05 + part() * 0.5, h = w / ratio
            guard h <= 1 else { continue }
            let from = CGRect(x: part() * (1 - w), y: part() * (1 - h), width: w, height: h)
            let x = dice.roll(-1, 2), y = dice.roll(-1, 2)
            guard let grip = PreviewGrip(from, at: CGPoint(x: from.midX + CGFloat(x) * w / 2, y: from.midY + CGFloat(y) * h / 2),
                                         reach: 0.01), grip.x == x, grip.y == y else {
                check(false, "çerçevenin \(x), \(y) yeri tutulamadı")
                return
            }
            let to = grip.drag(from, by: CGSize(width: part() * 2 - 1, height: part() * 2 - 1), smallest: smallest, ratio: ratio)
            if !everything.contains(to) { isInside = false }
            if abs(to.width / to.height - ratio) > 1e-6 { isShaped = false }
            if x < 0, abs(to.maxX - from.maxX) > tiny { isHeld = false }
            if x > 0, abs(to.minX - from.minX) > tiny { isHeld = false }
            if y < 0, abs(to.maxY - from.maxY) > tiny { isHeld = false }
            if y > 0, abs(to.minY - from.minY) > tiny { isHeld = false }
            if min(to.width, to.height) < smallest - tiny { isLarge = false }
        }
        check(isInside && isShaped && isHeld && isLarge,
              "20000 sürükleme: içeride \(isInside), biçimi aynı \(isShaped), karşı kenar yerinde \(isHeld), yeterince büyük \(isLarge)")
    }

    // MARK: - Pictures

    private struct Colour {
        let red: Int, green: Int, blue: Int
        var drawn: CGColor {
            CGColor(srgbRed: CGFloat(red) / 255, green: CGFloat(green) / 255, blue: CGFloat(blue) / 255, alpha: 1)
        }
        static let red = Colour(red: 200, green: 30, blue: 30), yellow = Colour(red: 225, green: 200, blue: 40)
        static let green = Colour(red: 20, green: 130, blue: 45), blue = Colour(red: 25, green: 45, blue: 170)
    }

    /// A picture that can be looked at; places count from the top left, in pixels.
    private struct Pixels {
        let width: Int, height: Int
        private let data: [UInt8]

        init?(_ picture: CGImage) {
            let width = picture.width, height = picture.height
            var data = [UInt8](repeating: 0, count: width * height * 4)
            let isDrawn = data.withUnsafeMutableBytes { bytes -> Bool in
                guard let context = CGContext(data: bytes.baseAddress, width: width, height: height, bitsPerComponent: 8,
                                              bytesPerRow: width * 4, space: RenderContext.sRGB,
                                              bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return false }
                context.draw(picture, in: CGRect(x: 0, y: 0, width: width, height: height))
                return true
            }
            guard isDrawn else { return nil }
            self.width = width
            self.height = height
            self.data = data
        }

        /// How much of an area has this colour, 0 ... 1. A few pixels at its edges may be mixed.
        func part(_ left: Double, _ top: Double, _ right: Double, _ bottom: Double, _ colour: Colour) -> Double {
            var count = 0, same = 0
            for y in stride(from: Int(top + 3), to: Int(bottom - 3), by: 1) {
                for x in stride(from: Int(left + 3), to: Int(right - 3), by: 1) {
                    let i = (y * width + x) * 4
                    count += 1
                    if abs(Int(data[i]) - colour.red) < 14, abs(Int(data[i + 1]) - colour.green) < 14,
                       abs(Int(data[i + 2]) - colour.blue) < 14 { same += 1 }
                }
            }
            return count == 0 ? 0 : Double(same) / Double(count)
        }
    }

    private func save(_ picture: CGImage, _ name: String) {
        let url = folder.appendingPathComponent(name + ".png"), type = UTType.png.identifier as CFString
        guard let file = CGImageDestinationCreateWithURL(url as CFURL, type, 1, nil) else { return }
        CGImageDestinationAddImage(file, picture, nil)
        CGImageDestinationFinalize(file)
    }

    private func draw(_ p: Project, _ name: String) async throws -> Pixels {
        let picture = try await Sheet.picture(p, .empty, folder: folder, at: 1, longSide: 960)
        save(picture, name)
        guard let pixels = Pixels(picture) else { throw DevTools.failure(95, "Görüntü okunamadı: \(name)") }
        return pixels
    }

    /// The game is green in the middle and blue at the sides. Its camera sits in the lower left corner.
    private func writeFilm() async throws {
        let width = CGFloat(Self.width), height = CGFloat(Self.height), corner = Self.corner
        try await DevTools.writeMovie(url: folder.appendingPathComponent("film.mov"), width: Self.width, height: Self.height,
                                      fps: 30, duration: 2, bitrate: 8_000_000, label: "film", audio: nil) { g, _, _ in
            func fill(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ colour: Colour) {
                g.setFillColor(colour.drawn)
                g.fill(CGRect(x: x * width, y: (1 - y - h) * height, width: w * width, height: h * height))
            }
            fill(0, 0, 1, 1, .blue)
            fill(0.2, 0, 0.6, 1, .green)
            fill(corner.minX, corner.minY, corner.width / 2, corner.height, .red)
            fill(corner.midX, corner.minY, corner.width / 2, corner.height, .yellow)
        }
    }

    private func copy(_ p: Project) throws -> Project {
        try JSONDecoder().decode(Project.self, from: JSONEncoder().encode(p))
    }

    private func drawn() async throws {
        DevTools.log("Yüzü görüntünün içinde olan film")
        try await writeFilm()
        var p = film("film.mov", duration: 2)
        var read = try copy(p)
        check(!p.hasCameraVideo && read == p, "yüzü bilinmeyen filmde kamera yok")
        p.face = CropArea(Self.corner)
        change(&p, Arrangement.stack)
        read = try copy(p)
        check(p.hasCameraVideo && p.isFaceInFilm && !p.hasCameraFilm && read == p && read.face != nil,
              "yüzün yeri projeyle kaydediliyor: \(say(read.face))")

        var pixels = try await draw(p, "stacked")
        var w = Double(pixels.width), h = Double(pixels.height)
        let camera = (h * p.cameraStyle.share).rounded()
        let red = pixels.part(0, 0, w / 2, camera, .red), yellow = pixels.part(w / 2, 0, w, camera, .yellow)
        let green = pixels.part(0, camera, w, h, .green)
        let parts = String(format: "%.3f, %.3f; %.3f", red, yellow, green)
        check(w == 540 && h == 960 && red > Self.all && yellow > Self.all && green > 0.999,
              "\(Int(w))x\(Int(h)): üstte yüz, aynalanmamış, altta yalnızca oyun (\(parts))")

        // What is covered in the film is covered wherever the film is seen.
        change(&p) {
            $0.masks.append(MaskSegment(start: 0, end: 2, x: 0.06, y: 0.7, width: 0.08, height: 0.3, kind: .cover))
        }
        pixels = try await draw(p, "covered")
        let left = w * (0.05 / 0.18), right = w * (0.13 / 0.18)
        check(pixels.part(left, 0, right, camera, .red) == 0 && pixels.part(left, 0, right, camera, .yellow) == 0
              && pixels.part(0, 0, left, camera, .red) > Self.all, "kapatılan yer yüzün görüntüsünde de kapalı")
        let alone = try await draw(Sheet.cameraOnly(p), "camera-only")
        w = Double(alone.width)
        h = Double(alone.height)
        check(alone.part(w * 0.35, 0, w * 0.65, h, .red) == 0 && alone.part(w * 0.35, 0, w * 0.65, h, .yellow) == 0,
              "Claude kameraya bakınca da kapalı")
        let whole = try await draw(Sheet.screenOnly(p, nil), "screen-only")
        w = Double(whole.width)
        h = Double(whole.height)
        check(whole.part(w * 0.25, 0, w * 0.75, h, .green) > 0.99 && whole.part(w * 0.82, 0, w, h, .blue) > 0.99,
              "ekrana bakınca filmin tamamı")

        // The other layouts take the face, too.
        p.masks = []
        change(&p) { $0.cameraStyle.layout = .camera }
        pixels = try await draw(p, "full")
        w = Double(pixels.width)
        h = Double(pixels.height)
        check(pixels.part(0, 0, w / 2, h, .red) > Self.all && pixels.part(w / 2, 0, w, h, .yellow) > Self.all,
              "yalnızca kamera: yüz bütün tuvalde")
        change(&p) {
            $0.cameraStyle.layout = .bubble
            $0.cameraStyle.shape = .square
            $0.cameraStyle.corner = .topRight
            $0.cameraStyle.shadow = false
        }
        pixels = try await draw(p, "bubble")
        let canvas = CGSize(width: pixels.width, height: pixels.height)
        let bubble = Arrangement(project: p, placement: p.cameraStyle, canvas: canvas).camera ?? .zero
        // The arrangement counts from the bottom.
        let top = h - Double(bubble.maxY), bottom = h - Double(bubble.minY), middle = Double(bubble.midX)
        check(pixels.part(Double(bubble.minX), top, middle, bottom, .red) > Self.all
              && pixels.part(middle, top, Double(bubble.maxX), bottom, .yellow) > Self.all, "köşede balon olarak")
        p.face = nil
        pixels = try await draw(p, "none")
        check(!p.hasCameraVideo && pixels.part(Double(bubble.minX), top, middle, bottom, .red) == 0,
              "yüzün yeri kaldırılınca kamera da yok")
    }

    // MARK: - Finding the camera

    /// How much two places have in common: 1 = they are the same.
    private func common(_ a: CGRect?, _ b: CGRect) -> Double {
        guard let a else { return 0 }
        let both = a.intersection(b)
        let shared = both.isNull ? 0 : both.width * both.height
        return Double(shared / (a.width * a.height + b.width * b.height - shared))
    }

    private func search() async throws {
        DevTools.log("Kamerayı kendisi bulmak")
        let streams: [(name: String, stream: StreamPictures)] = [
            ("sol alt köşede",
             StreamPictures(camera: CGRect(x: 0, y: 810, width: 480, height: 270), seed: 1)),
            ("sağ üstte, oyunda da bir yüz var",
             StreamPictures(camera: CGRect(x: 1500, y: 40, width: 380, height: 285), hasOtherFace: true, seed: 2)),
            ("çerçeveli",
             StreamPictures(camera: CGRect(x: 1540, y: 700, width: 340, height: 340), border: 6, seed: 5)),
            ("küçük, oyunun kahramanı yanında duruyor",
             StreamPictures(camera: CGRect(x: 24, y: 900, width: 268, height: 150), hasPortrait: true, seed: 4)),
            ("arka planı kesilmiş",
             StreamPictures(camera: CGRect(x: 1400, y: 640, width: 480, height: 420), isCutOut: true, seed: 9)),
        ]
        for (name, stream) in streams {
            let drawn = (0..<12).compactMap { stream.draw($0) }
            var shots = drawn.compactMap { FaceShot($0.picture) }
            guard shots.count == 12 else { throw DevTools.failure(96, "Yayın çizilemedi") }
            save(drawn[0].picture, "stream-\(stream.seed)")
            // Without a border around it nobody can say where it ends.
            let least = stream.isCutOut ? 0.4 : 0.92
            for n in shots.indices { shots[n].faces = [drawn[n].face] }
            var found = FaceFinder.locate(shots)
            check(common(found, stream.place) > least, "\(name), yüzün yeri söylenince: \(say(place: found))")
            for n in shots.indices { shots[n].faces = [] }
            FaceFinder.recognize(&shots)
            found = FaceFinder.locate(shots)
            let seen = shots.filter { !$0.faces.isEmpty }.count
            check(common(found, stream.place) > least, "\(name): \(say(place: found)), yüz görülen görüntü \(seen)/12")
        }
        let empty = StreamPictures(hasCamera: false, hasOtherFace: true, hasPortrait: true, seed: 3)
        var without = (0..<12).compactMap { empty.draw($0) }.compactMap { FaceShot($0.picture) }
        for n in without.indices { without[n].faces = [CGRect(x: 900, y: 860, width: 110, height: 130)] }
        check(FaceFinder.locate(without) == nil, "hiç kıpırdamayan bir yüz kamera sayılmıyor")
        for n in without.indices { without[n].faces = [] }
        FaceFinder.recognize(&without)
        check(FaceFinder.locate(without) == nil, "kamera yoksa bulunmuyor")
        try await searchFilm()
    }

    /// A film in which the camera changes its place. What counts is the part that is left of it.
    private func searchFilm() async throws {
        let size = CGSize(width: Self.width, height: Self.height), first = Self.firstStream, then = Self.thenStream
        let pictures = (0..<20).compactMap { ($0 < 10 ? first : then).draw($0)?.picture }
        let film = folder.appendingPathComponent(Self.streamName)
        try await DevTools.writeMovie(url: film, width: Self.width, height: Self.height, fps: 30, duration: 8,
                                      bitrate: 8_000_000, label: "yayın", audio: nil) { g, number, _ in
            g.draw(pictures[min(number / 12, pictures.count - 1)], in: CGRect(origin: .zero, size: size))
        }
        var p = self.film(Self.streamName, duration: 8)
        for (name, stream, start) in [("ilk", first, 0.0), ("ikinci", then, 4.0)] {
            p.clips = [ClipSegment(sourceStart: start, sourceEnd: start + 4)]
            let begin = Date(), moments = FaceFinder.moments(in: p)
            let found = await FaceFinder.find(in: film, at: moments)
            let spent = Int(Date().timeIntervalSince(begin) * 1000)
            check(common(found, stream.place) > 0.92, "filmin \(name) yarısında: \(say(place: found)), \(spent) ms")
            await searchAgain(film, moments, stream.place)
        }
        let moments = FaceFinder.moments(in: p)
        let given = Task { () -> CGRect? in
            while !Task.isCancelled { await Task.yield() }
            return await FaceFinder.find(in: film, at: moments)
        }
        given.cancel()
        let nothing = await given.value
        check(nothing == nil, "vazgeçilince aranmıyor")
    }

    /// macOS does not know the face in every picture, and not on every Mac in the same ones. Told of a single one, it has
    /// to get to the camera as well.
    private func searchAgain(_ film: URL, _ moments: [Double], _ camera: CGRect) async {
        func isThere(_ face: CGRect, in shot: FaceShot) -> Bool {
            camera.contains(CGPoint(x: face.midX / CGFloat(shot.width), y: face.midY / CGFloat(shot.height)))
        }
        func seen(_ shots: [FaceShot]) -> Int {
            shots.filter { shot in shot.faces.contains { isThere($0, in: shot) } }.count
        }
        var shots = await FaceFinder.take(from: film, at: moments)
        FaceFinder.recognize(&shots)
        let before = seen(shots)
        guard let one = shots.firstIndex(where: { shot in shot.faces.contains { isThere($0, in: shot) } }),
              let face = shots[one].faces.first(where: { isThere($0, in: shots[one]) }) else {
            DevTools.log("    macOS yüzü hiçbir görüntüde tanımadı")
            return
        }
        whatHelps(shots, face)
        for i in shots.indices {
            let shot = shots[i]
            shots[i].faces = i == one ? shot.faces.filter { isThere($0, in: shot) } : []
        }
        FaceFinder.lookAgain(&shots)
        let found = FaceFinder.locate(shots), count = seen(shots)
        // In less than four of twelve it counts for nothing, and how many the system knows is not up to Kadraj.
        guard count >= 4 else {
            DevTools.log("    macOS yüzü yakından da yalnızca \(count) görüntüde tanıyor (önce \(before))")
            return
        }
        check(common(found, camera) > 0.92, "yüz tek görüntüde tanınınca da bulunuyor: \(say(place: found)), "
              + "yüz görülen görüntü \(count)/\(shots.count) (önce \(before))")
    }

    /// In how many pictures the system knows this face, depending on how much around it is looked at.
    private func whatHelps(_ shots: [FaceShot], _ face: CGRect) {
        let sizes: [CGFloat] = [2, 3, 4, 5, 6, 8, 10, 12, 16, 20]
        var lines: [String] = []
        for size in sizes {
            var count = 0
            for shot in shots {
                let part = FaceFinder.part(around: face, size, of: shot)
                guard let picture = shot.picture.cropping(to: part),
                      let found = try? FaceFinder.faces(in: picture) else { continue }
                let isSeen = found.contains { box in
                    face.contains(CGPoint(x: part.minX + box.midX * part.width, y: part.minY + box.midY * part.height))
                }
                if isSeen { count += 1 }
            }
            lines.append("x\(Int(size)) \(count)/\(shots.count)")
        }
        DevTools.log("    yüz görülen görüntüler, bakılan yer yüzün kaç katıysa: " + lines.joined(separator: "  "))
    }

    // MARK: - The editor

    private func wait(_ seconds: Double, until isDone: () -> Bool) async -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while !isDone() {
            if Date() > end { return false }
            try? await Task.sleep(for: .milliseconds(20))
        }
        return true
    }

    /// One click, a frame that goes to the camera by itself, one more click. Then everything that can be changed about it.
    private func editor() async throws {
        DevTools.log("Düzenleyicide")
        var p = film(Self.streamName, duration: 8)
        p.clips = [ClipSegment(sourceStart: 4, sourceEnd: 8)]
        let store = ProjectStore(rootURL: folder.appendingPathComponent("library", isDirectory: true))
        let home = try store.makeFolder(for: p.id)
        try FileManager.default.copyItem(at: folder.appendingPathComponent(Self.streamName),
                                         to: home.appendingPathComponent(Self.streamName))
        if let problem = store.save(p, in: home) { throw problem }
        let vm = EditorViewModel(project: p, store: store), place = Self.thenStream.place
        await vm.load()
        check(vm.loadError == nil && InsTab.all(for: vm.project).contains(.camera), "filmin de kamera sayfası var")
        let before = vm.project
        vm.stackFace()
        check(vm.isChoosingFace && vm.faceFrame == .search && vm.cropFrame == EditorViewModel.usualFace && !vm.canFrameFill
              && vm.isFrameUntouched, "önce kendisi arıyor")
        check(vm.previewProject.style.background.kind == .none && vm.project == before, "önizlemede filmin tamamı")
        let isDone = await wait(30) { !vm.isLookingForFace }
        check(isDone && common(vm.cropFrame, place) > 0.92 && vm.faceFrame == .confirmation,
              "çerçeve kendiliğinden kameranın üstünde: \(say(place: vm.cropFrame))")
        if vm.foundFace == nil { vm.cropFrame = place }
        let known = vm.cropFrame
        vm.cancelCropping()
        check(!vm.isCropping && !vm.isChoosingFace && vm.foundFace == nil && vm.project == before, "vazgeçince bir şey değişmiyor")

        vm.stackFace()
        vm.cropFrame = CGRect(x: 0.5, y: 0.5, width: 0.3, height: 0.3)
        check(vm.faceFrame == .hand && !vm.isFrameUntouched, "elle taşınınca aradığını söylemiyor")
        _ = await wait(30) { !vm.isLookingForFace }
        check(vm.cropFrame == CGRect(x: 0.5, y: 0.5, width: 0.3, height: 0.3), "elle taşınan çerçeve yerinde kalıyor")
        vm.resetFrame()
        check(common(vm.cropFrame, place) > 0.92, "sıfırlanınca bulduğu yere dönüyor")
        vm.cropFrame = known
        vm.applyCrop()
        check(vm.project.isFaceInFilm && Arrangement.isStacked(vm.project) && !vm.isCropping && !vm.isLookingForFace
              && isFull(vm.project, 1080, 1920), "tek onayla yüz üstte, oyun altta")
        let title = String(localized: "Yüz Üstte, Oyun Altta")
        check(vm.undoActionTitle == String(localized: "Geri Al: \(title)"), "menü başlığı: \(vm.undoActionTitle)")
        let stacked = vm.project
        vm.undo()
        check(vm.project == before, "tek adımda geri alınıyor")
        vm.redo()
        check(vm.project == stacked, "yineleniyor")

        vm.beginCropping()
        check(!vm.isChoosingFace && vm.canFrameFill && vm.cropRatio != nil
              && common(vm.cropFrame, vm.project.shownArea) > 0.999, "çerçeve oyunun yerinin biçiminde")
        if let ratio = vm.cropRatio, let frame = vm.cropFrame, let corner = PreviewGrip(frame, at: frame.origin, reach: 0.02),
           let body = PreviewGrip(frame, at: CGPoint(x: frame.midX, y: frame.midY), reach: 0.02) {
            let smallest = CGFloat(EditorViewModel.smallestCrop)
            let smaller = corner.drag(frame, by: CGSize(width: 0.1, height: 0.1), smallest: smallest, ratio: CGFloat(ratio))
            vm.cropFrame = body.drag(smaller, by: CGSize(width: 0.2, height: 0), smallest: smallest, ratio: CGFloat(ratio))
            vm.applyCrop()
        }
        let moved = vm.project.shownArea, was = stacked.shownArea
        check(Arrangement.isStacked(vm.project) && moved.width < was.width - 0.05 && moved.minX > was.minX + 0.1,
              "küçültülüp yana alındı, boşluk yok: \(say(vm.project.crop))")
        keep(vm)
        vm.beginCropping()
        vm.fillWithFrame(false)
        vm.resetFrame()
        check(vm.cropRatio == nil && vm.cropFrame == CropArea.everything, "serbestken sıfırlanınca bütün görüntü")
        vm.fillWithFrame(true)
        vm.resetFrame()
        check(vm.cropRatio != nil && near(Double(vm.cropFrame?.height ?? 0), 1) && (vm.cropFrame?.width ?? 1) < 0.9
              && vm.isFrameUntouched, "boşluksuzken yerini dolduran en büyük bölüm")
        vm.cancelCropping()

        vm.chooseFace()
        check(vm.isChoosingFace && !vm.isLookingForFace && vm.cropFrame == vm.project.faceArea, "bilinen yer yeniden aranmıyor")
        vm.resetFrame()
        check(vm.isLookingForFace && vm.cropFrame == EditorViewModel.usualFace, "sıfırlanınca yeniden arıyor")
        vm.cancelCropping()
        check(!vm.isLookingForFace && vm.foundFace == nil, "vazgeçilince arama da bitiyor")
        vm.chooseFace()
        vm.cropFrame = CGRect(x: 0.7, y: 0.02, width: 0.28, height: 0.28)
        vm.applyCrop()
        check(near(vm.project.face?.x ?? 0, 0.7) && Arrangement.isStacked(vm.project), "yeri değişti, düzen aynı kaldı")
        vm.removeFace()
        check(!vm.project.hasCameraVideo && !vm.project.cameraStyle.visible && Arrangement.isFilled(vm.project),
              "kaldırılınca oyun tuvali tek başına dolduruyor")
        while vm.canUndo { vm.undo() }
        check(vm.project == before, "hepsi geri alınıyor")
        vm.stackFace()
        vm.play()
        check(!vm.isCropping && !vm.isLookingForFace, "oynatınca çerçeve kapanıyor")
        vm.willClose()
    }

    /// Somebody has chosen what is shown of the game. It stays chosen, whatever happens to its place in the video.
    private func keep(_ vm: EditorViewModel) {
        let chosen = vm.project
        func undo() {
            while vm.project != chosen, vm.canUndo { vm.undo() }
        }
        for share in [0.6, 0.45, 0.65, chosen.cameraStyle.share] {
            vm.update("Görünümü Düzenle", coalesce: false) { $0.cameraStyle.share = share }
        }
        check(isSame(chosen.crop, vm.project.crop), "kameranın payı gidip gelince seçilen yer kaymıyor")
        vm.setAspect(.landscape16x9)
        vm.setAspect(.square)
        vm.setAspect(.portrait9x16)
        check(isSame(chosen.crop, vm.project.crop) && Arrangement.isStacked(vm.project), "video çevrilip geri gelince de")
        undo()

        vm.beginCropping()
        vm.setAspect(.square)
        let frame = vm.cropFrame ?? CropArea.everything, film = vm.project.screen
        let width = Double(frame.width) * Double(film.pixelWidth), height = Double(frame.height) * Double(film.pixelHeight)
        let place = Arrangement.placeAspect(vm.project) ?? 0, ratio = vm.cropRatio ?? 0
        check(vm.isCropping && near(width / height, place) && near(ratio, Double(frame.width / frame.height)),
              "açık çerçeve videonun yeni biçimine uyuyor: \(say(place: frame))")
        vm.applyCrop()
        check(Arrangement.isFilled(vm.project), "onaylanınca yine boşluk yok")
        vm.beginCropping()
        vm.setAspect(.auto)
        check(vm.isCropping && vm.cropRatio == nil && !vm.canFrameFill, "dolduracak yer kalmayınca çerçeve serbest")
        vm.stackFace()
        check(!vm.isCropping && Arrangement.isStacked(vm.project), "çerçeve açıkken dizilince kapanıyor")
        undo()
        check(vm.project == chosen, "hepsi geri alındı")
    }

    // MARK: - Claude

    /// Carries a wish out, and says why not if it was refused.
    private func plan(_ p: inout Project, _ wanted: String) async throws -> (refusal: String?, notes: [String]) {
        let fields = try JSONSerialization.jsonObject(with: Data(wanted.utf8)) as? [String: Any] ?? [:]
        let plan = EditPlan(p, .empty, Arguments(fields))
        do {
            _ = try await plan.apply(own: [], voice: { nil })
            p = plan.project
            return (nil, plan.notes)
        } catch let problem as ToolProblem {
            return (problem.message, plan.notes)
        }
    }

    private func plans() async throws {
        DevTools.log("Claude")
        let face = "\"face\": {\"left\": 0.01, \"top\": 0.72, \"right\": 0.19, \"bottom\": 0.96}"
        let p = film("film.mov", duration: 2)
        var q = p
        var answer = try await plan(&q, "{\"camera\": {\"view\": \"beside\"}}")
        check(answer.refusal?.contains("say with face where") == true, "kamera yokken yüzün yerini soruyor")
        q = p
        answer = try await plan(&q, "{\(face)}")
        check(answer.refusal == nil && q.isFaceInFilm && answer.notes.contains { $0.contains("the camera is hidden") },
              "yalnızca yüz: kameranın gizli olduğunu söylüyor")
        q = p
        let camera = "\"camera\": {\"view\": \"beside\", \"side\": \"top\", \"share\": 0.4}"
        answer = try await plan(&q, "{\"shape\": \"9:16\", \(face), \(camera), \"frame\": {\"margin\": 0}, \"fill\": true}")
        check(answer.refusal == nil && Arrangement.isStacked(q) && isFull(q, 1080, 1920) && answer.notes.isEmpty,
              "tek istekle yüz üstte, oyun altta: \(answer.refusal ?? say(q.crop)) \(answer.notes)")
        let told = Digest.edit(q, .empty)
        check(told.contains("face: left 0.01, top 0.72, right 0.19, bottom 0.96") && told.contains("which fills its place")
              && !told.contains("fill only"), "düzenleme böyle anlatılıyor:\n\(told)")
        let before = q.crop?.width ?? 0
        answer = try await plan(&q, "{\"camera\": {\"share\": 0.5}, \"fill\": true}")
        check(answer.refusal == nil && isFull(q, 1080, 1920) && near(q.crop?.height ?? 0, 1) && (q.crop?.width ?? 0) > before,
              "pay sonradan değişince yeniden, bütün kayıttan: \(say(q.crop))")
        q = p
        answer = try await plan(&q, "{\"fill\": true}")
        check(answer.refusal == nil && q.crop == nil && answer.notes.contains { $0.hasPrefix("fill changes nothing") },
              "doldurulacak yer yoksa söylüyor")
        q = withCamera(1280, 720)
        answer = try await plan(&q, "{\(face)}")
        check(answer.refusal?.contains("a picture of its own") == true, "kendi filmi olan kamerada yüz istenmiyor")
    }
}
#endif
