#if KADRAJ_TOOLS
import Foundation

/// Writes down everything that both versions of Kadraj have to find out in the same way from a text: what a cut leaves,
/// how subtitles are divided, where words begin ... scripts/compat_text.py makes up the cases and compares the two.
/// The same lines as TextTools.cs.
struct TextTools {
    private struct Cases: Decodable {
        var all: [Case]
    }

    private struct Case: Decodable {
        var name: String
        var project: Project?
        var transcript: Transcript?
        var older: Transcript?
        var steps: [Step]?
        /// What a language model may answer
        var answer: String?
        var sound: Sound?
    }

    private struct Step: Decodable {
        var `do`: String
        var first: Int
        var last: Int
        var text: String?
    }

    /// A made-up recording: how loud it is for how many steps, and what a recognition has heard.
    private struct Sound: Decodable {
        var duration: Double
        var levels: [Double]
        var noise: [Double]
        var counts: [Int]
        var parts: [Passage]
        var longest: Int
        var answers: [String]
    }

    static func run(cases: URL, output: URL) -> Int32 {
        do {
            let all = try JSONDecoder().decode(Cases.self, from: Data(contentsOf: cases)).all
            var tools = TextTools()
            for each in all { tools.write(each) }
            try tools.text.write(to: output, atomically: true, encoding: .utf8)
            print("\(all.count) örnek")
            return 0
        } catch {
            print("Hata: \(error)")
            return 1
        }
    }

    private var text = ""

    private mutating func line(_ title: String, _ values: Any...) {
        text += title + ":"
        for value in values { text += " \(value)" }
        text += "\n"
    }

    /// Millionths of a second
    private func micro(_ seconds: Double) -> Int { Int((seconds * 1_000_000 + 0.5).rounded(.down)) }

    private func bits(_ values: [Bool]) -> String { values.map { $0 ? "1" : "0" }.joined() }

    private func list(_ values: [Int], _ separator: String = ",") -> String {
        values.map(String.init).joined(separator: separator)
    }

    private func show(_ part: Passage) -> String { "\(micro(part.start))-\(micro(part.end))" }

    private func show(_ word: SpokenWord) -> String {
        let from = word.from.map { String(micro($0)) } ?? "-", to = word.to.map { String(micro($0)) } ?? "-"
        return "[\(word.text)] \(micro(word.start)) \(micro(word.end)) \(from) \(to)"
    }

    private mutating func write(_ transcript: Transcript) {
        line("language", transcript.language)
        for part in transcript.covered { line("covered", show(part)) }
        line("sentences", list(transcript.firsts, " "))
        for word in transcript.words { line("word", show(word)) }
    }

    private mutating func write(_ spoken: SpokenText, _ project: Project) {
        let kept = spoken.kept(project.clips)
        for clip in project.clips { line("clip", micro(clip.sourceStart), micro(clip.sourceEnd), micro(clip.speed)) }
        line("kept", bits(kept))
        for each in project.corrections { line("correction", micro(each.start), "[\(each.was)]", "[\(each.text)]") }
        let texts = spoken.texts(project.corrections), isIn = spoken.words(in: kept)
        line("texts", texts.joined(separator: "|"))
        line("shown", spoken.shown(isIn, texts).joined(separator: "|"))
        for each in Fillers.find(in: texts, language: spoken.transcript.language, counts: isIn) {
            line("filler", "[\(each.name)]", each.isSound ? "sound" : "word", each.length, list(each.places))
        }
        let look = Subtitles(project: project, text: spoken)
        line("subtitles", look.lineLength, look.isFromRight ? "right" : "left", look.words.count)
        for cue in look.cues {
            let upper = look.line(of: cue, isLower: false)
            let lower = cue.upper < cue.count ? look.line(of: cue, isLower: true) : (text: "", places: [0])
            line("cue", cue.start, cue.end, cue.first, cue.count, cue.upper, "\(upper.text) / \(lower.text)",
                 list(upper.places), list(lower.places))
        }
        let duration = project.timeMap.outputDuration
        for i in 0...12 {
            let time = duration * Double(i) / 12
            line("moment", micro(time), look.cue(at: time).map { "\($0.first) \(look.spokenWord(of: $0, at: time))" } ?? "-")
        }
        line("srt", Subtitles.forFile(project: project, text: spoken).srt().replacingOccurrences(of: "\r\n", with: "¶"))
    }

    private mutating func write(_ each: Case) {
        text += "== \(each.name)\n"
        if let sound = each.sound { write(sound) }
        guard let transcript = each.transcript, var project = each.project else { return }
        write(transcript)
        for word in transcript.words {
            let units = word.text.units
            line("letters", "[\(String(units: Letters.core(units)))]",
                 "[\(String(units: Letters.plain(units, transcript.language)))]",
                 "[\(Letters.capitalized(word.text, transcript.language))]", Letters.width(units),
                 Letters.startsWithCapital(units) ? "A" : "a")
        }
        var spoken = SpokenText(transcript, duration: project.duration)
        for item in spoken.items { line("item", item.word ?? -1, micro(item.from), micro(item.to)) }
        for i in 0...transcript.sentences.count { line("first", spoken.firstItem(of: i)) }
        for i in 0...20 {
            let item = spoken.item(at: project.duration * Double(i) / 20)
            line("at", item ?? -1, item.map { spoken.sentence(at: $0) } ?? -1)
        }
        write(spoken, project)
        writeSuggestions(each.answer ?? "", spoken, project)
        let inside = Passage.of(project.clips)
        for part in inside { line("part", show(part)) }
        for part in Passage.without(inside, transcript.covered) { line("missing", show(part)) }
        for step in each.steps ?? [] {
            let isCorrection = step.do == "correct", text = step.text ?? ""
            let last = min(step.last, (isCorrection ? spoken.words.count : spoken.items.count) - 1)
            guard step.first <= last else { continue }
            let range = step.first...last
            line("step", step.do, step.first, last, "[\(text)]")
            if isCorrection {
                project.corrections = spoken.correct(project.corrections, range, text)
            } else {
                let chosen = spoken.items.indices.map { range.contains($0) }
                let clips = step.do == "cut" ? spoken.cut(project.clips, chosen) : spoken.restore(project.clips, chosen)
                if clips.isEmpty { line("nothing left") } else { project.clips = clips }
            }
            write(spoken, project)
        }
        guard let older = each.older else { return }
        var both = transcript
        both.complete(with: older)
        write(both)
        spoken = SpokenText(both, duration: project.duration)
        project.corrections = spoken.adopt(project.corrections)
        write(spoken, project)
    }

    private mutating func writeSuggestions(_ answer: String, _ spoken: SpokenText, _ project: Project) {
        let lines = Suggestions.lines(of: project, spoken), map = project.timeMap
        line("prompt", Suggestions.prompt(lines, duration: map.outputDuration).replacingOccurrences(of: "\n", with: "¶"))
        line("cost", micro(Suggestions.cost(of: lines)))
        guard let texts = Suggestions.read(answer, lines: lines) else { return line("no suggestions") }
        for title in texts.titles { line("title", "[\(title)]") }
        for chapter in texts.chapters { line("chapter", micro(chapter.start), "[\(chapter.title)]") }
        line("description", texts.fullDescription(in: map).replacingOccurrences(of: "\n", with: "¶"))
    }

    private mutating func write(_ sound: Sound) {
        var power: [Float] = []
        for (level, count) in zip(sound.levels, sound.counts) {
            for _ in 0..<count { power.append(Float(level * sound.noise[power.count % sound.noise.count])) }
        }
        let tapes = Tape(sound.parts, steps: power.count).split(power, longest: sound.longest)
        for tape in tapes {
            line("tape", tape.length, tape.pieces.map { "\($0.at),\($0.start),\($0.count)" }.joined(separator: " "))
        }
        let times = WordTimes(power: power, duration: sound.duration)
        line("speech", Int((times.speech * 1000 + 0.5).rounded(.down)), times.isSilent ? "silent" : "")
        line("tape costs", micro(TranscriptMaker.cost(of: sound.parts)))
        var maker = TranscriptMaker()
        for (tape, answer) in zip(tapes, sound.answers) {
            guard let heard = HeardText(json: Data(answer.utf8)) else { continue }
            maker.add(heard.segments, from: tape)
        }
        write(maker.transcript(language: "", engine: "", times: times, parts: sound.parts))
    }
}
#endif
