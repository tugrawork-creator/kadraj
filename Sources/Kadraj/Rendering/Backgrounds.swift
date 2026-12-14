import Foundation
import CoreImage
import CoreGraphics

struct GradientPreset: Identifiable, Hashable {
    enum Category: String, CaseIterable, Identifiable, Hashable {
        case mesh, pastel, dark, classic

        var id: String { rawValue }

        var title: String {
            switch self {
            case .mesh: return "Mesh"
            case .pastel: return "Pastel"
            case .dark: return String(localized: "Koyu")
            case .classic: return String(localized: "Klasik")
            }
        }
    }

    /// One soft colour blob of a mesh-style gradient. Normalized canvas coordinates, origin top-left;
    /// the blob stretches with the canvas, so a preset keeps its composition in every aspect ratio.
    struct Blob: Hashable {
        var x: Double
        var y: Double
        /// Reach of the blob as a fraction of the canvas.
        var radius: Double
        /// Colour at the blob's centre (its alpha is the blob's strength).
        var color: RGBAColor
    }

    var id: Int
    var name: String
    var category: Category = .classic
    var colors: [RGBAColor]   // 2 or 3 stops; for mesh presets this is the wash under the blobs
    /// Angle in degrees, 0 = left->right, 90 = bottom->top
    var angle: Double
    /// Empty for plain linear gradients.
    var blobs: [Blob] = []

    var isMesh: Bool { !blobs.isEmpty }

    /// Four representative colours (top-left, top-right, bottom-right, bottom-left) for ambient UI lighting.
    var ambientColors: [RGBAColor] {
        guard let first = colors.first, let last = colors.last else { return [] }
        if blobs.isEmpty {
            let middle = colors[colors.count / 2]
            return [last, middle, first, middle]
        }
        let base = colors[colors.count / 2]
        func nearest(_ x: Double, _ y: Double) -> RGBAColor {
            let blob = blobs.min { hypot($0.x - x, $0.y - y) < hypot($1.x - x, $1.y - y) } ?? blobs[0]
            let k = min(max(blob.color.a, 0), 1)
            return RGBAColor(r: base.r + (blob.color.r - base.r) * k,
                             g: base.g + (blob.color.g - base.g) * k,
                             b: base.b + (blob.color.b - base.b) * k)
        }
        return [nearest(0, 0), nearest(1, 0), nearest(1, 1), nearest(0, 1)]
    }
}

/// Built-in backgrounds: original, Kadraj-made palettes. Besides the classic linear gradients there are
/// mesh-style ones (a wash plus soft colour blobs) in three moods: vivid, pastel and dark glow.
/// Preset ids are stored in projects (`BackgroundStyle.gradientIndex`): only ever append.
enum BackgroundLibrary {
    private typealias BlobSpec = (Double, Double, Double, UInt32, Double)   // x, y, radius, hex, alpha

    private static let presets: [GradientPreset] = {
        let classic: [(String, [UInt32], Double)] = [
            (String(localized: "Alacakaranlık"), [0x2E1A47, 0xA23B72, 0xF28C6A], 62),
            (String(localized: "Okyanus"),       [0x0B2E6B, 0x1C7FC4, 0x5FD6E0], 118),
            (String(localized: "Nane"),          [0x0E5F55, 0x35B89B, 0xBDF2D5], 40),
            (String(localized: "Şeftali"),       [0xFFD9B0, 0xFF9A8B, 0xF06D8F], 145),
            (String(localized: "Menekşe"),       [0x2B1268, 0x6A2FD0, 0xB28CFF], 75),
            (String(localized: "Grafit"),        [0x16181D, 0x2E333D, 0x4C5363], 100),
            (String(localized: "Gün Doğumu"),    [0xF25C6E, 0xFB9F6B, 0xFFDC8E], 80),
            (String(localized: "Gece Yarısı"),   [0x070B1F, 0x16245A, 0x34509C], 125),
            (String(localized: "Orman"),         [0x0F2E22, 0x2C6A4C, 0x8CBF7B], 55),
            (String(localized: "Lav"),           [0x2A0707, 0xA0221B, 0xFF8436], 70),
            (String(localized: "Buzul"),         [0xE6F0FF, 0xA9C8FF, 0x7590F5], 135),
            (String(localized: "Lavanta"),       [0xB7A4FA, 0xF2C6F2], 25),
            (String(localized: "Mercan"),        [0xFF7A6B, 0xFFBD86], 160),
            (String(localized: "Kum"),           [0xEAD9BC, 0xC49D78], 95),
            (String(localized: "Kuzey Işıkları"), [0x081A33, 0x187C7B, 0x7CE5A6], 65),
            (String(localized: "Mürdüm"),        [0x260B36, 0x6A2A86, 0xD06AA3], 130),
        ]
        // name, category, wash stops, wash angle, blobs (x, y, radius, colour, strength)
        let mesh: [(String, GradientPreset.Category, [UInt32], Double, [BlobSpec])] = [
            // Vivid
            (String(localized: "Neon Rüya"), .mesh, [0x2A1B8F, 0x5B2BD6], 45, [
                (0.08, 0.12, 0.66, 0x38C8F5, 1), (0.94, 0.10, 0.60, 0xFF3D9A, 1),
                (0.90, 0.94, 0.62, 0x8A2BE2, 1), (0.10, 0.92, 0.56, 0x3F5BFF, 1), (0.55, 0.50, 0.34, 0xB14DFF, 0.7)]),
            (String(localized: "Gün Batımı Sisi"), .mesh, [0xFF7A3D, 0xFF3D6E], 90, [
                (0.12, 0.12, 0.64, 0xFFC24B, 1), (0.92, 0.16, 0.60, 0xFF5E8A, 1),
                (0.88, 0.94, 0.68, 0x7B2FF7, 1), (0.12, 0.92, 0.56, 0xFF8A3D, 1)]),
            (String(localized: "Tropik"), .mesh, [0x00B2A9, 0x1DD3B0], 30, [
                (0.08, 0.10, 0.62, 0xFFE066, 1), (0.92, 0.12, 0.62, 0x00C2FF, 1),
                (0.92, 0.92, 0.62, 0x2979FF, 1), (0.10, 0.92, 0.56, 0x3DDC97, 1)]),
            (String(localized: "Şeker"), .mesh, [0xFF8FD2, 0xB59CFF], 20, [
                (0.10, 0.16, 0.62, 0xFF7EB6, 1), (0.92, 0.10, 0.58, 0x9D8CFF, 1),
                (0.88, 0.92, 0.62, 0x5EC8FF, 1), (0.12, 0.92, 0.56, 0xFFB36B, 1)]),
            (String(localized: "Elektrik"), .mesh, [0x0A2BFF, 0x3D00D9], 60, [
                (0.12, 0.12, 0.62, 0x00D4FF, 1), (0.92, 0.16, 0.56, 0x7A3BFF, 1),
                (0.88, 0.92, 0.62, 0xFF2E93, 1), (0.08, 0.88, 0.52, 0x1F3BFF, 1)]),
            ("Mango", .mesh, [0xFFB300, 0xFF6A00], 75, [
                (0.08, 0.10, 0.62, 0xFFE14D, 1), (0.92, 0.12, 0.60, 0xFF8A1F, 1),
                (0.92, 0.92, 0.62, 0xFF3D54, 1), (0.12, 0.92, 0.52, 0xFFC93C, 1)]),
            (String(localized: "Lagün"), .mesh, [0x0061FF, 0x00A6FF], 110, [
                (0.08, 0.16, 0.62, 0x60EFFF, 1), (0.92, 0.10, 0.52, 0x3B5BFF, 1),
                (0.92, 0.92, 0.62, 0x7A5CFF, 1), (0.10, 0.92, 0.52, 0x00D6C3, 1)]),
            (String(localized: "Orkide"), .mesh, [0x8E2DE2, 0xC33FE0], 50, [
                (0.08, 0.12, 0.62, 0xFF6FD8, 1), (0.92, 0.12, 0.60, 0x6A5BFF, 1),
                (0.88, 0.92, 0.62, 0x3813C2, 1), (0.10, 0.92, 0.52, 0xFF9A8B, 1)]),
            (String(localized: "Yeşim"), .mesh, [0x0BAB64, 0x3BB78F], 35, [
                (0.08, 0.10, 0.62, 0xB8F28A, 1), (0.92, 0.10, 0.56, 0x17C3B2, 1),
                (0.92, 0.92, 0.62, 0x0B6E8F, 1), (0.10, 0.92, 0.52, 0x2ECC71, 1)]),
            (String(localized: "Gökkuşağı Camı"), .mesh, [0xA18CD1, 0xFBC2EB], 15, [
                (0.06, 0.08, 0.50, 0x84FAB0, 1), (0.50, 0.04, 0.46, 0x8FD3F4, 1), (0.94, 0.12, 0.50, 0xFFA8E0, 1),
                (0.94, 0.90, 0.56, 0xA6C1EE, 1), (0.50, 0.96, 0.50, 0xFFE29F, 1), (0.06, 0.92, 0.50, 0xFF9FB4, 1)]),
            // Pastel
            (String(localized: "Pamuk Şeker"), .pastel, [0xFDE7F3, 0xE6E9FF], 30, [
                (0.08, 0.12, 0.62, 0xFFC6E0, 1), (0.92, 0.10, 0.62, 0xC9D6FF, 1),
                (0.92, 0.92, 0.62, 0xD7C6FF, 1), (0.10, 0.92, 0.56, 0xFFE3C9, 1)]),
            (String(localized: "Sabah Sisi"), .pastel, [0xEAF4FF, 0xF7F1FF], 60, [
                (0.12, 0.16, 0.62, 0xBFE3FF, 1), (0.92, 0.16, 0.56, 0xE3D4FF, 1),
                (0.84, 0.92, 0.62, 0xFFD9E8, 1), (0.08, 0.92, 0.52, 0xD2F5E8, 1)]),
            (String(localized: "Şerbet"), .pastel, [0xFFF1D6, 0xFFE0E0], 45, [
                (0.08, 0.10, 0.62, 0xFFD6A5, 1), (0.92, 0.12, 0.56, 0xFFADC6, 1),
                (0.92, 0.92, 0.62, 0xFFC9A8, 1), (0.10, 0.92, 0.52, 0xFFF3B0, 1)]),
            (String(localized: "Nane Krema"), .pastel, [0xE6FBF2, 0xEAF7FF], 70, [
                (0.08, 0.12, 0.62, 0xB8F1D6, 1), (0.92, 0.10, 0.56, 0xBEE5FF, 1),
                (0.92, 0.92, 0.62, 0xD9F0C8, 1), (0.10, 0.92, 0.52, 0xC8F4F0, 1)]),
            (String(localized: "Lila Bulut"), .pastel, [0xEFE7FF, 0xE3ECFF], 25, [
                (0.08, 0.10, 0.62, 0xD3C2FF, 1), (0.92, 0.12, 0.62, 0xBFD4FF, 1),
                (0.88, 0.92, 0.62, 0xF2C6F5, 1), (0.10, 0.92, 0.52, 0xC9E4FF, 1)]),
            (String(localized: "Kayısı"), .pastel, [0xFFE9DC, 0xFFF4E0], 80, [
                (0.08, 0.16, 0.62, 0xFFCDB2, 1), (0.92, 0.10, 0.56, 0xFFD8E4, 1),
                (0.92, 0.92, 0.62, 0xFFE5A8, 1), (0.10, 0.92, 0.52, 0xFFB4A2, 1)]),
            (String(localized: "Sedef"), .pastel, [0xF4F0FF, 0xF0FAFF], 40, [
                (0.06, 0.08, 0.50, 0xC4F1FF, 1), (0.55, 0.04, 0.46, 0xE9D0FF, 1), (0.96, 0.16, 0.50, 0xFFD6EC, 1),
                (0.92, 0.92, 0.56, 0xD0FFE9, 1), (0.45, 0.96, 0.50, 0xFFF1C9, 1), (0.04, 0.86, 0.50, 0xD7DAFF, 1)]),
            (String(localized: "Kar"), .pastel, [0xF5F6F8, 0xE9ECF2], 100, [
                (0.12, 0.12, 0.62, 0xFFFFFF, 1), (0.92, 0.16, 0.62, 0xDDE3EE, 1),
                (0.88, 0.92, 0.62, 0xEEF0F5, 1), (0.08, 0.92, 0.56, 0xD8DEEA, 1)]),
            // Dark glow
            (String(localized: "Gece Neonu"), .dark, [0x07070F, 0x0D0B1F], 45, [
                (0.08, 0.16, 0.58, 0x5B2BFF, 0.85), (0.94, 0.12, 0.52, 0xFF2E93, 0.70),
                (0.88, 0.96, 0.58, 0x0FB5FF, 0.60), (0.08, 0.96, 0.46, 0x2A1B8F, 0.90)]),
            (String(localized: "Kor"), .dark, [0x0C0605, 0x1A0A06], 80, [
                (0.14, 0.92, 0.62, 0xFF5A1F, 0.85), (0.86, 0.96, 0.52, 0xFFB02E, 0.60),
                (0.92, 0.08, 0.52, 0x7A1010, 0.70), (0.08, 0.08, 0.46, 0x2B0B0B, 0.90)]),
            (String(localized: "Derin Deniz"), .dark, [0x020A14, 0x04121F], 110, [
                (0.08, 0.12, 0.58, 0x0A4D8C, 0.90), (0.92, 0.16, 0.52, 0x0FB5A6, 0.55),
                (0.88, 0.96, 0.62, 0x1433A6, 0.80), (0.08, 0.92, 0.46, 0x062B4F, 0.90)]),
            (String(localized: "Zümrüt Gece"), .dark, [0x030D0A, 0x06140F], 60, [
                (0.12, 0.16, 0.58, 0x0E7A53, 0.85), (0.92, 0.08, 0.52, 0x1AA37A, 0.50),
                (0.92, 0.92, 0.62, 0x0B3D5C, 0.80), (0.08, 0.92, 0.52, 0x7CCB5A, 0.35)]),
            (String(localized: "Kozmos"), .dark, [0x06040F, 0x0B0720], 30, [
                (0.16, 0.16, 0.52, 0x6B2BD9, 0.80), (0.88, 0.22, 0.52, 0x2B4BFF, 0.70),
                (0.78, 0.92, 0.58, 0xC23BD6, 0.60), (0.08, 0.92, 0.52, 0x101A6B, 0.90)]),
            (String(localized: "Grafit Işık"), .dark, [0x0B0C0F, 0x14161B], 100, [
                (0.12, 0.08, 0.62, 0x3A3F4B, 0.90), (0.92, 0.16, 0.52, 0x252932, 1.00),
                (0.88, 0.96, 0.62, 0x4A5060, 0.60), (0.08, 0.92, 0.52, 0x1A1D24, 1.00)]),
            (String(localized: "Şarap"), .dark, [0x0D0308, 0x1A0610], 55, [
                (0.08, 0.16, 0.58, 0x8C1D4F, 0.85), (0.92, 0.12, 0.52, 0x4A1B8C, 0.70),
                (0.92, 0.92, 0.62, 0xC2334D, 0.60), (0.08, 0.92, 0.52, 0x2B0A2E, 0.90)]),
            (String(localized: "Kutup Gecesi"), .dark, [0x02060F, 0x050B1A], 70, [
                (0.18, 0.12, 0.58, 0x1DE9B6, 0.45), (0.82, 0.08, 0.52, 0x3D5AFE, 0.70),
                (0.92, 0.92, 0.62, 0x7C4DFF, 0.55), (0.08, 0.92, 0.52, 0x00B8D4, 0.40)]),
        ]

        var list: [GradientPreset] = classic.enumerated().map { index, item in
            GradientPreset(id: index, name: item.0, category: .classic,
                           colors: item.1.map { RGBAColor(hex: $0) }, angle: item.2)
        }
        for item in mesh {
            let blobs = item.4.map { spec in
                GradientPreset.Blob(x: spec.0, y: spec.1, radius: spec.2, color: RGBAColor(hex: spec.3, alpha: spec.4))
            }
            list.append(GradientPreset(id: list.count, name: item.0, category: item.1,
                                       colors: item.2.map { RGBAColor(hex: $0) }, angle: item.3, blobs: blobs))
        }
        return list
    }()

    static var gradients: [GradientPreset] { presets }

    /// Background image exactly covering CGRect(origin: .zero, size: size).
    /// `.none` -> black, and `.video` too: the renderer draws the recording itself. `.image` -> aspect-fill the image file (falls back to gradient 0 when missing), with blur.
    static func image(for style: BackgroundStyle, size: CGSize) -> CIImage {
        let w = size.width.isFinite ? max(1, size.width.rounded()) : 1
        let h = size.height.isFinite ? max(1, size.height.rounded()) : 1
        let rect = CGRect(x: 0, y: 0, width: w, height: h)
        let result: CIImage
        switch style.kind {
        case .gradient:
            let index = presets.isEmpty ? 0 : ((style.gradientIndex % presets.count) + presets.count) % presets.count
            result = gradientImage(presets[index], rect: rect)
        case .solid:
            result = CIImage(color: style.solid.ciColor).cropped(to: rect)
        case .image:
            if let path = style.imagePath, let photo = photoImage(path: path, size: rect.size) {
                let unit = min(w, h) / 1080
                let radius = style.imageBlur.isFinite ? max(0, min(style.imageBlur, 200)) * Double(unit) : 0
                if radius > 0.25 {
                    result = photo.clampedToExtent()
                        .applyingFilter("CIGaussianBlur", parameters: [kCIInputRadiusKey: radius])
                        .cropped(to: rect)
                } else {
                    result = photo
                }
            } else {
                result = gradientImage(presets[0], rect: rect)
            }
        case .video, .none:
            result = CIImage(color: CIColor(red: 0, green: 0, blue: 0)).cropped(to: rect)
        }
        // Always opaque and exactly the requested rect.
        let opaque = result.composited(over: CIImage(color: CIColor(red: 0, green: 0, blue: 0))).cropped(to: rect)
        guard style.kind != .none, let grain = style.grain, grain.isFinite, grain > 0.004 else { return opaque }
        return grained(opaque, amount: min(grain, 1), rect: rect)
    }

    /// Presets of one category, in library order.
    static func gradients(in category: GradientPreset.Category) -> [GradientPreset] {
        presets.filter { $0.category == category }
    }

    static func gradient(at index: Int) -> GradientPreset? {
        guard !presets.isEmpty else { return nil }
        return presets[((index % presets.count) + presets.count) % presets.count]
    }

    // MARK: - Swatches

    private static let swatchLock = NSLock()
    private static var swatchCache: [Int: CGImage] = [:]
    private static let swatchContext = CIContext(options: [.cacheIntermediates: false])

    /// Small square rendering of a preset for pickers — drawn by the same code as the video background.
    static func swatch(for preset: GradientPreset, pixels: Int = 96) -> CGImage? {
        swatchLock.lock()
        if let cached = swatchCache[preset.id] {
            swatchLock.unlock()
            return cached
        }
        swatchLock.unlock()

        let rect = CGRect(x: 0, y: 0, width: pixels, height: pixels)
        let image = gradientImage(preset, rect: rect)
        guard let rendered = swatchContext.createCGImage(image, from: rect, format: .RGBA8,
                                                         colorSpace: CGColorSpace(name: CGColorSpace.sRGB)) else {
            return nil
        }
        swatchLock.lock()
        swatchCache[preset.id] = rendered
        swatchLock.unlock()
        return rendered
    }

    // MARK: - Grain

    /// Static film grain (a fixed noise texture, so every frame gets the same grain): breaks up banding
    /// and gives flat colour fields some tooth. `amount` 0...1.
    static func grained(_ image: CIImage, amount: Double, rect: CGRect) -> CIImage {
        guard let noise = CIFilter(name: "CIRandomGenerator")?.outputImage else { return image }
        // Grain size follows the output resolution (about 1.3 px on a 1080p canvas).
        let unit = max(1, min(rect.width, rect.height) / 1080 * 1.3)
        let third = CIVector(x: 1.0 / 3, y: 1.0 / 3, z: 1.0 / 3, w: 0)
        // The generator's alpha is random too, and CIColorMatrix divides by it: over black, the noise stays as it is.
        let grain = noise
            .transformed(by: CGAffineTransform(scaleX: unit, y: unit))
            .composited(over: CIImage(color: CIColor(red: 0, green: 0, blue: 0)))
            .applyingFilter("CIColorMatrix", parameters: [
                "inputRVector": third,
                "inputGVector": third,
                "inputBVector": third,
                "inputAVector": CIVector(x: 0, y: 0, z: 0, w: 0),
                "inputBiasVector": CIVector(x: 0, y: 0, z: 0, w: CGFloat(0.06 + amount * 0.5)),
            ])
            .cropped(to: rect)
        return grain
            .applyingFilter("CIOverlayBlendMode", parameters: [kCIInputBackgroundImageKey: image])
            .cropped(to: rect)
    }

    // MARK: - Gradients

    private static func gradientImage(_ preset: GradientPreset, rect: CGRect) -> CIImage {
        var image = linearImage(preset, rect: rect)
        guard !preset.blobs.isEmpty else { return image }
        // Blobs are laid out on a 1000 x 1000 board that is stretched over the canvas.
        let board: CGFloat = 1000
        let stretch = CGAffineTransform(scaleX: rect.width / board, y: rect.height / board)
            .concatenating(CGAffineTransform(translationX: rect.minX, y: rect.minY))
        for blob in preset.blobs {
            guard blob.radius.isFinite, blob.radius > 0.01,
                  let filter = CIFilter(name: "CIGaussianGradient") else { continue }
            let c = blob.color
            filter.setValue(CIVector(x: CGFloat(blob.x) * board, y: CGFloat(1 - blob.y) * board), forKey: "inputCenter")
            filter.setValue(c.ciColor, forKey: "inputColor0")
            filter.setValue(RGBAColor(r: c.r, g: c.g, b: c.b, a: 0).ciColor, forKey: "inputColor1")
            filter.setValue(CGFloat(blob.radius) * board, forKey: "inputRadius")
            guard let glow = filter.outputImage else { continue }
            image = glow.transformed(by: stretch).cropped(to: rect).composited(over: image)
        }
        return image.cropped(to: rect)
    }

    private static func linearImage(_ preset: GradientPreset, rect: CGRect) -> CIImage {
        var colors = preset.colors
        if colors.isEmpty { colors = [.black, .black] }
        if colors.count == 1 { colors.append(colors[0]) }

        let radians = (preset.angle.isFinite ? preset.angle : 0) * .pi / 180
        let dir = CGVector(dx: cos(radians), dy: sin(radians))
        let center = CGPoint(x: rect.midX, y: rect.midY)
        let half = (abs(rect.width * dir.dx) + abs(rect.height * dir.dy)) / 2
        func point(_ fraction: CGFloat) -> CGPoint {
            let d = (fraction * 2 - 1) * half
            return CGPoint(x: center.x + dir.dx * d, y: center.y + dir.dy * d)
        }

        let stops = colors.count
        // First segment covers 0 ... 1/(n-1); each following segment is blended in behind a hard step mask.
        var image = linear(from: point(0), to: point(1 / CGFloat(stops - 1)), colors[0].ciColor, colors[1].ciColor)
        if stops > 2 {
            for k in 1..<(stops - 1) {
                let a = CGFloat(k) / CGFloat(stops - 1)
                let b = CGFloat(k + 1) / CGFloat(stops - 1)
                let next = linear(from: point(a), to: point(b), colors[k].ciColor, colors[k + 1].ciColor)
                // Both images equal colors[k] around the boundary, so a ~1px step is invisible.
                let p = point(a)
                let m0 = CGPoint(x: p.x - dir.dx, y: p.y - dir.dy)
                let m1 = CGPoint(x: p.x + dir.dx, y: p.y + dir.dy)
                let mask = linear(from: m0, to: m1, CIColor(red: 0, green: 0, blue: 0), CIColor(red: 1, green: 1, blue: 1))
                image = next.applyingFilter("CIBlendWithMask", parameters: [
                    kCIInputBackgroundImageKey: image,
                    kCIInputMaskImageKey: mask,
                ])
            }
        }
        return image.cropped(to: rect)
    }

    private static func linear(from p0: CGPoint, to p1: CGPoint, _ c0: CIColor, _ c1: CIColor) -> CIImage {
        guard let filter = CIFilter(name: "CILinearGradient") else { return CIImage(color: c0) }
        filter.setValue(CIVector(cgPoint: p0), forKey: "inputPoint0")
        filter.setValue(CIVector(cgPoint: p1), forKey: "inputPoint1")
        filter.setValue(c0, forKey: "inputColor0")
        filter.setValue(c1, forKey: "inputColor1")
        return filter.outputImage ?? CIImage(color: c0)
    }

    // MARK: - Image backgrounds

    private static let photoLock = NSLock()
    private static var photoCache: [String: CIImage] = [:]

    /// Aspect-filled, rasterized photo at exactly `size` (cached by path + size + modification date).
    private static func photoImage(path: String, size: CGSize) -> CIImage? {
        let url = URL(fileURLWithPath: path)
        let attributes = try? FileManager.default.attributesOfItem(atPath: path)
        guard let attributes else { return nil }
        let modified = (attributes[.modificationDate] as? Date)?.timeIntervalSince1970 ?? 0
        let key = "\(path)|\(Int(size.width))x\(Int(size.height))|\(modified)"

        photoLock.lock()
        if let cached = photoCache[key] {
            photoLock.unlock()
            return cached
        }
        photoLock.unlock()

        guard let source = CIImage(contentsOf: url, options: [.applyOrientationProperty: true]) else { return nil }
        let extent = source.extent
        guard extent.width >= 1, extent.height >= 1, extent.width.isFinite, extent.height.isFinite else { return nil }
        let rect = CGRect(origin: .zero, size: size)
        let scale = max(size.width / extent.width, size.height / extent.height)
        let scaledW = extent.width * scale, scaledH = extent.height * scale
        let transform = CGAffineTransform(translationX: -extent.minX, y: -extent.minY)
            .concatenating(CGAffineTransform(scaleX: scale, y: scale))
            .concatenating(CGAffineTransform(translationX: (size.width - scaledW) / 2, y: (size.height - scaledH) / 2))
        let filled = source.clampedToExtent()
            .transformed(by: transform, highQualityDownsample: true)
            .cropped(to: rect)
        let raster = RenderContext.rasterize(filled, in: rect)

        photoLock.lock()
        if photoCache.count >= 6 { photoCache.removeAll() }
        photoCache[key] = raster
        photoLock.unlock()
        return raster
    }
}
