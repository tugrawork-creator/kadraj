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

    private func draw(_ context: GraphicsContext, _ size: CGSize) {
        let all = CGRect(origin: .zero, size: size)
        guard all.width >= 8, all.height >= 8 else { return }
        let style = look.style, camera = look.cameraStyle
        context.fill(Path(roundedRect: all, cornerRadius: 7), with: .color(.primary.opacity(0.07)))
        let ratio = style.aspect.ratio.map { CGFloat($0) }
        let video = ratio.map { InsMiniature.fitted($0, in: all) } ?? all
        let unit = min(video.width, video.height)
        var picture = context
        picture.clip(to: Path(roundedRect: video, cornerRadius: ratio == nil ? 7 : 4))
        InsMiniature.drawBackground(picture, style.background, photo: photo, in: video)

        if camera.kind == .split || camera.kind == .camera {
            InsMiniature.draw(picture, sample, camera, in: video)
            return
        }
        let gap = CGFloat(style.padding) * unit
        let room = video.insetBy(dx: gap, dy: gap)
        let window = style.padding < 0.005 && ratio == nil ? room : InsMiniature.fitted(1.6, in: room)
        InsMiniature.drawScreen(picture, window, corner: CGFloat(style.cornerRadius) / 1080 * unit * InsMiniature.exaggeration,
                                style: style)
        if camera.kind == .bubble { drawBubble(picture, video, unit: unit) }
    }

    /// Screen and camera are beside each other: where they lie depends on their shapes.
    private var sample: Project {
        var project = Project(name: "", duration: 1,
                              screen: ScreenSource(pixelWidth: 1600, pixelHeight: 1000, scale: 2, kind: "display", title: "",
                                                   hasSystemAudio: false),
                              camera: CameraSource(hasVideo: true, hasAudio: false, pixelWidth: 1280, pixelHeight: 720))
        project.style = look.style
        project.cameraStyle = look.cameraStyle
        return project
    }

    /// A little larger than it is, like everything here.
    private func drawBubble(_ context: GraphicsContext, _ video: CGRect, unit: CGFloat) {
        let camera = look.cameraStyle
        let side = CGFloat(camera.size) * unit * 1.25, gap = CGFloat(camera.margin) * unit
        let place = camera.bubblePlace
        let r = CGRect(x: video.minX + gap + place.x * max(0, video.width - 2 * gap - side),
                       y: video.minY + gap + place.y * max(0, video.height - 2 * gap - side), width: side, height: side)
        let corner: CGFloat
        switch camera.shape {
        case .circle: corner = side / 2
        case .roundedRect: corner = CGFloat(camera.roundness) * side
        case .square: corner = 0
        }
        InsMiniature.drawBorder(context, camera, r, corner: corner, unit: unit)
        InsMiniature.drawCamera(context, r, corner: corner)
    }
}
