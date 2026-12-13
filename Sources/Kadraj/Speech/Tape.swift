import Foundation

/// The audible parts of a recording one after the other, as the recognition gets them. Where something was cut out of
/// the video there is only a short silence: nobody needs to hear the rest, or to pay for it.
/// Counts in steps of `WordTimes.step`. The same rules as on Windows (Tape in SpeechSound.cs).
struct Tape: Hashable {
    /// `count` steps of the recording from `start` on, which are at the place `at` of the tape.
    struct Piece: Hashable {
        var at: Int
        var start: Int
        var count: Int

        var end: Int { at + count }
    }

    /// The longest silence between two parts (steps)
    private static let silence = 100
    /// Words may be heard this much later than they were said (steps).
    private static let late = 20

    private(set) var pieces: [Piece] = []
    private(set) var length = 0

    /// - parts: in order, not overlapping
    /// - steps: how many the recording has
    init(_ parts: [Passage], steps: Int) {
        var last = 0
        for part in parts {
            let start = max(last, Int((part.start / WordTimes.step + 1e-6).rounded(.down)))
            let end = min(steps, Int((part.end / WordTimes.step - 1e-6).rounded(.up)))
            if end <= start { continue }
            if !pieces.isEmpty { length += min(Self.silence, start - last) }
            pieces.append(Piece(at: length, start: start, count: end - start))
            length += end - start
            last = end
        }
    }

    /// What it has of the recording
    var parts: [Passage] {
        pieces.map { (piece: Piece) -> Passage in
            Passage(start: Double(piece.start) * WordTimes.step, end: Double(piece.start + piece.count) * WordTimes.step)
        }
    }

    /// Several tapes, none of them longer than this; they end where it is quiet.
    /// - power: of every step of the recording
    /// - earliest: a tape may end anywhere from this length on; nil = only near the longest one
    func split(_ power: [Float], longest: Int, earliest: Int? = nil) -> [Tape] {
        var tapes: [Tape] = [], from = 0
        while length - from > longest {
            let to = calmest(power, from + (earliest ?? longest / 6 * 5), from + longest)
            tapes.append(part(from, to))
            from = to
        }
        return tapes + [from == 0 ? self : part(from, length)]
    }

    private func part(_ from: Int, _ to: Int) -> Tape {
        var tape = self
        tape.length = to - from
        tape.pieces = pieces.compactMap { piece in
            let start = max(piece.at, from), end = min(piece.end, to)
            return end > start ? Piece(at: start - from, start: piece.start + start - piece.at, count: end - start) : nil
        }
        return tape
    }

    /// The middle of the quietest half second in this part of the tape.
    private func calmest(_ power: [Float], _ from: Int, _ to: Int) -> Int {
        let window = 100
        var sums = [0.0], piece = 0
        for i in from..<to {
            while piece < pieces.count, pieces[piece].end <= i { piece += 1 }
            let isSound = piece < pieces.count && pieces[piece].at <= i
            sums.append(sums[i - from] + (isSound ? Double(power[pieces[piece].start + i - pieces[piece].at]) : 0))
        }
        var best = from, lowest = Double.infinity, i = from
        while i + window <= to {
            let sum = sums[i + window - from] - sums[i - from]
            if sum < lowest {
                lowest = sum
                best = i
            }
            i += window / 4
        }
        return best + window / 2
    }

    /// Moves a word from its place on the tape to the one in the recording.
    func moveToSource(_ word: inout SpokenWord) {
        let step = WordTimes.step
        var n = 0
        while n + 1 < pieces.count {
            let end = pieces[n].end, gap = pieces[n + 1].at - end
            // Right behind a part it is still the last word of it, heard a little late; after that the next one, heard
            // early.
            if word.start < Double(end + min(Self.late, gap / 2)) * step { break }
            n += 1
        }
        let piece = pieces[n]
        let first = Double(piece.start) * step, last = Double(piece.start + piece.count) * step
        let shift = Double(piece.start - piece.at) * step
        word.start = min(max(word.start + shift, first), last)
        word.end = min(max(word.end + shift, word.start), last)
    }
}
