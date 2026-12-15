import SwiftUI
import AppKit
import ImageIO
import UniformTypeIdentifiers

/// Right-hand settings panel. Sections/tabs: Arka Plan (styles + background + padding/radius/shadow + aspect + crop),
/// Kamera (selected layout or that of the rest + camera), İmleç (cursor + pressed shortcuts), Zoom (selected zoom or
/// zoom defaults), Maske (selected mask), Klip (selected clip speed + idle parts), Ses (audio volumes), Yazı (what is
/// said: cutting by the text, subtitles, texts for YouTube). All edits go through viewModel.update(...).
///
/// Every control reads `viewModel.project` and writes through `viewModel.update("<Türkçe eylem adı>")`;
/// a slider keeps the same action name for the whole drag so the editor can coalesce it into one undo step.
/// Selecting a zoom / layout / mask / clip in the timeline switches to the matching tab.
/// The styles, the camera tab, the mask tab and the text tab have files of their own: InspectorStyles.swift,
/// InspectorCamera.swift, InspectorMasks.swift, InspectorText.swift.
struct InspectorView: View {
    @Bindable var viewModel: EditorViewModel
    @Namespace private var tabNamespace
    /// Here and not in the tab itself: a text can arrive while another tab is open.
    @State private var textState = InsTextState()

    init(viewModel: EditorViewModel) {
        _viewModel = Bindable(wrappedValue: viewModel)
    }

    var body: some View {
        VStack(spacing: 0) {
            InsTabBar(selection: $viewModel.inspectorTab, tabs: InsTab.all(for: viewModel.project), namespace: tabNamespace)
            Divider()
            page
                .environment(viewModel)
                .environment(textState)
        }
        .frame(minWidth: 260, idealWidth: 320, maxWidth: 340, maxHeight: .infinity)
        .onChange(of: InsSpeechNews(text: viewModel.speech.spoken, isRunning: viewModel.speech.isRunning)) { old, new in
            if new.text != old.text {
                textState.showText()
                viewModel.textSection = .text
            } else if old.isRunning, !new.isRunning, viewModel.speech.problem != nil {
                textState.showProblem()
            }
        }
        .onChange(of: viewModel.selection) { _, newSelection in
            switch newSelection {
            case .zoom?:
                viewModel.inspectorTab = .zoom
            case .layout?:
                viewModel.inspectorTab = .camera
            case .mask?:
                viewModel.inspectorTab = .mask
            case .clip?:
                viewModel.inspectorTab = .clip
            case nil:
                break
            }
        }
        #if KADRAJ_TOOLS
        .task {
            // Development aid: start in another tab (`--inspector=camera`), with something selected to show there,
            // with a layout (`--inspector=layout`) or while cropping (`--inspector=crop`). In a film that shows a camera,
            // with the frame that has gone there (`face`), or with what becomes of it (`stacked`). The text has a page for
            // each of its sections (`--inspector=text`, `subtitles`, `youtube`) and for the beginning (`transcribe`).
            guard let name = CommandLine.arguments.first(where: { $0.hasPrefix("--inspector=") })?.dropFirst(12)
            else { return }
            while viewModel.isLoading, !Task.isCancelled { try? await Task.sleep(for: .milliseconds(50)) }
            if name == "transcribe" {
                textState.beginAgain(viewModel.speech)
                viewModel.inspectorTab = .text
            }
            if let section = TextSection(rawValue: String(name)) {
                viewModel.textSection = section
                viewModel.inspectorTab = .text
                if section == .subtitles { viewModel.update("Altyazıyı göster") { $0.showSubtitles(true) } }
            }
            if name == "crop" {
                viewModel.beginCropping()
                viewModel.cropFrame = CGRect(x: 0.12, y: 0.1, width: 0.7, height: 0.75)
            }
            if name == "face" || name == "stacked" {
                viewModel.inspectorTab = .camera
                viewModel.stackFace()
                while viewModel.isLookingForFace, !Task.isCancelled { try? await Task.sleep(for: .milliseconds(50)) }
                if name == "stacked" { viewModel.applyCrop() }
            }
            if name == "layout" {
                if viewModel.project.layouts.isEmpty { viewModel.addLayout(atOutput: viewModel.outputDuration / 3) }
                if let part = viewModel.project.layouts.first { viewModel.selectLayout(id: part.id) }
            }
            guard let wanted = InsTab(rawValue: String(name)) else { return }
            viewModel.inspectorTab = wanted
            if wanted == .mask {
                if viewModel.project.masks.isEmpty { viewModel.addMask(atOutput: viewModel.outputDuration / 3) }
                if let mask = viewModel.project.masks.first { viewModel.selectMask(id: mask.id) }
            }
            if wanted == .zoom, let zoom = viewModel.project.zooms.first { viewModel.selection = .zoom(zoom.id) }
            if wanted == .clip, let clip = viewModel.project.clips.first { viewModel.selection = .clip(clip.id) }
        }
        #endif
    }

    @ViewBuilder
    private var page: some View {
        if viewModel.inspectorTab == .text {
            InsTextPage(viewModel: viewModel)       // its text scrolls by itself
        } else {
            InsScrollingPage { tabContent }
                .id(viewModel.inspectorTab)
        }
    }

    @ViewBuilder
    private var tabContent: some View {
        switch viewModel.inspectorTab {
        case .background:
            InsBackgroundTab(viewModel: viewModel)
        case .camera:
            InsCameraTab(viewModel: viewModel)
        case .cursor:
            InsCursorTab(viewModel: viewModel)
        case .zoom:
            InsZoomTab(viewModel: viewModel)
        case .mask:
            InsMaskTab(viewModel: viewModel)
        case .clip:
            InsClipTab(viewModel: viewModel)
        case .audio:
            InsAudioTab(viewModel: viewModel)
        case .text:
            EmptyView()
        }
    }
}

// MARK: - Tabs

enum InsTab: String, CaseIterable, Identifiable {
    case background, camera, cursor, zoom, mask, clip, audio, text

    var id: String { rawValue }

    var title: String {
        switch self {
        case .background: return String(localized: "Arka Plan")
        case .camera: return String(localized: "Kamera")
        case .cursor: return String(localized: "İmleç")
        case .zoom: return String(localized: "Zoom")
        case .mask: return String(localized: "Maske")
        case .clip: return String(localized: "Klip")
        case .audio: return String(localized: "Ses")
        case .text: return String(localized: "Yazı")
        }
    }

    var symbol: String {
        switch self {
        case .background: return "photo.on.rectangle.angled"
        case .camera: return "web.camera"
        case .cursor: return "cursorarrow.rays"
        case .zoom: return "plus.magnifyingglass"
        case .mask: return "eye.slash"
        case .clip: return "film"
        case .audio: return "speaker.wave.2"
        case .text: return "captions.bubble"
        }
    }
}

extension InsTab {
    /// What a camera has seen has no second picture, and neither that nor a film or a game has a pointer: the pages would
    /// have nothing to set.
    static func all(for project: Project) -> [InsTab] {
        allCases.filter { tab in
            if tab == .camera { return !project.screen.isCamera }
            if tab == .cursor { return project.screen.hasPointer }
            return true
        }
    }
}

private struct InsTabBar: View {
    @Binding var selection: InsTab
    let tabs: [InsTab]
    let namespace: Namespace.ID

    var body: some View {
        // As tight as that because the eight titles need nearly all of the width in English.
        HStack(spacing: 1) {
            ForEach(tabs) { tab in
                InsTabButton(tab: tab, isSelected: tab == selection, namespace: namespace) {
                    withAnimation(.snappy(duration: 0.22)) { selection = tab }
                }
            }
        }
        .padding(.horizontal, 6)
        .padding(.vertical, 7)
    }
}

private struct InsTabButton: View {
    let tab: InsTab
    let isSelected: Bool
    let namespace: Namespace.ID
    let action: () -> Void
    @State private var isHovering = false

    var body: some View {
        Button(action: action) {
            VStack(spacing: 3) {
                Image(systemName: tab.symbol)
                    .font(.system(size: 14, weight: isSelected ? .semibold : .regular))
                    .frame(height: 18)
                Text(tab.title)
                    .font(.system(size: 10, weight: isSelected ? .semibold : .medium))
                    .fixedSize()        // a longer title takes its room from the other tabs
            }
            .padding(.horizontal, 2)
            .foregroundStyle(isSelected ? Color.accentColor : (isHovering ? Color.primary : Color.secondary))
            .frame(maxWidth: .infinity)
            .padding(.vertical, 6)
            .background {
                if isSelected {
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .fill(Color.accentColor.opacity(0.15))
                        .matchedGeometryEffect(id: "inspector-tab-highlight", in: namespace)
                } else if isHovering {
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .fill(Color.primary.opacity(0.06))
                }
            }
            .contentShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
        }
        .buttonStyle(.plain)
        .onHover { isHovering = $0 }
        .help(tab.title)
        .accessibilityLabel(Text(tab.title))
        .accessibilityAddTraits(isSelected ? [.isSelected] : [])
    }
}

// MARK: - Arka Plan

private struct InsBackgroundTab: View {
    let viewModel: EditorViewModel

    var body: some View {
        let background = viewModel.project.style.background
        VStack(alignment: .leading, spacing: 18) {
            InsStylesSection(viewModel: viewModel)

            InsSection("Arka Plan", systemImage: "photo.on.rectangle.angled") {
                InsSegmentedPicker("Arka plan türü",
                                   selection: insBinding(viewModel, \.style.background.kind, "Arka plan türü"),
                                   options: BackgroundKind.allCases.map { (value: $0, label: $0.title) })

                switch background.kind {
                case .gradient:
                    InsGradientGrid(viewModel: viewModel)
                case .solid:
                    InsSolidColorEditor(viewModel: viewModel)
                case .image:
                    InsImageBackgroundEditor(viewModel: viewModel)
                case .video:
                    InsVideoBackgroundEditor(viewModel: viewModel)
                case .none:
                    InsNote(systemImage: "info.circle",
                            text: "Arka plan kapalı. Ekranın çevresindeki boşluklar siyah olarak işlenir.")
                }

                if background.kind != .none {
                    InsSliderRow("Gren",
                                 value: Binding(
                                    get: { viewModel.project.style.background.grain ?? 0 },
                                    set: { newValue in
                                        guard (viewModel.project.style.background.grain ?? 0) != newValue else { return }
                                        viewModel.update("Arka plan greni") {
                                            $0.style.background.grain = newValue > 0.004 ? newValue : nil
                                        }
                                    }),
                                 range: 0...1, step: 0.01, format: InsFormat.percent)
                }
            }

            InsSection("Yerleşim", systemImage: "rectangle.inset.filled") {
                VStack(alignment: .leading, spacing: 6) {
                    InsCaption("En boy oranı")
                    InsAspectGrid(viewModel: viewModel)
                }
                InsSliderRow("Kenar boşluğu",
                             value: insBinding(viewModel, \.style.padding, "Kenar boşluğu"),
                             range: 0...0.3, step: 0.005, format: InsFormat.percent)
                InsSliderRow("Köşe yuvarlaklığı",
                             value: insBinding(viewModel, \.style.cornerRadius, "Köşe yuvarlaklığı"),
                             range: 0...60, step: 1, format: InsFormat.pixels)
                Divider()
                InsCropControls(viewModel: viewModel)
            }

            InsSection("Gölge", systemImage: "square.filled.on.square") {
                InsSliderRow("Gölge opaklığı",
                             value: insBinding(viewModel, \.style.shadowOpacity, "Gölge opaklığı"),
                             range: 0...1, step: 0.01, format: InsFormat.percent)
                InsSliderRow("Gölge yumuşaklığı",
                             value: insBinding(viewModel, \.style.shadowRadius, "Gölge yumuşaklığı"),
                             range: 0...100, step: 1, format: InsFormat.integer)
            }
        }
    }
}

/// The recording itself as its own background.
private struct InsVideoBackgroundEditor: View {
    let viewModel: EditorViewModel

    var body: some View {
        let usual = BackgroundStyle.usualVideoBlur
        let blur = Binding<Double>(
            get: { viewModel.project.style.background.videoBlur ?? usual },
            set: { newValue in
                guard (viewModel.project.style.background.videoBlur ?? usual) != newValue else { return }
                viewModel.update("Arka plan bulanıklığı") {
                    $0.style.background.videoBlur = newValue == usual ? nil : newValue
                }
            })
        InsNote(systemImage: "info.circle",
                text: "Boşlukları görüntünün kendisi doldurur: büyütülmüş, bulanık ve biraz koyu.")
        InsSliderRow("Bulanıklık", value: blur, range: 10...60, step: 1, format: InsFormat.integer)
    }
}

/// How much of the recording is shown; the frame itself is drawn in the preview.
private struct InsCropControls: View {
    let viewModel: EditorViewModel

    var body: some View {
        let project = viewModel.project
        let isCropped = project.crop != nil
        let size = project.shownPixelSize
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                InsCaption("Görünen bölüm")
                Spacer(minLength: 8)
                Text(isCropped ? "\(Int(size.width)) × \(Int(size.height))" as String : String(localized: "Tamamı"))
                    .font(.system(size: 12))
                    .monospacedDigit()
                    .foregroundStyle(.secondary)
            }
            HStack(spacing: 6) {
                Button { viewModel.beginCropping() } label: {
                    Label(isCropped ? "Kırpmayı Düzenle" : "Görüntüyü Kırp", systemImage: "crop")
                }
                .disabled(viewModel.isCropping)
                if isCropped && !viewModel.isCropping {
                    Button { viewModel.removeCrop() } label: {
                        Label("Kaldır", systemImage: "xmark")
                    }
                    .fixedSize()
                }
            }
            .buttonStyle(InsActionButtonStyle())
            if !viewModel.isCropping && viewModel.canCropToCanvas {
                Button { viewModel.cropToCanvas() } label: {
                    Label("Tuvale Göre Kırp", systemImage: "arrow.up.left.and.arrow.down.right")
                }
                .buttonStyle(InsActionButtonStyle())
                .help("Görünen bölümü tuvalin biçimine, ortasından kırpar; yanında boşluk kalmaz")
            }
        }
    }
}

private struct InsGradientGrid: View {
    let viewModel: EditorViewModel
    @State private var category: GradientPreset.Category
    private let columns = Array(repeating: GridItem(.flexible(), spacing: 8), count: 6)

    init(viewModel: EditorViewModel) {
        self.viewModel = viewModel
        let selected = BackgroundLibrary.gradient(at: viewModel.project.style.background.gradientIndex)
        _category = State(initialValue: selected?.category ?? .mesh)
    }

    var body: some View {
        let selectedIndex = viewModel.project.style.background.gradientIndex
        let selected = BackgroundLibrary.gradient(at: selectedIndex)
        let presets = BackgroundLibrary.gradients(in: category)
        VStack(alignment: .leading, spacing: 10) {
            InsSegmentedPicker("Gradyan koleksiyonu", selection: $category,
                               options: GradientPreset.Category.allCases.map { (value: $0, label: $0.title) })
            LazyVGrid(columns: columns, spacing: 8) {
                ForEach(presets) { preset in
                    InsGradientSwatch(preset: preset, isSelected: preset.id == selected?.id) {
                        guard preset.id != selected?.id || viewModel.project.style.background.kind != .gradient else { return }
                        viewModel.update("Arka plan gradyanı") { project in
                            project.style.background.gradientIndex = preset.id
                            project.style.background.kind = .gradient
                        }
                    }
                }
            }
            if let selected {
                HStack(spacing: 6) {
                    Text(selected.name)
                        .foregroundStyle(.primary)
                    Text("· \(selected.category.title)")
                        .foregroundStyle(.tertiary)
                }
                .font(.system(size: 11, weight: .medium))
            }
        }
        .onChange(of: selectedIndex) { _, index in
            // Undo / redo can bring back a preset from another collection: follow it.
            if let preset = BackgroundLibrary.gradient(at: index) { category = preset.category }
        }
    }
}

private struct InsGradientSwatch: View {
    let preset: GradientPreset
    let isSelected: Bool
    let action: () -> Void
    @State private var isHovering = false

    var body: some View {
        Button(action: action) {
            InsGradientSwatchFill(preset: preset)
                .clipShape(RoundedRectangle(cornerRadius: 9, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .strokeBorder(Color.white.opacity(0.16), lineWidth: 0.5)
                )
                .aspectRatio(1, contentMode: .fit)
                .padding(3)
                .overlay(
                    RoundedRectangle(cornerRadius: 11, style: .continuous)
                        .strokeBorder(isSelected ? Color.accentColor : (isHovering ? Color.primary.opacity(0.3) : Color.clear),
                                      lineWidth: 2)
                )
                .overlay {
                    if isSelected {
                        Image(systemName: "checkmark")
                            .font(.system(size: 10, weight: .bold))
                            .foregroundStyle(.white)
                            .shadow(color: .black.opacity(0.55), radius: 1.5)
                    }
                }
                .scaleEffect(isHovering && !isSelected ? 1.06 : 1)
                .animation(.snappy(duration: 0.16), value: isHovering)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovering = $0 }
        .help(preset.name)
        .accessibilityLabel(Text(preset.name))
        .accessibilityAddTraits(isSelected ? [.isSelected] : [])
    }
}

/// The swatch is drawn by the same renderer as the video background, so what you pick is what you get.
private struct InsGradientSwatchFill: View {
    let preset: GradientPreset

    var body: some View {
        if let image = BackgroundLibrary.swatch(for: preset) {
            Image(decorative: image, scale: 2)
                .resizable()
                .interpolation(.high)
        } else {
            Rectangle().fill(insLinearGradient(for: preset))
        }
    }
}

private struct InsSolidColorEditor: View {
    let viewModel: EditorViewModel

    private static let palette: [RGBAColor] = [
        RGBAColor(hex: 0x1E1E2E), RGBAColor(hex: 0x0B1220), RGBAColor(hex: 0x121212), RGBAColor(hex: 0xF4F4F6),
        RGBAColor(hex: 0x2F6BFF), RGBAColor(hex: 0x7A4DFF), RGBAColor(hex: 0x10A37F), RGBAColor(hex: 0xF29A1F),
    ]

    var body: some View {
        let current = viewModel.project.style.background.solid
        VStack(alignment: .leading, spacing: 10) {
            InsColorRow("Renk", color: insColorBinding(viewModel, \.style.background.solid, "Arka plan rengi"))
            HStack(spacing: 6) {
                ForEach(Array(Self.palette.enumerated()), id: \.offset) { _, swatch in
                    let isSelected = insColorsClose(swatch, current)
                    Button {
                        guard !isSelected else { return }
                        viewModel.update("Arka plan rengi") { $0.style.background.solid = swatch }
                    } label: {
                        Circle()
                            .fill(swatch.color)
                            .overlay(Circle().strokeBorder(Color.primary.opacity(0.2), lineWidth: 0.5))
                            .frame(width: 20, height: 20)
                            .padding(2)
                            .overlay(Circle().strokeBorder(isSelected ? Color.accentColor : Color.clear, lineWidth: 2))
                            .contentShape(Circle())
                    }
                    .buttonStyle(.plain)
                    .help("Hazır renk")
                }
            }
        }
    }
}

private struct InsImageBackgroundEditor: View {
    let viewModel: EditorViewModel

    var body: some View {
        let background = viewModel.project.style.background
        let path = background.imagePath
        let exists = path.map { FileManager.default.fileExists(atPath: $0) } ?? false
        VStack(alignment: .leading, spacing: 10) {
            InsImageThumbnail(path: exists ? path : nil)

            HStack(spacing: 8) {
                Button {
                    chooseImage()
                } label: {
                    Label("Görsel Seç…", systemImage: "photo")
                }
                if path != nil {
                    Button {
                        viewModel.update("Arka plan görseli") { $0.style.background.imagePath = nil }
                    } label: {
                        Label("Kaldır", systemImage: "xmark")
                    }
                }
                Spacer(minLength: 0)
            }
            .controlSize(.small)

            if let path {
                Text(URL(fileURLWithPath: path).lastPathComponent)
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .help(path)
                if !exists {
                    InsNote(systemImage: "exclamationmark.triangle.fill",
                            text: "Görsel dosyası bulunamadı. Yerine varsayılan gradyan kullanılır.",
                            tint: .orange)
                }
            } else {
                InsNote(systemImage: "info.circle",
                        text: "PNG, JPEG veya HEIC bir görsel seçin. Görsel seçilene kadar varsayılan gradyan kullanılır.")
            }

            InsSliderRow("Bulanıklık",
                         value: insBinding(viewModel, \.style.background.imageBlur, "Arka plan bulanıklığı"),
                         range: 0...60, step: 1, format: InsFormat.integer)
                .disabled(!exists)
        }
    }

    private func chooseImage() {
        let panel = NSOpenPanel()
        panel.title = String(localized: "Arka Plan Görseli Seç")
        panel.prompt = String(localized: "Seç")
        panel.message = String(localized: "Arka plan olarak kullanılacak görseli seçin (PNG, JPEG veya HEIC).")
        panel.allowedContentTypes = [.png, .jpeg, .heic]
        panel.allowsMultipleSelection = false
        panel.canChooseDirectories = false
        panel.canChooseFiles = true
        if let current = viewModel.project.style.background.imagePath {
            panel.directoryURL = URL(fileURLWithPath: current).deletingLastPathComponent()
        } else {
            panel.directoryURL = FileManager.default.urls(for: .picturesDirectory, in: .userDomainMask).first
        }

        let viewModel = self.viewModel
        let completion: (NSApplication.ModalResponse) -> Void = { response in
            guard response == .OK, let url = panel.url else { return }
            let path = url.path(percentEncoded: false)
            viewModel.update("Arka plan görseli") { project in
                project.style.background.imagePath = path
                project.style.background.kind = .image
            }
        }
        if let window = NSApp.keyWindow ?? NSApp.mainWindow {
            panel.beginSheetModal(for: window, completionHandler: completion)
        } else {
            completion(panel.runModal())
        }
    }
}

private struct InsImageThumbnail: View {
    let path: String?
    @State private var image: NSImage?

    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Color.primary.opacity(0.06))
            if let image {
                Image(nsImage: image)
                    .resizable()
                    .scaledToFill()
            } else {
                VStack(spacing: 4) {
                    Image(systemName: "photo")
                        .font(.system(size: 22))
                    Text("Görsel seçilmedi")
                        .font(.system(size: 10.5))
                }
                .foregroundStyle(.tertiary)
            }
        }
        .frame(maxWidth: .infinity)
        .frame(height: 110)
        .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .strokeBorder(Color.primary.opacity(0.1), lineWidth: 1)
        )
        .task(id: path) {
            image = nil
            guard let path else { return }
            let loaded = await InsThumbnailLoader.load(path: path, maxPixelSize: 640)
            if !Task.isCancelled { image = loaded }
        }
    }
}

enum InsThumbnailLoader {
    /// Decodes a downscaled thumbnail off the main thread.
    static func load(path: String, maxPixelSize: Int) async -> NSImage? {
        let box = await Task.detached(priority: .userInitiated) { () -> InsImageBox in
            let url = URL(fileURLWithPath: path)
            guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return InsImageBox(image: nil) }
            let options: [CFString: Any] = [
                kCGImageSourceCreateThumbnailFromImageAlways: true,
                kCGImageSourceCreateThumbnailWithTransform: true,
                kCGImageSourceThumbnailMaxPixelSize: maxPixelSize,
            ]
            return InsImageBox(image: CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary))
        }.value
        guard let cgImage = box.image else { return nil }
        return NSImage(cgImage: cgImage, size: NSSize(width: cgImage.width, height: cgImage.height))
    }
}

/// CGImage is immutable; safe to hand from the decoding task to the main actor.
private struct InsImageBox: @unchecked Sendable {
    let image: CGImage?
}

private struct InsAspectGrid: View {
    let viewModel: EditorViewModel
    private let columns = Array(repeating: GridItem(.flexible(), spacing: 6), count: 3)

    var body: some View {
        let current = viewModel.project.style.aspect
        let screenRatio = viewModel.project.shownAspect ?? 16.0 / 9.0
        LazyVGrid(columns: columns, spacing: 6) {
            ForEach(AspectRatio.allCases) { aspect in
                Button {
                    guard aspect != current else { return }
                    viewModel.setAspect(aspect)
                } label: {
                    VStack(spacing: 4) {
                        InsAspectGlyph(ratio: aspect.ratio ?? screenRatio, dashed: aspect == .auto)
                        Text(aspect.title)
                            .font(.system(size: 11, weight: .medium))
                            .lineLimit(1)
                            .minimumScaleFactor(0.8)
                    }
                }
                .buttonStyle(InsTileButtonStyle(isSelected: aspect == current))
                .help(aspect == .auto ? String(localized: "Kaydın kendi en boy oranı") : aspect.title)
            }
        }
    }
}

private struct InsAspectGlyph: View {
    let ratio: Double
    var dashed = false

    var body: some View {
        let box: CGFloat = 20
        let r = CGFloat(ratio.isFinite ? min(max(ratio, 0.25), 4) : 1)
        let width = r >= 1 ? box : box * r
        let height = r >= 1 ? box / r : box
        RoundedRectangle(cornerRadius: 2.5, style: .continuous)
            .strokeBorder(style: StrokeStyle(lineWidth: 1.5, dash: dashed ? [2.5, 2] : []))
            .frame(width: width, height: height)
            .frame(width: box, height: box)
    }
}

// MARK: - İmleç

private struct InsCursorTab: View {
    let viewModel: EditorViewModel

    var body: some View {
        let style = viewModel.project.cursorStyle
        let hasCursorData = !viewModel.events.cursor.isEmpty
        VStack(alignment: .leading, spacing: 18) {
            if !hasCursorData {
                InsNote(systemImage: "cursorarrow.slash",
                        text: "Bu kayıtta imleç hareketi verisi yok; imleç ve tıklama efektleri görünmeyebilir.",
                        tint: .orange)
            }

            InsSection("İmleç", systemImage: "cursorarrow.rays") {
                InsToggleRow("İmleci göster", isOn: insBinding(viewModel, \.cursorStyle.visible, "İmleci göster"))
                Group {
                    InsSliderRow("Boyut",
                                 value: insBinding(viewModel, \.cursorStyle.size, "İmleç boyutu"),
                                 range: 0.5...4, step: 0.05, format: InsFormat.multiplier)
                    InsSliderRow("Hareket yumuşatma",
                                 value: insBinding(viewModel, \.cursorStyle.smoothing, "İmleç yumuşatma"),
                                 range: 0...1, step: 0.01, minLabel: String(localized: "Doğal"), maxLabel: String(localized: "Yumuşak"),
                                 format: InsFormat.percent)
                }
                .disabled(!style.visible)
            }

            InsSection("Tıklamalar", systemImage: "cursorarrow.click.2") {
                InsToggleRow("Tıklama efektleri", subtitle: "Her tıklamada halka şeklinde bir dalga gösterir",
                             isOn: insBinding(viewModel, \.cursorStyle.showClicks, "Tıklama efektleri"))
                InsColorRow("Efekt rengi",
                            color: insColorBinding(viewModel, \.cursorStyle.clickColor, "Tıklama efekti rengi"),
                            supportsOpacity: true)
                    .disabled(!style.showClicks)
                if !style.visible {
                    InsFootnote("İmleç gizliyken tıklama efektleri de görünmez.")
                }
            }
            .disabled(!style.visible)

            InsSection("Boşta Gizleme", systemImage: "eye.slash") {
                InsToggleRow("Hareketsizken gizle", subtitle: "İmleç bir süre kıpırdamazsa yavaşça kaybolur",
                             isOn: insBinding(viewModel, \.cursorStyle.hideWhenIdle, "İmleci boştayken gizle"))
                InsSliderRow("Gizleme gecikmesi",
                             value: insBinding(viewModel, \.cursorStyle.idleDelay, "İmleç gizleme gecikmesi"),
                             range: 0.5...5, step: 0.1, format: InsFormat.seconds)
                    .disabled(!style.hideWhenIdle)
            }
            .disabled(!style.visible)

            InsSection("Klavye Kısayolları", systemImage: "keyboard") {
                if viewModel.events.keys.isEmpty {
                    InsFootnote("Bu kayıtta kısayol yok. Kaydetmek için kayıt penceresinde “Klavye kısayollarını kaydet” seçeneğini aç; yazdığın metinler hiçbir zaman kaydedilmez.")
                } else {
                    InsToggleRow("Basılan kısayolları göster",
                                 subtitle: "⌘C gibi kısayollar, basıldıkları anda videonun altında belirir",
                                 isOn: insBinding(viewModel, \.keyStyle.visible, "Klavye kısayollarını göster"))
                    InsSliderRow("Boyut",
                                 value: insBinding(viewModel, \.keyStyle.size, "Kısayol boyutu"),
                                 range: 0.5...2, step: 0.05, format: InsFormat.multiplier)
                        .disabled(!viewModel.project.keyStyle.visible)
                }
            }
        }
    }
}

// MARK: - Zoom

private struct InsZoomTab: View {
    let viewModel: EditorViewModel
    @State private var confirmRemoveAll = false

    var body: some View {
        let zooms = viewModel.project.zooms
        let autoCount = zooms.filter(\.isAuto).count
        VStack(alignment: .leading, spacing: 18) {
            if let zoom = viewModel.selectedZoom {
                InsSelectedZoomSection(viewModel: viewModel, zoom: zoom)
            } else {
                InsNote(systemImage: "hand.tap",
                        text: "Düzenlemek için zaman çizelgesinde bir zoom seç ya da zoom izinde boş bir alana tıklayarak yeni bir zoom ekle.")
            }

            InsSection("Zoom Ayarları", systemImage: "slider.horizontal.3") {
                InsSliderRow("Geçiş süresi",
                             value: insBinding(viewModel, \.zoomSettings.transitionDuration, "Zoom geçiş süresi"),
                             range: 0.2...2, step: 0.05, format: InsFormat.seconds)
                InsSliderRow("Varsayılan ölçek",
                             value: insBinding(viewModel, \.zoomSettings.defaultScale, "Varsayılan zoom ölçeği"),
                             range: 1.1...5, step: 0.05, format: InsFormat.multiplier)
                InsFootnote("Varsayılan ölçek, yeni eklenen ve otomatik oluşturulan zoom'lara uygulanır.")
            }

            InsSection("Zoom'lar", systemImage: "square.stack.3d.up") {
                VStack(spacing: 6) {
                    InsInfoRow("Toplam", String(localized: "\(zooms.count) zoom"))
                    InsInfoRow("Otomatik", "\(autoCount)")
                    InsInfoRow("Manuel", "\(zooms.count - autoCount)")
                }
                Button {
                    viewModel.addZoom(atOutput: viewModel.currentTime)
                } label: {
                    Label("Oynatma kafasına zoom ekle", systemImage: "plus.magnifyingglass")
                }
                .buttonStyle(InsActionButtonStyle())
                .disabled(viewModel.outputDuration <= 0)

                // They are made of clicks, and nobody clicks in front of a camera.
                if viewModel.project.screen.hasPointer {
                    Button {
                        viewModel.regenerateAutoZooms()
                    } label: {
                        Label("Otomatik zoom'ları yeniden oluştur", systemImage: "wand.and.stars")
                    }
                    .buttonStyle(InsActionButtonStyle())
                }

                Button(role: .destructive) {
                    confirmRemoveAll = true
                } label: {
                    Label("Tüm zoom'ları kaldır", systemImage: "trash")
                }
                .buttonStyle(InsActionButtonStyle())
                .disabled(zooms.isEmpty)

                if viewModel.project.screen.hasPointer {
                    InsFootnote(viewModel.events.clicks.isEmpty
                         ? "Bu kayıtta tıklama olmadığı için otomatik zoom oluşturulamayabilir."
                         : "Otomatik zoom'lar tıklamalara göre oluşturulur; manuel zoom'lar korunur.")
                }
            }
        }
        .confirmationDialog("Tüm zoom'lar kaldırılsın mı?", isPresented: $confirmRemoveAll, titleVisibility: .visible) {
            Button("Tümünü Kaldır", role: .destructive) {
                viewModel.removeAllZooms()
            }
            Button("Vazgeç", role: .cancel) {}
        } message: {
            Text("\(zooms.count) zoom kaldırılacak. Bu işlemi Geri Al (⌘Z) ile geri alabilirsin.")
        }
    }
}

private enum InsFocusMode: Hashable {
    case followCursor
    case manual
}

private struct InsSelectedZoomSection: View {
    let viewModel: EditorViewModel
    let zoom: ZoomSegment

    var body: some View {
        let id = zoom.id
        // The pad shows what is left by the crop; the project keeps fractions of the whole recording.
        let shown = viewModel.project.shownArea
        let manualPoint: CGPoint? = {
            if case .manual(let x, let y) = zoom.focus {
                return CGPoint(x: (x - shown.minX) / shown.width, y: (y - shown.minY) / shown.height)
            }
            return nil
        }()
        let timeMap = viewModel.timeMap
        let outStart = timeMap.nearestOutputTime(atSource: zoom.start)
        let outEnd = max(outStart, timeMap.nearestOutputTime(atSource: zoom.end))
        let screenAspect = CGFloat(viewModel.project.shownAspect ?? 16.0 / 9.0)

        InsSection("Seçili Zoom", systemImage: "plus.magnifyingglass") {
            HStack(spacing: 6) {
                InsBadge(text: zoom.isAuto ? "Otomatik" : "Manuel",
                         systemImage: zoom.isAuto ? "wand.and.stars" : "hand.point.up.left")
                Spacer(minLength: 0)
            }

            InsSliderRow("Ölçek",
                         value: insZoomBinding(viewModel, zoomID: id, \.scale, "Zoom ölçeği", fallback: zoom.scale),
                         range: 1.1...5, step: 0.05, format: InsFormat.multiplier)

            // What a camera has seen has no pointer that a zoom could follow.
            if viewModel.project.screen.hasPointer {
                VStack(alignment: .leading, spacing: 6) {
                    InsCaption("Odak")
                    InsSegmentedPicker("Zoom odağı",
                                       selection: focusModeBinding(id: id),
                                       options: [(value: InsFocusMode.followCursor, label: String(localized: "İmleci takip et")),
                                                 (value: InsFocusMode.manual, label: String(localized: "Sabit nokta"))])
                }
            }

            if let point = manualPoint {
                InsNote(systemImage: "cursorarrow.click", text: "Önizlemeye tıklayarak odak noktasını seçin")
                InsFocusPad(aspect: screenAspect, point: point, scale: zoom.scale) { newPoint in
                    insSetZoomFocus(viewModel, zoomID: id,
                                    .manual(x: Double(shown.minX + newPoint.x * shown.width),
                                            y: Double(shown.minY + newPoint.y * shown.height)), actionName: "Zoom odağı")
                }
                InsSliderRow("Yatay konum (X)", value: focusComponentBinding(id: id, horizontal: true),
                             range: 0...1, step: 0.005, format: InsFormat.percent)
                InsSliderRow("Dikey konum (Y)", value: focusComponentBinding(id: id, horizontal: false),
                             range: 0...1, step: 0.005, format: InsFormat.percent)
            }

            Divider()

            VStack(spacing: 6) {
                InsInfoRow("Başlangıç", InsFormat.preciseSeconds(outStart))
                InsInfoRow("Bitiş", InsFormat.preciseSeconds(outEnd))
                InsInfoRow("Süre", InsFormat.preciseSeconds(outEnd - outStart))
            }

            Button(role: .destructive) {
                viewModel.deleteZoom(id: id)
            } label: {
                Label("Zoom'u Sil", systemImage: "trash")
            }
            .buttonStyle(InsActionButtonStyle())
        }
    }

    private func focusModeBinding(id: UUID) -> Binding<InsFocusMode> {
        let viewModel = self.viewModel
        return Binding(
            get: {
                guard let zoom = viewModel.project.zooms.first(where: { $0.id == id }) else { return .followCursor }
                if case .manual = zoom.focus { return .manual }
                return .followCursor
            },
            set: { mode in
                switch mode {
                case .followCursor:
                    insSetZoomFocus(viewModel, zoomID: id, .followCursor, actionName: "Zoom odak modu")
                case .manual:
                    guard let zoom = viewModel.project.zooms.first(where: { $0.id == id }) else { return }
                    if case .manual = zoom.focus { return }
                    insSetZoomFocus(viewModel, zoomID: id, viewModel.newManualFocus, actionName: "Zoom odak modu")
                }
            }
        )
    }

    /// 0 ... 1 of what is shown.
    private func focusComponentBinding(id: UUID, horizontal: Bool) -> Binding<Double> {
        let viewModel = self.viewModel
        return Binding(
            get: {
                guard let zoom = viewModel.project.zooms.first(where: { $0.id == id }),
                      case .manual(let x, let y) = zoom.focus else { return 0.5 }
                let shown = viewModel.project.shownArea
                return horizontal ? (x - shown.minX) / shown.width : (y - shown.minY) / shown.height
            },
            set: { value in
                guard let zoom = viewModel.project.zooms.first(where: { $0.id == id }),
                      case .manual(let x, let y) = zoom.focus else { return }
                let shown = viewModel.project.shownArea
                let v = min(max(value, 0), 1)
                let focus: ZoomFocus = horizontal ? .manual(x: shown.minX + v * shown.width, y: y)
                                                  : .manual(x: x, y: shown.minY + v * shown.height)
                insSetZoomFocus(viewModel, zoomID: id, focus, actionName: "Zoom odağı")
            }
        )
    }
}

/// Miniature of the recorded screen: shows the focus point and the zoomed viewport; click/drag to move it.
private struct InsFocusPad: View {
    let aspect: CGFloat
    let point: CGPoint
    let scale: Double
    let onChange: (CGPoint) -> Void

    var body: some View {
        GeometryReader { geometry in
            let size = geometry.size
            let zoom = CGFloat(max(scale, 1))
            let viewportWidth = size.width / zoom
            let viewportHeight = size.height / zoom
            let focusX = min(max(point.x, 0), 1) * size.width
            let focusY = min(max(point.y, 0), 1) * size.height
            let viewportX = min(max(focusX, viewportWidth / 2), size.width - viewportWidth / 2)
            let viewportY = min(max(focusY, viewportHeight / 2), size.height - viewportHeight / 2)

            ZStack(alignment: .topLeading) {
                RoundedRectangle(cornerRadius: 6, style: .continuous)
                    .fill(LinearGradient(colors: [Color.primary.opacity(0.10), Color.primary.opacity(0.04)],
                                         startPoint: .top, endPoint: .bottom))
                Path { path in
                    for i in 1...2 {
                        let x = size.width * CGFloat(i) / 3
                        let y = size.height * CGFloat(i) / 3
                        path.move(to: CGPoint(x: x, y: 0))
                        path.addLine(to: CGPoint(x: x, y: size.height))
                        path.move(to: CGPoint(x: 0, y: y))
                        path.addLine(to: CGPoint(x: size.width, y: y))
                    }
                }
                .stroke(Color.primary.opacity(0.08), lineWidth: 0.5)

                RoundedRectangle(cornerRadius: 3, style: .continuous)
                    .fill(Color.accentColor.opacity(0.12))
                    .overlay(
                        RoundedRectangle(cornerRadius: 3, style: .continuous)
                            .strokeBorder(Color.accentColor, style: StrokeStyle(lineWidth: 1.5, dash: [4, 3]))
                    )
                    .frame(width: viewportWidth, height: viewportHeight)
                    .position(x: viewportX, y: viewportY)

                Circle()
                    .fill(Color.accentColor)
                    .overlay(Circle().strokeBorder(Color.white, lineWidth: 2))
                    .shadow(color: .black.opacity(0.3), radius: 2)
                    .frame(width: 12, height: 12)
                    .position(x: focusX, y: focusY)
            }
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { value in
                        guard size.width > 0, size.height > 0 else { return }
                        let x = min(max(value.location.x / size.width, 0), 1)
                        let y = min(max(value.location.y / size.height, 0), 1)
                        onChange(CGPoint(x: x, y: y))
                    }
            )
        }
        .aspectRatio(min(max(aspect, 0.3), 4), contentMode: .fit)
        .frame(maxWidth: .infinity, maxHeight: 190)
        .overlay(
            RoundedRectangle(cornerRadius: 6, style: .continuous)
                .strokeBorder(Color.primary.opacity(0.12), lineWidth: 1)
        )
        .help("Odak noktasını taşımak için tıkla veya sürükle")
        .accessibilityLabel(Text("Zoom odak noktası"))
    }
}

// MARK: - Klip

private struct InsClipTab: View {
    let viewModel: EditorViewModel

    var body: some View {
        let project = viewModel.project
        VStack(alignment: .leading, spacing: 18) {
            if let clip = viewModel.selectedClip {
                InsSelectedClipSection(viewModel: viewModel, clip: clip)
            } else {
                InsNote(systemImage: "film", text: "Zaman çizelgesinde bir klip seçin")
            }

            InsIdleSection(viewModel: viewModel)
            InsMarksSection(viewModel: viewModel)

            InsSection("Genel", systemImage: "clock") {
                VStack(spacing: 6) {
                    InsInfoRow("Toplam süre", InsFormat.timecode(viewModel.outputDuration))
                    InsInfoRow("Klip sayısı", "\(project.clips.count)")
                    InsInfoRow("Kaynak kayıt", InsFormat.timecode(project.duration))
                }
                if viewModel.selectedClip == nil {
                    InsFootnote("Klipleri bölmek için oynatma kafasını konumlandırıp S tuşuna basabilir veya bir klip seçip bu sekmeden bölebilirsin.")
                }
            }
        }
    }
}

/// The moments that were marked while recording: going from one to the next, and keeping only what is around them.
private struct InsMarksSection: View {
    let viewModel: EditorViewModel

    private static let markKeys = "⌥⌘M"

    var body: some View {
        let all = viewModel.events.marks.count, inVideo = viewModel.marks.count
        if all > 0 {
            InsSection("İşaretler", systemImage: "flag") {
                InsFootnote("Kaydederken \(Self.markKeys) ile işaretlediğin anlar. Zaman çizelgesinde bayrakla dururlar; Page Up ve Page Down tuşlarıyla aralarında gezersin.")
                InsInfoRow("Kayıtta", inVideo == all ? String(localized: "\(all) işaret")
                                                    : String(localized: "\(all) işaret, \(inVideo) tanesi videoda"))
                HStack(spacing: 6) {
                    Button { viewModel.seekToMark(-1) } label: {
                        Label("Önceki", systemImage: "backward.end")
                    }
                    Button { viewModel.seekToMark(1) } label: {
                        Label("Sonraki", systemImage: "forward.end")
                    }
                }
                .buttonStyle(InsActionButtonStyle())
                .disabled(inVideo == 0)
                InsSliderRow("İşaretten öncesi", value: before, range: 0...60, step: 1, format: InsFormat.seconds)
                InsSliderRow("İşaretten sonrası", value: after, range: 0...60, step: 1, format: InsFormat.seconds)
                InsInfoRow("Kalacak süre", InsFormat.timecode(viewModel.durationAroundMarks))
                Button { viewModel.keepAroundMarks() } label: {
                    Label("Yalnızca Çevrelerini Tut", systemImage: "scissors")
                }
                .buttonStyle(InsActionButtonStyle())
                .disabled(!viewModel.canKeepAroundMarks)
                .help("Her işaretin öncesini ve sonrasını tutar, gerisini videodan çıkarır; kaydın kendisi değişmez")
            }
        }
    }

    private var before: Binding<Double> {
        Binding(get: { viewModel.beforeMark }, set: { viewModel.beforeMark = $0 })
    }

    private var after: Binding<Double> {
        Binding(get: { viewModel.afterMark }, set: { viewModel.afterMark = $0 })
    }
}

/// Parts of the recording in which nothing happens. They are looked for as soon as this can be seen.
private struct InsIdleSection: View {
    let viewModel: EditorViewModel

    private static let speed = 4.0

    var body: some View {
        let parts = viewModel.idleInVideo()
        // In what a camera has seen and in films the pauses of the voice are looked for, see IdleRules.
        let isVoice = viewModel.project.screen.isAlone, isFilm = viewModel.project.screen.isFilm
        InsSection(isVoice ? "Sessiz Bölümler" : "Hareketsiz Bölümler", systemImage: "hare") {
            if isFilm {
                InsFootnote("Kimsenin konuşmadığı yerler, yalnızca videonun sesinden bulunur. Her birinin başında ve sonunda kısa bir pay kalır.")
            } else {
                InsFootnote(isVoice
                    ? "Sustuğun yerler, yalnızca mikrofonun sesinden bulunur. Her birinin başında ve sonunda kısa bir pay kalır."
                    : "Farenin durduğu, hiçbir şeyin tıklanmadığı, ses olmayan ve ekranın değişmediği, 2 saniyeden uzun bölümler.")
            }
            if isVoice, !viewModel.project.hasMicAudio {
                InsFootnote(isFilm ? "Bu videoda ses yok; sessiz yerler ancak sesten bulunabilir."
                                   : "Bu kayıtta mikrofon sesi yok; sessiz yerler ancak sesten bulunabilir.")
            } else if isVoice {
                InsSliderRow("En kısa susma", value: pause, range: IdleRules.tightestPause...IdleRules.calmestPause,
                             step: 0.1, format: InsFormat.seconds)
            }
            InsInfoRow("Bulunan", summary(of: parts))
            HStack(spacing: 6) {
                Button { viewModel.speedUpIdle(Self.speed) } label: {
                    Label("\(InsFormat.speed(Self.speed)) Hızlandır", systemImage: "hare")
                }
                .disabled(viewModel.idleInVideo(slowerThan: Self.speed).isEmpty)
                .help(isVoice ? "Sessiz bölümleri ayrı kliplere ayırıp hızlandırır"
                              : "Hareketsiz bölümleri ayrı kliplere ayırıp hızlandırır")
                Button { viewModel.cutIdle() } label: {
                    Label("Kes", systemImage: "scissors")
                }
                .disabled(parts.isEmpty)
                .help(isVoice ? "Sessiz bölümleri videodan çıkarır; kaydın kendisi değişmez"
                              : "Hareketsiz bölümleri videodan çıkarır; kaydın kendisi değişmez")
            }
            .buttonStyle(InsActionButtonStyle())
        }
        .onAppear { viewModel.idle.look(in: viewModel.project, shortestPause: viewModel.shortestPause) }
        .onChange(of: viewModel.project.audio) {
            viewModel.idle.look(in: viewModel.project, shortestPause: viewModel.shortestPause)
        }
    }

    /// How long nobody has to speak. It is no part of the project: nothing changes there before something is cut.
    private var pause: Binding<Double> {
        Binding(get: { viewModel.shortestPause }, set: { seconds in
            viewModel.shortestPause = seconds
            viewModel.idle.look(in: viewModel.project, shortestPause: seconds)
        })
    }

    private func summary(of parts: [IdlePart]) -> String {
        if viewModel.idle.parts == nil { return String(localized: "Aranıyor…") }
        if parts.isEmpty { return String(localized: "Yok") }
        let seconds = parts.reduce(0) { $0 + $1.length }
        return String(localized: "\(parts.count) bölüm") + " · " + InsFormat.seconds(seconds)
    }
}

private struct InsSelectedClipSection: View {
    let viewModel: EditorViewModel
    let clip: ClipSegment

    private static let speedPresets: [Double] = [0.5, 1, 1.5, 2, 3, 4]

    var body: some View {
        let project = viewModel.project
        let index = project.clips.firstIndex(where: { $0.id == clip.id }).map { $0 + 1 } ?? 0
        let canDelete = project.clips.count > 1
        let canSplit = Self.playheadIsInsideAClip(viewModel)

        InsSection("Seçili Klip", systemImage: "film") {
            if index > 0 {
                HStack {
                    InsBadge(text: "Klip \(index) / \(project.clips.count)", systemImage: "rectangle.split.3x1")
                    Spacer(minLength: 0)
                }
            }

            VStack(alignment: .leading, spacing: 6) {
                InsCaption("Hız")
                HStack(spacing: 4) {
                    ForEach(Self.speedPresets, id: \.self) { preset in
                        let isSelected = abs(clip.speed - preset) < 0.001
                        Button {
                            guard !isSelected else { return }
                            viewModel.setSpeed(preset, clipID: clip.id)
                        } label: {
                            Text(InsFormat.speed(preset))
                                .font(.system(size: 11, weight: .semibold))
                                .monospacedDigit()
                        }
                        .buttonStyle(InsTileButtonStyle(isSelected: isSelected, verticalPadding: 5))
                    }
                }
            }

            InsSliderRow("Özel hız", value: speedBinding(clipID: clip.id),
                         range: 0.25...4, step: 0.05, commitOnRelease: true,
                         minLabel: InsFormat.speed(0.25), maxLabel: InsFormat.speed(4), format: InsFormat.speed)

            Divider()

            VStack(spacing: 6) {
                InsInfoRow("Kaynak aralığı",
                           "\(InsFormat.timecode(clip.sourceStart)) – \(InsFormat.timecode(clip.sourceEnd))")
                InsInfoRow("Kaynak süresi", InsFormat.preciseSeconds(clip.sourceDuration))
                InsInfoRow("Çıktı süresi", InsFormat.preciseSeconds(clip.outputDuration))
            }

            Button {
                viewModel.splitAtPlayhead()
            } label: {
                Label("Oynatma kafasından böl", systemImage: "scissors")
            }
            .buttonStyle(InsActionButtonStyle())
            .disabled(!canSplit)
            .help("Oynatma kafasının bulunduğu klibi ikiye böler (S)")

            Button(role: .destructive) {
                viewModel.deleteClip(id: clip.id)
            } label: {
                Label("Klibi Sil", systemImage: "trash")
            }
            .buttonStyle(InsActionButtonStyle())
            .disabled(!canDelete)
            .help(canDelete ? "Klibi zaman çizelgesinden kaldırır" : "Son kalan klip silinemez")
        }
    }

    private func speedBinding(clipID: UUID) -> Binding<Double> {
        let viewModel = self.viewModel
        return Binding(
            get: { viewModel.project.clips.first(where: { $0.id == clipID })?.speed ?? 1 },
            set: { value in
                let speed = min(max(value, 0.25), 4)
                guard let current = viewModel.project.clips.first(where: { $0.id == clipID }),
                      abs(current.speed - speed) > 0.0001 else { return }
                viewModel.setSpeed(speed, clipID: clipID)
            }
        )
    }

    /// True when the playhead is inside a clip, far enough from its edges to produce two clips.
    @MainActor
    private static func playheadIsInsideAClip(_ viewModel: EditorViewModel) -> Bool {
        let t = viewModel.currentTime
        let margin = 0.05
        return viewModel.timeMap.entries.contains { t > $0.outputStart + margin && t < $0.outputEnd - margin }
    }
}

// MARK: - Ses

private struct InsAudioTab: View {
    let viewModel: EditorViewModel

    var body: some View {
        let project = viewModel.project
        let audio = project.audio
        let hasSystemAudio = project.screen.hasSystemAudio
        let hasMic = project.hasMicAudio
        VStack(alignment: .leading, spacing: 18) {
            if project.screen.isFilm {
                // One sound, which counts as that of the microphone.
                InsSection("Videonun Sesi", systemImage: "speaker.wave.2") {
                    if !hasMic {
                        InsNote(systemImage: "speaker.slash", text: "Bu videoda Kadraj'ın açabildiği bir ses yok.")
                    }
                    level(\.audio.micVolume, "Ses düzeyi", \.audio.micMuted, "Sesi kapat", isMuted: audio.micMuted)
                        .disabled(!hasMic)
                }
            } else {
                InsSection("Sistem Sesi", systemImage: "speaker.wave.2") {
                    if !hasSystemAudio {
                        InsNote(systemImage: "speaker.slash", text: "Bu kayıtta sistem sesi yok.")
                    }
                    level(\.audio.systemVolume, "Sistem sesi düzeyi", \.audio.systemMuted, "Sistem sesini kapat",
                          isMuted: audio.systemMuted)
                        .disabled(!hasSystemAudio)
                }

                InsSection("Mikrofon", systemImage: "mic") {
                    if !hasMic {
                        InsNote(systemImage: "mic.slash", text: "Bu kayıtta mikrofon sesi yok.")
                    }
                    level(\.audio.micVolume, "Mikrofon düzeyi", \.audio.micMuted, "Mikrofonu kapat", isMuted: audio.micMuted)
                        .disabled(!hasMic)
                }
            }

            if hasSystemAudio || hasMic {
                InsFootnote("\(InsFormat.percent(1))'ün üzerindeki değerler sesi yükseltir; çok yüksek düzeyler bozulmaya yol açabilir.")
                    .padding(.horizontal, 4)
            }
        }
    }

    /// The names are those of the changes, for the Edit menu.
    private func level(_ volume: WritableKeyPath<Project, Double>, _ setsVolume: LocalizedStringResource,
                       _ mute: WritableKeyPath<Project, Bool>, _ mutes: LocalizedStringResource, isMuted: Bool) -> some View {
        Group {
            InsSliderRow("Ses düzeyi", value: insBinding(viewModel, volume, setsVolume),
                         range: 0...AudioSettings.loudest, step: 0.01, commitOnRelease: true,
                         minLabel: InsFormat.percent(0), maxLabel: InsFormat.percent(AudioSettings.loudest),
                         format: InsFormat.percent)
                .disabled(isMuted)
            InsToggleRow("Sessize al", isOn: insBinding(viewModel, mute, mutes))
        }
    }
}

// MARK: - Reusable rows

/// A page that is longer than the panel, with the margins that all of them have.
struct InsScrollingPage<Content: View>: View {
    let content: Content

    init(@ViewBuilder content: () -> Content) {
        self.content = content()
    }

    var body: some View {
        ScrollView(.vertical) {
            content
                .padding(.horizontal, 12)
                .padding(.top, 14)
                .padding(.bottom, 24)
                .frame(maxWidth: .infinity, alignment: .topLeading)
        }
        .scrollIndicators(.automatic)
    }
}

struct InsSection<Content: View>: View {
    let title: LocalizedStringResource
    let systemImage: String?
    let content: Content

    init(_ title: LocalizedStringResource, systemImage: String? = nil, @ViewBuilder content: () -> Content) {
        self.title = title
        self.systemImage = systemImage
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack(spacing: 5) {
                if let systemImage {
                    Image(systemName: systemImage)
                        .font(.system(size: 10, weight: .semibold))
                }
                Text(title)
                    .font(.system(size: 11, weight: .semibold))
            }
            .foregroundStyle(.secondary)
            .padding(.leading, 4)

            VStack(alignment: .leading, spacing: 12) {
                content
            }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .fill(Color.primary.opacity(0.045))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .strokeBorder(Color.primary.opacity(0.07), lineWidth: 1)
            )
        }
    }
}

struct InsCaption: View {
    let text: LocalizedStringResource

    init(_ text: LocalizedStringResource) {
        self.text = text
    }

    var body: some View {
        Text(text)
            .font(.system(size: 11, weight: .medium))
            .foregroundStyle(.secondary)
    }
}

/// A few words that explain what is above.
struct InsFootnote: View {
    let text: Text

    init(_ text: LocalizedStringResource) {
        self.text = Text(text)
    }

    init(verbatim: String) {
        text = Text(verbatim: verbatim)
    }

    var body: some View {
        text
            .font(.system(size: 10.5))
            .foregroundStyle(.secondary)
            .fixedSize(horizontal: false, vertical: true)
    }
}

struct InsNote: View {
    let systemImage: String
    let text: Text
    let tint: Color

    init(systemImage: String, text: LocalizedStringResource, tint: Color = .secondary) {
        self.systemImage = systemImage
        self.text = Text(text)
        self.tint = tint
    }

    init(systemImage: String, verbatim: String, tint: Color = .secondary) {
        self.systemImage = systemImage
        text = Text(verbatim: verbatim)
        self.tint = tint
    }

    var body: some View {
        HStack(alignment: .top, spacing: 8) {
            Image(systemName: systemImage)
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(tint)
            text
                .font(.system(size: 11))
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
        }
        .padding(10)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(tint.opacity(0.09))
        )
    }
}

private struct InsBadge: View {
    let text: LocalizedStringResource
    let systemImage: String

    var body: some View {
        Label(String(localized: text), systemImage: systemImage)
            .font(.system(size: 10.5, weight: .semibold))
            .foregroundStyle(.secondary)
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(Capsule().fill(Color.primary.opacity(0.07)))
    }
}

struct InsInfoRow: View {
    let title: LocalizedStringResource
    let value: String

    init(_ title: LocalizedStringResource, _ value: String) {
        self.title = title
        self.value = value
    }

    var body: some View {
        HStack(spacing: 8) {
            Text(title)
                .foregroundStyle(.secondary)
            Spacer(minLength: 8)
            Text(value)
                .monospacedDigit()
                .lineLimit(1)
        }
        .font(.system(size: 12))
    }
}

struct InsToggleRow: View {
    let title: LocalizedStringResource
    let subtitle: LocalizedStringResource?
    @Binding var isOn: Bool
    @Environment(\.isEnabled) private var isEnabled

    init(_ title: LocalizedStringResource, subtitle: LocalizedStringResource? = nil, isOn: Binding<Bool>) {
        self.title = title
        self.subtitle = subtitle
        _isOn = isOn
    }

    var body: some View {
        HStack(alignment: .center, spacing: 8) {
            VStack(alignment: .leading, spacing: 1) {
                Text(title)
                    .font(.system(size: 12))
                if let subtitle {
                    InsFootnote(subtitle)
                }
            }
            Spacer(minLength: 8)
            Toggle(String(localized: title), isOn: $isOn)
                .labelsHidden()
                .toggleStyle(.switch)
                .controlSize(.small)
        }
        .opacity(isEnabled ? 1 : 0.5)
    }
}

struct InsColorRow: View {
    let title: LocalizedStringResource
    @Binding var color: Color
    let supportsOpacity: Bool
    @Environment(\.isEnabled) private var isEnabled

    init(_ title: LocalizedStringResource, color: Binding<Color>, supportsOpacity: Bool = false) {
        self.title = title
        _color = color
        self.supportsOpacity = supportsOpacity
    }

    var body: some View {
        HStack(spacing: 8) {
            Text(title)
                .font(.system(size: 12))
            Spacer(minLength: 8)
            ColorPicker(String(localized: title), selection: $color, supportsOpacity: supportsOpacity)
                .labelsHidden()
        }
        .opacity(isEnabled ? 1 : 0.5)
    }
}

/// Labeled slider with a live value readout.
/// `commitOnRelease`: while dragging only the readout changes; the value is written once on release
/// (for edits that rebuild the whole composition, e.g. clip speed or audio levels).
struct InsSliderRow: View {
    let title: LocalizedStringResource
    @Binding var value: Double
    let range: ClosedRange<Double>
    let step: Double
    let commitOnRelease: Bool
    let minLabel: String?
    let maxLabel: String?
    let format: (Double) -> String

    @State private var draft: Double?
    @State private var isEditing = false
    @Environment(\.isEnabled) private var isEnabled
    @Environment(EditorViewModel.self) private var editor: EditorViewModel?

    init(_ title: LocalizedStringResource, value: Binding<Double>, range: ClosedRange<Double>, step: Double = 0,
         commitOnRelease: Bool = false, minLabel: String? = nil, maxLabel: String? = nil,
         format: @escaping (Double) -> String) {
        self.title = title
        _value = value
        self.range = range
        self.step = step
        self.commitOnRelease = commitOnRelease
        self.minLabel = minLabel
        self.maxLabel = maxLabel
        self.format = format
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(alignment: .firstTextBaseline, spacing: 8) {
                Text(title)
                Spacer(minLength: 8)
                Text(format(draft ?? clamped(value)))
                    .monospacedDigit()
                    .foregroundStyle(.secondary)
            }
            .font(.system(size: 12))

            Slider(value: sliderBinding, in: range, onEditingChanged: { editing in
                isEditing = editing
                if editing {
                    editor?.beginDrag()
                    return
                }
                if let pending = draft {
                    draft = nil
                    if abs(pending - value) > 1e-9 { value = pending }
                }
                editor?.endDrag()
            })
            .controlSize(.small)
            .accessibilityLabel(Text(title))
            .accessibilityValue(Text(format(draft ?? clamped(value))))

            if minLabel != nil || maxLabel != nil {
                HStack {
                    Text(minLabel ?? "")
                    Spacer()
                    Text(maxLabel ?? "")
                }
                .font(.system(size: 10))
                .foregroundStyle(.tertiary)
            }
        }
        .opacity(isEnabled ? 1 : 0.5)
    }

    private var sliderBinding: Binding<Double> {
        Binding(
            get: { draft ?? clamped(value) },
            set: { newValue in
                let snappedValue = snapped(newValue)
                if commitOnRelease && isEditing {
                    draft = snappedValue
                } else if abs(snappedValue - value) > 1e-9 {
                    value = snappedValue
                }
            }
        )
    }

    private func clamped(_ v: Double) -> Double {
        guard v.isFinite else { return range.lowerBound }
        return min(max(v, range.lowerBound), range.upperBound)
    }

    private func snapped(_ v: Double) -> Double {
        var result = clamped(v)
        if step > 0 {
            result = (result / step).rounded() * step
            result = clamped(result)
        }
        return result
    }
}

struct InsTileButtonStyle: ButtonStyle {
    let isSelected: Bool
    var verticalPadding: CGFloat = 7

    func makeBody(configuration: Configuration) -> some View {
        InsTileBody(configuration: configuration, isSelected: isSelected, verticalPadding: verticalPadding)
    }
}

private struct InsTileBody: View {
    let configuration: ButtonStyleConfiguration
    let isSelected: Bool
    let verticalPadding: CGFloat
    @Environment(\.isEnabled) private var isEnabled
    @State private var isHovering = false

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 8, style: .continuous)
        configuration.label
            .frame(maxWidth: .infinity)
            .padding(.vertical, verticalPadding)
            .padding(.horizontal, 4)
            .foregroundStyle(isSelected ? Color.accentColor : Color.primary)
            .background(shape.fill(fill))
            .overlay(shape.strokeBorder(isSelected ? Color.accentColor.opacity(0.9) : Color.primary.opacity(0.08),
                                        lineWidth: isSelected ? 1.5 : 1))
            .contentShape(shape)
            .opacity(isEnabled ? 1 : 0.45)
            .onHover { isHovering = $0 }
            .accessibilityAddTraits(isSelected ? [.isSelected] : [])
    }

    private var fill: Color {
        if isSelected { return Color.accentColor.opacity(configuration.isPressed ? 0.24 : 0.16) }
        if configuration.isPressed { return Color.primary.opacity(0.13) }
        return Color.primary.opacity(isHovering && isEnabled ? 0.09 : 0.05)
    }
}

struct InsActionButtonStyle: ButtonStyle {
    /// What the page is there for; at most one button of a page
    var isMain = false

    func makeBody(configuration: Configuration) -> some View {
        InsActionBody(configuration: configuration, isMain: isMain)
    }
}

private struct InsActionBody: View {
    let configuration: ButtonStyleConfiguration
    let isMain: Bool
    @Environment(\.isEnabled) private var isEnabled
    @State private var isHovering = false

    var body: some View {
        let destructive = configuration.role == .destructive
        let letters: Color = isMain ? .white : destructive ? .red : .primary
        let shape = RoundedRectangle(cornerRadius: 7, style: .continuous)
        configuration.label
            .font(.system(size: 12, weight: isMain ? .semibold : .medium))
            .lineLimit(1)
            .minimumScaleFactor(0.85)
            .frame(maxWidth: .infinity)
            .padding(.vertical, isMain ? 8 : 6)
            .padding(.horizontal, 10)
            .foregroundStyle(letters)
            .background(shape.fill(fill(destructive: destructive)))
            .overlay(shape.strokeBorder(Color.primary.opacity(0.1), lineWidth: 1))
            .contentShape(shape)
            .opacity(isEnabled ? 1 : 0.45)
            .onHover { isHovering = $0 }
    }

    private func fill(destructive: Bool) -> Color {
        if isMain {
            if configuration.isPressed { return Color.accentColor.opacity(0.75) }
            return Color.accentColor.opacity(isHovering && isEnabled ? 0.9 : 1)
        }
        let base = destructive ? Color.red : Color.primary
        if configuration.isPressed { return base.opacity(destructive ? 0.2 : 0.14) }
        if isHovering && isEnabled { return base.opacity(destructive ? 0.13 : 0.09) }
        return base.opacity(destructive ? 0.07 : 0.05)
    }
}

// MARK: - Segmented control

/// Native segmented control that spans the full width of the inspector column.
/// SwiftUI's segmented `Picker` on macOS never grows past its intrinsic width, which leaves
/// short option sets dangling next to full-width sliders.
struct InsSegmentedPicker<Value: Hashable>: NSViewRepresentable {
    private let title: LocalizedStringResource
    private let values: [Value]
    private let labels: [String]
    @Binding private var selection: Value

    init(_ title: LocalizedStringResource, selection: Binding<Value>, options: [(value: Value, label: String)]) {
        self.title = title
        self.values = options.map(\.value)
        self.labels = options.map(\.label)
        self._selection = selection
    }

    func makeCoordinator() -> InsSegmentTarget {
        InsSegmentTarget()
    }

    func makeNSView(context: Context) -> NSSegmentedControl {
        let control = NSSegmentedControl()
        control.trackingMode = .selectOne
        // Five as wide as the longest word of them are wider than the column.
        control.segmentDistribution = labels.count > 4 ? .fillProportionally : .fillEqually
        control.target = context.coordinator
        control.action = #selector(InsSegmentTarget.segmentChanged(_:))
        control.setContentHuggingPriority(.defaultLow, for: .horizontal)
        control.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        return control
    }

    func updateNSView(_ control: NSSegmentedControl, context: Context) {
        if control.segmentCount != labels.count {
            control.segmentCount = labels.count
        }
        for (index, label) in labels.enumerated() where control.label(forSegment: index) != label {
            control.setLabel(label, forSegment: index)
        }
        let selectedIndex = values.firstIndex(of: selection) ?? -1
        if control.selectedSegment != selectedIndex {
            control.selectedSegment = selectedIndex
        }
        control.isEnabled = context.environment.isEnabled
        control.setAccessibilityLabel(String(localized: title))

        let values = self.values
        let binding = $selection
        context.coordinator.onChange = { index in
            guard values.indices.contains(index), binding.wrappedValue != values[index] else { return }
            binding.wrappedValue = values[index]
        }
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView: NSSegmentedControl, context: Context) -> CGSize? {
        let intrinsic = nsView.intrinsicContentSize
        guard let width = proposal.width, width.isFinite else { return intrinsic }
        return CGSize(width: max(width, 0), height: intrinsic.height)
    }
}

/// Target-action receiver for `InsSegmentedPicker`; AppKit calls it on the main thread.
final class InsSegmentTarget: NSObject {
    var onChange: ((Int) -> Void)?

    @objc func segmentChanged(_ sender: NSSegmentedControl) {
        onChange?(sender.selectedSegment)
    }
}

// MARK: - Bindings

/// Binding to a project value; writes go through `viewModel.update(actionName)` and are skipped when unchanged.
@MainActor
func insBinding<Value: Equatable>(_ viewModel: EditorViewModel,
                                  _ keyPath: WritableKeyPath<Project, Value>,
                                  _ actionName: LocalizedStringResource) -> Binding<Value> {
    Binding(
        get: { viewModel.project[keyPath: keyPath] },
        set: { newValue in
            guard viewModel.project[keyPath: keyPath] != newValue else { return }
            viewModel.update(actionName) { $0[keyPath: keyPath] = newValue }
        }
    )
}

/// SwiftUI Color binding over an RGBAColor stored in the project.
@MainActor
func insColorBinding(_ viewModel: EditorViewModel,
                     _ keyPath: WritableKeyPath<Project, RGBAColor>,
                     _ actionName: LocalizedStringResource) -> Binding<Color> {
    Binding(
        get: { viewModel.project[keyPath: keyPath].color },
        set: { newColor in
            let rgba = RGBAColor(newColor)
            guard !insColorsClose(viewModel.project[keyPath: keyPath], rgba) else { return }
            viewModel.update(actionName) { $0[keyPath: keyPath] = rgba }
        }
    )
}

/// Binding to a property of one zoom segment (looked up by id on every access).
@MainActor
private func insZoomBinding<Value: Equatable>(_ viewModel: EditorViewModel,
                                              zoomID: UUID,
                                              _ keyPath: WritableKeyPath<ZoomSegment, Value>,
                                              _ actionName: LocalizedStringResource,
                                              fallback: Value) -> Binding<Value> {
    Binding(
        get: { viewModel.project.zooms.first(where: { $0.id == zoomID })?[keyPath: keyPath] ?? fallback },
        set: { newValue in
            guard let current = viewModel.project.zooms.first(where: { $0.id == zoomID }),
                  current[keyPath: keyPath] != newValue else { return }
            viewModel.update(actionName) { project in
                guard let index = project.zooms.firstIndex(where: { $0.id == zoomID }) else { return }
                project.zooms[index][keyPath: keyPath] = newValue
            }
        }
    )
}

@MainActor
private func insSetZoomFocus(_ viewModel: EditorViewModel, zoomID: UUID, _ focus: ZoomFocus, actionName: LocalizedStringResource) {
    guard let current = viewModel.project.zooms.first(where: { $0.id == zoomID }), current.focus != focus else { return }
    viewModel.update(actionName) { project in
        guard let index = project.zooms.firstIndex(where: { $0.id == zoomID }) else { return }
        project.zooms[index].focus = focus
    }
}

private func insColorsClose(_ a: RGBAColor, _ b: RGBAColor) -> Bool {
    let tolerance = 1.0 / 512
    return abs(a.r - b.r) < tolerance && abs(a.g - b.g) < tolerance
        && abs(a.b - b.b) < tolerance && abs(a.a - b.a) < tolerance
}

/// Swatch preview of a gradient preset. Angle: 0° = left→right, 90° = bottom→top; the gradient line is
/// stretched so its ends touch the corners (CSS-style), like a background covering the canvas.
private func insLinearGradient(for preset: GradientPreset) -> LinearGradient {
    var colors = preset.colors.map(\.color)
    if colors.isEmpty { colors = [Color.gray, Color.black] }
    if colors.count == 1 { colors.append(colors[0]) }
    let radians = (preset.angle.isFinite ? preset.angle : 0) * .pi / 180
    let cosA = cos(radians)
    let sinA = sin(radians)
    let halfLength = (abs(cosA) + abs(sinA)) / 2
    let dx = cosA * halfLength
    let dy = sinA * halfLength
    return LinearGradient(colors: colors,
                          startPoint: UnitPoint(x: 0.5 - dx, y: 0.5 + dy),
                          endPoint: UnitPoint(x: 0.5 + dx, y: 0.5 - dy))
}

// MARK: - Alerts

/// Tells what went wrong, in the window in front. Not in a save panel that is just closing: the alert would go with it.
@MainActor
func insTell(_ title: String, _ reason: String) {
    let alert = NSAlert()
    alert.alertStyle = .warning
    alert.messageText = title
    alert.informativeText = reason
    let front = NSApp.keyWindow ?? NSApp.mainWindow
    if let window = front?.sheetParent ?? front {
        alert.beginSheetModal(for: window, completionHandler: nil)
    } else {
        alert.runModal()
    }
}

// MARK: - Formatting

enum InsFormat {
    static func number(_ value: Double, digits: Int) -> String {
        guard value.isFinite else { return "–" }
        return value.formatted(.number.precision(.fractionLength(digits)).locale(AppLanguage.locale))
    }

    /// "%50" in Turkish, "50%" in English
    static func percent(_ value: Double) -> String {
        guard value.isFinite else { return "–" }
        return AppLanguage.percent(Int((value * 100).rounded()))
    }

    static func pixels(_ value: Double) -> String {
        guard value.isFinite else { return "–" }
        let rounded = (value * 2).rounded() / 2
        return rounded == rounded.rounded() ? "\(Int(rounded)) px" : number(rounded, digits: 1) + " px"
    }

    static func integer(_ value: Double) -> String {
        guard value.isFinite else { return "–" }
        return String(Int(value.rounded()))
    }

    static func seconds(_ value: Double) -> String { String(localized: "\(number(value, digits: 1)) sn") }

    static func preciseSeconds(_ value: Double) -> String { String(localized: "\(number(max(0, value), digits: 2)) sn") }

    static func multiplier(_ value: Double) -> String { number(value, digits: 1) + "×" }

    /// "0,5×", "1×", "1,25×"
    static func speed(_ value: Double) -> String {
        guard value.isFinite else { return "–" }
        return value.formatted(.number.precision(.fractionLength(0...2)).locale(AppLanguage.locale)) + "×"
    }

    /// "1:05,3" / "1:02:03,0"; with a point in English
    static func timecode(_ seconds: Double) -> String {
        guard seconds.isFinite else { return "–" }
        let tenthsTotal = Int((max(0, seconds) * 10).rounded(.down))
        let tenths = tenthsTotal % 10
        let total = tenthsTotal / 10
        let h = total / 3600, m = (total % 3600) / 60, s = total % 60
        let separator = AppLanguage.locale.decimalSeparator ?? "."
        if h > 0 { return String(format: "%d:%02d:%02d%@%d", h, m, s, separator, tenths) }
        return String(format: "%d:%02d%@%d", m, s, separator, tenths)
    }
}
