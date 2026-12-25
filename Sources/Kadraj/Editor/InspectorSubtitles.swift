import SwiftUI

/// How the subtitles look in the video, and the file for YouTube and players.
struct InsSubtitlesPage: View {
    let viewModel: EditorViewModel
    @State private var isSaving = false

    private let columns = Array(repeating: GridItem(.flexible(), spacing: 6), count: 2)

    var body: some View {
        let style = viewModel.project.subtitles
        VStack(alignment: .leading, spacing: 18) {
            InsSection("Altyazı", systemImage: "captions.bubble") {
                InsToggleRow("Videoda göster", subtitle: "Altyazı videonun üstüne yazılır; izleyen kapatamaz.",
                             isOn: isVisible)
                LazyVGrid(columns: columns, spacing: 6) {
                    ForEach(InsSubtitleLook.allCases, id: \.self) { look in
                        tile(look, isSelected: style.visible && look.matches(style))
                    }
                }
            }
            if style.visible {
                InsSubtitleStyleSection(viewModel: viewModel)
            }
            InsSection("Altyazı Dosyası", systemImage: "doc.text") {
                InsFootnote("YouTube'a videoyla birlikte yükleyebileceğin .srt dosyası. Orada izleyen altyazıyı açıp kapatabilir.")
                Button { save() } label: {
                    Label("Altyazıyı Kaydet…", systemImage: "square.and.arrow.down")
                }
                .buttonStyle(InsActionButtonStyle())
                .disabled(isSaving)
                InsToggleRow("Dışa aktarırken de kaydet", subtitle: "Videonun yanına aynı adla konur",
                             isOn: insBinding(viewModel, \.export.subtitleFile, "Altyazı dosyası"))
            }
        }
    }

    private var isVisible: Binding<Bool> {
        Binding(
            get: { viewModel.project.subtitles.visible },
            set: { newValue in
                guard viewModel.project.subtitles.visible != newValue else { return }
                viewModel.update("Altyazıyı göster") { $0.showSubtitles(newValue) }
            }
        )
    }

    /// Choosing one also shows the subtitles: nobody chooses a look for something that is not there.
    private func tile(_ look: InsSubtitleLook, isSelected: Bool) -> some View {
        Button {
            viewModel.update("Altyazı stili", coalesce: false) { project in
                look.apply(to: &project.subtitles)
                project.showSubtitles(true)
            }
        } label: {
            VStack(spacing: 4) {
                InsSubtitleSample(style: look.style)
                Text(look.title)
                    .font(.system(size: 11, weight: .medium))
                    .lineLimit(1)
            }
        }
        .buttonStyle(InsTileButtonStyle(isSelected: isSelected, verticalPadding: 4))
    }

    private func save() {
        guard !isSaving, let text = viewModel.speech.spoken else { return }
        guard SubtitleFile.hasLines(viewModel.project, text) else {
            insTell(String(localized: "Kaydedilecek altyazı yok"),
                    String(localized: "Videodaki sözlerin hepsi kesilmiş ya da iki kattan hızlı oynatılıyor."))
            return
        }
        viewModel.pause()
        let project = viewModel.project
        isSaving = true
        Task {
            if let url = await ExpSavePanel.chooseSubtitleDestination(for: project, text: text) {
                do {
                    try SubtitleFile.write(project, text, to: url)
                } catch {
                    insTell(String(localized: "Altyazı dosyası kaydedilemedi"), error.localizedDescription)
                }
            }
            isSaving = false
        }
    }
}

extension Project {
    /// In a square picture a bubble in a lower corner leaves no room beside it, and the subtitles would cover the face:
    /// there they begin at the top. An upright one has room above the bubble, where they are anyway.
    mutating func showSubtitles(_ isVisible: Bool) {
        if isVisible, !subtitles.visible, subtitles.position == .bottom, hasCameraVideo, cameraStyle.kind == .bubble,
           cameraStyle.bubblePlace.y > 0.5, !Arrangement.isWide(self), !Subtitles.isUpright(canvasAspect) {
            subtitles.position = .top
        }
        subtitles.visible = isVisible
    }
}

// MARK: - Looks

private enum InsSubtitleLook: CaseIterable {
    case classic, plain, highlighted, lively

    var title: LocalizedStringResource {
        switch self {
        case .classic: return "Klasik"
        case .plain: return "Sade"
        case .highlighted: return "Vurgulu"
        case .lively: return "Canlı"
        }
    }

    var style: SubtitleStyle {
        switch self {
        case .classic: return SubtitleStyle(highlightsWord: false)
        case .plain: return SubtitleStyle(look: .outline, highlightsWord: false)
        case .highlighted: return SubtitleStyle(length: .oneLine)
        case .lively: return SubtitleStyle(look: .outline, length: .fewWords)
        }
    }

    /// The size, the place and the colours are not part of it, they stay.
    func apply(to style: inout SubtitleStyle) {
        let own = self.style
        style.look = own.look
        style.length = own.length
        style.highlightsWord = own.highlightsWord
        style.dropOwnLetters()
    }

    func matches(_ style: SubtitleStyle) -> Bool {
        let own = self.style
        return style.look == own.look && style.length == own.length && style.highlightsWord == own.highlightsWord && !style.hasOwnLetters
    }
}

/// Two words that look like the subtitles of a style. The same drawing as on Windows (SubtitlePage.cs).
private struct InsSubtitleSample: View {
    let style: SubtitleStyle

    private static let behind = Gradient(colors: [RGBAColor(hex: 0x5B6CFF).color, RGBAColor(hex: 0xB05CE6).color])
    private static let box = RGBAColor(hex: 0x0E0E12, alpha: 0.92).color
    private static let edge = RGBAColor(hex: 0x0A0A0E, alpha: 0.94).color

    var body: some View {
        Canvas { context, size in
            draw(context, size)
        }
        .frame(height: 44)
        .accessibilityHidden(true)
    }

    private func draw(_ context: GraphicsContext, _ size: CGSize) {
        let all = CGRect(origin: .zero, size: size)
        guard all.width >= 40, all.height >= 20 else { return }
        context.fill(Path(roundedRect: all, cornerRadius: 7),
                     with: .linearGradient(Self.behind, startPoint: .zero, endPoint: CGPoint(x: all.maxX, y: all.maxY)))

        // Smaller letters where these do not fit beside each other
        var letters: CGFloat = style.length == .fewWords ? 19 : 13.5
        var line = lineSize(context, letters)
        let fitting = (all.width - 22) / line.width
        if fitting < 1 {
            letters *= fitting
            line = lineSize(context, letters)
        }
        let place = CGRect(x: all.midX - line.width / 2, y: all.midY - line.height / 2,
                           width: line.width, height: line.height)
        if style.look == .box {
            context.fill(Path(roundedRect: place.insetBy(dx: -7, dy: -2.5), cornerRadius: 5), with: .color(Self.box))
        } else {
            // A canvas cannot draw the outlines of letters, so a ring of dark ones lies behind them.
            for step in 0..<16 {
                let angle = CGFloat(step) / 8 * .pi
                let spot = place.offsetBy(dx: 1.5 * cos(angle), dy: 1.5 * sin(angle))
                write(context, letters, at: spot, first: Self.edge, second: Self.edge)
            }
        }
        let second: Color = style.highlightsWord ? style.highlightColor.color : .white
        write(context, letters, at: place, first: .white, second: second)
    }

    private func words(_ letters: CGFloat) -> [Text] {
        let font = Font.system(size: letters, weight: style.look == .box ? .semibold : .bold)
        return [Text("Merhaba").font(font), Text("dünya").font(font)]
    }

    /// Of both words with a space between them
    private func lineSize(_ context: GraphicsContext, _ letters: CGFloat) -> CGSize {
        let sizes: [CGSize] = words(letters).map { word in
            context.resolve(word).measure(in: CGSize(width: 1000, height: 100))
        }
        return CGSize(width: sizes[0].width + letters * 0.27 + sizes[1].width, height: sizes[0].height)
    }

    private func write(_ context: GraphicsContext, _ letters: CGFloat, at place: CGRect, first: Color, second: Color) {
        let both = words(letters)
        context.draw(both[0].foregroundColor(first), at: CGPoint(x: place.minX, y: place.midY), anchor: .leading)
        context.draw(both[1].foregroundColor(second), at: CGPoint(x: place.maxX, y: place.midY), anchor: .trailing)
    }
}

// MARK: - Style

private struct InsSubtitleStyleSection: View {
    let viewModel: EditorViewModel

    var body: some View {
        InsSection("Görünüm", systemImage: "slider.horizontal.3") {
            InsSegmentedPicker("Altyazı görünümü",
                               selection: insBinding(viewModel, \.subtitles.look, "Altyazı görünümü"),
                               options: [(value: SubtitleLook.box, label: String(localized: "Zeminli")),
                                         (value: SubtitleLook.outline, label: String(localized: "Konturlu"))])
            VStack(alignment: .leading, spacing: 6) {
                InsCaption("Aynı anda")
                InsSegmentedPicker("Altyazı uzunluğu",
                                   selection: insBinding(viewModel, \.subtitles.length, "Altyazı uzunluğu"),
                                   options: [(value: SubtitleLength.twoLines, label: String(localized: "İki satır")),
                                             (value: SubtitleLength.oneLine, label: String(localized: "Tek satır")),
                                             (value: SubtitleLength.fewWords, label: String(localized: "Birkaç söz"))])
            }
            VStack(alignment: .leading, spacing: 6) {
                InsCaption("Konum")
                InsSegmentedPicker("Altyazı konumu",
                                   selection: insBinding(viewModel, \.subtitles.position, "Altyazı konumu"),
                                   options: [(value: SubtitlePosition.bottom, label: String(localized: "Altta")),
                                             (value: SubtitlePosition.middle, label: String(localized: "Ortada")),
                                             (value: SubtitlePosition.top, label: String(localized: "Üstte"))])
            }
            InsSliderRow("Boyut", value: insBinding(viewModel, \.subtitles.size, "Altyazı boyutu"),
                         range: 0.5...2, step: 0.05, format: InsFormat.percent)
            InsColorRow("Yazı rengi", color: insColorBinding(viewModel, \.subtitles.textColor, "Altyazı yazı rengi"))

            Divider()

            InsToggleRow("Söylenen sözü vurgula",
                         isOn: insBinding(viewModel, \.subtitles.highlightsWord, "Söylenen sözü vurgula"))
            if viewModel.project.subtitles.highlightsWord {
                InsColorRow("Vurgu rengi",
                            color: insColorBinding(viewModel, \.subtitles.highlightColor, "Altyazı vurgu rengi"))
            }
        }
    }
}
