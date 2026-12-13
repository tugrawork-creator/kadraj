import SwiftUI

/// What the tab "Yazı" has to know as long as the editor is open, whichever tab is shown.
@MainActor
@Observable
final class InsTextState {
    /// The page for the beginning, although there is a text
    var isAgain = false
    /// Who was asked last to write something down; nil: nobody yet
    private(set) var engine: SpeechEngine?
    /// What the recognition of this Mac knows. Empty: there is none; nil: not known yet
    private(set) var macLanguages: [InsLanguage]?

    func findLanguages() async {
        guard macLanguages == nil else { return }
        let codes = await AppleSpeech.languages()
        if !Task.isCancelled { macLanguages = InsLanguage.list(codes) }
    }

    /// Whether it can write down this language now, without anything that the user has to do first.
    func canUse(_ engine: SpeechEngine, for language: String) -> Bool {
        switch engine {
        case .mac: return macLanguages?.contains(where: { $0.code == language }) == true
        case .wiro: return WiroAccount.shared.isConnected
        }
    }

    /// Has these parts of the recording written down.
    /// - language: empty: nobody knows which one it is
    func begin(_ viewModel: EditorViewModel, _ engine: SpeechEngine, language: String, terms: String,
               parts: [Passage]) {
        self.engine = engine
        viewModel.speech.start(engine: engine, language: language.isEmpty ? "auto" : language, terms: terms,
                               parts: parts)
    }
}

/// The tab for everything that comes from what is said: cutting by the text, subtitles, texts for YouTube. Until there
/// is a text, it is the page where it can be had.
struct InsTextPage: View {
    @Bindable var viewModel: EditorViewModel
    @Environment(InsTextState.self) private var state
    /// Here, so that it goes on while another section is open.
    @State private var writer = InsVideoTextsWriter()

    init(viewModel: EditorViewModel) {
        _viewModel = Bindable(wrappedValue: viewModel)
    }

    var body: some View {
        VStack(spacing: 0) {
            if isBeginning {
                InsScrollingPage { InsTranscribePage(viewModel: viewModel, state: state) }
            } else {
                head
                section
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .task { await state.findLanguages() }
        .onDisappear { writer.cancel() }
    }

    private var isBeginning: Bool {
        state.isAgain || viewModel.speech.isRunning || viewModel.speech.spoken == nil
    }

    private var head: some View {
        HStack(spacing: 8) {
            InsSegmentedPicker("Yazı", selection: $viewModel.textSection,
                               options: [(value: TextSection.text, label: String(localized: "Metin")),
                                         (value: TextSection.subtitles, label: String(localized: "Altyazı")),
                                         (value: TextSection.youtube, label: "YouTube")])
            more
        }
        .padding(.horizontal, 12)
        .padding(.top, 12)
    }

    private var more: some View {
        Menu {
            Button { SpokenCopy.copyAll(viewModel) } label: {
                Label("Tüm Metni Kopyala", systemImage: "doc.on.doc")
            }
            Divider()
            Button { state.isAgain = true } label: {
                Label("Yeniden Yazıya Dök…", systemImage: "mic")
            }
            if WiroAccount.shared.isConnected {
                Button { WiroAccount.shared.disconnect() } label: {
                    Label("Wiro Bağlantısını Kaldır", systemImage: "rectangle.portrait.and.arrow.right")
                }
            }
        } label: {
            Label("Diğer", systemImage: "ellipsis.circle")
                .labelStyle(.iconOnly)
                .font(.system(size: 14))
        }
        .menuStyle(.button)
        .buttonStyle(.borderless)
        .menuIndicator(.hidden)
        .fixedSize()
        .help("Diğer")
    }

    @ViewBuilder
    private var section: some View {
        switch viewModel.textSection {
        case .text:
            SpokenPane(viewModel: viewModel) { complete() }
        case .subtitles:
            InsScrollingPage { InsSubtitlesPage(viewModel: viewModel) }
        case .youtube:
            InsScrollingPage { InsVideoTextsPage(viewModel: viewModel, writer: writer) }
        }
    }

    /// What is missing in the text, from whoever has written the rest and in the same language: two languages would not
    /// become one text. If that is not possible now, only the page for the beginning opens.
    private func complete() {
        state.isAgain = true
        guard let made = viewModel.speech.spoken?.transcript, let engine = SpeechEngine(rawValue: made.engine),
              state.canUse(engine, for: made.language) else { return }
        state.begin(viewModel, engine, language: made.language, terms: SpeechSettings.terms,
                    parts: viewModel.speech.missing)
    }
}
