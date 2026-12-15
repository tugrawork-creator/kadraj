import SwiftUI

/// Kamera: how screen and camera share the picture, in the part that is selected in the timeline or without one
/// everywhere else. What the camera itself looks like is the same in the whole video.
struct InsCameraTab: View {
    let viewModel: EditorViewModel

    var body: some View {
        let project = viewModel.project
        VStack(alignment: .leading, spacing: 18) {
            if !project.hasCameraVideo {
                InsNote(systemImage: "video.slash",
                        text: "Bu kayıtta ayrı bir kamera görüntüsü yok. Yüzün oyun görüntüsünün içindeyse Kadraj onu bulur ve kamera gibi kullanır.")
            }
            InsUprightSection(viewModel: viewModel)
            if project.hasCameraVideo {
                let kinds = Set([project.cameraStyle.kind] + project.layouts.map(\.kind))
                InsArrangementSection(viewModel: viewModel)
                InsLayoutsSection(viewModel: viewModel)
                if kinds.contains(.bubble) {
                    InsBubbleSection(viewModel: viewModel)
                }
                if kinds != [.screen] {
                    InsCameraPictureSection(viewModel: viewModel, hasFrame: kinds.contains(.bubble) || kinds.contains(.split))
                }
            }
        }
    }
}

// MARK: - An upright clip

/// The face above, the game below. In a film that shows both together, also where the face is.
private struct InsUprightSection: View {
    let viewModel: EditorViewModel

    var body: some View {
        let project = viewModel.project
        let isStacked = Arrangement.isStacked(project), isGame = !project.screen.hasPointer
        InsSection("Dikey Klip", systemImage: isGame ? "gamecontroller" : "rectangle.split.1x2") {
            VStack(alignment: .leading, spacing: 8) {
                if !isStacked {
                    Button { viewModel.stackFace() } label: {
                        Label(String(localized: viewModel.stackTitle), systemImage: "rectangle.split.1x2")
                    }
                }
                if project.isFaceInFilm {
                    let width = (project.faceArea.width * CGFloat(project.screen.pixelWidth)).rounded()
                    let height = (project.faceArea.height * CGFloat(project.screen.pixelHeight)).rounded()
                    InsInfoRow("Yüzün yeri", "\(Int(width)) × \(Int(height))")
                    HStack(spacing: 6) {
                        Button { viewModel.chooseFace() } label: {
                            Label("Yerini Değiştir", systemImage: "crop")
                        }
                        Button { viewModel.removeFace() } label: {
                            Label("Kaldır", systemImage: "xmark")
                        }
                        .fixedSize()
                    }
                }
                if isStacked {
                    Button { viewModel.beginCropping() } label: {
                        Label(isGame ? "Oyunun Görünen Yerini Seç" : "Ekranın Görünen Yerini Seç", systemImage: "crop")
                    }
                }
            }
            .buttonStyle(InsActionButtonStyle())
            .disabled(viewModel.isCropping)
            InsFootnote(isGame
                ? "Shorts, Reels ve TikTok için 9:16 video: yüzün üstte, oyun altında, yanlarda boşluk yok."
                : "Shorts, Reels ve TikTok için 9:16 video: yüzün üstte, ekran altında, yanlarda boşluk yok.")
        }
    }
}

// MARK: - One layout

/// That of the selected part, or that of all the rest.
private struct InsArrangementSection: View {
    let viewModel: EditorViewModel

    var body: some View {
        let layout = viewModel.editedLayout
        InsSection(viewModel.selectedLayout == nil ? "Ekran ve Kamera" : "Seçili Görünüm",
                   systemImage: "rectangle.inset.bottomright.filled") {
            InsLayoutGrid(viewModel: viewModel)
            switch layout.kind {
            case .bubble:
                VStack(alignment: .leading, spacing: 6) {
                    InsCaption("Konum")
                    InsPlacePad(viewModel: viewModel)
                    InsFootnote("Kamerayı önizlemede sürükleyerek istediğin yere de koyabilirsin.")
                }
                InsSliderRow("Boyut",
                             value: binding("Kamera boyutu", get: { $0.size }, set: { $0.size = $1 }),
                             range: 0.1...0.6, step: 0.01, format: InsFormat.percent)
            case .split:
                VStack(alignment: .leading, spacing: 6) {
                    InsCaption("Kameranın yeri")
                    InsSegmentedPicker("Kameranın yeri",
                                       selection: binding("Kamera konumu", coalesce: false,
                                                          get: { $0.side }, set: { $0.side = $1 }),
                                       options: CameraSide.allCases.map { (value: $0, label: $0.title) })
                }
                share(of: layout)
            case .camera, .screen:
                EmptyView()
            }
            if let part = viewModel.selectedLayout {
                Divider()
                times(of: part)
                InsFootnote("Bunlar yalnızca seçili bölüm için. Videonun geri kalanını değiştirmek için Esc tuşuna bas.")
                Button(role: .destructive) { viewModel.deleteLayout(id: part.id) } label: {
                    Label("Görünümü Sil", systemImage: "trash")
                }
                .buttonStyle(InsActionButtonStyle())
            }
        }
    }

    /// The camera gets what the screen has no use for in any case. If that is almost everything, there is no choice.
    @ViewBuilder
    private func share(of layout: any CameraPlacement) -> some View {
        let project = viewModel.project, shares = Arrangement.shares
        let least = Arrangement.leastShare(project, layout.side,
                                           canvas: CompositionBuilder.renderSize(for: project, longSide: 1000))
        if least < shares.upperBound - 0.01 {
            InsSliderRow("Kameranın payı",
                         value: binding("Kameranın payı", get: { max($0.share, least) }, set: { $0.share = $1 }),
                         range: max(shares.lowerBound, least)...shares.upperBound, step: 0.01, format: InsFormat.percent)
        }
    }

    private func times(of part: LayoutSegment) -> some View {
        let map = viewModel.timeMap
        let start = map.nearestOutputTime(atSource: part.start)
        let end = max(start, map.nearestOutputTime(atSource: part.end))
        return VStack(spacing: 6) {
            InsInfoRow("Başlangıç", InsFormat.preciseSeconds(start))
            InsInfoRow("Bitiş", InsFormat.preciseSeconds(end))
            InsInfoRow("Süre", InsFormat.preciseSeconds(end - start))
        }
    }

    private func binding<Value: Equatable>(_ actionName: LocalizedStringResource, coalesce: Bool = true,
                                           get read: @escaping (any CameraPlacement) -> Value,
                                           set write: @escaping (inout any CameraPlacement, Value) -> Void) -> Binding<Value> {
        let viewModel = self.viewModel
        return Binding(
            get: { read(viewModel.editedLayout) },
            set: { newValue in
                guard read(viewModel.editedLayout) != newValue else { return }
                viewModel.changeLayout(actionName, coalesce: coalesce) { write(&$0, newValue) }
            }
        )
    }
}

/// The four ways to show screen and camera, drawn with the look of this video.
private struct InsLayoutGrid: View {
    let viewModel: EditorViewModel
    @State private var photo: NSImage?
    private let columns = Array(repeating: GridItem(.flexible(), spacing: 6), count: 2)

    private var photoPath: String? {
        let background = viewModel.project.style.background
        return background.kind == .image ? background.imagePath : nil
    }

    var body: some View {
        let project = viewModel.project, layout = viewModel.editedLayout
        let isWide = Arrangement.isWide(project)
        LazyVGrid(columns: columns, spacing: 6) {
            ForEach(LayoutKind.allCases) { kind in
                let like = layout.like(kind, isWide: isWide)
                Button {
                    viewModel.changeLayout("Görünümü Değiştir", coalesce: false) { $0.become(kind, isWide: isWide) }
                } label: {
                    VStack(spacing: 4) {
                        InsLayoutPicture(project: project, placement: like, photo: photo)
                        Text(like.title)
                            .font(.system(size: 11, weight: .medium))
                            .lineLimit(1)
                            .minimumScaleFactor(0.8)
                    }
                }
                .buttonStyle(InsTileButtonStyle(isSelected: layout.kind == kind, verticalPadding: 4))
                .help(like.title)
            }
        }
        .task(id: photoPath) {
            guard let photoPath else {
                photo = nil
                return
            }
            let loaded = await InsThumbnailLoader.load(path: photoPath, maxPixelSize: 320)
            if !Task.isCancelled { photo = loaded }
        }
    }
}

/// The picture in small, with nine places for the bubble. One that lies elsewhere has a dot of its own.
private struct InsPlacePad: View {
    let viewModel: EditorViewModel

    private static let names: [LocalizedStringResource] = [
        "Sol Üst", "Üst", "Sağ Üst",
        "Sol", "Orta", "Sağ",
        "Sol Alt", "Alt", "Sağ Alt",
    ]

    /// 0, 0.5 or 1 from the left and from the top
    private static func place(_ index: Int) -> CGPoint {
        CGPoint(x: CGFloat(index % 3) / 2, y: CGFloat(index / 3) / 2)
    }

    var body: some View {
        let now = viewModel.editedLayout.bubblePlace
        let chosen = (0..<9).first { abs(Self.place($0).x - now.x) < 0.001 && abs(Self.place($0).y - now.y) < 0.001 }
        VStack(spacing: 0) {
            ForEach(0..<3, id: \.self) { row in
                HStack(spacing: 0) {
                    ForEach(0..<3, id: \.self) { column in
                        button(row * 3 + column, isChosen: row * 3 + column == chosen)
                    }
                }
            }
        }
        .overlay {
            if chosen == nil {
                GeometryReader { geo in
                    // Where the middles of the first and the last button are, there lie 0 and 1.
                    dot(isChosen: true)
                        .position(x: geo.size.width * (1 + 4 * now.x) / 6, y: geo.size.height * (1 + 4 * now.y) / 6)
                }
                .allowsHitTesting(false)
            }
        }
        .padding(3)
        .frame(height: 90)
        .background(RoundedRectangle(cornerRadius: 9, style: .continuous).fill(Color.primary.opacity(0.06)))
    }

    private func button(_ index: Int, isChosen: Bool) -> some View {
        Button {
            viewModel.changeLayout("Kamera konumu", coalesce: false) { $0.bubblePlace = Self.place(index) }
        } label: {
            dot(isChosen: isChosen)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .help(Text(Self.names[index]))
        .accessibilityLabel(Text(Self.names[index]))
        .accessibilityAddTraits(isChosen ? [.isSelected] : [])
    }

    private func dot(isChosen: Bool) -> some View {
        let size: CGFloat = isChosen ? 16 : 6
        return Circle()
            .fill(isChosen ? Color.accentColor : Color.secondary.opacity(0.6))
            .overlay(Circle().strokeBorder(Color.primary, lineWidth: isChosen ? 1.75 : 0))
            .frame(width: size, height: size)
    }
}

// MARK: - All layouts

private struct InsLayoutsSection: View {
    let viewModel: EditorViewModel

    var body: some View {
        let count = viewModel.project.layouts.count
        InsSection("Görünümler", systemImage: "rectangle.split.2x1") {
            if count > 0 {
                InsInfoRow("Toplam", String(localized: "\(count) görünüm"))
            }
            Button {
                viewModel.addLayout(atOutput: viewModel.currentTime)
            } label: {
                Label("Görünüm Ekle", systemImage: "plus")
            }
            .buttonStyle(InsActionButtonStyle())
            .disabled(viewModel.outputDuration <= 0 || viewModel.isCropping)
            if count > 0 {
                InsSliderRow("Geçiş süresi",
                             value: insBinding(viewModel, \.cameraStyle.transition, "Görünüm geçiş süresi"),
                             range: 0...2, step: 0.05, format: InsFormat.preciseSeconds)
            }
            InsFootnote("Videonun istediğin bölümünde kamerayı yana al, tüm görüntüye yay ya da gizle. Bir görünümden ötekine yumuşakça geçilir.")
        }
    }
}

// MARK: - The camera itself

private struct InsBubbleSection: View {
    let viewModel: EditorViewModel

    var body: some View {
        InsSection("Kamera Balonu", systemImage: "web.camera") {
            VStack(alignment: .leading, spacing: 6) {
                InsCaption("Şekil")
                InsSegmentedPicker("Kamera şekli",
                                   selection: insBinding(viewModel, \.cameraStyle.shape, "Kamera şekli"),
                                   options: CameraShape.allCases.map { (value: $0, label: $0.title) })
            }
            if viewModel.project.cameraStyle.shape == .roundedRect {
                InsSliderRow("Köşe yuvarlaklığı",
                             value: insBinding(viewModel, \.cameraStyle.roundness, "Kamera köşe yuvarlaklığı"),
                             range: 0...0.5, step: 0.01, format: InsFormat.percent)
            }
            InsSliderRow("Kenar mesafesi",
                         value: insBinding(viewModel, \.cameraStyle.margin, "Kamera kenar mesafesi"),
                         range: 0...0.15, step: 0.005, format: InsFormat.percent)
            InsToggleRow("Gölge", isOn: insBinding(viewModel, \.cameraStyle.shadow, "Kamera gölgesi"))
        }
    }
}

private struct InsCameraPictureSection: View {
    let viewModel: EditorViewModel
    /// There is a layout in which the camera has an edge.
    let hasFrame: Bool

    var body: some View {
        InsSection("Kamera Görüntüsü", systemImage: "person.crop.rectangle") {
            // What is a part of the recording is seen the way it was recorded.
            if viewModel.project.hasCameraFilm {
                InsToggleRow("Aynala", subtitle: "Görüntüyü yatay olarak çevirir",
                             isOn: insBinding(viewModel, \.cameraStyle.mirror, "Kamerayı aynala"))
            }
            if hasFrame {
                InsSliderRow("Çerçeve kalınlığı",
                             value: insBinding(viewModel, \.cameraStyle.borderWidth, "Kamera çerçeve kalınlığı"),
                             range: 0...20, step: 0.5, format: InsFormat.pixels)
                if viewModel.project.cameraStyle.borderWidth > 0 {
                    InsColorRow("Çerçeve rengi",
                                color: insColorBinding(viewModel, \.cameraStyle.borderColor, "Kamera çerçeve rengi"),
                                supportsOpacity: true)
                }
            }
        }
    }
}
