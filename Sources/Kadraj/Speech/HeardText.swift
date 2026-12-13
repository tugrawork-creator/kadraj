import Foundation

/// What a recognition has heard, in the form in which NVIDIA's models at wiro.ai write it down.
struct HeardText: Decodable {
    var language = ""
    var segments: [HeardSentence] = []
}

struct HeardSentence: Decodable {
    var text = ""
    /// Seconds from the beginning of the sound
    var start: Double?
    var end: Double?
    var words: [HeardWord] = []
}

struct HeardWord: Decodable {
    var text = ""
    var start: Double?
    var end: Double?
}

extension HeardText {
    private enum CodingKeys: String, CodingKey { case language, segments }

    /// nil: not what was expected
    init?(json: Data) {
        guard let heard = try? JSONDecoder().decode(HeardText.self, from: json) else { return nil }
        self = heard
    }

    /// If nobody has said anything, the list is empty. If there is none, this is something else.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        _ = try c.nestedUnkeyedContainer(forKey: .segments)
        self.init(language: c.value(.language, or: ""), segments: c.elements(.segments))
    }
}

extension HeardSentence {
    private enum CodingKeys: String, CodingKey { case text, start, end, words }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(text: c.value(.text, or: ""), start: try? c.number(.start), end: try? c.number(.end),
                  words: c.elements(.words))
    }

    /// Words without times share what is between their neighbours, the longer ones get more of it.
    var spokenWords: [SpokenWord] {
        var list = words
        if list.isEmpty {
            list = text.utf16.split { $0 == 0x20 || $0 == 0x0A }.map { HeardWord(text: String(units: $0)) }
        }
        for i in list.indices { list[i].text = Transcript.clean(list[i].text) }
        list.removeAll { $0.text.isEmpty }
        var result: [SpokenWord] = []
        var i = 0
        while i < list.count {
            let next = list[i...].firstIndex { $0.start != nil } ?? list.count
            let nextStart = next < list.count ? list[next].start : nil
            if next > i {
                let from = result.last?.end ?? start ?? 0, to = nextStart ?? end ?? from
                let all = Double(list[i..<next].reduce(0) { $0 + $1.text.utf16.count })
                var at = 0.0
                for word in list[i..<next] {
                    let start = from + max(0, to - from) * at / all
                    at += Double(word.text.utf16.count)
                    result.append(SpokenWord(text: word.text, start: start, end: from + max(0, to - from) * at / all))
                }
            }
            if let nextStart {
                result.append(SpokenWord(text: list[next].text, start: nextStart,
                                         end: max(nextStart, list[next].end ?? nextStart)))
            }
            i = next + 1
        }
        return result
    }
}

extension HeardWord {
    private enum CodingKeys: String, CodingKey { case text, start, end }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(text: c.value(.text, or: ""), start: try? c.number(.start), end: try? c.number(.end))
    }
}

/// Makes a transcript out of what was heard on one or more tapes. The same rules as on Windows (Recognizer.cs).
struct TranscriptMaker {
    /// US dollars for a second of sound at wiro.ai
    static let price = 0.00004
    /// Longer sentences (words) are divided: nobody finds anything in them.
    private static let longestSentence = 40

    private var heard: [SpokenWord] = []

    /// Nothing has been heard so far.
    var isEmpty: Bool { heard.isEmpty }

    /// About what it will cost at wiro.ai (US dollars).
    static func cost(of parts: [Passage]) -> Double {
        Double(Tape(parts, steps: .max).length) * WordTimes.step * price
    }

    /// The words of the next tape, at their places in the recording.
    mutating func add(_ sentences: [HeardSentence], from tape: Tape) {
        for sentence in sentences {
            let number = heard.last.map { $0.sentence + 1 } ?? 0
            for var word in sentence.spokenWords {
                tape.moveToSource(&word)
                // Nobody says a word before the one that comes ahead of it.
                if let last = heard.last { word.start = max(word.start, last.start) }
                word.end = max(word.end, word.start)
                word.sentence = number
                heard.append(word)
            }
        }
    }

    /// - parts: what was listened to, in order, not overlapping
    func transcript(language: String, engine: String, times: WordTimes, parts: [Passage]) -> Transcript {
        let covered = parts.map { Passage(start: $0.start.milliseconds, end: $0.end.milliseconds) }
        var words = times.arrange(heard), part = 0
        for i in words.indices {
            // What was cut out belongs to no word: it must not come back together with one.
            while part + 1 < parts.count, parts[part].end <= words[i].middle { part += 1 }
            words[i].from = words[i].from.map { max($0, min(words[i].start, covered[part].start)) }
            words[i].to = words[i].to.map { min($0, max(words[i].end, covered[part].end)) }
        }
        var sentences: [SpokenSentence] = [], first = 0
        for i in words.indices where i + 1 == words.count || words[i + 1].sentence != words[i].sentence {
            Self.divide(Array(words[first...i]), into: &sentences)
            first = i + 1
        }
        return Transcript(language: language, engine: engine, covered: covered, sentences: sentences)
    }

    /// Long sentences are divided at their longest pauses, near the middle if there is none.
    private static func divide(_ words: [SpokenWord], into sentences: inout [SpokenSentence]) {
        guard words.count > longestSentence else {
            sentences.append(SpokenSentence(words: words))
            return
        }
        let middle = Double(words.count) / 2
        var best = 0, highest = -Double.infinity
        for i in 5...(words.count - 5) {
            let value = words[i].start - words[i - 1].end + 0.3 * (1 - abs(Double(i) - middle) / middle)
            if value > highest {
                highest = value
                best = i
            }
        }
        divide(Array(words[..<best]), into: &sentences)
        divide(Array(words[best...]), into: &sentences)
    }
}
