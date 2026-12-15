import Foundation
import CoreGraphics

/// A recording as text: what Claude knows of it before it looks at any picture. The same words as on Windows (Digest.cs);
/// Claude reads them, so they are not translated.
enum Digest {
    static var noText: String {
        let button = String(localized: "Yazıya Dök")
        return "there is no text of what is said. The user can have it written down in Kadraj (\"\(button)\")."
    }

    /// A pause of this length begins a new line: there is a good place for a cut (seconds).
    private static let linePause = 0.6
    /// So much of the silence beside a word is needed for its quiet beginning and for its end to be heard (seconds).
    private static let beforeWord = 0.1, behindWord = 0.2
    /// In a part of at most this length every word has its time (seconds).
    private static let everyWord = 60.0
    /// Two clicks that are this close are one double click (seconds, fraction of the recording).
    private static let doubleTime = 0.5, doubleDistance = 0.01
    /// The mouse rests if it stays this long within this distance.
    private static let restTime = 2.0, restDistance = 0.015
    /// More clicks or keys than this are only counted: in games there are hundreds.
    private static let mostEvents = 150
    private static let mostRests = 40, fields = 60.0
    /// At least so many clicks, each this soon after the one before and about as far from the first, are told in one
    /// line (seconds, fraction of the recording).
    private static let burst = 4
    private static let burstTime = 3.0, burstDistance = 0.05
    /// Games hold the mouse in the middle. That says nothing.
    private static let middle = 0.02
    /// Between these somebody is said to speak. If there are too many, only longer pauses count (seconds).
    private static let voicePause = 0.8
    /// Speech that is longer than this has to be cut somewhere in between: in a pause of at least this length, with
    /// this distance to the next one (seconds).
    private static let longSpeech = 8.0, shortPause = 0.3, pauseDistance = 2.0
    /// Two sounds that get loud within this time get loud together (seconds).
    private static let together = 2.0
    /// Below this a voice is quiet, other sound is quiet, and nobody hears it any more (dB).
    private static let quietVoice = -26.0, quiet = -38.0, hardlyAudible = -50.0
    /// Answers that are longer than this come in parts (characters).
    private static let longest = 24_000

    private struct Line {
        var time: Double
        var text: String
    }

    private static func say(_ number: Double, _ digits: Int = 2) -> String { Arguments.say(number, digits) }

    private static func place(_ x: Double, _ y: Double) -> String { "\(say(x, 3)),\(say(y, 3))" }

    // MARK: In one line

    /// The beginning of the id is enough to tell recordings apart, and easier to repeat.
    static func id(of id: UUID) -> String {
        String(id.uuidString.replacingOccurrences(of: "-", with: "").lowercased().prefix(8))
    }

    /// - original: for a version that Claude has made: what it was made from
    static func card(_ p: Project, original: UUID?, hasText: Bool) -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.calendar = Calendar(identifier: .gregorian)
        formatter.dateFormat = "yyyy-MM-dd HH:mm"
        var parts = [formatter.string(from: p.createdAt), say(p.duration, 1) + " s recorded"]
        if abs(p.outputDuration - p.duration) > 0.1 { parts.append(say(p.outputDuration, 1) + " s in the video") }
        parts += contents(p, hasText: hasText)
        if let original { parts.append("YOUR VERSION of " + id(of: original)) }
        return "\(id(of: p.id)) \"\(p.name)\": " + parts.joined(separator: ", ")
    }

    private static func contents(_ p: Project, hasText: Bool) -> [String] {
        var kind = p.screen.kind == "window" ? "window" : "screen"
        if p.screen.game { kind = "game" }
        if p.screen.isCamera { kind = "camera alone" }
        if p.screen.isFilm { kind = "ready video" }
        var parts = ["\(kind) \(p.screen.pixelWidth)x\(p.screen.pixelHeight)"]
        if p.hasCameraVideo { parts.append(p.isFaceInFilm ? "face inside of the picture" : "camera") }
        if p.hasMicAudio { parts.append(p.screen.isFilm ? "sound" : "microphone") }
        if p.screen.hasSystemAudio { parts.append("sound of the computer") }
        parts.append(hasText ? "text of what is said" : "no text")
        return parts
    }

    // MARK: What happens

    /// - isPart: only a part was asked for
    /// - microphone: nil: there is none
    /// - computer: its sound; nil: there is none
    /// - camera: where a camera seems to be inside of the picture; nil: nobody has looked, or there is none
    static func write(_ p: Project, _ events: RecordingEvents, original: UUID?, from: Double, to: Double, isPart: Bool,
                      microphone: Listening?, computer: Listening?, camera: CGRect? = nil) -> String {
        var b = card(p, original: original, hasText: events.spoken != nil) + "\n"
        if events.isTextBusy { b += "Its text cannot be read at the moment, another program has the file.\n" }
        var lines: [Line] = [], hints: [String] = []
        if let spoken = events.spoken {
            addSentences(&lines, p, spoken, from, to, isExact: isPart && to - from <= everyWord)
        } else if let microphone, let voice = Self.voice(of: microphone, in: p) {
            addVoice(&hints, voice, isFilm: p.screen.isFilm, p.duration, from, to)
        }
        addMarks(&lines, events, from, to)
        addClicks(&lines, &hints, events, from, to)
        addKeys(&lines, &hints, events, from, to)
        if p.screen.hasPointer, events.clicks.count <= mostEvents { addRests(&lines, events, from, to) }
        let voiced = p.screen.isFilm ? "The sound of the video" : "The microphone"
        let loud = addLoudness(&hints, voiced, quietVoice, microphone, from, to)
        let others = addLoudness(&hints, "The sound of the computer", quiet, computer, from, to)
        let both = loud.filter { a in others.contains { abs($0.time - a.time) < together } }
        if !both.isEmpty {
            let times = both.map { say($0.time, 1) }.joined(separator: ", ")
            hints.append("Both get louder together at: \(times). Mostly something happens there.")
        }
        if let camera {
            hints.append("A camera seems to be a part of the picture, with a face that stays in its place: \(sides(camera)). "
                + "For a vertical clip with the face above, give that to face.")
        }
        if events.spoken == nil {
            let missing = p.hasMicAudio ? "T\(noText.dropFirst()) " : ""
            hints.append(missing + "Use look to see what happens.")
        }

        b += "\nWHAT HAPPENS" + (isPart ? " from \(say(from)) to \(say(to))" : "")
        b += " (seconds of the recording; places x,y as fractions, 0,0 = top left)\n"
        var budget = longest
        var rest: Double?
        for line in lines.ordered(by: { $0.time }) {
            budget -= line.text.utf16.count + 1
            if budget < 0 {
                rest = line.time
                break
            }
            b += line.text + "\n"
        }
        if lines.isEmpty { b += "Nothing that could be told in words.\n" }
        // Rounded up, the first of the rest would never be told.
        if let rest { b += "... The rest: read_recording with from \(say((rest * 100).rounded(.down) / 100))\n" }
        for hint in hints { b += "\n\(hint)\n" }
        b += "\nHOW IT IS EDITED NOW\n" + edit(p, events)
        return b
    }

    /// A word with the silence that it needs. Cuts on these borders and anywhere outside of them lose nothing of it.
    static func around(_ spoken: SpokenText, word: Int) -> Passage {
        let item = spoken.items[spoken.places[word]], heard = spoken.words[word]
        return Passage(start: max(item.from, heard.start - beforeWord), end: min(item.to, heard.end + behindWord))
    }

    private static func addSentences(_ lines: inout [Line], _ p: Project, _ spoken: SpokenText, _ from: Double, _ to: Double,
                                     isExact: Bool) {
        let texts = spoken.texts(p.corrections), firsts = spoken.transcript.firsts
        for (begin, end) in zip(firsts, firsts.dropFirst()) {
            var first = begin
            while first < end {
                var last = first
                while last + 1 < end,
                      around(spoken, word: last + 1).start - around(spoken, word: last).end < linePause { last += 1 }
                let range = first...last
                first = last + 1
                let start = around(spoken, word: range.lowerBound).start, stop = around(spoken, word: last).end
                if stop <= from || start >= to { continue }
                var words: [String] = []
                for i in range where !texts[i].isEmpty {
                    words.append(isExact ? "[\(say(around(spoken, word: i).start))]\(texts[i])" : texts[i])
                }
                if !words.isEmpty {
                    let text = words.joined(separator: " ")
                    lines.append(Line(time: start, text: "\(say(start))-\(say(stop)) says: \(text)"))
                }
            }
        }
    }

    private static func addMarks(_ lines: inout [Line], _ events: RecordingEvents, _ from: Double, _ to: Double) {
        for t in events.marks where t >= from && t <= to {
            lines.append(Line(time: t, text: say(t) + " MARK: the user marked this moment while recording"))
        }
    }

    private static func addClicks(_ lines: inout [Line], _ hints: inout [String], _ events: RecordingEvents, _ from: Double,
                                  _ to: Double) {
        let inside = 0.0...1.0
        let clicks = events.clicks.filter { $0.t >= from && $0.t <= to && inside.contains($0.x) && inside.contains($0.y) }
        if clicks.count > mostEvents {
            hints.append("\(clicks.count) clicks, too many to list. " + rate(clicks.map(\.t), from, to))
            return
        }
        func areClose(_ a: ClickEvent, _ b: ClickEvent, _ distance: Double) -> Bool {
            abs(a.x - b.x) < distance && abs(a.y - b.y) < distance
        }
        var i = 0
        while i < clicks.count {
            let c = clicks[i]
            var last = i
            while last + 1 < clicks.count, clicks[last + 1].t - clicks[last].t < burstTime,
                  areClose(clicks[last + 1], c, burstDistance) { last += 1 }
            let count = last - i + 1
            if count >= burst {
                let right = clicks[i...last].filter { $0.button == 1 }.count
                let rights = right > 0 ? ", \(right) of them right" : ""
                let times = "\(say(c.t))-\(say(clicks[last].t))"
                lines.append(Line(time: c.t, text: "\(times) \(count) clicks around \(place(c.x, c.y))\(rights)"))
                i = last + 1
                continue
            }
            var isDouble = false
            if i + 1 < clicks.count {
                let next = clicks[i + 1]
                isDouble = next.button == c.button && next.t - c.t < doubleTime && areClose(next, c, doubleDistance)
            }
            let single = c.button == 1 ? "right click" : c.button == 0 ? "click" : "middle click"
            let kind = isDouble ? "double click" : single
            lines.append(Line(time: c.t, text: "\(say(c.t)) \(kind) \(place(c.x, c.y))"))
            i += isDouble ? 2 : 1
        }
    }

    private static func addKeys(_ lines: inout [Line], _ hints: inout [String], _ events: RecordingEvents, _ from: Double,
                                _ to: Double) {
        let keys = events.keys.filter { $0.t >= from && $0.t <= to }
        if keys.count > mostEvents {
            hints.append("\(keys.count) keyboard shortcuts, too many to list. " + rate(keys.map(\.t), from, to))
            return
        }
        for k in keys { lines.append(Line(time: k.t, text: "\(say(k.t)) keys \(k.keys.joined(separator: "+"))")) }
    }

    /// How many there are when, as far as it fits into one line.
    private static func rate(_ times: [Double], _ from: Double, _ to: Double) -> String {
        let field = max(5, ((to - from) / fields).rounded(.up))
        var counts = [Int](repeating: 0, count: Int(((to - from) / field).rounded(.up)) + 1)
        for t in times { counts[Int((t - from) / field)] += 1 }
        var parts: [String] = []
        for (i, count) in counts.enumerated() where count > 0 {
            parts.append("\(say(from + Double(i) * field, 0)): \(count)")
        }
        return "How many begin in the \(say(field, 0)) s after each time: " + parts.joined(separator: ", ")
    }

    /// Where the mouse stays in one place, something is mostly being shown or talked about. The longest ones.
    private static func addRests(_ lines: inout [Line], _ events: RecordingEvents, _ from: Double, _ to: Double) {
        let way = events.cursor, inside = 0.0...1.0
        var rests: [(length: Double, line: Line)] = []
        var i = 0
        while i < way.count {
            let place = way[i]
            var last = i
            while last + 1 < way.count, abs(way[last + 1].x - place.x) < restDistance,
                  abs(way[last + 1].y - place.y) < restDistance { last += 1 }
            // The next sample belongs to the way away from there; until then it rested.
            let next = min(last + 1, way.count - 1)
            let start = max(place.t, from), end = min(way[next].t, to)
            let isHeld = abs(place.x - 0.5) < middle && abs(place.y - 0.5) < middle
            if end - start >= restTime, !isHeld, inside.contains(place.x), inside.contains(place.y) {
                let text = "\(say(start))-\(say(end)) mouse rests at \(Self.place(place.x, place.y))"
                rests.append((length: end - start, line: Line(time: start, text: text)))
            }
            i = last + 1
        }
        for rest in rests.ordered(by: { -$0.length }).prefix(mostRests) { lines.append(rest.line) }
    }

    /// When somebody speaks. nil: nobody can be heard, or not yet.
    static func voice(of microphone: Listening, in p: Project) -> WordTimes? {
        guard microphone.isDone, let power = microphone.power else { return nil }
        let voice = WordTimes(power: power, duration: p.duration)
        return voice.isSilent ? nil : voice
    }

    /// - isFilm: its sound can be anything, not only a voice.
    private static func addVoice(_ hints: inout [String], _ voice: WordTimes, isFilm: Bool, _ duration: Double,
                                 _ from: Double, _ to: Double) {
        let whole = [Passage(start: 0, end: duration)]
        var parts: [Passage] = []
        var shortest = voicePause
        while true {
            parts = Passage.without(whole, voice.pauses(shortest: shortest)).filter { $0.end > from && $0.start < to }
            if parts.count <= mostEvents || shortest > 60 { break }
            shortest *= 2
        }
        let times = parts.map { "\(say($0.start, 1))-\(say($0.end, 1))" }.joined(separator: ", ")
        let what = isFilm ? "Somebody speaks, or something else sounds, at: " : "Somebody speaks at: "
        hints.append(what + (parts.isEmpty ? "no time" : times))

        // The longest pauses are the best places for a cut.
        var cuts: [Double] = []
        for pause in voice.pauses(shortest: shortPause).ordered(by: { -$0.length }) {
            if cuts.count == mostEvents { break }
            let middle = (pause.start + pause.end) / 2
            guard middle > from, middle < to,
                  parts.contains(where: { $0.length > longSpeech && pause.start > $0.start && pause.end < $0.end }),
                  !cuts.contains(where: { abs($0 - middle) < pauseDistance }) else { continue }
            cuts.append(middle)
        }
        if !cuts.isEmpty {
            let places = cuts.sorted().map { say($0) }.joined(separator: ", ")
            hints.append("Short pauses inside of the longer parts, where a cut loses no syllable either: " + places)
        }
    }

    /// Returns the loudest moments.
    private static func addLoudness(_ hints: inout [String], _ what: String, _ quiet: Double, _ sound: Listening?,
                                    _ from: Double, _ to: Double) -> [Peak] {
        guard let sound else { return [] }
        guard sound.isDone else {
            hints.append("\(what) is still being listened to (\(say(sound.progress * 100, 0)) %). "
                + "Call this again a little later to learn when it is loud and when somebody speaks.")
            return []
        }
        guard let power = sound.power else {
            hints.append(what + " cannot be read.")
            return []
        }
        let loudness = Hearing.measure(power, from: from, to: to)
        if loudness.isSilent {
            hints.append(what + " is silent.")
            return []
        }
        var how = loudness.usual < quiet ? ", which is quiet" : ""
        if loudness.usual < hardlyAudible { how = ", which can hardly be heard" }
        let peaks = loudness.peaks.map { "\(say($0.time, 1)) (+\(say($0.above, 0)) dB)" }.joined(separator: ", ")
        hints.append("\(what) is usually at \(say(loudness.usual, 0)) dB\(how)."
            + (peaks.isEmpty ? "" : " Clearly louder at: " + peaks))
        return loudness.peaks
    }

    // MARK: How it is edited

    /// "bottomRight" -> "bottom right"
    private static func name(_ value: String) -> String {
        var name = ""
        for c in value {
            if c.isUppercase, !name.isEmpty { name += " " }
            name += c.lowercased()
        }
        return name
    }

    private static func placement(_ at: some CameraPlacement) -> String {
        switch at.kind {
        case .bubble:
            let spot = at.place.map { "place " + place($0.x, $0.y) } ?? name(at.corner.rawValue)
            return "corner (\(spot), size \(say(at.size)))"
        case .split: return "beside (\(name(at.side.rawValue)), share \(say(at.share)))"
        case .camera: return "full"
        case .screen: return "hidden"
        }
    }

    /// What of the recording lies under a camera that is seen over it, while nothing is enlarged.
    private static func covered(_ p: Project, _ at: some CameraPlacement, _ canvas: CGSize) -> String {
        guard at.kind == .bubble else { return "" }
        let arrangement = Arrangement(project: p, placement: at, canvas: canvas)
        guard let screen = arrangement.screen, let camera = arrangement.camera else { return "" }
        let under = camera.intersection(screen)
        if under.isEmpty { return ", covers nothing of the recording" }
        // The arrangement counts from the bottom.
        let crop = p.shownArea
        func across(_ x: CGFloat) -> String {
            let part: CGFloat = (x - screen.minX) / screen.width
            return say(Double(crop.minX + part * crop.width))
        }
        func down(_ y: CGFloat) -> String {
            let part: CGFloat = (screen.maxY - y) / screen.height
            return say(Double(crop.minY + part * crop.height))
        }
        return ", covers x \(across(under.minX))-\(across(under.maxX)), y \(down(under.maxY))-\(down(under.minY)) of the recording"
    }

    private static func sides(_ area: CGRect) -> String {
        let left = say(Double(area.minX), 3), top = say(Double(area.minY), 3)
        return "left \(left), top \(top), right \(say(Double(area.maxX), 3)), bottom \(say(Double(area.maxY), 3))"
    }

    private static func size(_ area: CGRect?) -> Double { area.map { Double($0.width * $0.height) } ?? 0 }

    /// The whole edit, with the same words as the fields of edit_recording.
    static func edit(_ p: Project, _ events: RecordingEvents) -> String {
        let canvas = CompositionBuilder.renderSize(for: p, longSide: 1920)
        let shape = EditPlan.shapes[AspectRatio.allCases.firstIndex(of: p.style.aspect) ?? 0]
        var b = "Video: \(say(p.outputDuration, 1)) s, shape \(shape) (\(Int(canvas.width))x\(Int(canvas.height)))\n"
        b += kept(p)
        if p.isFaceInFilm { b += "face: \(sides(p.faceArea)) of the recording counts as the camera\n" }
        if p.hasCameraVideo {
            let style = p.cameraStyle
            let form = style.shape == .roundedRect ? "rounded" : name(style.shape.rawValue)
            b += "camera: \(placement(style)), \(form)\(covered(p, style, canvas))\n"
            if !p.layouts.isEmpty { b += "camera_parts:\n" }
            for part in p.layouts {
                b += "  \(say(part.start))-\(say(part.end)) \(placement(part))\(covered(p, part, canvas))\n"
            }
        }
        b += p.zooms.isEmpty ? "zooms: none\n" : "zooms:\n"
        for zoom in p.zooms {
            var focus = " follows the mouse"
            if case let .manual(x, y) = zoom.focus { focus = " at " + place(x, y) }
            let isAuto = zoom.isAuto ? " (made automatically)" : ""
            b += "  \(say(zoom.start))-\(say(zoom.end)) scale \(say(zoom.scale))\(focus)\(isAuto)\n"
        }
        if p.crop != nil {
            b += "crop: \(sides(p.shownArea))"
            b += (Arrangement.isFilled(p) ? ", which fills its place in the video" : "") + "\n"
        }
        let margin = say(p.style.padding, 3), radius = say(p.style.cornerRadius, 0)
        let background = p.style.background.kind == .video ? "blur" : name(p.style.background.kind.rawValue)
        b += "frame: margin \(margin), corner_radius \(radius), background \(background)\n"
        let main = Arrangement(project: p, placement: p.cameraStyle, canvas: canvas)
        let seen = main.kind == .split ? size(main.screen) + size(main.camera)
            : main.kind == .camera ? size(main.camera) : size(main.screen)
        let filled = seen / Double(canvas.width * canvas.height)
        if filled < 0.6 {
            b += "  " + (main.kind == .split ? "Recording and camera fill" : "The recording fills")
            b += " only \(say(filled * 100, 0)) % of the picture.\n"
        }
        if p.screen.hasPointer {
            b += "pointer: " + (p.cursorStyle.visible ? "visible, size \(say(p.cursorStyle.size))" : "not visible") + "\n"
        }
        if events.spoken != nil {
            let style = p.subtitles
            let look = [style.look.rawValue, style.length.rawValue, style.position.rawValue].map { name($0) }
            b += "subtitles: " + (style.visible ? look.joined(separator: ", ") : "off") + "\n"
        }
        for mask in p.masks {
            let start = place(mask.x, mask.y), end = place(mask.x + mask.width, mask.y + mask.height)
            b += "hidden: \(say(mask.start))-\(say(mask.end)) \(name(mask.kind.rawValue)) from \(start) to \(end)\n"
        }
        var sound: [String] = []
        if p.hasMicAudio {
            let level = p.audio.micMuted ? "off" : say(p.audio.micVolume)
            sound.append("microphone \(level)" + (p.screen.isFilm ? " (the whole sound of this video)" : ""))
        }
        if p.screen.hasSystemAudio { sound.append("computer " + (p.audio.systemMuted ? "off" : say(p.audio.systemVolume))) }
        b += "sound: " + (sound.isEmpty ? "none" : sound.joined(separator: ", ")) + "\n"
        return b
    }

    /// Which parts of the recording the video has.
    private static func kept(_ p: Project) -> String {
        let entries = p.timeMap.entries
        if entries.count == 1, entries[0].clip.sourceDuration >= p.duration - 0.05, entries[0].clip.speed == 1 {
            return "keep: everything, nothing is cut\n"
        }
        var b = "keep: \(entries.count) parts\n"
        for entry in entries.prefix(mostEvents) {
            let clip = entry.clip
            let speed = clip.speed == 1 ? "" : " at speed \(say(clip.speed))"
            let start = say(entry.outputStart, 1), end = say(entry.outputEnd, 1)
            b += "  \(say(clip.sourceStart))-\(say(clip.sourceEnd))\(speed) -> in the video \(start)-\(end)\n"
        }
        if entries.count > mostEvents { b += "  ... and \(entries.count - mostEvents) more\n" }
        return b
    }
}
