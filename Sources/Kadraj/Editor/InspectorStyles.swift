import SwiftUI

/// The looks that come with Kadraj and those of the user: a click gives the video the look, the menu of a right click
/// has the rest.
struct InsStylesSection: View {
    let viewModel: EditorViewModel

    @State private var isNaming = false
    /// nil while a new style gets its name
    @State private var renamed: SavedStyle?
    @State private var name = ""
    @State private var isDeleting = false
    @State private var doomed: SavedStyle?
    @State private var hasFailed = false
    @State private var problem = ""

    private let columns = Array(repeating: GridItem(.flexible(), spacing: 6), count: 3)

    var body: some View {
        let store = SavedStyles.shared
        let styles: [SavedStyle] = store.all.reversed() + SavedStyle.builtIn
        let current = styles.first { $0.matches(viewModel.project) }?.id
        InsSection("Stiller", systemImage: "wand.and.stars") {
            LazyVGrid(columns: columns, spacing: 6) {
                ForEach(styles) { style in
                    tile(style, isSelected: style.id == current, isStandard: store.isStandard(style))
                }
            }
            Button {
                renamed = nil
                name = freeName(in: store.all)
                isNaming = true
            } label: {
                Label("Görünümü Stil Olarak Kaydet…", systemImage: "plus")
            }
            .buttonStyle(InsActionButtonStyle())
            .help("Arka planı, yerleşimi, gölgeyi, kamerayı, imleci ve zoom ayarlarını bir arada saklar")
            InsFootnote("Adını değiştirmek, silmek ya da yeni kayıtlarda kullanmak için bir stile sağ tıkla.")
        }
        .alert(renamed == nil ? "Stilin Adı" : "Stili Yeniden Adlandır", isPresented: $isNaming) {
            TextField("Stilin Adı", text: $name)
            Button("Kaydet") { finishNaming() }
            Button("Vazgeç", role: .cancel) {}
        }
        .confirmationDialog("“\(doomed?.name ?? "")” silinsin mi?", isPresented: $isDeleting, titleVisibility: .visible) {
            Button("Sil", role: .destructive) {
                if let doomed { keep { try store.delete(doomed.id) } }
            }
            Button("Vazgeç", role: .cancel) {}
        } message: {
            Text("Bu stille hazırlanmış videolar değişmez.")
        }
        .alert("Stiller kaydedilemedi", isPresented: $hasFailed) {
            Button("Tamam", role: .cancel) {}
        } message: {
            Text(verbatim: problem)
        }
    }

    private func tile(_ style: SavedStyle, isSelected: Bool, isStandard: Bool) -> some View {
        Button { viewModel.apply(style) } label: {
            VStack(spacing: 4) {
                InsStylePicture(look: style)
                    .overlay(alignment: .topTrailing) {
                        if isStandard {
                            Image(systemName: "pin.fill")
                                .font(.system(size: 7.5, weight: .semibold))
                                .foregroundStyle(.white)
                                .frame(width: 15, height: 15)
                                .background(Circle().fill(.black.opacity(0.7)))
                                .padding(3)
                        }
                    }
                Text(verbatim: style.name)
                    .font(.system(size: 11, weight: .medium))
                    .lineLimit(1)
                    .truncationMode(.tail)
            }
        }
        .buttonStyle(InsTileButtonStyle(isSelected: isSelected, verticalPadding: 4))
        .help(Text(verbatim: isStandard ? style.name + " · " + String(localized: "yeni kayıtlar böyle başlar") : style.name))
        .contextMenu {
            Button { keep { try SavedStyles.shared.setStandard(style) } } label: {
                if isStandard {
                    Label("Yeni Kayıtlarda Kullan", systemImage: "checkmark")
                } else {
                    Text("Yeni Kayıtlarda Kullan")
                }
            }
            if !SavedStyle.builtIn.contains(where: { $0.id == style.id }) {
                Divider()
                Button("Yeniden Adlandır…") {
                    renamed = style
                    name = style.name
                    isNaming = true
                }
                Button("Şimdiki Görünümle Güncelle") {
                    keep { try SavedStyles.shared.replace(style.id, with: viewModel.project) }
                }
                Divider()
                Button("Sil…", role: .destructive) {
                    doomed = style
                    isDeleting = true
                }
            }
        }
    }

    private func freeName(in styles: [SavedStyle]) -> String {
        var number = 1
        while styles.contains(where: { $0.name == String(localized: "Stil \(number)") }) { number += 1 }
        return String(localized: "Stil \(number)")
    }

    private func finishNaming() {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        keep {
            if let renamed {
                try SavedStyles.shared.rename(renamed.id, to: name)
            } else {
                try SavedStyles.shared.add(SavedStyle(of: viewModel.project, name: name))
            }
        }
    }

    private func keep(_ change: () throws -> Void) {
        do {
            try change()
        } catch {
            problem = error.localizedDescription
            hasFailed = true
        }
    }
}

/// A look in small, with a made-up window and somebody in front of the camera. The same drawing as on Windows
/// (StylesCard.cs).
private struct InsStylePicture: View {
    let look: SavedStyle
    @State private var photo: NSImage?

    private static let paper = RGBAColor(hex: 0xF1F3F7).color
    private static let bar = RGBAColor(hex: 0xD9DEE7).color
    private static let line = RGBAColor(hex: 0xC3CAD6).color
    private static let room = Gradient(colors: [RGBAColor(hex: 0x6E7BFF).color, RGBAColor(hex: 0xB65CF2).color])

    private var photoPath: String? {
        look.style.background.kind == .image ? look.style.background.imagePath : nil
    }

    var body: some View {
        Canvas { context, size in
            draw(context, size)
        }
        .frame(height: 48)
        .accessibilityHidden(true)
        .task(id: photoPath) {
            guard let photoPath else {
                photo = nil
                return
            }
            let loaded = await InsThumbnailLoader.load(path: photoPath, maxPixelSize: 320)
            if !Task.isCancelled { photo = loaded }
        }
    }

    /// The largest rectangle of this ratio (width / height) in the middle of another.
    private static func fitted(_ ratio: CGFloat, in r: CGRect) -> CGRect {
        let width = min(r.width, r.height * ratio), height = min(r.height, r.width / ratio)
        return CGRect(x: r.midX - width / 2, y: r.midY - height / 2, width: width, height: height)
    }

    /// The smallest one that covers it.
    private static func filling(_ ratio: CGFloat, _ r: CGRect) -> CGRect {
        let width = max(r.width, r.height * ratio), height = max(r.height, r.width / ratio)
        return CGRect(x: r.midX - width / 2, y: r.midY - height / 2, width: width, height: height)
    }

    private func draw(_ context: GraphicsContext, _ size: CGSize) {
        let all = CGRect(origin: .zero, size: size)
        guard all.width >= 8, all.height >= 8 else { return }
        let style = look.style
        context.fill(Path(roundedRect: all, cornerRadius: 7), with: .color(.primary.opacity(0.07)))
        let ratio = style.aspect.ratio.map { CGFloat($0) }
        let video = ratio.map { Self.fitted($0, in: all) } ?? all
        let unit = min(video.width, video.height)
        var picture = context
        picture.clip(to: Path(roundedRect: video, cornerRadius: ratio == nil ? 7 : 4))
        drawBackground(picture, video)

        // The numbers are for a picture twenty times as large: corners and shadows would not be seen.
        let exaggeration: CGFloat = 2.4
        let gap = CGFloat(style.padding) * unit
        let room = video.insetBy(dx: gap, dy: gap)
        let window = style.padding < 0.005 && ratio == nil ? room : Self.fitted(1.6, in: room)
        guard window.width > 1, window.height > 1 else { return }
        let outline = Path(roundedRect: window, cornerRadius: CGFloat(style.cornerRadius) / 1080 * unit * exaggeration)
        var shaded = picture
        if style.shadowOpacity > 0.01 {
            shaded.addFilter(.shadow(color: .black.opacity(min(1, style.shadowOpacity)),
                                     radius: 1.5 + CGFloat(style.shadowRadius) / 20, y: 1))
        }
        shaded.fill(outline, with: .color(Self.paper))
        var inside = picture
        inside.clip(to: outline)
        inside.fill(Path(CGRect(x: window.minX, y: window.minY, width: window.width, height: window.height * 0.17)),
                    with: .color(Self.bar))
        let height = max(1, window.height * 0.07)
        let lengths: [CGFloat] = [0.5, 0.36, 0.43]
        for (i, length) in lengths.enumerated() {
            inside.fill(Path(CGRect(x: window.minX + window.width * 0.1,
                                    y: window.minY + window.height * 0.32 + CGFloat(i) * height * 2.2,
                                    width: window.width * length, height: height)), with: .color(Self.line))
        }
        if look.cameraStyle.visible { drawCamera(picture, video, unit: unit, exaggeration: exaggeration) }
    }

    private func drawBackground(_ context: GraphicsContext, _ video: CGRect) {
        let background = look.style.background
        let area = Path(video)
        switch background.kind {
        case .none:
            context.fill(area, with: .color(.black))
        case .solid:
            context.fill(area, with: .color(background.solid.color))
        case .gradient, .image:
            if let photo, background.kind == .image, photo.size.height > 0 {
                context.draw(Image(nsImage: photo), in: Self.filling(photo.size.width / photo.size.height, video))
            } else if let preset = BackgroundLibrary.gradient(at: background.gradientIndex),
                      let swatch = BackgroundLibrary.swatch(for: preset) {
                context.draw(Image(decorative: swatch, scale: 2), in: Self.filling(1, video))
            }
        }
    }

    private func drawCamera(_ context: GraphicsContext, _ video: CGRect, unit: CGFloat, exaggeration: CGFloat) {
        let camera = look.cameraStyle
        let side = CGFloat(camera.size) * unit * 1.25, gap = CGFloat(camera.margin) * unit
        let isLeft = camera.corner == .topLeft || camera.corner == .bottomLeft
        let isTop = camera.corner == .topLeft || camera.corner == .topRight
        let r = CGRect(x: isLeft ? video.minX + gap : video.maxX - gap - side,
                       y: isTop ? video.minY + gap : video.maxY - gap - side, width: side, height: side)
        let corner: CGFloat
        switch camera.shape {
        case .circle: corner = side / 2
        case .roundedRect: corner = CGFloat(camera.roundness) * side
        case .square: corner = 0
        }
        if camera.borderWidth > 0.1 {
            let width = max(0.8, CGFloat(camera.borderWidth) / 1080 * unit * exaggeration)
            context.fill(Path(roundedRect: r.insetBy(dx: -width, dy: -width), cornerRadius: corner + width),
                         with: .color(camera.borderColor.color))
        }
        var inside = context
        inside.clip(to: Path(roundedRect: r, cornerRadius: corner))
        inside.fill(Path(r), with: .linearGradient(Self.room, startPoint: CGPoint(x: r.midX, y: r.minY),
                                                   endPoint: CGPoint(x: r.midX, y: r.maxY)))
        /// `y`: middle, from the middle of the bubble; all in parts of its side
        func ellipse(y: CGFloat, width: CGFloat, height: CGFloat) -> Path {
            Path(ellipseIn: CGRect(x: r.midX - side * width, y: r.midY + side * (y - height),
                                   width: side * width * 2, height: side * height * 2))
        }
        inside.fill(ellipse(y: -0.08, width: 0.17, height: 0.19), with: .color(.white.opacity(0.7)))
        inside.fill(ellipse(y: 0.5, width: 0.34, height: 0.32), with: .color(.white.opacity(0.7)))
    }
}
