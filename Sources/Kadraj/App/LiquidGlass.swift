import SwiftUI
import AppKit

/// Kadraj's Liquid Glass design system (macOS 26).
///
/// The rule every window follows: *content* (the video canvas, thumbnails) sits on a dark ambient
/// backdrop; *controls* (inspector, timeline, transport, toolbars, recording HUD) float above it as
/// Liquid Glass. Glass is never stacked on glass — inside a glass panel, groups use soft fills.
enum KDS {
    /// Corner radius of the big floating glass panels (inspector, timeline).
    static let panelRadius: CGFloat = 22
    /// Corner radius of glass cards inside a window (recorder sections, empty states).
    static let cardRadius: CGFloat = 18
    /// Gap between floating panels, and between a panel and the window edge.
    static let gap: CGFloat = 10

    /// "Recording" red, used for every start / stop recording control.
    static let record = Color(red: 1.0, green: 0.27, blue: 0.31)

    /// Ambient colours for windows that are not showing a project (library, recorder).
    static let brandPalette: [RGBAColor] = [
        RGBAColor(hex: 0x5B3DF5), RGBAColor(hex: 0xC2399B), RGBAColor(hex: 0x1F6FEB), RGBAColor(hex: 0xFF6F61),
    ]

    /// The stage colour everything fades into.
    static let stage = RGBAColor(r: 0.035, g: 0.035, b: 0.055)

    static func mix(_ a: RGBAColor, _ b: RGBAColor, _ t: Double) -> RGBAColor {
        let k = min(max(t, 0), 1)
        return RGBAColor(r: a.r + (b.r - a.r) * k, g: a.g + (b.g - a.g) * k, b: a.b + (b.b - a.b) * k, a: 1)
    }
}

// MARK: - Glass helpers

extension View {
    /// A floating Liquid Glass panel. The content is clipped to the panel's shape, so scrolling
    /// content never pokes out of the rounded corners.
    func glassPanel(cornerRadius: CGFloat = KDS.panelRadius) -> some View {
        let shape = RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
        return self
            .clipShape(shape)
            .glassEffect(.regular, in: shape)
    }

    /// A small glass card (a section inside a window that has an ambient backdrop).
    func glassCard(cornerRadius: CGFloat = KDS.cardRadius) -> some View {
        glassEffect(.regular, in: RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
    }

    /// A glass capsule for floating HUD elements (hints, badges, transport).
    func glassCapsule(interactive: Bool = false) -> some View {
        glassEffect(interactive ? .regular.interactive() : .regular, in: Capsule())
    }
}

// MARK: - Ambient backdrop

/// The dark, softly coloured field the glass layer floats on: colour glows in the corners,
/// a calm near-black centre so the content keeps its own colours.
struct AmbientBackdrop: View {
    /// Up to four colours (top-left, top-right, bottom-right, bottom-left). Fewer are repeated.
    var palette: [RGBAColor]
    /// 0 = plain stage, 1 = full colour in the corners.
    var strength: Double = 0.5

    var body: some View {
        let colors = corners
        let stage = KDS.stage
        let tl = KDS.mix(stage, colors[0], strength)
        let tr = KDS.mix(stage, colors[1], strength * 0.85)
        let br = KDS.mix(stage, colors[2], strength)
        let bl = KDS.mix(stage, colors[3], strength * 0.8)
        let centre = KDS.mix(stage, colors[0], strength * 0.10)
        MeshGradient(
            width: 3, height: 3,
            points: [
                [0.0, 0.0], [0.5, 0.0], [1.0, 0.0],
                [0.0, 0.5], [0.46, 0.46], [1.0, 0.55],
                [0.0, 1.0], [0.5, 1.0], [1.0, 1.0],
            ],
            colors: [
                tl.color, KDS.mix(KDS.mix(tl, tr, 0.5), stage, 0.55).color, tr.color,
                KDS.mix(KDS.mix(tl, bl, 0.5), stage, 0.50).color, centre.color, KDS.mix(KDS.mix(tr, br, 0.5), stage, 0.35).color,
                bl.color, KDS.mix(KDS.mix(bl, br, 0.5), stage, 0.40).color, br.color,
            ],
            background: stage.color,
            smoothsColors: true
        )
        .animation(.smooth(duration: 0.7), value: palette)
        .ignoresSafeArea()
    }

    private var corners: [RGBAColor] {
        var list = palette.isEmpty ? KDS.brandPalette : palette
        var index = 0
        while list.count < 4 {
            list.append(list[index % max(list.count, 1)])
            index += 1
        }
        return Array(list.prefix(4))
    }
}

/// Ambient colours taken from a project's background, so the editor's stage echoes the video.
extension BackgroundStyle {
    var ambientPalette: [RGBAColor] {
        switch kind {
        case .gradient:
            let presets = BackgroundLibrary.gradients
            guard !presets.isEmpty else { return KDS.brandPalette }
            let index = ((gradientIndex % presets.count) + presets.count) % presets.count
            let colors = presets[index].ambientColors
            return colors.isEmpty ? KDS.brandPalette : colors
        case .solid:
            let lighter = KDS.mix(solid, .white, 0.25)
            let darker = KDS.mix(solid, .black, 0.35)
            return [solid, lighter, solid, darker]
        case .image, .video, .none:
            return KDS.brandPalette
        }
    }
}

// MARK: - App appearance

enum KadrajAppearance {
    /// Kadraj is a dark "studio": video colours read best on a dark stage and Liquid Glass picks up
    /// the ambient light around it.
    @MainActor static func install() {
        NSApp.appearance = NSAppearance(named: .darkAqua)
    }
}
