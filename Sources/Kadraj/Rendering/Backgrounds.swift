import Foundation
import CoreImage
import CoreGraphics

struct GradientPreset: Identifiable, Hashable {
    var id: Int
    var name: String
    var colors: [RGBAColor]   // 2 or 3 stops
    /// Angle in degrees, 0 = left->right, 90 = bottom->top
    var angle: Double
}

/// Built-in backgrounds (original, Kadraj-made gradient palettes, at least 12).
/// OWNER: rendering agent.
enum BackgroundLibrary {
    private static let presets: [GradientPreset] = {
        let list: [(String, [UInt32], Double)] = [
            ("Alacakaranlık", [0x2E1A47, 0xA23B72, 0xF28C6A], 62),
            ("Okyanus",       [0x0B2E6B, 0x1C7FC4, 0x5FD6E0], 118),
            ("Nane",          [0x0E5F55, 0x35B89B, 0xBDF2D5], 40),
            ("Şeftali",       [0xFFD9B0, 0xFF9A8B, 0xF06D8F], 145),
            ("Menekşe",       [0x2B1268, 0x6A2FD0, 0xB28CFF], 75),
            ("Grafit",        [0x16181D, 0x2E333D, 0x4C5363], 100),
            ("Gün Doğumu",    [0xF25C6E, 0xFB9F6B, 0xFFDC8E], 80),
            ("Gece Yarısı",   [0x070B1F, 0x16245A, 0x34509C], 125),
            ("Orman",         [0x0F2E22, 0x2C6A4C, 0x8CBF7B], 55),
            ("Lav",           [0x2A0707, 0xA0221B, 0xFF8436], 70),
            ("Buzul",         [0xE6F0FF, 0xA9C8FF, 0x7590F5], 135),
            ("Lavanta",       [0xB7A4FA, 0xF2C6F2], 25),
            ("Mercan",        [0xFF7A6B, 0xFFBD86], 160),
            ("Kum",           [0xEAD9BC, 0xC49D78], 95),
            ("Kuzey Işıkları", [0x081A33, 0x187C7B, 0x7CE5A6], 65),
            ("Mürdüm",        [0x260B36, 0x6A2A86, 0xD06AA3], 130),
        ]
        return list.enumerated().map { index, item in
            GradientPreset(id: index, name: item.0, colors: item.1.map { RGBAColor(hex: $0) }, angle: item.2)
        }
    }()

    static var gradients: [GradientPreset] { presets }

    /// Background image exactly covering CGRect(origin: .zero, size: size).
    /// `.none` -> black. `.image` -> aspect-fill the image file (falls back to gradient 0 when missing), with blur.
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
        case .none:
            result = CIImage(color: CIColor(red: 0, green: 0, blue: 0)).cropped(to: rect)
        }
        // Always opaque and exactly the requested rect.
        return result.composited(over: CIImage(color: CIColor(red: 0, green: 0, blue: 0))).cropped(to: rect)
    }

    // MARK: - Gradients

    private static func gradientImage(_ preset: GradientPreset, rect: CGRect) -> CIImage {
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
