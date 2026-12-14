import Foundation

/// Brings recognized words and the sound together. Recognizers know only roughly when a word begins, and hardly ever
/// when it ends; whoever cuts at such times swallows syllables. So the pauses are looked for in the sound itself, and
/// between any two words there is one place for a cut: the quietest moment, near the middle of the pause.
/// The same rules as on Windows (WordTimes.cs).
struct WordTimes {
    /// Seconds. The loudness is measured in steps of this length.
    static let step = 0.005
    /// Seconds. A longer pause stands for itself: something may be happening on the screen, so it stays when its
    /// neighbours go.
    private static let longPause = 1.0
    /// So much of a long pause goes with the word beside it, at most.
    private static let reach = 0.4
    /// A word fades away slowly and begins suddenly.
    private static let afterWord = 0.04, beforeWord = 0.02
    /// Where there is no pause between two words, the border may be off by this much.
    private static let touching = 0.05
    /// How far the recognized beginning of a word may be behind the real one, and how far ahead of it.
    private static let late = 0.2, early = 0.25
    /// Words that follow each other this closely touch: where the first one ends is only a guess then.
    private static let close = 0.05
    /// If the first word begins this early, or the last one ends this late, nothing is left before or behind it.
    private static let edge = 1.2
    /// A word may have been heard this far beside the place where it was said.
    private static let near = 0.3
    private static let shortestWord = 0.06
    /// Shorter ones are inside of words: "t", "k" and "p" begin with one.
    private static let shortestSilence = 0.11
    /// At the ends of a range the sound has to be this much quieter than in its middle to be preferred (dB).
    private static let centre = 8.0
    private static let nothing = -100.0

    /// dB
    private let level: [Double]
    /// Below this nobody is speaking (dB).
    private let limit: Double
    private let duration: Double
    private let silences: [Passage]

    /// How loud speech is in this recording (dB), as far as one can tell.
    let speech: Double
    /// A microphone that was switched off, or nothing at all: there cannot be a word.
    var isSilent: Bool { speech < -75 }

    /// The pauses of a speaker that are at least this long (seconds), without what stays of each: words fade away slowly
    /// and begin suddenly, so more of a pause stays behind a word than before the next one. The same on Windows.
    func pauses(shortest: Double) -> [Passage] {
        let before = Self.pauseBefore(shortest), after = 2 * before
        return silences.compactMap { silence in
            guard silence.length >= shortest - 1e-9 else { return nil }
            // At the very beginning and at the very end there is no word to protect.
            let start = silence.start <= 1e-9 ? 0 : silence.start + after
            let end = silence.end >= duration - Self.step ? duration : silence.end - before
            return end - start > 1e-9 ? Passage(start: start, end: end) : nil
        }
    }

    /// So much of a pause stays before the word that follows it; twice as much behind the one before it.
    static func pauseBefore(_ shortest: Double) -> Double {
        0.02 + shortest / 10
    }

    /// - power: the mean square of every step
    init(power: [Float], duration: Double) {
        self.duration = duration
        let last = power.count - 1
        let level = power.indices.map { i in
            let sum = Double(power[i]) + Double(power[max(0, i - 1)]) + Double(power[min(last, i + 1)])
            return Self.decibels(sum / 3)
        }
        let (speech, limit) = Self.loudness(power)
        var silences: [Passage] = []
        var i = 0
        while i < level.count {
            var end = i
            while end < level.count, level[end] < limit { end += 1 }
            if Double(end - i) * Self.step >= Self.shortestSilence - 1e-9 {
                silences.append(Passage(start: Double(i) * Self.step, end: Double(end) * Self.step))
            }
            i = end + 1
        }
        self.level = level
        self.speech = speech
        self.limit = limit
        self.silences = silences
    }

    private static func decibels(_ power: Double) -> Double { max(nothing, 10 * log10(power + 1e-12)) }

    /// Every room has a noise of its own, and speech is clearly louder. If it is not, only silence itself counts as
    /// silence.
    private static func loudness(_ power: [Float]) -> (speech: Double, limit: Double) {
        let window = 40
        var all: [Double] = []
        var i = 0
        while i + window <= power.count {
            let v = decibels(power[i..<(i + window)].reduce(0) { $0 + Double($1) } / Double(window))
            if v > -95 { all.append(v) }        // the rest was never meant to be heard
            i += window / 2
        }
        if all.isEmpty { return (nothing, -90) }
        all.sort()
        let noise = all[all.count / 20], speech = all[all.count - 1 - all.count / 20]
        return (speech, speech - noise < 12 ? -90 : noise + min(max((speech - noise) / 2, 6), 15))
    }

    private func loudest(from: Double, to: Double) -> Double {
        var loudest = Self.nothing, i = max(0, Int(from / Self.step))
        while i < level.count, Double(i) * Self.step <= to {
            loudest = max(loudest, level[i])
            i += 1
        }
        return loudest
    }

    /// The best moment for a cut between these times.
    private func quietest(from: Double, to: Double) -> Double {
        let centre = (from + to) / 2, half = (to - from) / 2
        if half <= Self.step { return centre }
        var best = centre, lowest = Double.infinity
        var i = max(0, Int((from / Self.step).rounded(.up)))
        while i < level.count, Double(i + 1) * Self.step <= to {
            let t = (Double(i) + 0.5) * Self.step
            let v = level[i] + Self.centre * abs(t - centre) / half
            if v < lowest {
                lowest = v
                best = t
            }
            i += 1
        }
        return best
    }

    /// The pause right before a word that was recognized at this time; nil = it follows without one.
    private func pause(before word: Double, notBefore earliest: Double) -> Passage? {
        var last: Passage?
        for silence in silences {
            if silence.start > word + 0.02 { break }
            if silence.end > earliest { last = silence }
        }
        return last.flatMap { $0.end >= word - Self.late ? $0 : nil }
    }

    /// The first pause that is not over yet at this time.
    private func pause(after time: Double, before latest: Double) -> Passage? {
        for silence in silences {
            if silence.start >= latest { break }
            if silence.end > time { return silence }
        }
        return nil
    }

    /// Finds out where the words (in order) really begin and end and what has to go with each when it is cut out.
    /// Recognizers hear words where there is nothing, "yes" and "thank you" most of all: those are dropped.
    func arrange(_ heard: [SpokenWord]) -> [SpokenWord] {
        var words = heard.filter {
            $0.start < duration && loudest(from: $0.start - Self.near, to: $0.end + Self.near) >= limit
        }
        for i in words.indices { words[i].end = min(words[i].end, duration) }
        findBorders(of: &words)
        findCuts(between: &words)
        for i in words.indices {
            words[i].start = words[i].start.milliseconds
            words[i].end = words[i].end.milliseconds
            words[i].from = words[i].from?.milliseconds
            words[i].to = words[i].to?.milliseconds
        }
        return words
    }

    private func findBorders(of words: inout [SpokenWord]) {
        for i in words.indices {
            let start = words[i].start
            guard i > 0 else {
                if let pause = self.pause(before: start, notBefore: 0) { words[i].start = moved(words[i], to: pause) }
                words[i].end = max(words[i].end, words[i].start)
                continue
            }
            let before = words[i - 1]
            // Not into the word before: somebody who says "dikkat" is silent in the middle of it.
            let pause = self.pause(before: start, notBefore: before.start + min(0.1, (start - before.start) / 2))
            let touches = start - before.end <= Self.close
            if let first = touches ? pause : self.pause(after: before.end, before: start) {
                words[i - 1].end = max(first.start, before.start + Self.shortestWord)
            }
            if let pause { words[i].start = moved(words[i], to: pause) }
            words[i - 1].end = min(words[i - 1].end, words[i].start)
            words[i].end = max(words[i].end, words[i].start)
        }
        guard let last = words.last else { return }
        var end = last.end
        if let pause = self.pause(after: end, before: duration), pause.start < end + 0.5 {
            end = max(pause.start, last.start + Self.shortestWord)
        }
        words[words.count - 1].end = min(end, duration)
    }

    /// Where a word begins that follows a pause.
    private func moved(_ word: SpokenWord, to pause: Passage) -> Double {
        min(pause.end, min(word.start + Self.early, max(word.start, word.end - Self.shortestWord)))
    }

    private func findCuts(between words: inout [SpokenWord]) {
        for i in words.indices {
            let word = words[i]
            if i == 0 {
                words[i].from = word.start <= Self.edge ? 0
                    : quietest(from: word.start - Self.reach, to: word.start - Self.beforeWord)
            }
            guard i + 1 < words.count else {
                words[i].to = duration - word.end <= Self.edge ? duration
                    : quietest(from: word.end + Self.afterWord, to: word.end + Self.reach)
                return
            }
            let next = words[i + 1], gap = next.start - word.end
            if gap >= Self.longPause {
                words[i].to = quietest(from: word.end + Self.afterWord, to: word.end + Self.reach)
                words[i + 1].from = quietest(from: next.start - Self.reach, to: next.start - Self.beforeWord)
                continue
            }
            let cut = gap > 0
                ? quietest(from: word.end + min(Self.afterWord, 0.3 * gap), to: next.start - min(Self.beforeWord, 0.2 * gap))
                : quietest(from: max(next.start - Self.touching, word.middle),
                           to: min(next.start + Self.touching, next.middle))
            words[i].to = cut
            words[i + 1].from = cut
        }
    }
}

extension Double {
    /// Seconds with three decimals, rounded like on Windows
    var milliseconds: Double { (self * 1000).rounded(.toNearestOrEven) / 1000 }
}
