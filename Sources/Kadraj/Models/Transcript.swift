import Foundation

/// One spoken word. Times are SOURCE seconds.
struct SpokenWord: Hashable {
    var text: String
    var start: Double
    var end: Double
    /// What has to go with the word when it is cut out: up to the quietest moment beside it.
    var from: Double?
    var to: Double?
    /// Only while a transcript is made: the number of its sentence
    var sentence = 0

    var middle: Double { (start + end) / 2 }
}

extension SpokenWord: Codable {
    private enum CodingKeys: String, CodingKey { case text, start, end, from, to }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(text: try c.decode(String.self, forKey: .text), start: try c.number(.start), end: try c.number(.end),
                  from: try? c.number(.from), to: try? c.number(.to))
    }
}

struct SpokenSentence: Codable, Hashable {
    var words: [SpokenWord] = []
}

extension SpokenSentence {
    init(from decoder: Decoder) throws {
        self.init(words: try decoder.container(keyedBy: CodingKeys.self).elements(.words))
    }
}

/// A part of the recording, SOURCE seconds.
struct Passage: Codable, Hashable {
    var start: Double
    var end: Double

    var length: Double { end - start }
}

extension Passage {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(start: try c.number(.start), end: try c.number(.end))
    }

    /// The parts of the recording that the video has. Clips that follow each other are one part.
    static func of(_ clips: [ClipSegment]) -> [Passage] {
        joined(clips.filter { $0.sourceEnd > $0.sourceStart }.map { Passage(start: $0.sourceStart, end: $0.sourceEnd) })
    }

    /// In order, and as few as possible
    static func joined(_ parts: [Passage]) -> [Passage] {
        var result: [Passage] = []
        for part in parts.sorted(by: { $0.start < $1.start }) {
            if let last = result.last, part.start <= last.end + 0.001 {
                result[result.count - 1].end = max(last.end, part.end)
            } else {
                result.append(part)
            }
        }
        return result
    }

    /// What the first ones have and the others (in order, not overlapping) do not.
    static func without(_ parts: [Passage], _ others: [Passage]) -> [Passage] {
        var result: [Passage] = []
        for part in parts {
            var at = part.start
            for other in others where other.end > at && other.start < part.end {
                if other.start > at { result.append(Passage(start: at, end: other.start)) }
                at = other.end
            }
            if at < part.end { result.append(Passage(start: at, end: part.end)) }
        }
        return result
    }
}

/// What is said in a recording, as it was recognized (transcript.json). It is written once and never changed: the project
/// says what was heard wrongly (`Project.corrections`) and which parts the video has (`Project.clips`).
struct Transcript: Hashable {
    /// "tr", "en" ...; empty: nobody knows
    var language = ""
    /// Who wrote it down: "wiro", "mac" (see SpeechEngine)
    var engine = ""
    /// What was listened to. Parts that had been cut out of the video may be missing.
    var covered: [Passage] = []
    private(set) var sentences: [SpokenSentence] = []

    /// All words in a row.
    private(set) var words: [SpokenWord] = []
    /// The number of the first word of each sentence, and at the end the number of words.
    private(set) var firsts = [0]

    init(language: String = "", engine: String = "", covered: [Passage] = [], sentences: [SpokenSentence] = []) {
        self.language = language
        self.engine = engine
        self.covered = covered
        fill(with: sentences)
    }

    /// Puts everything in order: no empty words, nothing that ends before it begins or begins before the one ahead of it.
    private mutating func fill(with all: [SpokenSentence]) {
        var last = 0.0
        sentences = []
        words = []
        firsts = []
        for sentence in all {
            var tidy: [SpokenWord] = []
            for var word in sentence.words where (word.start + word.end).isFinite {
                word.text = Self.clean(word.text)
                if word.text.isEmpty { continue }
                word.start = max(word.start, last)
                word.end = max(word.end, word.start)
                last = word.start
                tidy.append(word)
            }
            if tidy.isEmpty { continue }
            firsts.append(words.count)
            words += tidy
            sentences.append(SpokenSentence(words: tidy))
        }
        firsts.append(words.count)
    }

    /// Takes over what an older transcript has in parts that nobody listened to this time: what was cut out of the video
    /// before can still be put back word by word.
    mutating func complete(with old: Transcript) {
        if language.isEmpty { language = old.language }
        if old.language != language, !old.language.isEmpty { return }
        var own = sentences, added: [SpokenSentence] = []
        for sentence in old.sentences {
            var isNew = true
            for word in sentence.words {
                if covered.contains(where: { word.middle >= $0.start && word.middle < $0.end }) {
                    isNew = true
                } else if let around = own.firstIndex(where: {
                    $0.words[0].start <= word.start && word.start < $0.words[$0.words.count - 1].start
                }) {
                    let place = own[around].words.firstIndex { $0.start > word.start } ?? own[around].words.count
                    own[around].words.insert(word, at: place)
                    isNew = true
                } else {
                    // A sentence that was heard across a cut ends where the new text begins.
                    if !isNew, let last = added.last?.words.last?.start,
                       own.contains(where: { $0.words[0].start > last && $0.words[0].start <= word.start }) {
                        isNew = true
                    }
                    if isNew { added.append(SpokenSentence()) }
                    isNew = false
                    added[added.count - 1].words.append(word)
                }
            }
        }
        covered = Passage.joined(covered + old.covered)
        fill(with: (own + added).ordered { $0.words[0].start })
    }

    /// White space and characters that are none, as Windows sees them
    private static func isGap(_ c: UInt16) -> Bool {
        switch c {
        case 0...0x20, 0x7F...0xA0, 0x1680, 0x2000...0x200A, 0x2028, 0x2029, 0x202F, 0x205F, 0x3000: return true
        default: return false
        }
    }

    /// One line, one space between words, letters with their marks as one character.
    static func clean(_ text: String) -> String {
        let words = text.precomposedStringWithCanonicalMapping.utf16.split(whereSeparator: isGap)
        return words.map { String(units: $0) }.joined(separator: " ")
    }

    /// The sentence that the word belongs to.
    func sentence(of word: Int) -> Int {
        var low = 0, high = firsts.count
        while low < high {
            let middle = (low + high) / 2
            if firsts[middle] <= word { low = middle + 1 } else { high = middle }
        }
        return low - 1
    }
}

extension Transcript: Codable {
    private enum CodingKeys: String, CodingKey { case formatVersion, language, engine, covered, sentences }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(language: c.value(.language, or: ""), engine: c.value(.engine, or: ""), covered: c.elements(.covered),
                  sentences: c.elements(.sentences))
    }

    func encode(to encoder: Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(1, forKey: .formatVersion)
        try c.encode(language, forKey: .language)
        try c.encode(engine, forKey: .engine)
        try c.encode(covered, forKey: .covered)
        try c.encode(sentences, forKey: .sentences)
    }

    /// nil: the recording has not been written down yet, or the file is damaged.
    /// - isBusy: there is one, but it cannot be opened right now
    static func load(from file: URL, isBusy: inout Bool) -> Transcript? {
        guard let data = try? Data(contentsOf: file) else {
            isBusy = FileManager.default.fileExists(atPath: file.path(percentEncoded: false))
            return nil
        }
        isBusy = false
        return try? JSONDecoder().decode(Transcript.self, from: data)
    }

    func save(to file: URL) throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        try encoder.encode(self).write(to: file, options: .atomic)
    }
}

extension Array {
    /// Equal ones stay in their order, which `sorted` does not promise.
    func ordered(by value: (Element) -> Double) -> [Element] {
        let values = map(value)
        return indices.sorted { values[$0] != values[$1] ? values[$0] < values[$1] : $0 < $1 }.map { self[$0] }
    }
}
