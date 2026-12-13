import AppKit
import Observation

/// The pages of the tab "Yazı".
enum TextSection: String, CaseIterable { case text, subtitles, youtube }

/// Words and pauses that follow each other in the text: numbers of `SpokenText.items`.
struct ItemRange: Hashable {
    let first: Int
    let last: Int

    init(_ a: Int, _ b: Int) {
        first = min(a, b)
        last = max(a, b)
    }

    func has(_ item: Int) -> Bool { item >= first && item <= last }
}

/// Words that somebody is writing anew, in the field below the text.
struct SpokenCorrection: Hashable {
    let text: SpokenText
    /// Numbers of words, not of items
    let words: ClosedRange<Int>
    var draft: String
}

/// Editing the video by what is said in it. Cutting words out is cutting the timeline, nothing else.
extension EditorViewModel {
    /// Whoever wants to change more than a long sentence would not find it again in the field.
    private static let mostCorrected = 40

    /// The video has nothing of what is marked: it can be put back.
    var isMarkedCut: Bool {
        guard let marked else { return false }
        return !speech.kept[marked.first...marked.last].contains(true)
    }

    /// The numbers of the words that are marked; nil: nothing is, or only a pause.
    var markedWords: ClosedRange<Int>? {
        guard let marked, let spoken = speech.spoken else { return nil }
        let chosen = spoken.items[marked.first...marked.last]
        guard let first = chosen.first(where: { !$0.isPause })?.word,
              let last = chosen.last(where: { !$0.isPause })?.word else { return nil }
        return first...last
    }

    var canCorrectMarked: Bool {
        guard let words = markedWords else { return false }
        return words.count <= Self.mostCorrected
    }

    /// The Delete key: what is marked goes out of the video, or comes back if it is out already. It stays marked.
    func cutMarked() {
        guard let marked, let spoken = speech.spoken else { return }
        let chosen: [Bool] = spoken.items.indices.map { marked.has($0) }
        guard isMarkedCut else {
            cutItems(chosen, name: "Sözleri Kes")
            return
        }
        update("Sözleri Geri Getir", coalesce: false) { $0.clips = spoken.restore($0.clips, chosen) }
    }

    /// - chosen: for each item of the text whether it shall go
    func cutItems(_ chosen: [Bool], name: LocalizedStringResource) {
        guard let spoken = speech.spoken, chosen.count == spoken.items.count else { return }
        let clips = spoken.cut(project.clips, chosen)
        guard !clips.isEmpty else {
            NSSound.beep()   // nothing would be left
            return
        }
        update(name, coalesce: false) { $0.clips = clips }
    }

    /// Another text for words that were heard wrongly, or none. Neither the times nor the cuts change.
    /// - first, last: numbers of words, not of items
    func correctText(first: Int, last: Int, text: String) {
        guard let spoken = speech.spoken, first >= 0, first <= last, last < spoken.words.count else { return }
        update("Metni Düzelt", coalesce: false) {
            $0.corrections = spoken.correct($0.corrections, first...last, text)
        }
    }

    /// Opens the field below the text with the words that are marked; nothing if it is open already.
    func beginCorrecting() {
        guard speech.correction == nil, canCorrectMarked, let spoken = speech.spoken, let words = markedWords
        else { return }
        pause()
        speech.correction = SpokenCorrection(text: spoken, words: words,
                                             draft: SpokenCopy.plain(speech, words, onlyKept: false))
    }

    /// Takes what was written in the field. Everything that ends the writing comes here, only Escape does not.
    func finishCorrecting() {
        guard let correction = speech.correction else { return }
        speech.correction = nil
        // In another text the numbers would mean other words.
        guard correction.text === speech.spoken else { return }
        correctText(first: correction.words.lowerBound, last: correction.words.upperBound, text: correction.draft)
    }
}

/// What could go at once: sounds, empty words and long pauses that the video still has, and which of them are chosen
/// for it.
@MainActor
@Observable
final class SpokenCleaning {
    struct Findings {
        var fillers: [Filler] = []
        var pauses = 0
        /// How long the pauses are altogether, seconds
        var silence = 0.0
    }

    private struct Choice: Hashable {
        /// All sounds are chosen from the beginning and no words, for these may mean something. Here are those that
        /// somebody has chosen otherwise.
        var exceptions: Set<String> = []
        var takesSilence = false
    }

    private var choice = Choice()

    @ObservationIgnored private var seenText: SpokenText?
    @ObservationIgnored private var seenKept: [Bool] = []
    @ObservationIgnored private var seenTexts: [String] = []
    @ObservationIgnored private var found = Findings()
    /// For this choice; nil: something else has been found since then.
    @ObservationIgnored private var doomedFor: Choice?
    @ObservationIgnored private var doomedItems: [Bool] = []

    var takesSilence: Bool {
        get { choice.takesSilence }
        set { choice.takesSilence = newValue }
    }

    func isChosen(_ filler: Filler) -> Bool {
        filler.isSound != choice.exceptions.contains(filler.key)
    }

    func choose(_ filler: Filler, _ isOn: Bool) {
        guard isOn != filler.isSound else {
            choice.exceptions.remove(filler.key)
            return
        }
        choice.exceptions.insert(filler.key)
    }

    /// This is asked for whenever something of the project changes, but finding it takes a while.
    func findings(in speech: Transcription) -> Findings {
        let text = speech.spoken, kept = speech.kept, texts = speech.texts
        guard text !== seenText || kept != seenKept || texts != seenTexts else { return found }
        seenText = text
        seenKept = kept
        seenTexts = texts
        doomedFor = nil
        found = Findings()
        guard let spoken = text else { return found }
        found.fillers = Fillers.find(in: texts, language: spoken.transcript.language, counts: spoken.words(in: kept))
        for (item, isKept) in zip(spoken.items, kept) where isKept && item.isPause {
            found.pauses += 1
            found.silence += item.length
        }
        return found
    }

    /// For each item of the text whether it is chosen to go
    func doomed(in speech: Transcription) -> [Bool] {
        let chosen = choice, fillers = findings(in: speech).fillers
        guard let spoken = speech.spoken else { return [] }
        if doomedFor == chosen { return doomedItems }
        var items = [Bool](repeating: false, count: spoken.items.count)
        for filler in fillers where isChosen(filler) {
            for word in filler.places {
                for i in spoken.places[word]...spoken.places[word + filler.length - 1] { items[i] = true }
            }
        }
        if chosen.takesSilence {
            for i in items.indices where spoken.items[i].isPause && seenKept[i] { items[i] = true }
        }
        doomedFor = chosen
        doomedItems = items
        return items
    }

    /// How long that is altogether, seconds
    func length(in speech: Transcription) -> Double {
        guard let spoken = speech.spoken else { return 0 }
        var length = 0.0
        for (item, isDoomed) in zip(spoken.items, doomed(in: speech)) where isDoomed { length += item.length }
        return length
    }
}

extension Filler {
    /// The same for "ıı" and "ıııı", and for nothing else in a text
    fileprivate var key: String {
        guard isSound else { return name }
        var units: Units = []
        for unit in name.utf16 where unit != units.last { units.append(unit) }
        return String(units: units)
    }
}
