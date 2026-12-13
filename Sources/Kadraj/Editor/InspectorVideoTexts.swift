import SwiftUI
import AppKit

/// Has the texts for YouTube written. It is kept by the editor, so that it goes on while something else is shown.
@MainActor
@Observable
final class InsVideoTextsWriter {
    private(set) var cause = SpeechFailure.Cause.other
    /// The user has gone to wiro.ai to pay in because of it.
    var isPaying = false
    private var trouble: String?
    /// The key that the last attempt was made with
    private var used: WiroKey?
    private var job: Task<Void, Never>?

    var isWriting: Bool { job != nil }

    /// For the user: why the last attempt has led to nothing. Another key may fare better.
    var problem: String? { used == WiroAccount.shared.known ? trouble : nil }

    func write(for viewModel: EditorViewModel) {
        guard job == nil, let spoken = viewModel.speech.spoken else { return }
        let lines = Suggestions.lines(of: viewModel.project, spoken)
        guard !lines.isEmpty else { return }
        let duration = viewModel.outputDuration, language = spoken.transcript.language
        trouble = nil
        used = nil
        isPaying = false
        WiroAccount.shared.notice = nil
        job = Task {
            do {
                // The one that is connected now: another one may be when the answer is there.
                let key = try await WiroAccount.shared.key()
                if Task.isCancelled { return }
                used = key
                let made = try await Suggestions.run(lines, duration: duration, language: language, key: key)
                if Task.isCancelled { return }
                viewModel.update("YouTube Metinleri", coalesce: false) { $0.videoTexts = made }
                WiroAccount.shared.wasUsed()
            } catch {
                if Task.isCancelled { return }
                tell(error)
            }
            job = nil
        }
    }

    /// Whatever still comes of it is not wanted any more.
    func cancel() {
        job?.cancel()
        job = nil
    }

    private func tell(_ error: Error) {
        WiroAccount.shared.wasUsed()
        guard let failure = error as? SpeechFailure else {
            cause = .other
            trouble = String(localized: "Öneri yazılamadı.") + " " + error.localizedDescription
            return
        }
        cause = failure.cause
        trouble = failure.message + SpeechFormat.spent(failure.cost)
    }
}

/// Title, description and chapters for YouTube, made from the text when the user asks for them.
struct InsVideoTextsPage: View {
    let viewModel: EditorViewModel
    let writer: InsVideoTextsWriter

    var body: some View {
        let isConnected = WiroAccount.shared.isConnected
        VStack(alignment: .leading, spacing: 18) {
            InsSection("YouTube Metinleri", systemImage: "wand.and.stars") {
                Text("Videoda anlattıklarından başlık, açıklama ve bölüm önerileri çıkarır.")
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                if writer.isWriting {
                    writing
                } else {
                    if let problem = writer.problem {
                        InsTrouble(message: problem, cause: writer.cause, isPaying: Bindable(writer).isPaying)
                    }
                    InsWiroNotice()
                    if isConnected { order }
                }
            }
            if !isConnected, !writer.isWriting {
                InsWiroSection()
            }
            if let texts = viewModel.project.videoTexts {
                InsVideoTextsSections(texts: texts, map: viewModel.timeMap)
            }
        }
    }

    @ViewBuilder
    private var writing: some View {
        InsWorkRow(title: "Yazılıyor…")
        Button { writer.cancel() } label: {
            Label("Vazgeç", systemImage: "xmark")
        }
        .buttonStyle(InsActionButtonStyle())
    }

    @ViewBuilder
    private var order: some View {
        let lines = viewModel.speech.spoken.map { Suggestions.lines(of: viewModel.project, $0) } ?? []
        Button { writer.write(for: viewModel) } label: {
            Label(viewModel.project.videoTexts == nil ? "Öneri Yaz" : "Yeniden Yaz", systemImage: "wand.and.stars")
        }
        .buttonStyle(InsActionButtonStyle(isMain: true))
        .disabled(lines.isEmpty)
        if lines.isEmpty {
            InsFootnote("Videoda söz kalmadı.")
        } else {
            let cost = SpeechFormat.dollars(Suggestions.cost(of: lines))
            InsFootnote("Önerileri Wiro üzerinden bir OpenAI modeli yazar. Bunun için videonun metni Wiro'ya gider ve oradaki iş kaydında kalır. En yüksek tutarı: \(cost), kendi Wiro hesabından.")
        }
    }
}

// MARK: - What was written

/// The texts belong to the suggestion: they can be marked and copied, but whoever changes them does so at YouTube.
private struct InsVideoTextsSections: View {
    let texts: VideoTexts
    let map: TimeMap

    var body: some View {
        let titles = Array(texts.titles.prefix(Suggestions.mostTitles))
        let description = texts.fullDescription(in: map)
        VStack(alignment: .leading, spacing: 18) {
            if !titles.isEmpty {
                InsSection("Başlık Önerileri", systemImage: "textformat") { list(titles) }
            }
            if !description.isEmpty {
                InsSection("Açıklama", systemImage: "text.alignleft") { whole(description) }
            }
        }
    }

    private func list(_ titles: [String]) -> some View {
        VStack(alignment: .leading, spacing: 9) {
            ForEach(titles.indices, id: \.self) { i in
                HStack(alignment: .firstTextBaseline, spacing: 6) {
                    written(titles[i])
                    InsCopyButton(text: titles[i], isBrief: true)
                }
            }
        }
    }

    @ViewBuilder
    private func whole(_ description: String) -> some View {
        written(description)
        InsCopyButton(text: description, isBrief: false)
        if !texts.chapters(in: map).isEmpty {
            InsFootnote("Bölüm süreleri kurgunun şimdiki hâline göredir. Bir yeri kesersen kendiliğinden güncellenir.")
        }
    }

    private func written(_ text: String) -> some View {
        Text(verbatim: text)
            .font(.system(size: 12))
            .textSelection(.enabled)
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
    }
}

/// Copies a text, and says so for a moment.
private struct InsCopyButton: View {
    let text: String
    /// Only the sign, for a place beside the text
    let isBrief: Bool
    @State private var copies = 0
    @State private var isCopied = false

    var body: some View {
        Group {
            if isBrief {
                button
                    .labelStyle(.iconOnly)
                    .buttonStyle(.borderless)
                    .help("Kopyala")
            } else {
                button
                    .buttonStyle(InsActionButtonStyle())
            }
        }
        .task(id: copies) {
            guard isCopied else { return }
            try? await Task.sleep(for: .seconds(1.8))
            if !Task.isCancelled { isCopied = false }
        }
    }

    private var button: some View {
        Button {
            NSPasteboard.general.clearContents()
            guard NSPasteboard.general.setString(text, forType: .string) else { return }
            isCopied = true
            copies += 1
        } label: {
            Label(isCopied ? "Kopyalandı" : "Kopyala", systemImage: isCopied ? "checkmark" : "doc.on.doc")
        }
    }
}
