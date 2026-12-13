import SwiftUI

/// What the tab "Yazı" has to know as long as the editor is open, whichever tab is shown.
@MainActor
@Observable
final class InsTextState {
    /// The page for the beginning, although there is a text
    private(set) var isAgain = false
    /// What is missing in the text is wanted, and not another text.
    private var isCompleting = false
    /// What was chosen for the text that is wanted now, also if somebody looks at something else meanwhile or asks
    /// another one to write it down; nil: nothing yet
    var language: String?
    /// What the recognition of this Mac knows. Empty: there is none; nil: not known yet
    private(set) var macLanguages: [InsLanguage]?

    func findLanguages() async {
        guard macLanguages == nil else { return }
        let codes = await AppleSpeech.languages()
        if !Task.isCancelled { macLanguages = InsLanguage.list(codes) }
    }

    /// Whether it can write down this language now, without anything that the user has to do first.
    private func canUse(_ engine: SpeechEngine, for language: String) -> Bool {
        switch engine {
        case .mac: return macLanguages?.contains(where: { $0.code == language }) == true
        case .wiro: return WiroAccount.shared.isConnected
        }
    }

    /// Only the missing parts are written down, by whoever has written the rest and in its language: two languages
    /// would not become one text.
    func completes(_ speech: Transcription) -> Bool {
        isCompleting && speech.spoken != nil && !speech.missing.isEmpty
    }

    // MARK: Which page

    /// The page for the beginning, where another text can be had
    func beginAgain(_ speech: Transcription) {
        isAgain = true
        guard !speech.isRunning else { return }
        isCompleting = false
        language = nil
    }

    /// Back to the text. What is being written down goes on.
    func leave(_ speech: Transcription) {
        isAgain = false
        if !speech.isRunning { isCompleting = false }
    }

    /// Whoever went back to the text meanwhile shall hear why nothing has come.
    func showProblem() { isAgain = true }

    /// There is a new text.
    func showText() {
        isAgain = false
        isCompleting = false
        language = nil
    }

    // MARK: Writing it down

    /// What is missing in the text. If that is not possible right now, only the page for the beginning opens.
    func complete(_ viewModel: EditorViewModel) {
        isAgain = true
        isCompleting = true
        guard let made = viewModel.speech.spoken?.transcript, let engine = SpeechEngine(rawValue: made.engine),
              canUse(engine, for: made.language) else { return }
        begin(viewModel, engine, language: made.language, terms: SpeechSettings.terms, parts: viewModel.speech.missing)
    }

    /// Has these parts of the recording written down.
    /// - language: empty: nobody knows which one it is
    func begin(_ viewModel: EditorViewModel, _ engine: SpeechEngine, language: String, terms: String,
               parts: [Passage]) {
        viewModel.speech.start(engine: engine, language: language.isEmpty ? "auto" : language, terms: terms,
                               parts: parts)
    }
}

/// What can happen to the speech while somebody looks at something else
struct InsSpeechNews: Equatable {
    let text: SpokenText?
    let isRunning: Bool
}

/// The tab for everything that comes from what is said: cutting by the text, subtitles, texts for YouTube. Until there
/// is a text, it is the page where it can be had.
struct InsTextPage: View {
    @Bindable var viewModel: EditorViewModel
    @Environment(InsTextState.self) private var state

    init(viewModel: EditorViewModel) {
        _viewModel = Bindable(wrappedValue: viewModel)
    }

    var body: some View {
        VStack(spacing: 0) {
            if state.isAgain || viewModel.speech.spoken == nil {
                InsTranscribePage(viewModel: viewModel, state: state)
            } else {
                head
                section
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .task { await state.findLanguages() }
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
            Button { state.beginAgain(viewModel.speech) } label: {
                Label("Yeniden Yazıya Dök…", systemImage: "mic")
            }
            if WiroAccount.shared.isConnected {
                Button { insDisconnect() } label: {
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
            SpokenPane(viewModel: viewModel) { state.complete(viewModel) }
        case .subtitles:
            InsScrollingPage { InsSubtitlesPage(viewModel: viewModel) }
        case .youtube:
            InsScrollingPage { InsVideoTextsPage(viewModel: viewModel, writer: viewModel.videoTextsWriter) }
        }
    }
}
