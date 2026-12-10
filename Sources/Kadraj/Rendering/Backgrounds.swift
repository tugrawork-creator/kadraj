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
    static var gradients: [GradientPreset] { fatalError("TODO") }

    /// Background image exactly covering CGRect(origin: .zero, size: size).
    /// `.none` -> black. `.image` -> aspect-fill the image file (falls back to gradient 0 when missing), with blur.
    static func image(for style: BackgroundStyle, size: CGSize) -> CIImage {
        fatalError("TODO")
    }
}
