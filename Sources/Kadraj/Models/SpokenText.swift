import Foundation

/// A word, or a pause that is long enough to be shown. They follow each other without a gap from the beginning of the
/// recording to its end.
struct SpokenItem: Hashable {
    /// nil: a pause
    var word: Int?
    /// SOURCE seconds. What goes when this is cut out.
    var from: Double
    var to: Double

    var isPause: Bool { word == nil }
    var length: Double { to - from }
}

/// Another text for one recognized word: the one that begins at this time and was read like this. If the recording is
/// transcribed anew and the word is another one, the correction means nothing any more.
struct Correction: Codable, Hashable {
    /// SOURCE seconds
    var start: Double
    var was: String
    /// May be several words. Empty: it is not shown.
    var text: String
}

extension Correction {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        // As the words are.
        self.init(start: try c.number(.start), was: Transcript.clean(try c.decode(String.self, forKey: .was)),
                  text: try c.decode(String.self, forKey: .text))
    }
}

/// A transcript as the text that the video is edited by. Which words the video has is nowhere written down: it follows
/// from the clips, so that cuts in the timeline, undo and everything else show in the text by themselves.
/// The same rules as on Windows (SpokenText.cs).
final class SpokenText: Sendable {
    /// Seconds. What is left beside a cut and shorter than this disappears too if it has nothing to say, and when
    /// something is put back, such a gap beside it is closed. Nobody could see either of them in the text.
    private static let scrap = 1.0
    private static let tiny = 1e-6

    let transcript: Transcript
    let items: [SpokenItem]
    /// Where each word is in `items`.
    let places: [Int]

    var words: [SpokenWord] { transcript.words }

    init(_ transcript: Transcript, duration: Double) {
        self.transcript = transcript
        let words = transcript.words
        var items: [SpokenItem] = [], places: [Int] = []
        var at = 0.0
        for (i, word) in words.enumerated() {
            let isLast = i == words.count - 1
            // Files of other programs may not say what goes with a word: then half of the gap.
            var from = word.from ?? (i == 0 ? 0 : (words[i - 1].end + word.start) / 2)
            var to = word.to ?? (isLast ? duration : (word.end + words[i + 1].start) / 2)
            from = max(at, min(from, word.middle))
            if from - at > Self.tiny { items.append(SpokenItem(word: nil, from: at, to: from)) }
            to = max(from, min(max(to, word.middle), isLast ? duration : words[i + 1].middle))
            places.append(items.count)
            items.append(SpokenItem(word: i, from: from, to: to))
            at = to
        }
        if duration - at > Self.tiny { items.append(SpokenItem(word: nil, from: at, to: duration)) }
        self.items = items
        self.places = places
    }

    // MARK: Finding things

    /// The first item of a sentence, or behind the last one for the number of sentences. A pause belongs to the sentence
    /// before it, the one at the beginning to the first.
    func firstItem(of sentence: Int) -> Int {
        if sentence <= 0 { return 0 }
        let word = transcript.firsts[sentence]
        return word < places.count ? places[word] : items.count
    }

    /// The sentence that an item is shown with.
    func sentence(at item: Int) -> Int {
        items[...item].last { !$0.isPause }?.word.map { transcript.sentence(of: $0) } ?? 0
    }

    /// The item at a moment of the recording (seconds); nil: there is nothing at all.
    func item(at source: Double) -> Int? {
        var low = 0, high = items.count - 1
        while low < high {
            let middle = (low + high) / 2
            if items[middle].to <= source { low = middle + 1 } else { high = middle }
        }
        return high < 0 ? nil : high
    }

    // MARK: What the video has

    /// For each item whether it is in the video: the middle of a word, half of a pause or a second of it.
    /// - clips: in order, not overlapping
    func kept(_ clips: [ClipSegment]) -> [Bool] {
        var first = 0
        return items.map { item in
            while first < clips.count, clips[first].sourceEnd <= item.from { first += 1 }
            if let word = item.word {
                let middle = words[word].middle
                var k = first
                while k < clips.count, clips[k].sourceStart <= middle {
                    if middle < clips[k].sourceEnd { return true }
                    k += 1
                }
                return false
            }
            var played = 0.0, k = first
            while k < clips.count, clips[k].sourceStart < item.to {
                played += max(0, min(clips[k].sourceEnd, item.to) - max(clips[k].sourceStart, item.from))
                k += 1
            }
            return played >= min(item.length / 2, 1) - Self.tiny
        }
    }

    /// For each word whether it is in the video.
    func words(in kept: [Bool]) -> [Bool] { places.map { kept[$0] } }

    /// The parts of the recording that belong to the chosen items.
    func parts(_ chosen: [Bool]) -> [Passage] {
        var parts: [Passage] = []
        var i = 0
        while i < items.count {
            guard chosen[i] else {
                i += 1
                continue
            }
            let first = i
            while i + 1 < items.count, chosen[i + 1] { i += 1 }
            if items[i].to > items[first].from { parts.append(Passage(start: items[first].from, end: items[i].to)) }
            i += 1
        }
        return parts
    }

    /// The first of these for which it is true, or their number. For all behind it, it has to be true, too.
    private static func first(of count: Int, _ isTrue: (Int) -> Bool) -> Int {
        var low = 0, high = count
        while low < high {
            let middle = (low + high) / 2
            if isTrue(middle) { high = middle } else { low = middle + 1 }
        }
        return high
    }

    /// The items that are at least partly between these times (SOURCE seconds).
    private func items(from start: Double, to end: Double) -> Range<Int> {
        let first = Self.first(of: items.count) { items[$0].to > start }
        let behind = items[first...].firstIndex { $0.from >= end } ?? items.count
        return first..<behind
    }

    /// Whether this part of the recording has something to say: a word of the video, or a pause that counts as being in it.
    private func hasSomething(from start: Double, to end: Double, _ kept: [Bool]) -> Bool {
        items(from: start, to: end).contains { i in
            guard kept[i] else { return false }
            guard let word = items[i].word else { return true }
            return words[word].middle >= start && words[word].middle < end
        }
    }

    /// - parts: in order, not overlapping
    private static func touches(_ parts: [Passage], _ start: Double, _ end: Double) -> Bool {
        let left = first(of: parts.count) { parts[$0].end - start > -tiny }
        if left < parts.count, parts[left].end - start < tiny { return true }
        let right = first(of: parts.count) { parts[$0].start - end > -tiny }
        return right < parts.count && parts[right].start - end < tiny
    }

    /// The clips without the chosen items; empty if nothing is left.
    func cut(_ clips: [ClipSegment], _ chosen: [Bool]) -> [ClipSegment] {
        let parts = self.parts(chosen)
        var result: [ClipSegment] = [], next = 0
        for clip in clips {
            while next < parts.count, parts[next].end <= clip.sourceStart { next += 1 }
            var at = clip.sourceStart, isFirst = true
            func keep(to end: Double) {
                guard end - at > Self.tiny else { return }
                var part = clip
                if !isFirst { part.id = UUID() }
                isFirst = false
                part.sourceStart = at
                part.sourceEnd = end
                result.append(part)
            }
            for part in parts[next...] {
                if part.start >= clip.sourceEnd { break }
                guard part.end > at else { continue }
                keep(to: part.start)
                at = part.end
            }
            keep(to: clip.sourceEnd)
        }
        let kept = self.kept(result)
        result.removeAll {
            $0.sourceDuration < Self.scrap && Self.touches(parts, $0.sourceStart, $0.sourceEnd)
                && !hasSomething(from: $0.sourceStart, to: $0.sourceEnd, kept)
        }
        return result
    }

    /// The clips with the chosen items in them again.
    func restore(_ clips: [ClipSegment], _ chosen: [Bool]) -> [ClipSegment] {
        let parts = self.parts(chosen)
        var result = clips
        for part in parts { Self.fill(&result, from: part.start, to: part.end) }
        let kept = self.kept(result)
        for i in result.indices.dropFirst().reversed() {
            let start = result[i - 1].sourceEnd, end = result[i].sourceStart
            guard end - start > Self.tiny, end - start < Self.scrap, Self.touches(parts, start, end) else { continue }
            // Whether something in this gap between two clips is missing in the video.
            let hasCut = items(from: start, to: end).contains { !kept[$0] }
            if !hasCut { Self.fill(&result, from: start, to: end) }
        }
        return result
    }

    /// Puts this part of the recording into the clips, as far as it is not there.
    private static func fill(_ clips: inout [ClipSegment], from start: Double, to end: Double) {
        // One gap after the other, also the ones before the first clip and behind the last.
        var i = 0
        while i <= clips.count {
            let left = i > 0 ? clips[i - 1] : nil, right = i < clips.count ? clips[i] : nil
            let from = max(start, left?.sourceEnd ?? start), to = min(end, right?.sourceStart ?? end)
            if to - from > tiny {
                // As fast as what is around it.
                let around = Set([left, right].compactMap { $0?.speed })
                let touchesLeft = left.map { from - $0.sourceEnd < tiny } ?? false
                let touchesRight = right.map { $0.sourceStart - to < tiny } ?? false
                if touchesLeft, touchesRight, let left, let right, left.speed == right.speed {
                    clips[i - 1].sourceEnd = right.sourceEnd
                    clips.remove(at: i)
                    i -= 1
                } else if touchesLeft {
                    clips[i - 1].sourceEnd = to
                } else if touchesRight {
                    clips[i].sourceStart = from
                } else {
                    let speed = around.count == 1 ? around.first ?? 1 : 1
                    clips.insert(ClipSegment(sourceStart: from, sourceEnd: to, speed: speed), at: i)
                }
            }
            i += 1
        }
    }

    // MARK: What was heard wrongly

    /// What is shown for each word: the recognized text, or another one. "" = not shown.
    func texts(_ corrections: [Correction]) -> [String] {
        var texts = words.map(\.text)
        for c in corrections {
            if let i = word(near: c.start, c.was, tolerance: 0.0015) { texts[i] = Transcript.clean(c.text) }
        }
        return texts
    }

    /// Marks that end a sentence, what may stand behind them, and what does not belong at an end.
    private static let ends = Set(".…!?\u{61F}。！？\u{964}\u{965}".utf16)
    private static let closing = Set("\"'\u{201D}\u{2019}»)]}」』】》）".utf16)
    private static let commas = Set(",;:\u{60C}\u{61B}、，；：".utf16)

    /// What can be read of each word in the video, "" for those that are not in it. A sentence that has lost its
    /// beginning ("Iıı, bugün …") begins with a capital letter again, and one that has lost its end gets its mark back,
    /// except in words that somebody has written.
    /// - isIn: for each word whether it is in the video
    func shown(_ isIn: [Bool], _ texts: [String]) -> [String] {
        var shown = zip(texts, isIn).map { $1 ? $0 : "" }
        var before: Int?
        for i in shown.indices where !shown[i].isEmpty {
            mend(&shown, texts, left: before, right: i)
            before = i
        }
        mend(&shown, texts, left: before, right: nil)
        return shown
    }

    /// Where one sentence meets another: the last word of the left one and the first word of the right one.
    private func mend(_ shown: inout [String], _ texts: [String], left: Int?, right: Int?) {
        let a = left.map { transcript.sentence(of: $0) }, b = right.map { transcript.sentence(of: $0) }
        if a == b { return }
        let end = a.map { transcript.firsts[$0 + 1] - 1 }, start = b.map { transcript.firsts[$0] }
        // The end of one and the beginning of the next one are gone: what is left has become one sentence.
        if left != end, right != start { return }
        if let right, let start, right != start, texts[right] == words[right].text,
           Letters.startsWithCapital(words[start].text.units) {
            shown[right] = Letters.capitalized(shown[right], transcript.language)
        }
        if let left, let end, left != end, texts[left] == words[left].text {
            shown[left] = Self.ended(shown[left], like: words[end].text)
        }
    }

    /// The word with the mark that another one ends with.
    private static func ended(_ word: String, like other: String) -> String {
        guard let mark = other.utf16.last(where: { !closing.contains($0) }), ends.contains(mark) else { return word }
        var units = word.units
        while units.count > 1, commas.contains(units[units.count - 1]) { units.removeLast() }
        return Letters.isLetter(units[units.count - 1]) ? String(units: units + [mark]) : word
    }

    /// The nearest word that was read like this and begins at about this time.
    /// - isPlain: other marks around it and other capitals do not matter
    private func word(near start: Double, _ text: String, tolerance: Double, isPlain: Bool = false) -> Int? {
        let plain: Units = isPlain ? Letters.plain(text.units, transcript.language) : []
        var low = 0, high = words.count, best: Int?
        while low < high {
            let middle = (low + high) / 2
            if words[middle].start < start - tolerance { low = middle + 1 } else { high = middle }
        }
        while low < words.count, words[low].start <= start + tolerance {
            let heard = words[low].text
            let isSame = isPlain ? Letters.plain(heard.units, transcript.language) == plain : heard == text
            if isSame, best.map({ abs(words[low].start - start) < abs(words[$0].start - start) }) ?? true { best = low }
            low += 1
        }
        return best
    }

    /// Corrections of an older transcript of this recording, as far as they still mean something. The same word may have
    /// another mark behind it now, or a capital: not everyone who listens writes them.
    func adopt(_ corrections: [Correction]) -> [Correction] {
        var result: [Correction] = []
        for c in corrections {
            let found = word(near: c.start, c.was, tolerance: 0.2) ?? word(near: c.start, c.was, tolerance: 0.2, isPlain: true)
            guard let i = found, !result.contains(where: { $0.start == words[i].start }) else { continue }
            let now = words[i].text, text = written(c.text, for: c.was, as: now)
            if text != now { result.append(Correction(start: words[i].start, was: now, text: text)) }
        }
        return result
    }

    /// What somebody has written for a word, now that the word has other marks around it or a capital.
    private func written(_ text: String, for was: String, as now: String) -> String {
        let old = was.units, new = now.units, mine = text.units
        let a = Letters.core(new), b = Letters.core(old), core = Letters.core(mine)
        guard now != was, !core.isEmpty, let start = new.firstIndex(where: Letters.isLetter),
              let before = old.firstIndex(where: Letters.isLetter) else { return text }
        var result = mine
        // Whoever has written marks of their own has meant them.
        if mine == Array(old[..<before]) + core + Array(old[(before + b.count)...]) {
            result = Array(new[..<start]) + core + Array(new[(start + a.count)...])
        }
        let isAtStart = Letters.startsWithCapital(new) && !Letters.startsWithCapital(old)
        return isAtStart ? Letters.capitalized(String(units: result), transcript.language) : String(units: result)
    }

    /// Another text for some words in a row. Every new word gets the place of the old one it stands for, so that
    /// subtitles still light up at the right time; nothing about the clips changes.
    func correct(_ corrections: [Correction], _ range: ClosedRange<Int>, _ text: String) -> [Correction] {
        let text = Transcript.clean(text), heard = words[range].map(\.text)
        let now = text == heard.joined(separator: " ") ? heard : aligned(Array(texts(corrections)[range]), with: text)
        var result = corrections.filter { c in
            word(near: c.start, c.was, tolerance: 0.0015).map { !range.contains($0) } ?? true
        }
        for (i, word) in zip(range, words[range]) where now[i - range.lowerBound] != word.text {
            result.append(Correction(start: word.start, was: word.text, text: now[i - range.lowerBound]))
        }
        return result.ordered { $0.start }
    }

    /// The new words, each with the old one whose place it takes.
    private func aligned(_ shown: [String], with text: String) -> [String] {
        var old: [Units] = [], owners: [Int] = []
        for (i, each) in shown.enumerated() {
            for part in Self.tokens(each) {
                old.append(Letters.plain(part.units, transcript.language))
                owners.append(i)
            }
        }
        let parts = Self.tokens(text), new = parts.map { Letters.plain($0.units, transcript.language) }
        let n = old.count, m = new.count
        // The longest row of words that both have.
        var common = [[Int]](repeating: [Int](repeating: 0, count: m + 1), count: n + 1)
        for i in (0..<n).reversed() {
            for k in (0..<m).reversed() {
                common[i][k] = old[i] == new[k] ? common[i + 1][k + 1] + 1 : max(common[i + 1][k], common[i][k + 1])
            }
        }
        var owner = [Int](repeating: 0, count: m)
        var x = 0, y = 0, x0 = 0, y0 = 0
        while true {
            while x < n, y < m, old[x] != new[y] {
                if common[x + 1][y] >= common[x][y + 1] { x += 1 } else { y += 1 }
            }
            let isFound = x < n && y < m
            if !isFound { (x, y) = (n, m) }
            // Between two words that both have: x0 ... x were replaced by y0 ... y.
            var replaced: [Int] = []
            for i in x0..<x where replaced.last != owners[i] { replaced.append(owners[i]) }
            if replaced.isEmpty { replaced.append(x0 > 0 ? owners[x0 - 1] : isFound ? owners[x] : 0) }
            for k in y0..<y { owner[k] = replaced[(k - y0) * replaced.count / (y - y0)] }
            if !isFound { break }
            owner[y] = owners[x]
            (x, y) = (x + 1, y + 1)
            (x0, y0) = (x, y)
        }
        var result = [String](repeating: "", count: shown.count)
        for (part, i) in zip(parts, owner) {
            let isApart = !result[i].isEmpty && Letters.hasSpace(between: result[i], and: part)
            result[i] += (isApart ? " " : "") + part
        }
        return result
    }

    /// Words; where no spaces are written every character stands for itself.
    private static func tokens(_ text: String) -> [String] {
        var tokens: [String] = []
        for word in text.parts {
            let units = word.units
            var start = 0
            for i in 1...units.count {
                if i < units.count, Letters.hasSpace(between: String(units: [units[i - 1]]), and: String(units: [units[i]])) {
                    continue
                }
                tokens.append(String(units: units[start..<i]))
                start = i
            }
        }
        return tokens
    }
}
