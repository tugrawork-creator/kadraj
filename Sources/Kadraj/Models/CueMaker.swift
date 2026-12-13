import Foundation

/// A word of the subtitles. Times are milliseconds of the edited video.
struct SubtitleWord: Hashable {
    /// What ends with it
    enum Mark { case none, comma, colon, sentenceEnd }

    var text: String
    var start: Int
    var end: Int
    /// The number of its sentence in the transcript
    var sentence: Int
    var mark = Mark.none
}

/// What can be read at one time: one line or two.
struct Cue: Hashable {
    /// The words first ... first + count - 1 of the subtitles
    var first: Int
    var count: Int
    /// How many of them are in the upper line; count = there is only one line.
    var upper: Int
    /// Milliseconds of the edited video
    var start = 0
    var end = 0

    var last: Int { first + count - 1 }
}

/// Divides words into subtitles as the guides of Netflix, the BBC and TED want it: what belongs together stays together,
/// no line is longer than the eye likes it, and there is time to read. Every gap between two words has a price, nothing
/// at the end of a sentence and a lot between "çok" and "güzel"; then the cheapest way through the whole text is taken.
/// Only whole numbers, so that both versions of Kadraj divide in the same way (CueMaker.cs).
struct CueMaker {
    private static func marks(_ text: String) -> Set<UInt16> { Set(text.utf16) }
    private static func anyOf(_ words: String...) -> Set<Units> { Set(words.map(\.units)) }

    /// Marks that may stand behind the one that counts.
    private static let closing = marks("\"'\u{201D}\u{2019}»)]}」』】》）")
    private static let commas = marks(",-–—\u{60C}、，")
    private static let colons = marks(";:\u{61B}；：")
    private static let sentenceEnds = marks("!?\u{61F}。！？\u{964}\u{965}")
    private static let dots = marks(".…")
    /// Marks that stand right behind a word when they were heard as words of their own.
    private static let tight = closing.union(sentenceEnds).union(dots).union(marks(",;:%\u{60C}\u{61B}、，；："))
    private static let fullStop = UInt16(0x2E), ellipsis = UInt16(0x2026)
    private static let impossible = 1_000_000_000

    // Milliseconds
    /// Between two subtitles nothing is shown for two frames, so that one sees that there is a new one.
    private static let gap = 80
    /// What was said stays for a moment; and if the next one comes soon after that, until then.
    private static let tail = 500, chain = 500
    /// The same for a few words at a time, which follow each other without a gap.
    private static let hold = 250

    private var words: [SubtitleWord]
    private let habits: WordHabits
    private let isBrief: Bool
    /// Characters in a line, and how many lines there may be.
    private let lineLength: Int, lines: Int
    /// Milliseconds: nothing is shown longer or (if there is room) shorter than this, and a pause of this length always
    /// ends it.
    private let longest: Int, shortest: Int, silence: Int
    /// Characters that can be read in a second
    private let pace: Int
    /// Where each word begins if all of them were in one line; and one for the end.
    private var places: [Int]
    /// Whether a space follows.
    private var spaces: [Bool]
    /// The silence behind each word, and what a break there costs.
    private var gaps: [Int], prices: [Int]
    /// The words as they are written, and as they are compared.
    private let texts: [Units], plain: [Units]

    private init(_ words: [SubtitleWord], language: String, length: SubtitleLength, lineLength: Int) {
        self.words = words
        habits = .of(language)
        isBrief = length == .fewWords
        self.lineLength = lineLength
        lines = length == .twoLines ? 2 : 1
        longest = isBrief ? 1500 : 6500
        shortest = isBrief ? 300 : 1000
        silence = isBrief ? 400 : 1000
        pace = habits.isEnglish ? 20 : 17
        let n = words.count
        let texts = words.map(\.text.units)
        self.texts = texts
        plain = texts.map { Letters.plain($0, language) }
        places = [0]
        spaces = []
        gaps = []
        for i in 0..<n {
            let isLast = i + 1 == n
            spaces.append(!isLast && Letters.hasSpace(between: words[i].text, and: words[i + 1].text))
            places.append(places[i] + Letters.width(texts[i]) + (spaces[i] ? 1 : 0))
            gaps.append(isLast ? 1_000_000 : words[i + 1].start - words[i].end)
        }
        prices = []
        for i in 0..<n { self.words[i].mark = mark(i) }
        prices = (0..<n).map { max(0, min(300, price($0))) }
    }

    /// - words: as `prepare` returns them; here they get their marks
    /// - lineLength: the most characters in a line
    /// - duration: milliseconds, the end of the video
    static func make(_ words: inout [SubtitleWord], language: String, length: SubtitleLength, lineLength: Int,
                     duration: Int) -> [Cue] {
        let maker = CueMaker(words, language: language, length: length, lineLength: lineLength)
        words = maker.words
        return maker.timed(maker.divided(), duration: duration)
    }

    /// Puts marks that were heard as words of their own behind the word before them, and the times in order.
    static func prepare(_ list: [SubtitleWord]) -> [SubtitleWord] {
        var words: [SubtitleWord] = []
        for word in list {
            guard !words.isEmpty, !word.text.utf16.contains(where: Letters.isLetter) else {
                words.append(word)
                continue
            }
            let last = words.count - 1
            words[last].text += (word.text.utf16.allSatisfy(tight.contains) ? "" : " ") + word.text
            words[last].end = max(words[last].end, word.end)
        }
        for i in words.indices {
            if i > 0 { words[i].start = max(words[i].start, words[i - 1].start) }
            let start = words[i].start, text = words[i].text.utf16
            let digits = text.reduce(0) { $0 + (Letters.isDigit($1) ? 1 : 0) }
            // Nobody needs longer for it. Some recognizers say that a word lasts until the next one, and hide the pause.
            words[i].end = max(start, min(words[i].end, start + 300 + 100 * text.count + 250 * digits))
            if i > 0 { words[i - 1].end = min(words[i - 1].end, start) }
        }
        return words
    }

    // MARK: What ends with a word

    /// Where the marks begin that only close something.
    private static func end(of text: Units) -> Int {
        (text.lastIndex { !closing.contains($0) } ?? -1) + 1
    }

    private func mark(_ i: Int) -> SubtitleWord.Mark {
        let text = texts[i], end = Self.end(of: text), isLast = i == words.count - 1
        guard end > 0 else { return unmarked(i) }
        let c = text[end - 1]
        if Self.sentenceEnds.contains(c) { return .sentenceEnd }
        if c == Self.ellipsis || c == Self.fullStop && end > 1 && text[end - 2] == Self.fullStop {
            return isLast || gaps[i] >= 300 || Letters.startsWithCapital(texts[i + 1]) ? .sentenceEnd : .comma
        }
        if c == Self.fullStop {
            if habits.titles.contains(plain[i]) { return isLast ? .sentenceEnd : .none }
            // "5. bölüm", "II. Murat", "A. Kaya"
            let core = Letters.core(text)
            let isShort = habits.abbreviations.contains(plain[i]) || core.count == 1
                || !habits.isEnglish && (Self.isNumber(core) || Self.isRoman(core))
            return !isShort || isLast || gaps[i] >= 500 && Letters.startsWithCapital(texts[i + 1]) ? .sentenceEnd : .none
        }
        if Self.colons.contains(c) { return .colon }
        if Self.commas.contains(c) { return .comma }
        return unmarked(i)
    }

    /// Not every recognizer writes full stops.
    private func unmarked(_ i: Int) -> SubtitleWord.Mark {
        i < words.count - 1 && words[i].sentence != words[i + 1].sentence ? .colon : .none
    }

    private static let inNumbers = marks(".,:/-"), roman = marks("IVXLC")

    private static func isNumber(_ core: Units) -> Bool {
        guard let first = core.first, Letters.isDigit(first) else { return false }
        return core.allSatisfy { Letters.isDigit($0) || inNumbers.contains($0) }
    }

    private static func isRoman(_ core: Units) -> Bool {
        !core.isEmpty && core.allSatisfy(roman.contains)
    }

    // MARK: What a break costs

    private static func ends(_ text: Units, with endings: [Units]) -> Bool {
        endings.contains { $0.count <= text.count && text[(text.count - $0.count)...].elementsEqual($0) }
    }

    private static func starts(_ text: Units, with beginnings: [Units]) -> Bool {
        beginnings.contains { text.starts(with: $0) }
    }

    private static func contains(_ text: Units, _ parts: [Units]) -> Bool {
        parts.contains { part in
            guard part.count <= text.count else { return false }
            return (0...(text.count - part.count)).contains { text[$0..<($0 + part.count)].elementsEqual(part) }
        }
    }

    private static let from = ["dan", "den", "tan", "ten"].map(\.units), to = ["a", "e"].map(\.units)
    private static let afterOrBefore = anyOf("sonra", "önce"), towards = anyOf("doğru", "karşı")
    private static let also = anyOf("da", "de"), beforeAlso = anyOf("ya", "hem", "ne")
    private static let asMuch = "kadar".units, beforeAsMuch = anyOf("bu", "şu", "o", "ne")
    private static let itOrYou = anyOf("it", "you"), me = "i".units, meAndMore = "i'".units

    private func isEnd(_ i: Int) -> Bool { words[i].mark == .sentenceEnd }

    private func price(_ i: Int) -> Int {
        let mark = words[i].mark, gap = gaps[i]
        if mark == .sentenceEnd || i == words.count - 1 { return 0 }
        var price = mark == .none ? 60 : mark == .comma ? 20 : 15
        price -= gap >= 500 ? 40 : gap >= 250 ? 25 : gap >= 120 ? 10 : 0
        if mark != .none { return price }

        let a = plain[i], b = plain[i + 1]
        let isTurkish = habits.isTurkish, isEnglish = habits.isEnglish
        let hasStop = texts[i].last == Self.fullStop
        let isAttached = isTurkish && WordHabits.attached.contains(b)
        var toLeft = isAttached || habits.left.contains(b)
        if isTurkish, WordHabits.helpers.contains(b) || Self.starts(b, with: WordHabits.helperBeginnings) { toLeft = true }
        var opens = habits.opening.contains(b)
        if isTurkish, Self.afterOrBefore.contains(b) {
            // "bundan sonra", "iki gün önce"; otherwise it begins something: "sonra kaydediyoruz"
            toLeft = Self.ends(a, with: Self.from) || WordHabits.times.contains(a)
            opens = !toLeft
        }
        if isTurkish, Self.towards.contains(b) { toLeft = Self.ends(a, with: Self.to) }

        var toRight = habits.right.contains(a) || habits.titles.contains(a) && hasStop
        // "ya da", "hem de", "ne kadar"
        if isTurkish, i > 0 {
            let before = plain[i - 1]
            if Self.also.contains(a) && Self.beforeAlso.contains(before) { toRight = true }
            if a == Self.asMuch && Self.beforeAsMuch.contains(before) { toRight = true }
        }
        if toRight, opens, isTurkish ? !habits.opening.contains(a) : WordHabits.alone.contains(a) { toRight = false }

        if toLeft {
            price += isAttached ? 200 : isTurkish ? 100 : 80
        } else if isEnglish, Self.itOrYou.contains(b) {
            price += 30
        }
        if toRight {
            price += habits.strongRight.contains(a) ? 130 : 80
        } else if !opens, a.count >= 5, Self.ends(a, with: habits.adjectives) {
            price += 40
        }

        if Self.isNumber(a) || habits.numbers.contains(a)
            || !isEnglish && hasStop && Self.isRoman(Letters.core(texts[i])) { price += 120 }
        let pair: Units = a + [0x20] + b
        if a == b || habits.pairs.contains(pair) { price += 100 }
        // First name and last name
        let isMe = isEnglish && (b == Self.me || b.starts(with: Self.meAndMore))
        if Letters.startsWithCapital(texts[i]), Letters.startsWithCapital(texts[i + 1]), !isMe {
            price += i == 0 || isEnd(i - 1) ? 30 : 60
        }

        let isLong = isTurkish && a.count >= 5
        let isParticiple = isLong && Self.contains(a, WordHabits.participles)
        let hasCase = isParticiple && Self.ends(a, with: WordHabits.cases)
        if isTurkish, b.count >= 5, Self.ends(b, with: WordHabits.owned) { price += 20 }
        if isLong && Self.ends(a, with: WordHabits.owners) || isParticiple && !hasCase { price += 25 }
        // "a, b ve c" stays together.
        if WordHabits.and.contains(b), i > 0, words[i - 1].mark == .comma {
            price += 40
        } else if opens, !toLeft {
            price -= 25
        }
        if !toRight, habits.closing.contains(a) || isLong && Self.ends(a, with: WordHabits.verbEndings) || hasCase {
            price -= 15
        }
        return price
    }

    // MARK: Dividing

    /// Characters from one word to another, both included
    private func width(_ first: Int, _ last: Int) -> Int {
        places[last + 1] - places[first] - (spaces[last] ? 1 : 0)
    }

    /// What it costs to write these words into one line or two, and how many of them the upper line has then.
    private func layout(_ first: Int, _ last: Int) -> (cost: Int, upper: Int) {
        var best = (cost: Self.impossible, upper: last - first + 1)
        if first == last || width(first, last) <= lineLength { return (0, best.upper) }
        guard lines > 1 else { return best }
        for i in first..<last {
            let above = width(first, i), below = width(i + 1, last)
            if above > lineLength || below > lineLength { continue }
            var cost = prices[i] <= 60 ? prices[i] / 2 : prices[i] - 30
            cost += (above > below ? above - below + 5 : below - above) / 2
            cost += i == first || i + 1 == last ? 15 : 0
            if cost < best.cost { best = (cost, i - first + 1) }
        }
        return best
    }

    /// When these words disappear again.
    private func disappearance(_ first: Int, _ last: Int) -> Int {
        let start = words[first].start, isLast = last + 1 == words.count
        var end = words[last].end
        if isBrief { return !isLast && gaps[last] < silence ? words[last + 1].start : end + Self.hold }
        end = max(end + Self.tail, start + max(shortest, width(first, last) * 1000 / pace))
        end = min(end, start + longest)
        if !isLast { end = min(end, words[last + 1].start - Self.gap) }
        return max(end, start + 1)
    }

    private func isWhole(_ first: Int, _ last: Int) -> Bool {
        isEnd(last) && (first == 0 || isEnd(first - 1))
    }

    private func cost(_ first: Int, _ last: Int) -> Int {
        var cost = layout(first, last).cost
        if cost >= Self.impossible { return cost }
        let width = self.width(first, last), shown = disappearance(first, last) - words[first].start
        cost += 40 + (width > lineLength ? 10 : 0)
        var inner = 0
        for i in first..<last {
            if isEnd(i) { inner += 1 } else { cost += gaps[i] >= 500 ? 60 : gaps[i] >= 300 ? 30 : 0 }
        }
        if inner > 0 { cost += 30 * inner + (isEnd(last) ? 0 : 70) + (first == 0 || isEnd(first - 1) ? 0 : 30) }
        if shown < shortest { cost += (shortest - shown) / 5 }
        cost += max(0, min(150, width * 10_000 / shown - pace * 10))
        if !isWhole(first, last) { cost += first == last ? 60 : width < 15 ? 30 : 0 }
        return cost + 2 * prices[last]
    }

    /// For a few words at a time: one to three, which are said in about a second.
    private func briefCost(_ first: Int, _ last: Int) -> Int {
        let width = self.width(first, last), shown = disappearance(first, last) - words[first].start
        let liked = lineLength * 4 / 5
        var cost = 40
        for i in first..<last { cost += 2 * max(0, 50 - prices[i]) }
        if shown < shortest { cost += (shortest - shown) / 3 }
        if first == last, width < 8, !isWhole(first, last) { cost += words[last].mark == .none ? 40 : 15 }
        if first < last, width > liked { cost += 10 * (width - liked) }
        return cost + prices[last]
    }

    /// Whether a subtitle cannot begin this early any more if it ends with the last word.
    private func isTooMuch(_ first: Int, _ last: Int) -> Bool {
        if gaps[first] >= silence { return true }
        let time = words[last].end - words[first].start
        if !isBrief { return width(first, last) > lineLength * lines + lines - 1 || time > longest }
        if isEnd(first) { return true }
        if first + 1 == last, habits.isTurkish, WordHabits.attached.contains(plain[last]) { return false }
        let size = (first...last).reduce(0) { $0 + (Letters.core(texts[$1]).count <= 3 ? 1 : 2) }
        return size > 6 || width(first, last) > lineLength || time > longest
    }

    private func divided() -> [Cue] {
        let n = words.count
        guard n > 0 else { return [] }
        var best = [Int](repeating: 0, count: n + 1), begin = best
        for end in 1...n {
            best[end] = Self.impossible
            var i = end - 1
            while i >= 0, i == end - 1 || !isTooMuch(i, end - 1) {
                let cost = isBrief ? briefCost(i, end - 1) : self.cost(i, end - 1)
                if cost < Self.impossible, best[i] + cost < best[end] {
                    best[end] = best[i] + cost
                    begin[end] = i
                }
                i -= 1
            }
        }
        var cues: [Cue] = []
        var end = n
        while end > 0 {
            let first = begin[end]
            cues.append(Cue(first: first, count: end - first, upper: layout(first, end - 1).upper))
            end = first
        }
        return cues.reversed()
    }

    private func timed(_ cues: [Cue], duration: Int) -> [Cue] {
        var cues = cues, before = 0
        for k in cues.indices {
            let first = cues[k].first, last = cues[k].last
            let start = max(words[first].start, before)
            var end = disappearance(first, last)
            if last + 1 < words.count {
                let next = words[last + 1].start - Self.gap
                if !isBrief, next > end, next - end < Self.chain { end = next }
            } else {
                end = min(end, max(duration, words[last].end))
            }
            end = max(end, start + 1)
            cues[k].start = start
            cues[k].end = end
            before = end
        }
        return cues
    }

    private static let unwanted = colons.union(marks(",\u{60C}、，。"))

    /// The last word of a few: nobody wants to see commas and full stops there.
    static func withoutEnding(_ word: SubtitleWord) -> String {
        var text = word.text.units
        let end = Self.end(of: text)
        guard end > 1 else { return word.text }
        let c = text[end - 1]
        let isStop = c == fullStop && text[end - 2] != fullStop && word.mark == .sentenceEnd
        guard isStop || unwanted.contains(c) else { return word.text }
        text.remove(at: end - 1)
        return String(units: text)
    }
}
