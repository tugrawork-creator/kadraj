import Foundation

/// What is said in the edited video, as subtitles. Both versions of Kadraj have to come to the same result: in the
/// picture and in the .srt file beside the video. The same as Subtitles.cs.
final class Subtitles: Sendable {
    /// Nobody understands more at this speed, and nobody could read it.
    private static let fastestSpeed = 2.001
    /// Longer lines are hard to read, however much room there is: normal ones and those of a few words.
    private static let longest = 42, longestBrief = 20

    let words: [SubtitleWord]
    let cues: [Cue]
    /// The most characters in a line
    let lineLength: Int
    /// Arabic, Hebrew, Urdu
    let isFromRight: Bool
    private let isBrief: Bool
    private let map: TimeMap

    /// As they are shown in the video.
    convenience init(project: Project, text: SpokenText) {
        self.init(project, text, length: project.subtitles.length, lineLength: Self.characters(project))
    }

    private init(_ project: Project, _ text: SpokenText, length: SubtitleLength, lineLength: Int) {
        self.lineLength = lineLength
        let language = text.transcript.language
        isFromRight = Letters.isFromRight(language)
        isBrief = length == .fewWords
        map = project.timeMap
        var words = CueMaker.prepare(Self.spoken(project, text, map))
        cues = CueMaker.make(&words, language: language, length: length, lineLength: lineLength,
                             duration: Self.milliseconds(map.outputDuration))
        self.words = words
    }

    /// For a file of their own: players show them in their own way, so they do not depend on how they look in the video.
    static func forFile(project: Project, text: SpokenText) -> Subtitles {
        Subtitles(project, text, length: .twoLines, lineLength: longest)
    }

    /// Whether both projects have the same subtitles, however they look.
    static func areSame(_ a: Project, _ b: Project) -> Bool {
        a.subtitles.length == b.subtitles.length && characters(a) == characters(b) && a.clips == b.clips
            && a.corrections == b.corrections
    }

    private static func milliseconds(_ seconds: Double) -> Int { Int((seconds * 1000 + 0.5).rounded(.down)) }

    /// The words of the video and when they are said there.
    private static func spoken(_ project: Project, _ text: SpokenText, _ map: TimeMap) -> [SubtitleWord] {
        let heard = text.words, count = heard.count
        var isIn = [Bool](repeating: false, count: count)
        var starts = [Int](repeating: 0, count: count), ends = starts
        var i = 0
        for entry in map.entries {
            let clip = entry.clip
            while i < count, heard[i].middle < clip.sourceStart { i += 1 }
            while i < count, heard[i].middle < clip.sourceEnd {
                isIn[i] = clip.speed <= fastestSpeed
                let start = max(heard[i].start, clip.sourceStart), end = min(heard[i].end, clip.sourceEnd)
                starts[i] = milliseconds(entry.outputStart + (start - clip.sourceStart) / clip.speed)
                ends[i] = max(starts[i], milliseconds(entry.outputStart + (end - clip.sourceStart) / clip.speed))
                i += 1
            }
        }
        let shown = text.shown(isIn, text.texts(project.corrections))
        var words: [SubtitleWord] = []
        for i in 0..<count where !shown[i].isEmpty {
            // A correction may be several words: each gets its part of the time.
            let time = ends[i] - starts[i], length = shown[i].utf16.count + 1
            var place = 0
            for part in shown[i].parts {
                let next = place + part.utf16.count + 1
                words.append(SubtitleWord(text: part, start: starts[i] + time * place / length,
                                          end: starts[i] + time * next / length,
                                          sentence: text.transcript.sentence(of: i)))
                place = next
            }
        }
        return words
    }

    // MARK: Size

    /// Height of the letters, ref px
    static func fontSize(_ style: SubtitleStyle) -> Double {
        (style.length == .fewWords ? 76 : 50) * (style.size.isFinite ? min(max(style.size, 0.5), 2) : 1)
    }

    /// Upright videos are watched on telephones, where buttons and a description lie over them.
    static func isUpright(_ aspect: Double) -> Bool { aspect < 0.7 }

    /// How wide a line may be, ref px
    static func room(_ aspect: Double) -> Double { 1080 * max(1, aspect) * (isUpright(aspect) ? 0.66 : 0.84) }

    private static func characters(_ project: Project) -> Int {
        let most = Double(project.subtitles.length == .fewWords ? longestBrief : longest)
        let fitting = (room(project.canvasAspect) / (fontSize(project.subtitles) * 0.5)).rounded(.down)
        return Int(min(max(fitting, 8), most))
    }

    /// Where their upper edge is, counted from the top of a canvas of this height. The lowest part belongs to the
    /// controls of players.
    static func top(_ position: SubtitlePosition, aspect: Double, canvas: Double, height: Double) -> Double {
        let isUpright = Self.isUpright(aspect)
        switch position {
        case .top: return canvas * (isUpright ? 0.15 : 0.07)
        case .middle: return (canvas - height) / 2
        case .bottom: return canvas * (isUpright ? 0.76 : 0.93) - height
        }
    }

    // MARK: Showing

    /// When a moment of the recording is in the edited video.
    func videoTime(atSource source: Double) -> Double { map.nearestOutputTime(atSource: source) }

    /// The cue at a moment of the edited video (seconds)
    func cue(at time: Double) -> Cue? {
        let t = Self.milliseconds(time)
        var low = 0, high = cues.count
        while low < high {
            let middle = (low + high) / 2
            if cues[middle].end <= t { low = middle + 1 } else { high = middle }
        }
        return low < cues.count && cues[low].start <= t ? cues[low] : nil
    }

    /// The word of the cue that is being said: 0 ... count - 1
    func spokenWord(of cue: Cue, at time: Double) -> Int {
        let t = Self.milliseconds(time)
        var i = 0
        while i + 1 < cue.count, words[cue.first + i + 1].start <= t { i += 1 }
        return i
    }

    /// The upper or the lower line, where each of its words begins in it (in UTF-16) and where the last one ends.
    func line(of cue: Cue, isLower: Bool) -> (text: String, places: [Int]) {
        let range = isLower ? cue.first + cue.upper..<cue.first + cue.count : cue.first..<cue.first + cue.upper
        var text = "", places: [Int] = []
        for i in range {
            if i > range.lowerBound, Letters.hasSpace(between: words[i - 1].text, and: words[i].text) { text += " " }
            places.append(text.utf16.count)
            text += isBrief && i == cue.last ? CueMaker.withoutEnding(words[i]) : words[i].text
        }
        return (text, places + [text.utf16.count])
    }

    /// The file that YouTube and players take. Nowhere is written down how it has to look, so this is what all of them
    /// understand: no two subtitles at once, no styles, none of the characters that some take for one.
    func srt() -> String {
        var file = "", before = -1
        for (i, cue) in cues.enumerated() {
            let start = max(cue.start, before + 1), end = max(cue.end, start + 1)
            before = end
            file += "\(i + 1)\r\n\(Self.clock(start)) --> \(Self.clock(end))\r\n"
            for isLower in cue.upper < cue.count ? [false, true] : [false] {
                file += line(of: cue, isLower: isLower).text.replacingOccurrences(of: "<", with: "‹")
                    .replacingOccurrences(of: ">", with: "›").replacingOccurrences(of: "{\\", with: "{ \\") + "\r\n"
            }
            file += "\r\n"
        }
        return file
    }

    private static func clock(_ t: Int) -> String {
        String(format: "%02d:%02d:%02d,%03d", t / 3_600_000, t / 60_000 % 60, t / 1000 % 60, t % 1000)
    }
}
