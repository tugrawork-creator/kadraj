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

    private var markedItems: [Bool] {
        guard let marked, let spoken = speech.spoken else { return [] }
        return spoken.items.indices.map { marked.has($0) }
    }

    /// How long the video is without the chosen items of the text, seconds; 0: nothing would be left.
    func duration(without chosen: [Bool]) -> Double {
        guard let spoken = speech.spoken, chosen.count == spoken.items.count else { return outputDuration }
        return TimeMap(clips: spoken.cut(project.clips, chosen)).outputDuration
    }

    /// How long it is after the Delete key
    var durationWithoutMarked: Double {
        guard marked != nil, let spoken = speech.spoken else { return outputDuration }
        guard isMarkedCut else { return duration(without: markedItems) }
        return TimeMap(clips: spoken.restore(project.clips, markedItems)).outputDuration
    }

    /// The Delete key: what is marked goes out of the video, or comes back if it is out already. It stays marked.
    func cutMarked() {
        guard marked != nil, let spoken = speech.spoken else { return }
        let chosen = markedItems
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
        /// For each item of the text whether it is a pause that the video has and that somebody has listened to. Where
        /// nobody has, anything may be said.
        var silent: [Bool] = []
        var pauses = 0
        /// How much shorter the video is without them, seconds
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
    @ObservationIgnored private var seenClips: [ClipSegment] = []
    @ObservationIgnored private var found = Findings()
    /// For this choice; nil: something else has been found since then.
    @ObservationIgnored private var doomedFor: Choice?
    @ObservationIgnored private var doomedItems: [Bool] = []
    /// How long the video is without them
    @ObservationIgnored private var remaining = 0.0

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
    func findings(in editor: EditorViewModel) -> Findings {
        let text = editor.speech.spoken, kept = editor.speech.kept, texts = editor.speech.texts
        let clips = editor.project.clips
        let isOther = text !== seenText || kept != seenKept || texts != seenTexts
        guard isOther || clips != seenClips else { return found }
        seenText = text
        seenKept = kept
        seenTexts = texts
        seenClips = clips
        doomedFor = nil
        guard let spoken = text else {
            found = Findings()
            return found
        }
        if isOther {
            found.fillers = Fillers.find(in: texts, language: spoken.transcript.language,
                                         counts: spoken.words(in: kept))
            found.silent = zip(spoken.items, kept).map { item, isKept in
                isKept && item.isPause && Self.wasHeard(item, spoken.transcript.covered)
            }
            found.pauses = found.silent.reduce(0) { $0 + ($1 ? 1 : 0) }
        }
        // The same words may be said faster now.
        found.silence = editor.outputDuration - editor.duration(without: found.silent)
        return found
    }

    private static func wasHeard(_ item: SpokenItem, _ covered: [Passage]) -> Bool {
        let unknown = Passage.without([Passage(start: item.from, end: item.to)], covered)
        return unknown.reduce(0) { $0 + $1.length } < 0.1
    }

    /// For each item of the text whether it is chosen to go
    func doomed(in editor: EditorViewModel) -> [Bool] {
        let chosen = choice, found = findings(in: editor)
        guard let spoken = editor.speech.spoken else { return [] }
        if doomedFor == chosen { return doomedItems }
        var items = [Bool](repeating: false, count: spoken.items.count)
        for filler in found.fillers where isChosen(filler) {
            for word in filler.places {
                for i in spoken.places[word]...spoken.places[word + filler.length - 1] { items[i] = true }
            }
        }
        if chosen.takesSilence {
            for i in items.indices where found.silent[i] { items[i] = true }
        }
        doomedFor = chosen
        doomedItems = items
        remaining = editor.duration(without: items)
        return items
    }

    /// How long the video is without all that, seconds; 0: nothing would be left.
    func duration(in editor: EditorViewModel) -> Double {
        _ = doomed(in: editor)
        return remaining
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
