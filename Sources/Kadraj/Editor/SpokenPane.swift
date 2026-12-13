import SwiftUI
import AppKit

/// The text of the recording with what can be done with it: cutting, putting back, correcting, cleaning up. Fills its
/// place and scrolls by itself.
struct SpokenPane: View {
    let viewModel: EditorViewModel
    /// The parts that nobody has listened to shall be written down too.
    let complete: () -> Void

    var body: some View {
        VStack(spacing: 0) {
            SpokenList(viewModel: viewModel) {
                SpokenHead(viewModel: viewModel, complete: complete)
            }
            Divider()
            SpokenFoot(viewModel: viewModel)
        }
        .onDisappear {
            viewModel.finishCorrecting()
            // The Delete key must not mean what nobody sees.
            viewModel.marked = nil
        }
    }
}

// MARK: - Above the text

/// Scrolls with the text: news about it, and what can be done with all of it at once.
private struct SpokenHead: View {
    let viewModel: EditorViewModel
    let complete: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            SpokenNews(speech: viewModel.speech)
            SpokenMissing(speech: viewModel.speech, complete: complete)
            SpokenCleaner(viewModel: viewModel)
        }
        .padding(.horizontal, 12)
        .padding(.top, 12)
        .padding(.bottom, 14)
    }
}

extension View {
    /// The surface that the sections of the other tabs have
    fileprivate func spokenCard() -> some View {
        let shape = RoundedRectangle(cornerRadius: 10, style: .continuous)
        return self
            .font(.system(size: 12))
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(shape.fill(Color.primary.opacity(0.045)))
            .overlay(shape.strokeBorder(Color.primary.opacity(0.07), lineWidth: 1))
    }
}

/// A text has just been made.
private struct SpokenNews: View {
    let speech: Transcription

    var body: some View {
        if let news = speech.news {
            HStack(alignment: .firstTextBaseline, spacing: 8) {
                Image(systemName: "checkmark")
                    .fontWeight(.semibold)
                    .foregroundStyle(.green)
                Text(verbatim: news)
                    .fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 0)
                Button { speech.news = nil } label: {
                    Label("Kapat", systemImage: "xmark")
                        .labelStyle(.iconOnly)
                        .font(.system(size: 10, weight: .semibold))
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .foregroundStyle(.secondary)
                .help("Kapat")
            }
            .spokenCard()
        }
    }
}

/// The video has parts that the text does not know.
private struct SpokenMissing: View {
    let speech: Transcription
    let complete: () -> Void

    var body: some View {
        let missing = speech.missing
        if !missing.isEmpty {
            VStack(alignment: .leading, spacing: 10) {
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Image(systemName: "info.circle")
                        .foregroundStyle(.secondary)
                    Text(verbatim: sentence(missing))
                        .fixedSize(horizontal: false, vertical: true)
                }
                Button { complete() } label: {
                    Label("Eksikleri Yazıya Dök", systemImage: "plus")
                }
                .buttonStyle(InsActionButtonStyle())
            }
            .spokenCard()
        }
    }

    private func sentence(_ missing: [Passage]) -> String {
        let seconds: Double = missing.reduce(0) { $0 + $1.length }
        let length = SpeechFormat.roughly(seconds)
        // This Mac does it for nothing.
        guard speech.spoken?.transcript.engine == SpeechEngine.wiro.rawValue else {
            return String(localized: "Videonun bir bölümü (\(length)) henüz yazıya dökülmedi.")
        }
        let cost = SpeechFormat.dollars(TranscriptMaker.cost(of: missing))
        return String(localized: """
            Videonun bir bölümü (\(length)) henüz yazıya dökülmedi. Yaklaşık tutarı: \(cost).
            """)
    }
}

/// Sounds, empty words and long pauses that can be cut out together
private struct SpokenCleaner: View {
    let viewModel: EditorViewModel

    var body: some View {
        let found = viewModel.speech.cleaning.findings(in: viewModel)
        if !found.fillers.isEmpty || found.pauses > 0 {
            InsSection("Temizle", systemImage: "wand.and.stars") {
                SpokenFlow {
                    ForEach(found.fillers, id: \.name) { filler in
                        chip(for: filler)
                    }
                    if found.pauses > 0 { silence(found) }
                }
                button
            }
        }
    }

    private func chip(for filler: Filler) -> some View {
        let cleaning = viewModel.speech.cleaning, isOn = cleaning.isChosen(filler)
        return SpokenChip(title: String(localized: "\(filler.name) · \(filler.places.count)"), isOn: isOn) {
            cleaning.choose(filler, !isOn)
        }
    }

    private func silence(_ found: SpokenCleaning.Findings) -> some View {
        let cleaning = viewModel.speech.cleaning, length = SpeechFormat.length(found.silence)
        return SpokenChip(title: String(localized: "Sessizlik · \(found.pauses)"), isOn: cleaning.takesSilence) {
            cleaning.takesSilence.toggle()
        }
        .help(String(localized: """
            Bir saniyeden uzun duraklamalar, toplam \(length). O sırada ekranda bir şey oluyorsa o da gider.
            """))
    }

    private var button: some View {
        let cleaning = viewModel.speech.cleaning, after = cleaning.duration(in: viewModel)
        let seconds = viewModel.outputDuration - after, length = SpeechFormat.length(seconds)
        let title = seconds > 0
            ? String(localized: "Seçilenleri Kes (\(length))") : String(localized: "Seçilenleri Kes")
        let help: LocalizedStringKey = seconds > 0 && after <= 0
            ? "Videoda en az bir bölüm kalmalı." : "Seçtiklerini videodan çıkarır. Tek adımda geri alabilirsin."
        return Button {
            // First what is being corrected: it may be a filler that was none.
            viewModel.finishCorrecting()
            viewModel.marked = nil
            viewModel.cutItems(cleaning.doomed(in: viewModel), name: "Metni Temizle")
        } label: {
            Label(title, systemImage: "scissors")
        }
        .buttonStyle(InsActionButtonStyle())
        .disabled(seconds <= 0 || after <= 0)
        .help(help)
    }
}

/// Something that can be chosen or left out
private struct SpokenChip: View {
    let title: String
    let isOn: Bool
    let toggle: () -> Void

    var body: some View {
        let ground = isOn ? Color.accentColor.opacity(0.16) : Color.primary.opacity(0.06)
        let edge = isOn ? Color.accentColor.opacity(0.9) : Color.primary.opacity(0.1)
        Button { toggle() } label: {
            Text(verbatim: title)
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(isOn ? Color.accentColor : Color.primary)
                .lineLimit(1)
                .padding(.horizontal, 10)
                .padding(.vertical, 4)
                .background(Capsule().fill(ground))
                .overlay(Capsule().strokeBorder(edge, lineWidth: isOn ? 1.5 : 1))
                .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(isOn ? [.isSelected] : [])
    }
}

/// Puts the chips side by side, in as many lines as they need.
private struct SpokenFlow: SwiftUI.Layout {
    private static let gap: CGFloat = 6

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        places(of: subviews, proposal).reduce(CGRect.zero) { $0.union($1) }.size
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        for (subview, place) in zip(subviews, places(of: subviews, proposal)) {
            subview.place(at: CGPoint(x: bounds.minX + place.minX, y: bounds.minY + place.minY),
                          proposal: ProposedViewSize(place.size))
        }
    }

    /// From the top left corner
    private func places(of subviews: Subviews, _ proposal: ProposedViewSize) -> [CGRect] {
        let width = proposal.width ?? .infinity
        var places: [CGRect] = [], x: CGFloat = 0, y: CGFloat = 0, height: CGFloat = 0
        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x > 0, x + size.width > width {
                x = 0
                y += height + Self.gap
                height = 0
            }
            places.append(CGRect(x: x, y: y, width: size.width, height: size.height))
            x += size.width + Self.gap
            height = max(height, size.height)
        }
        return places
    }
}

// MARK: - Below the text

/// What is marked and what can be done with it, or the field in which it is written anew.
private struct SpokenFoot: View {
    let viewModel: EditorViewModel

    var body: some View {
        Group {
            if let correction = viewModel.speech.correction {
                SpokenWriting(viewModel: viewModel, correction: correction)
                    .id(correction.words)
            } else {
                SpokenTools(viewModel: viewModel)
            }
        }
        .padding(.leading, 14)
        .padding(.trailing, 12)
        .padding(.top, 10)
        .padding(.bottom, 11)
        .frame(minHeight: 51)
    }
}

private struct SpokenTools: View {
    let viewModel: EditorViewModel

    var body: some View {
        let after = viewModel.durationWithoutMarked
        HStack(spacing: 6) {
            Text(verbatim: about(after))
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: .leading)
            if viewModel.markedWords != nil { correct }
            if viewModel.marked != nil { cut(isPossible: after > 0) }
        }
    }

    /// - after: how long the video is after the Delete key. What counts is the video, not the recording: clips may be
    ///   faster, and something may be cut out already.
    private func about(_ after: Double) -> String {
        guard viewModel.marked != nil else {
            return String(localized: "Sözleri seç, Delete tuşuna bas: videodan çıkarlar.")
        }
        let length = SpeechFormat.length(abs(viewModel.outputDuration - after))
        guard let words = viewModel.markedWords else { return String(localized: "Sessizlik · \(length)") }
        return String(localized: "\(words.count) kelime") + " · " + length
    }

    private var correct: some View {
        let isPossible = viewModel.canCorrectMarked
        let help: LocalizedStringKey = isPossible
            ? "Yanlış duyulan sözleri düzelt. Video değişmez." : "Bir seferde en çok 40 kelime düzeltilebilir."
        return Button { viewModel.beginCorrecting() } label: {
            Label("Düzelt", systemImage: "pencil")
        }
        .buttonStyle(InsActionButtonStyle())
        .fixedSize()
        .disabled(!isPossible)
        .help(help)
    }

    private func cut(isPossible: Bool) -> some View {
        let isCut = viewModel.isMarkedCut
        let title: LocalizedStringKey = isCut ? "Geri Getir" : "Kes"
        let help: LocalizedStringKey = isCut ? "Seçili sözleri videoya geri koyar (Delete)"
            : isPossible ? "Seçili sözleri videodan çıkarır (Delete)" : "Videoda en az bir bölüm kalmalı."
        return Button { viewModel.cutMarked() } label: {
            Label(title, systemImage: isCut ? "arrow.uturn.backward" : "scissors")
        }
        .buttonStyle(InsActionButtonStyle())
        .fixedSize()
        .disabled(!isPossible)
        .help(help)
    }
}

/// Other words for those that are marked
private struct SpokenWriting: View {
    let viewModel: EditorViewModel
    let correction: SpokenCorrection

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 7, style: .continuous)
        HStack(alignment: .bottom, spacing: 6) {
            // This text cannot be seen. It gives the field as many lines as it needs.
            Text(verbatim: correction.draft.isEmpty ? " " : correction.draft)
                .font(.system(size: 13))
                .lineLimit(10)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.horizontal, 3)
                .frame(maxWidth: .infinity, alignment: .leading)
                .hidden()
                .overlay { SpokenField(viewModel: viewModel, correction: correction) }
                .padding(.horizontal, 6)
                .padding(.vertical, 6)
                .background(shape.fill(Color(nsColor: .textBackgroundColor)))
                .overlay(shape.strokeBorder(Color.accentColor.opacity(0.9), lineWidth: 1.5))
            Button { viewModel.finishCorrecting() } label: {
                Label("Kaydet", systemImage: "checkmark")
            }
            .buttonStyle(InsActionButtonStyle())
            .fixedSize()
        }
    }
}

/// Has the keys as soon as it is there. Return takes what was written, Escape leaves everything as it was.
private struct SpokenField: NSViewRepresentable {
    let viewModel: EditorViewModel
    let correction: SpokenCorrection

    func makeCoordinator() -> SpokenFieldTarget { SpokenFieldTarget(viewModel, correction.words) }

    func makeNSView(context: Context) -> SpokenTextField {
        let field = SpokenTextField(frame: .zero)
        field.stringValue = correction.draft
        if Letters.isFromRight(correction.text.transcript.language) { field.baseWritingDirection = .rightToLeft }
        field.delegate = context.coordinator
        return field
    }

    func updateNSView(_ field: SpokenTextField, context: Context) {
        if field.stringValue != correction.draft { field.stringValue = correction.draft }
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView field: SpokenTextField, context: Context) -> CGSize? {
        proposal.replacingUnspecifiedDimensions()
    }
}

private final class SpokenTextField: NSTextField {
    /// The one of the window may still know what was written into another field.
    private let steps = UndoManager()

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        isBezeled = false
        isBordered = false
        drawsBackground = false
        focusRingType = .none
        font = NSFont.systemFont(ofSize: 13)
        usesSingleLineMode = false
        lineBreakMode = .byWordWrapping
        maximumNumberOfLines = 0
        cell?.isScrollable = false
        cell?.wraps = true
        setAccessibilityLabel(String(localized: "Düzeltilmiş metin"))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    /// The text view that does the writing for this field asks here (NSTextViewDelegate).
    @objc(undoManagerForTextView:)
    func undoManager(for view: NSTextView) -> UndoManager? { steps }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        // SwiftUI is still busy with everything around it.
        Task { @MainActor [weak self] in
            guard let self, let window = self.window else { return }
            window.makeFirstResponder(self)
        }
    }

    override func viewWillMove(toWindow newWindow: NSWindow?) {
        // Otherwise the window would go on writing into a field that is not there any more.
        if newWindow == nil, currentEditor() != nil { window?.makeFirstResponder(nil) }
        super.viewWillMove(toWindow: newWindow)
    }
}

/// Hears what is typed into the field, and what ends it.
@MainActor
private final class SpokenFieldTarget: NSObject, NSTextFieldDelegate {
    private let viewModel: EditorViewModel
    private let words: ClosedRange<Int>

    init(_ viewModel: EditorViewModel, _ words: ClosedRange<Int>) {
        self.viewModel = viewModel
        self.words = words
        super.init()
    }

    /// False: it has been taken or given up already, and the field only goes on until the next picture.
    private var isOpen: Bool { viewModel.speech.correction?.words == words }

    func controlTextDidChange(_ obj: Notification) {
        guard isOpen, let field = obj.object as? NSTextField else { return }
        viewModel.speech.correction?.draft = field.stringValue
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy commandSelector: Selector) -> Bool {
        if commandSelector == #selector(NSResponder.insertNewline(_:)) {
            if isOpen { viewModel.finishCorrecting() }
            return true
        }
        if commandSelector == #selector(NSResponder.cancelOperation(_:)) {
            if isOpen { viewModel.speech.correction = nil }
            return true
        }
        return false
    }

    /// Whoever goes on to something else has finished with it.
    func controlTextDidEndEditing(_ obj: Notification) {
        Task { @MainActor [weak self] in
            guard let self, self.isOpen else { return }
            self.viewModel.finishCorrecting()
        }
    }
}

// MARK: - For other programs

@MainActor
enum SpokenCopy {
    /// Everything that is said in the video
    static func copyAll(_ viewModel: EditorViewModel) {
        viewModel.finishCorrecting()
        guard let spoken = viewModel.speech.spoken, !spoken.words.isEmpty else { return }
        copy(plain(viewModel.speech, 0...(spoken.words.count - 1), onlyKept: true))
    }

    /// False if no word is marked. What is cut out is copied only if there is nothing else.
    @discardableResult
    static func copyMarked(_ viewModel: EditorViewModel) -> Bool {
        guard let words = viewModel.markedWords else { return false }
        copy(plain(viewModel.speech, words, onlyKept: !viewModel.isMarkedCut))
        return true
    }

    private static func copy(_ text: String) {
        guard !text.isEmpty else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }

    /// - words: their numbers, not those of items
    /// - onlyKept: as the video has it: without the words that were cut out, and one line for each sentence
    static func plain(_ speech: Transcription, _ words: ClosedRange<Int>, onlyKept: Bool) -> String {
        guard let spoken = speech.spoken else { return "" }
        let texts: [String] = onlyKept ? spoken.shown(spoken.words(in: speech.kept), speech.texts) : speech.texts
        var all = "", before: String?, sentence = -1
        for word in words where !texts[word].isEmpty {
            let text = texts[word], now = spoken.transcript.sentence(of: word)
            if let before {
                if onlyKept, now != sentence {
                    all += "\n"
                } else if Letters.hasSpace(between: before, and: text) {
                    all += " "
                }
            }
            all += text
            before = text
            sentence = now
        }
        return all
    }
}
