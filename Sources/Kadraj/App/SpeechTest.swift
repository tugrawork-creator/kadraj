#if KADRAJ_TOOLS
import AVFoundation
import CoreGraphics
import Foundation
import os

/// `--speech-test`: the rules for texts and subtitles, and the way of a recording to wiro.ai and back. Wiro is played
/// by scripts/fake_wiro.py on this Mac (KADRAJ_WIRO_URL); without it only the rules are tested. The same checks as on
/// Windows (SpeechTest.cs), and some for what only the Mac has.
enum SpeechTest {
    /// - folder: the one that the server works with, too
    /// - language: what is said to be spoken in the recording of the tests
    @MainActor
    static func run(folder: URL, language: String = "tr") async -> Int32 {
        WiroClient.pace = 0.02
        let checks = SpeechChecks(folder, language)
        await checks.everything()
        DevTools.log(checks.failures == 0 ? "Hepsi tamam" : "\(checks.failures) hata")
        return checks.failures == 0 ? 0 : 1
    }

    /// `--recognize`: writes down any sound with the recognition of this Mac.
    static func recognize(_ sound: URL, language: String = "tr") async -> Int32 {
        do {
            let languages = await AppleSpeech.languages()
            DevTools.log("Bu Mac'in dilleri: \(languages.joined(separator: " "))")
            let duration = try await AVURLAsset(url: sound).load(.duration).seconds
            let order = SpeechOrder(file: sound, duration: duration, parts: [Passage(start: 0, end: duration)],
                                    engine: .mac, language: language, terms: "")
            let last = OSAllocatedUnfairLock<SpeechStage?>(initialState: nil)
            let begin = ContinuousClock.now
            let result = try await Recognizer.run(order) { stage, _ in
                let isNew = last.withLock { (known: inout SpeechStage?) -> Bool in
                    defer { known = stage }
                    return known != stage
                }
                if isNew { DevTools.log("  (\(stage))") }
            }
            let seconds = begin.duration(to: .now) / Duration.seconds(1)
            for sentence in result.transcript.sentences {
                let start = sentence.words.first?.start ?? 0, end = sentence.words.last?.end ?? 0
                let text = sentence.words.map(\.text).joined(separator: " ")
                DevTools.log(String(format: "%8.2f – %.2f  ", start, end) + text)
            }
            let count = result.transcript.words.count
            DevTools.log("\(count) kelime, \(String(format: "%.1f", seconds)) sn sürdü")
            let isPatient = try await losesPieces(language)
            return count > 0 && isPatient ? 0 : 1
        } catch {
            DevTools.log("Hata: \(error.localizedDescription)")
            return 1
        }
    }
}

// MARK: - Pieces that macOS cannot cope with

extension SpeechTest {
    /// Whether the rest is kept if the recognition gives up on a piece. The files for the language have to be there.
    private static func losesPieces(_ language: String) async throws -> Bool {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("Deneme-\(UUID().uuidString).mov")
        defer { try? FileManager.default.removeItem(at: file) }
        _ = try await Recording.make(file)
        let whole = [Passage(start: 0, end: Recording.length)]
        let order = SpeechOrder(file: file, duration: Recording.length, parts: whole, engine: .mac, language: language,
                                terms: "")
        let pace = WiroClient.pace, asked = OSAllocatedUnfairLock(initialState: [String]())
        WiroClient.pace = 0.01
        defer {
            WiroClient.pace = pace
            Recognizer.testRecognition = nil
        }
        /// Hears one word in every piece, except in the broken ones.
        func hear(without broken: Set<String>) async throws -> SpeechResult {
            asked.withLock { $0 = [] }
            Recognizer.testRecognition = { (sound: URL) async throws -> [HeardSentence] in
                let name = sound.deletingPathExtension().lastPathComponent
                asked.withLock { $0.append(name) }
                if broken.contains(name) { throw DevTools.failure(73, "Denemelik hata") }
                return [HeardSentence(text: "Bir", start: 1, end: 2, words: [HeardWord(text: "Bir", start: 1, end: 2)])]
            }
            return try await Recognizer.run(order) { _, _ in }
        }
        func say(_ ok: Bool, _ what: String) -> Bool {
            DevTools.log("  \(ok ? "✓" : "✗ HATA:") \(what)")
            return ok
        }

        let all = try await hear(without: []), pieces = asked.withLock { $0 }
        let hasAll = all.trouble == nil && all.transcript.words.count == pieces.count
        let isWhole = say(hasAll && pieces.count > 1, "\(pieces.count) parça, hepsi duyuldu")
        let some = try await hear(without: ["0"]), names = asked.withLock { $0 }
        let tries = names.filter { $0 == "0" }.count, missing = Passage.without(whole, some.transcript.covered)
        let isTold = some.trouble?.message == "Denemelik hata", hasRest = some.transcript.words.count == pieces.count - 1
        let isFirst = missing.count == 1 && missing.first?.start == 0
        let isKept = say(tries == 4 && isTold && hasRest && isFirst, "ilk parça \(tries) kez denendi, gerisi duruyor")
        var isRefused = false
        do {
            _ = try await hear(without: Set(pieces))
        } catch {
            isRefused = error.localizedDescription == "Denemelik hata"
        }
        return say(isRefused, "hiçbiri olmayınca nedeni söyleniyor") && isWhole && isKept
    }
}

// MARK: - For the test of the editor, too (TextSelfTest.swift)

extension SpeechTest {
    /// Where a moment of the recording is in the sound that is sent; as simple as possible, to check Tape.
    static func onTape(_ parts: [Passage], _ time: Double) -> Double {
        var at = 0.0
        for (i, part) in parts.enumerated() {
            if i > 0 { at += min(0.5, part.start - parts[i - 1].end) }
            if time <= part.end { return at + time - part.start }
            at += part.length
        }
        return at
    }

    /// What the Wiro of the tests will answer: sentences end where they do, or after seven words.
    /// - folder: the one that the server works with
    static func publish(_ heard: [SpokenWord], _ parts: [Passage], language: String, in folder: URL) throws {
        var segments: [[String: Any]] = [], first = 0
        while first < heard.count {
            let end = heard[first...].firstIndex { $0.text.hasSuffix(".") }
            var words = Array(heard[first..<(end.map { $0 + 1 } ?? min(first + 7, heard.count))])
            first += words.count
            let last = words.count - 1
            if end == nil { words[last].text += "." }
            let rows = words.map { (word: SpokenWord) -> [String: Any] in
                ["text": word.text, "start": onTape(parts, word.start), "end": onTape(parts, word.end)]
            }
            let segment: [String: Any] = [
                "start": onTape(parts, words[0].start), "end": onTape(parts, words[last].end), "speaker": NSNull(),
                "text": words.map(\.text).joined(separator: " "), "words": rows,
            ]
            segments.append(segment)
        }
        let answer: [String: Any] = [
            "version": 1, "media": [String: Any](), "timing": "word", "speakers": [String: Any](),
            "segments": segments, "language": language,
        ]
        let data = try JSONSerialization.data(withJSONObject: answer)
        try data.write(to: folder.appendingPathComponent("transcript.json"))
    }
}

private typealias Recording = SpeechTest.Recording

/// One run of the tests: what they share, and how many of them have failed.
@MainActor
private final class SpeechChecks {
    private(set) var failures = 0
    private let folder: URL
    private let language: String
    private let whole = [Passage(start: 0, end: Recording.length)]

    init(_ folder: URL, _ language: String) {
        self.folder = folder
        self.language = language
    }

    private func check(_ ok: Bool, _ what: String) {
        DevTools.log("  \(ok ? "✓" : "✗ HATA:") \(what)")
        if !ok { failures += 1 }
    }

    /// Letter for letter: to Swift "é" is the same as "e" with an accent behind it.
    private func same(_ what: String, _ got: String, _ expected: String) {
        let isSame = got.units == expected.units
        check(isSame, isSame ? what : "\(what): \(got) yerine \(expected)")
    }

    /// "1.55", "12"
    private func number(_ value: Double) -> String { String(format: "%g", value) }

    /// A part that breaks off does not keep the others from being tried.
    private func attempt(_ part: () async throws -> Void) async {
        do {
            try await part()
        } catch {
            check(false, "yarıda kaldı: \(error.localizedDescription)")
        }
    }

    func everything() async {
        testLetters()
        testSubtitles()
        await attempt { try testSubtitleFile() }
        testCutting()
        testCompletion()
        testCorrections()
        testMending()
        testVideoTexts()
        testFillers()
        testFormats()
        testPieces()
        testSentences()
        await attempt { try await testStore() }
        await attempt {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            let recording = try await Recording.make(folder.appendingPathComponent("konusma.mov"))
            await attempt { try await testWordTimes(recording) }
            if WiroClient.testAddress == nil {
                DevTools.log("Wiro yok: bağlantı denenmedi")
            } else {
                await testWiro(recording)
            }
        }
    }

    /// In this order: what the server has seen by then is checked, too.
    private func testWiro(_ recording: Recording) async {
        await attempt { try await testKeys() }
        await attempt { try await testRecognition(recording) }
        await attempt { try await testParts(recording) }
        await attempt { try await testWriting() }
        await attempt { try await testTrouble(recording) }
        await attempt { try await testPatience(recording) }
        await attempt { try await testLongRecording(recording) }
        await attempt { try testLog() }
        await attempt { try await testAccount(recording) }
    }

    // MARK: - Rules

    private func plain(_ text: String, _ language: String) -> String {
        String(units: Letters.plain(text.units, language))
    }

    private func testLetters() {
        DevTools.log("Harfler")
        same("Türkçe küçük harf", plain("“IŞIKLARI”,", "tr") + " " + plain("İzmir’de", "tr"), "ışıkları izmir'de")
        same("İngilizce küçük harf", plain("I'm.", "en") + " " + plain("INDIA", "en"), "i'm india")
        let others = [plain("Ёлка!", "ru"), plain("Έλα;", "el"), plain("Žluťoučký", "cs")]
        same("öteki alfabeler", others.joined(separator: " "), "ёлка έλα žluťoučký")
        let capitals = ["“Łódź", "ılık", "5."].map { Letters.startsWithCapital($0.units) }
        check(capitals == [true, false, false], "büyük harf")
        check(Letters.width("日本語".units) == 6 && !Letters.hasSpace(between: "日本", and: "語")
            && Letters.hasSpace(between: "日本", and: "PC"), "Japonca")
        same("temizleme", Transcript.clean("  iki \r\n kelime\t") + "|" + Transcript.clean("cafe\u{301}"),
             "iki kelime|café")
    }

    /// A transcript that is said evenly: 60 ms for each letter, 40 ms between words, and half a second behind a full
    /// stop. "/" is a long pause.
    private func say(_ language: String, _ text: String) -> Transcript {
        var sentences = [SpokenSentence()], at = 0.5
        for word in text.parts {
            if word == "/" {
                at += 2
                continue
            }
            let end = at + 0.1 + 0.06 * Double(word.utf16.count)
            let spoken = SpokenWord(text: word, start: at.milliseconds, end: end.milliseconds)
            sentences[sentences.count - 1].words.append(spoken)
            let isEnd = [".", "?", "!"].contains { word.hasSuffix($0) }
            at = end + (isEnd ? 0.5 : 0.04)
            if isEnd { sentences.append(SpokenSentence()) }
        }
        return Transcript(language: language, sentences: sentences)
    }

    private func around(_ transcript: Transcript) -> Project {
        let end = transcript.words.last?.end ?? 0
        let screen = ScreenSource(pixelWidth: 1920, pixelHeight: 1080, scale: 1, kind: "display", title: "",
                                  hasSystemAudio: false)
        return Project(name: "Deneme", duration: (end + 1).rounded(.up), screen: screen, camera: nil)
    }

    private func show(_ subtitles: Subtitles) -> String {
        let cues = subtitles.cues.map { (cue: Cue) -> String in
            let upper = subtitles.line(of: cue, isLower: false).text
            return cue.upper < cue.count ? upper + "|" + subtitles.line(of: cue, isLower: true).text : upper
        }
        return cues.joined(separator: " / ")
    }

    private func testSubtitles() {
        DevTools.log("Altyazı")
        let transcript = say("tr", """
            Önce uygulamayı açıyoruz ve sağ üstteki kırmızı düğmeye basıyoruz. Kayıt bittikten sonra düzenleyici \
            kendiliğinden açılıyor. Evet, bu kadar kolay!
            """)
        var project = around(transcript)
        let text = SpokenText(transcript, duration: project.duration)
        func look() -> String { show(Subtitles(project: project, text: text)) }
        same("iki satır", look(), """
            Önce uygulamayı açıyoruz|ve sağ üstteki kırmızı düğmeye basıyoruz. / Kayıt bittikten sonra|düzenleyici \
            kendiliğinden açılıyor. / Evet, bu kadar kolay!
            """)
        project.subtitles.length = .oneLine
        same("tek satır", look(), """
            Önce uygulamayı açıyoruz / ve sağ üstteki kırmızı düğmeye basıyoruz. / Kayıt bittikten sonra / düzenleyici \
            kendiliğinden açılıyor. / Evet, bu kadar kolay!
            """)
        project.subtitles.length = .fewWords
        same("birkaç kelime", look(), """
            Önce uygulamayı / açıyoruz / ve sağ / üstteki kırmızı / düğmeye basıyoruz / Kayıt bittikten / sonra \
            düzenleyici / kendiliğinden / açılıyor / Evet / bu kadar kolay!
            """)
        testFile(Subtitles.forFile(project: project, text: text))

        // Cut: "ve sağ üstteki kırmızı"; faster; said wrongly.
        let words = transcript.words
        let cut = words[3].start, back = words[7].start, fast = words[8].end + 0.2, slow = words[14].end + 0.2
        project.clips = [
            ClipSegment(sourceStart: 0, sourceEnd: cut), ClipSegment(sourceStart: back, sourceEnd: fast, speed: 2),
            ClipSegment(sourceStart: fast, sourceEnd: slow, speed: 4),
            ClipSegment(sourceStart: slow, sourceEnd: project.duration),
        ]
        project.corrections = text.correct(project.corrections, 16...16, "gerçekten bu")
        project.subtitles.length = .twoLines
        same("kesilmiş, hızlandırılmış, düzeltilmiş", look(),
             "Önce uygulamayı açıyoruz|düğmeye basıyoruz. / Evet, gerçekten bu kadar kolay!")
        let cues = Subtitles(project: project, text: text).cues
        let end = Int((project.timeMap.outputDuration * 1000).rounded()), last = cues.last?.end ?? 0
        check(last <= end && cues.allSatisfy { $0.end > $0.start }, "videonun sonunda bitiyor")

        let normal = Subtitles(project: around(transcript), text: text).lineLength
        project.screen.pixelWidth = 1080
        project.screen.pixelHeight = 1920
        let upright = Subtitles(project: project, text: text).lineLength
        check(upright == 28 && normal == 42, "dikey videoda satırlar kısa")
        let nothing = Subtitles(project: project, text: SpokenText(Transcript(), duration: project.duration))
        check(nothing.cues.isEmpty && nothing.cue(at: 1) == nil, "boş metin")
    }

    private func testFile(_ subtitles: Subtitles) {
        let start = """
            1\r\n00:00:00,500 --> 00:00:05,620\r\nÖnce uygulamayı açıyoruz\r\nve sağ üstteki kırmızı düğmeye \
            basıyoruz.\r\n\r\n2\r\n
            """
        check(subtitles.srt().units.starts(with: start.units), "dosya görünüme bağlı değil")
        guard let first = subtitles.cues.first else { return }
        let behind = subtitles.cue(at: Double(first.end) / 1000)
        check(subtitles.cue(at: 0.4) == nil && subtitles.cue(at: 0.5) == first && behind != first, "zamanlar")
        let words = [0.5, 1].map { subtitles.spokenWord(of: first, at: $0) }
        check(words == [0, 1], "söylenen kelime")
    }

    private func testSubtitleFile() throws {
        DevTools.log("Altyazı dosyası")
        let transcript = say("tr", "Önce uygulamayı açıyoruz. Sonra kayıt başlıyor.")
        var project = around(transcript)
        let text = SpokenText(transcript, duration: project.duration)
        project.export.subtitleFile = true
        let files = FileManager.default, place = folder.appendingPathComponent("altyazi")
        try? files.removeItem(at: place)
        try files.createDirectory(at: place, withIntermediateDirectories: true)
        let video = place.appendingPathComponent("Ders.mp4"), file = place.appendingPathComponent("Ders.tr.srt")
        func write(_ hasReplaced: Bool) throws -> String {
            let made = try SubtitleFile.writeBeside(video, hasReplaced: hasReplaced, project: project, text: text)
            let all = try files.contentsOfDirectory(atPath: place.path(percentEncoded: false)).sorted()
            return (made?.lastPathComponent ?? "yok") + ": " + all.joined(separator: " ")
        }
        same("videonun yanında", try write(false), "Ders.tr.srt: Ders.tr.srt")
        let first = try String(contentsOf: file, encoding: .utf8), all = project.clips
        project.clips = text.cut(all, text.items.map { $0.word == 0 })
        same("başkasının dosyası duruyor", try write(false), "Ders (2).tr.srt: Ders (2).tr.srt Ders.tr.srt")
        try files.removeItem(at: place.appendingPathComponent("Ders (2).tr.srt"))
        same("video değişince o da değişiyor", try write(true), "Ders.tr.srt: Ders.tr.srt")
        let second = try String(contentsOf: file, encoding: .utf8)
        check(second != first && second.contains("Uygulamayı açıyoruz."), "yeni altyazı")
        project.export.subtitleFile = false
        try Data(second.replacingOccurrences(of: "Uygulamayı", with: "Programı").utf8).write(to: file)
        same("elle düzeltilen, aynı kesim", try write(true), "yok: Ders.tr.srt")
        project.clips = all
        same("elle düzeltilen, başka kesim", try write(true), "yok: ")
        project.export.subtitleFile = true
        project.clips[0].speed = 3
        same("okunamayacak kadar hızlı", try write(true), "yok: ")
        check(!SubtitleFile.hasLines(project, text), "kaydedilecek altyazı yok")

        let names = ["tr", "zh-Hans", "", "a:b", "tr/../../x"].map { (language: String) -> String in
            SubtitleFile.name(for: "V", text: SpokenText(Transcript(language: language), duration: 1))
        }
        same("adı bozuk dil", names.joined(separator: " "), "V.tr.srt V.zh-Hans.srt V.srt V.ab.srt V.trx.srt")
        let places = [firstPlace(.square, .bottomRight), firstPlace(.square, .topRight),
                      firstPlace(.landscape16x9, .bottomRight), firstPlace(.portrait9x16, .bottomLeft)]
        same("altyazının ilk yeri", places.joined(separator: " "), "top bottom bottom bottom")
    }

    /// Where the subtitles are when they are switched on for the first time: not over the face.
    private func firstPlace(_ aspect: AspectRatio, _ corner: ScreenCorner) -> String {
        let screen = ScreenSource(pixelWidth: 1920, pixelHeight: 1080, scale: 1, kind: "display", title: "",
                                  hasSystemAudio: false)
        let camera = CameraSource(hasVideo: true, hasAudio: false, pixelWidth: 1280, pixelHeight: 720)
        var project = Project(name: "Deneme", duration: 10, screen: screen, camera: camera)
        project.style.aspect = aspect
        project.cameraStyle.corner = corner
        project.showSubtitles(true)
        return "\(project.subtitles.position)"
    }

    private func show(_ clips: [ClipSegment]) -> String {
        let all = clips.map { (clip: ClipSegment) -> String in
            let place = number(clip.sourceStart) + "-" + number(clip.sourceEnd)
            return clip.speed == 1 ? place : place + "x" + number(clip.speed)
        }
        return all.joined(separator: " ")
    }

    private func testCutting() {
        DevTools.log("Metinden kesme")
        // Words of half a second with a tenth between them, then a pause of three seconds.
        let words = (0..<8).map { (i: Int) -> SpokenWord in
            let start: Double = 1 + Double(i) * 0.6 + (i >= 4 ? 3 : 0)
            return SpokenWord(text: "k\(i)", start: start, end: start + 0.5, from: start - 0.05, to: start + 0.55)
        }
        let transcript = Transcript(language: "tr", sentences: [SpokenSentence(words: words)])
        let text = SpokenText(transcript, duration: 12)
        let pauses = text.items.indices.filter { text.items[$0].isPause }
        check(text.items.count == 11 && pauses == [0, 5, 10], "sekiz kelime, üç sessizlik")
        func choose(_ places: Int...) -> [Bool] { text.items.indices.map { places.contains($0) } }

        let all = [ClipSegment(sourceStart: 0, sourceEnd: 12)]
        let one = text.cut(all, choose(2, 3))
        same("iki kelime kesildi", show(one), "0-1.55 2.75-12")
        check(one.first?.id == all[0].id && one.last?.id != all[0].id, "ilk parça aynı klip")
        let kept = text.kept(one)
        check(kept.indices.filter { !kept[$0] } == [2, 3], "metinde de kesik görünüyor")
        same("geri getirildi", show(text.restore(one, choose(2, 3))), "0-12")
        same("yalnız biri geri getirildi", show(text.restore(one, choose(3))), "0-1.55 2.15-12")
        same("yanındaki kesildi", show(text.cut(one, choose(4))), "0-1.55 3.35-12")
        same("sessizlik kesildi", show(text.cut(all, choose(5))), "0-3.35 6.35-12")
        check(text.cut(all, text.items.map { _ in true }).isEmpty, "geriye hiçbir şey kalmıyor")
        // A scrap between two cuts that has nothing to say goes as well.
        let cut = [ClipSegment(sourceStart: 0, sourceEnd: 2), ClipSegment(sourceStart: 3.2, sourceEnd: 12)]
        same("kırıntı kalmıyor", show(text.cut(cut, choose(5, 6, 7, 8, 9, 10))), "0-2")
        // Different speeds cannot become one clip.
        let fast = [ClipSegment(sourceStart: 0, sourceEnd: 1.55, speed: 2),
                    ClipSegment(sourceStart: 2.15, sourceEnd: 12)]
        same("hızlar kalıyor", show(text.restore(fast, choose(2))), "0-2.15x2 2.15-12")
        let faster = [fast[0], ClipSegment(sourceStart: 3.35, sourceEnd: 12, speed: 2)]
        same("araya giren de hızlı", show(text.restore(faster, choose(3))), "0-1.55x2 2.15-2.75x2 3.35-12x2")
        same("başa giren de hızlı", show(text.restore([faster[1]], choose(2))), "1.55-2.15x2 3.35-12x2")
    }

    private func testCompletion() {
        DevTools.log("Yeniden yazıya dökme")
        func passages(_ times: (Double, Double)...) -> [Passage] { times.map { Passage(start: $0.0, end: $0.1) } }
        func list(_ parts: [Passage]) -> String {
            parts.map { number($0.start) + "-" + number($0.end) }.joined(separator: " ")
        }
        let clips = [ClipSegment(sourceStart: 0, sourceEnd: 2), ClipSegment(sourceStart: 2, sourceEnd: 3, speed: 2),
                     ClipSegment(sourceStart: 5, sourceEnd: 9)]
        let parts = Passage.of(clips)
        same("videodaki bölümler", list(parts), "0-3 5-9")
        same("eksik bölümler", list(Passage.without(parts, passages((1, 2.5), (4, 5), (8, 20)))), "0-1 2.5-3 5-8")
        same("bitişik bölümler", list(Passage.joined(passages((4, 6), (0, 2), (2, 3), (5, 5.5)))), "0-3 4-6")

        // "ııı" and the second sentence had been cut out when it was written down again.
        var old = say("tr", "bugün ııı size anlatacağım. Bunu sonra kestim. Şimdi başlıyoruz.")
        old.covered = passages((0, 20))
        var first = say("tr", "Bugün xxx size anlatacağım.").sentences[0], last = old.sentences[2]
        first.words.remove(at: 1)
        for i in last.words.indices {
            last.words[i].start += 0.02
            if last.words[i].text == "başlıyoruz." { last.words[i].text = "başlayalım." }
        }
        let gone = passages((old.words[1].start, old.words[1].end),
                            (old.words[4].start - 0.1, old.words[6].end + 0.1))
        var again = Transcript(language: "tr", covered: Passage.without(old.covered, gone), sentences: [first, last])
        again.complete(with: old)
        let sentences = again.sentences.map { $0.words.map(\.text).joined(separator: " ") }
        same("kesilmiş kelimeler duruyor", sentences.joined(separator: " / "),
             "Bugün ııı size anlatacağım. / Bunu sonra kestim. / Şimdi başlayalım.")
        check(again.covered == old.covered && again.firsts == [0, 4, 7, 9], "bütün kayıt dinlenmiş sayılıyor")
        var english = say("en", "Today.")
        english.complete(with: old)
        check(english.words.count == 1, "başka dil karışmıyor")
    }

    private func testCorrections() {
        DevTools.log("Düzeltme")
        let text = SpokenText(say("tr", "bu kadraş uygulaması çok iyi"), duration: 5)
        func show(_ corrections: [Correction]) -> String { text.texts(corrections).joined(separator: "|") }
        let one = text.correct([], 1...1, " Kadraj ")
        same("bir kelime", show(one), "bu|Kadraj|uygulaması|çok|iyi")
        let all = text.correct(one, 0...4, "Bu Kadraj'ın uygulaması gerçekten çok iyi.")
        same("bütün cümle", show(all), "Bu|Kadraj'ın|uygulaması gerçekten|çok|iyi.")
        same("silinen kelime", show(text.correct(all, 1...1, "")), "Bu||uygulaması gerçekten|çok|iyi.")
        check(text.correct(all, 0...4, "bu kadraş uygulaması çok iyi").isEmpty,
              "eski hâline dönünce düzeltme kalmıyor")
        // Written down anew: the same words a little later, another one is recognized rightly now.
        var again = say("tr", "bu Kadraj uygulaması çok iyi").sentences[0]
        for i in again.words.indices { again.words[i].start += 0.08 }
        let newer = SpokenText(Transcript(language: "tr", sentences: [again]), duration: 5)
        same("yeniden yazıya dökülünce", newer.texts(newer.adopt(all)).joined(separator: "|"),
             "Bu|Kadraj|uygulaması gerçekten|çok|iyi.")
        // The same words with a comma, with a capital: not everyone who listens writes them.
        func adopt(_ now: String, _ word: Int, _ written: String) -> String {
            let heard = SpokenText(say("tr", now), duration: 5)
            let adopted = heard.adopt(text.correct([], word...word, written))
            return "\(adopted.count) " + heard.texts(adopted).joined(separator: "|")
        }
        same("virgül ve büyük harf", adopt("Bu Kadraş, uygulaması", 1, "kadraj"), "1 Bu|Kadraj,|uygulaması")
        same("elle konan işaretler", adopt("bu kadraş, uygulaması", 1, "“Kadraj”"), "1 bu|“Kadraj”|uygulaması")
        same("silinen söz geri gelmiyor", adopt("bu kadraş, uygulaması", 1, ""), "1 bu||uygulaması")
        same("artık doğru duyulan", adopt("Bu kadraş uygulaması", 0, "Bu"), "0 Bu|kadraş|uygulaması")
    }

    private func testMending() {
        DevTools.log("Sözü kesilen cümleler")
        let text = SpokenText(say("tr", """
            Iıı, şimdi başlıyoruz eee. Önce açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”
            """), duration: 20)
        func show(without cut: [Int], _ corrections: [Correction] = []) -> String {
            let isIn = text.words.indices.map { !cut.contains($0) }
            return text.shown(isIn, text.texts(corrections)).filter { !$0.isEmpty }.joined(separator: " ")
        }
        same("hiçbir şey kesilmeyince", show(without: []),
             "Iıı, şimdi başlıyoruz eee. Önce açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”")
        same("başı ve sonu", show(without: [0, 3]),
             "Şimdi başlıyoruz. Önce açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”")
        same("virgülün yerine", show(without: [6, 7, 8, 9]),
             "Iıı, şimdi başlıyoruz eee. Önce açıyoruz! “Sonra ilk video hazır”")
        same("iki cümle bir oldu", show(without: [2, 3, 4]),
             "Iıı, şimdi açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”")
        same("özel ad olduğu gibi", show(without: [4, 5, 6]),
             "Iıı, şimdi başlıyoruz eee. iPhone ile çekiyoruz! “Sonra ilk video hazır”")
        same("büyük İ", show(without: [10]),
             "Iıı, şimdi başlıyoruz eee. Önce açıyoruz, sonra iPhone ile çekiyoruz! İlk video hazır”")
        same("bir kelime kaldı", show(without: [0] + Array(2...13)), "Şimdi.")
        same("elle yazılan olduğu gibi", show(without: [0, 3], text.correct([], 1...2, "hemen başlarız")),
             "hemen başlarız Önce açıyoruz, sonra iPhone ile çekiyoruz! “Sonra ilk video hazır”")

        let small = "ılık istanbul çay “élan žlutý ŷ ÿ ёлка привет έλα όχι ßa 3d 日本 …"
        let large = small.parts.map { Letters.capitalized($0, "tr") } + [Letters.capitalized("istanbul", "en")]
        same("büyük harfler", large.joined(separator: " "),
             "Ilık İstanbul Çay “Élan Žlutý Ŷ Ÿ Ёлка Привет Έλα Όχι ßa 3d 日本 … Istanbul")
        // 0x3A2 is no character.
        for c: UInt16 in 0x41..<0x500 where c != 0x3A2 && Letters.isCapital(c) && !"ÂÎÛ".units.contains(c) {
            let capital = String(units: [c]), found = Letters.capitalized(plain(capital, "tr"), "tr")
            if found.units != [c] { same("büyük ve küçük \(c)", found, capital) }
        }
    }

    private func testVideoTexts() {
        DevTools.log("YouTube metinleri")
        let transcript = say("tr", """
            Merhaba, hoş geldiniz. Iıı, bugün kayıt alacağız. Önce düğmeye basıyoruz. Sonra bekliyoruz.
            """)
        var project = around(transcript)
        let text = SpokenText(transcript, duration: project.duration)
        project.clips = text.cut(project.clips, text.items.map { $0.word == 3 })
        let lines = Suggestions.lines(of: project, text)
        same("cümleler", lines.map(\.text).joined(separator: "|"),
             "Merhaba, hoş geldiniz.|Bugün kayıt alacağız.|Önce düğmeye basıyoruz.|Sonra bekliyoruz.")
        guard lines.count == 4 else { return }
        check(lines[1].source == transcript.words[4].start && lines[1].time < lines[1].source
            && lines[0].time == lines[0].source, "kayıttaki ve videodaki zamanları")
        testAnswers(lines)
        testChapters()
        let names = [SubtitleFile.name(for: "Video 1.5", text: text),
                     SubtitleFile.name(for: "V", text: SpokenText(Transcript(), duration: 1))]
        same("dosya adı", names.joined(separator: " "), "Video 1.5.tr.srt V.srt")
    }

    /// What language models write
    private func testAnswers(_ lines: [Suggestions.Line]) {
        let answer = #"""
            Tabii! ```json
            {"titles":[" Bir ","Bir","","İki <b>","Üç","Dört"],
            "description":"İlk satır \r\n\n\n\n • madde\n• madde 2\n",
            "chapters":[{"sentence":1,"title":"A"},{"sentence":1,"title":"tekrar"},{"sentence":3,"title":" "},
            {"sentence":3,"title":"B"},{"sentence":2,"title":"geri"},{"sentence":5,"title":"yok"},
            {"title":"numarasız"}]}
            ```
            """#
        let made = Suggestions.read(answer, lines: lines) ?? VideoTexts()
        same("başlıklar", made.titles.joined(separator: "|"), "Bir|İki ‹b›|Üç")
        same("açıklama", made.description.replacingOccurrences(of: "\n", with: "¶"), "İlk satır¶¶• madde¶• madde 2")
        let chapters = made.chapters.map { $0.title + number($0.start) }
        same("bölümler", chapters.joined(separator: " "), "A0.5 B" + number(lines[2].source))
        let useless = ["Bunu yapamam.", #"{"titles":[],"description":" "}"#, "{{", #"{"titles":7}"#]
        check(useless.allSatisfy { Suggestions.read($0, lines: lines) == nil }, "işe yaramayan cevaplar")
        let a = String(repeating: "a", count: 60), b = String(repeating: "b", count: 60)
        let short = Suggestions.read("{\"titles\":[\"\(a) \(b)\"]}", lines: lines)
        same("uzun başlık kısaltıldı", short?.titles.first ?? "", a + "…")
    }

    private func testChapters() {
        // Source seconds of a recording of two minutes; 30 seconds in the middle are cut out.
        let map = TimeMap(clips: [ClipSegment(sourceStart: 0, sourceEnd: 40),
                                  ClipSegment(sourceStart: 70, sourceEnd: 120)])
        func chapters(_ starts: Double...) -> String {
            let all = zip("abcdefg", starts).map { Chapter(start: $1, title: String($0)) }
            let shown = VideoTexts(chapters: all).chapters(in: map)
            return shown.map { $0.title + number($0.start) }.joined(separator: " ")
        }
        same("videodaki yerleri", chapters(1.5, 20.9, 75, 100), "a0 b20 c45 d70")
        same("kesilen bölüm", chapters(1, 20, 45, 60, 75), "a0 b20 e45")
        same("çok kısa olanlar", chapters(0, 5, 30, 36, 75, 119), "b0 c30 e45")
        same("kesilenin adı kalmıyor", chapters(0, 20, 42, 69.5, 77, 84, 100), "a0 b20 d40 f54 g70")
        same("üçten az", chapters(0, 30, 35), "")
        let three = [Chapter(start: 0, title: "a"), Chapter(start: 20, title: "b"), Chapter(start: 75, title: "c")]
        let full = VideoTexts(description: "X", chapters: three).fullDescription(in: map)
        same("tam metin", full.replacingOccurrences(of: "\n", with: "¶"), "X¶¶00:00 a¶00:20 b¶00:45 c")
    }

    private func testFillers() {
        DevTools.log("Dolgu sesleri")
        func find(_ language: String, _ text: String) -> String {
            let words = text.parts
            let found = Fillers.find(in: words, language: language, counts: words.map { _ in true })
            let names = found.map { (each: Filler) -> String in
                let places = each.places.map { String($0) }.joined(separator: ",")
                return each.name + (each.isSound ? "*" : "") + places
            }
            return names.joined(separator: " ")
        }
        same("Türkçe", find("tr", "Iıı, şimdi şey yani bir şey söyleyeceğim. Eee… hani ıı bu iş işte hmm"),
             "ıı*0,9 eee*7 hmm*13 şey2 yani3 işte12 hani8")
        same("İngilizce", find("en", "Um, so, I like it. It was, like, uh huh, you know, umm good"),
             "um*0,12 like7 you know10 so1")
        same("Almanca", find("de", "äh er hat ähm er halt"), "äh*0 ähm*3 halt5")
        same("bilinmeyen dil", find("xx", "er um hmm"), "hmm*2")
    }

    /// The real keychain. Only where nobody has anything in it: on the machines of GitHub.
    private func testStore() async throws {
        guard ProcessInfo.processInfo.environment["GITHUB_ACTIONS"] == "true" else { return }
        DevTools.log("Anahtar Zinciri")
        let work = Task.detached { () async throws -> [Bool] in
            let store = WiroKeychain(service: "app.kadraj.studio.wiro.test")
            let first = WiroKey(key: "anahtar-1", secret: "gizli-1"), second = WiroKey(key: "anahtar-2", secret: "")
            var answers: [Bool] = []
            store.delete()
            let nothing = try store.load()
            answers.append(nothing == nil && !store.hasKey)
            try store.save(first)
            let one = try store.load()
            answers.append(store.hasKey && one?.key == first && one?.isOld == false)
            try store.save(second)
            let other = try store.load()
            answers.append(other?.key == second)
            store.delete()
            let rest = try store.load()
            answers.append(rest == nil && !store.hasKey)
            return answers
        }
        // If macOS has a question, nobody is there to answer it.
        guard let result = await RecWait.limited(to: 60, { await work.result }) else {
            return check(false, "cevap vermiyor")
        }
        let names = ["boş", "yazılan aynen okundu", "yenisi eskinin yerine geçti", "silindi"]
        let answers = try result.get()
        for (ok, name) in zip(answers, names) { check(ok, name) }
    }

    // MARK: - What only the Mac has

    private func testFormats() {
        guard AppLanguage.isTurkish else { return }
        DevTools.log("Ücretler ve süreler")
        let prices: [Double] = [0, 0.004, 0.15, 12.5], times: [Double] = [3, 35, 120, 130, 3900]
        let lengths: [Double] = [0.04, 4.2, 65.3, 3765.5]
        same("ücret", prices.map { SpeechFormat.dollars($0) }.joined(separator: "|"),
             "0,00 $|1 sentten az|0,15 $|12,50 $")
        same("yaklaşık süre", times.map { SpeechFormat.roughly($0) }.joined(separator: "|"),
             "birkaç saniye|35 sn|2 dk|2 dk 10 sn|1 sa 5 dk")
        same("uzunluk", lengths.map { SpeechFormat.length($0) }.joined(separator: "|"),
             "0,0 sn|4,2 sn|1:05,3|1:02:45")
    }

    /// The recognition of macOS gets short pieces.
    private func testPieces() {
        DevTools.log("Mac: parçalar")
        // 50 seconds of sound that stops for half a second every eight seconds.
        let power = (0..<10_000).map { (i: Int) -> Float in i % 1600 < 100 ? 0 : 0.01 }
        let pieces = Tape([Passage(start: 0, end: 50)], steps: power.count).split(power, longest: 4000, earliest: 1200)
        check(pieces.map(\.length) == [1650, 1600, 1600, 1600, 3550], "sessizlikte bitiyorlar")
        let starts = pieces.map { $0.pieces.first?.start ?? -1 }
        check(starts == [0, 1650, 3250, 4850, 6450], "hiçbir şey arada kalmıyor")

        let half = (0..<2000).map { (i: Int) -> Float in i < 1000 ? 0.01 : 0 }
        let times = WordTimes(power: half, duration: 10)
        let loud = Tape([Passage(start: 1, end: 3)], steps: half.count)
        let quiet = Tape([Passage(start: 6, end: 9)], steps: half.count)
        check(times.canHear(loud) && !times.canHear(quiet), "sessiz parça dinlenmiyor")
        same("özel adlar", AppleSpeech.names(in: " Kadraj,  Ayşe  Yılmaz , , bir iki üç dört beş altı")
            .joined(separator: "|"), "Kadraj|Ayşe Yılmaz")
    }

    /// It tells words, parts of words and marks one after the other, with times for most of them.
    private func testSentences() {
        DevTools.log("Mac: cümleler")
        func piece(_ text: String, _ start: Double? = nil, _ end: Double? = nil) -> AppleSpeech.Piece {
            AppleSpeech.Piece(text: text, start: start, end: end)
        }
        func list(_ sentences: [HeardSentence]) -> String {
            sentences.map { $0.words.map(\.text).joined(separator: " ") }.joined(separator: "|")
        }
        let turkish = AppleSpeech.sentences(of: [
            [piece("Merhaba ", 0.5, 1), piece("kadraj", 1, 1.5), piece("lı ", 1.5, 1.75), piece("dünya", 1.75, 2),
             piece(".", 2, 2.5)],
            [piece("3.", 2.5, 2.75), piece(" bölüm ", 2.75, 3), piece("iki kelime ", 3, 4), piece("burada ", 4.75, 5)],
        ], language: "tr")
        same("kelimeler", list(turkish), "Merhaba kadrajlı dünya.|3. bölüm iki kelime|burada")
        guard turkish.count == 3 else { return }
        let ends = turkish[0].words.map { $0.end ?? -1 }
        check(ends == [1, 1.75, 2], "nokta kelimeyi uzatmıyor")
        let middle = turkish[1].words.map { $0.start ?? -1 }
        check(middle.count == 4 && middle[2] == 3 && middle[3] > 3.2 && middle[3] < 3.6, "birlikte gelen iki kelime")
        let japanese = AppleSpeech.sentences(of: [
            [piece("今日は", 0, 1), piece("。"), piece("晴れ", 1.2, 2)],
        ], language: "ja")
        same("Japonca", list(japanese), "今日は。|晴れ")
    }

    // MARK: - A recording

    private func testWordTimes(_ recording: Recording) async throws {
        DevTools.log("Kelimelerin yeri")
        let sound = try await SpeechSound(recording.file, duration: Recording.length, parts: whole)
        let power = try sound.listen { _ in }
        let times = WordTimes(power: power, duration: Recording.length), said = recording.words
        check(!times.isSilent && times.speech > -30 && times.speech < -15,
              "konuşma \(String(format: "%.1f", times.speech)) dB")
        var lost = 0, pauses = 0, inside = 0, late = 0, rests = 0
        for seed in 0..<20 {
            let words = times.arrange(recording.heard(seed))
            guard words.count == said.count else {
                lost += 1
                continue
            }
            for i in said.indices.dropLast() {
                let end = said[i].end, start = said[i + 1].start
                if start - end < 0.12 { continue }
                pauses += 1
                let to = words[i].to ?? -1, from = words[i + 1].from ?? -1
                let pause = (end - 0.02)...(start + 0.01)
                if !pause.contains(to) || !pause.contains(from) { inside += 1 }
                if abs(words[i + 1].start - start) > 0.03 { late += 1 }
                if start - end > 1.1, from - to < start - end - 0.9 { rests += 1 }
            }
        }
        check(lost == 0, "hiçbir kelime kaybolmadı")
        check(inside == 0, "\(pauses) aranın hiçbirinde kelimenin içinden kesilmiyor (\(inside))")
        check(late <= pauses / 100, "kelimeler sesin başladığı yerde başlıyor (\(late))")
        check(rests == 0, "uzun sessizlikler kendi başına duruyor")
        let invented = [SpokenWord(text: "Evet", start: 0.4, end: 0.72)] + recording.heard(0)
        check(times.arrange(invented).count == said.count, "sessizlikte duyulan kelime atıldı")
        let nothing = [Float](repeating: 0, count: 2000)
        check(WordTimes(power: nothing, duration: 10).isSilent, "sessiz kayıt")
    }

    // MARK: - Wiro

    private func client(_ key: String, _ secret: String = "") -> WiroClient {
        WiroClient(key: WiroKey(key: key, secret: secret))
    }

    /// What has gone wrong, or "" if nothing has.
    private func problem(_ cause: SpeechFailure.Cause, _ work: () async throws -> Void) async -> String {
        do {
            try await work()
            return ""
        } catch let failure as SpeechFailure {
            return failure.cause == cause ? failure.message : "\(failure.cause)!"
        } catch {
            DevTools.log("  (\(error))")
            return "?"
        }
    }

    private func testKeys() async throws {
        DevTools.log("Wiro: anahtar")
        let key = "test-api-key-0123456789abcdef", secret = "test-api-secret-0123456789abcdef"
        same("imza", WiroClient.signature(key: key, secret: secret, nonce: "1800000004444"),
             "0b5d41a051ac89471fb31960870440d4403b26497e7958af163c0edbf59703ae")
        same("ikinci imza", WiroClient.signature(key: key, secret: secret, nonce: "1800000006666"),
             "74115f550f693f85b138219b9d3670ffc8a26248e8da21b9c438e11bd5f8a946")
        let pasted = ["  “good-12345678”\r\n", "kısa", "iki ayrı kelime burada"].map { WiroKey.clean($0) ?? "" }
        same("yapıştırılan anahtar", pasted.joined(separator: "|"), "good-12345678||")
        same("anahtar hiçbir mesajda görünmüyor",
             client("good-12345678").withReason("Olmadı.", "the key good-12345678\r\n is  bad"),
             "Olmadı. (the key … is bad)")
        let money = try await client("good-12345678").balance()
        check(money == 12.5, "bakiye okundu")
        let unknown = await problem(.key) { _ = try await client("unknown-123").balance() }
        same("tanınmayan anahtar", unknown, String(localized: """
            Wiro bu anahtarı tanımıyor. Eksik kopyalanmış ya da silinmiş olabilir.
            """))
        let unsigned = await problem(.key) { _ = try await client("signature-12345").balance() }
        check(unsigned.contains("API Secret"), "imza isteyen anahtar")
        let wrong = await problem(.key) { _ = try await client("signature-12345", "wrong-secret").balance() }
        same("yanlış secret", wrong, String(localized: "“API Secret” bu anahtara uymuyor."))
        let signed = try await client("signature-12345", "right-secret").balance()
        check(signed == 12.5, "doğru secret")
        let moved = await problem(.other) { _ = try await client("moved-12345678").balance() }
        let elsewhere = try requests().filter { $0["post"] as? String == "Elsewhere" || $0["get"] as? String == "Elsewhere" }
        check(moved.count > 9 && elsewhere.isEmpty, "anahtar başka adrese yönlendirilemiyor")
    }

    private func publish(_ heard: [SpokenWord], _ parts: [Passage]) throws {
        try SpeechTest.publish(heard, parts, language: language, in: folder)
    }

    private func order(_ recording: Recording, _ parts: [Passage]? = nil) -> SpeechOrder {
        SpeechOrder(file: recording.file, duration: Recording.length, parts: parts ?? whole, engine: .wiro,
                    language: language, terms: " Kadraj,  Ayşe ")
    }

    private func recognize(_ recording: Recording, _ key: String, _ parts: [Passage]? = nil) async throws
        -> SpeechResult {
        try await Recognizer.run(order(recording, parts), key: WiroKey(key: key, secret: "")) { _, _ in }
    }

    /// Without the marks at the ends of sentences
    private func texts(_ words: [SpokenWord]) -> [String] {
        words.map { $0.text.replacingOccurrences(of: ".", with: "") }
    }

    /// Where Kadraj has sound at the moment
    private func temporaryFolders() throws -> Set<String> {
        let all = try FileManager.default.contentsOfDirectory(atPath: FileManager.default.temporaryDirectory.path)
        return Set(all.filter { $0.hasPrefix("Kadraj-") })
    }

    private func testRecognition(_ recording: Recording) async throws {
        DevTools.log("Wiro: yazıya dökme")
        let said = recording.words, before = try temporaryFolders()
        try publish(recording.heard(1), whole)
        let seen = OSAllocatedUnfairLock(initialState: Set<SpeechStage>())
        let key = WiroKey(key: "good-12345678", secret: "")
        let result = try await Recognizer.run(order(recording), key: key) { stage, _ in
            seen.withLock { _ = $0.insert(stage) }
        }
        let transcript = result.transcript, stages = seen.withLock { $0 }
        check(texts(transcript.words) == texts(said), "\(transcript.words.count) kelime")
        check(transcript.sentences.count == (said.count + 6) / 7 && transcript.covered == whole, "cümleler")
        check(transcript.language == language && transcript.engine == "wiro", "dil")
        check(result.cost == 0.0024 && !result.leftFiles, "ücret ve silme")
        check(stages == [.preparing, .sending, .waiting, .recognizing], "\(stages.count) aşama")
        let after = try temporaryFolders()
        check(after.isSubset(of: before), "geçici ses silindi")
        try testSaving(transcript)
    }

    private func testSaving(_ transcript: Transcript) throws {
        let file = folder.appendingPathComponent("transcript-saved.json")
        try transcript.save(to: file)
        var isBusy = false
        let saved = try Data(contentsOf: file), loaded = Transcript.load(from: file, isBusy: &isBusy)
        try loaded?.save(to: file)
        let again = try Data(contentsOf: file)
        check(loaded?.firsts == transcript.firsts && again == saved, "kaydedildi ve okundu, \(saved.count / 1024) KB")

        let damaged = #"""
            {"sentences":[{"words":[{"text":"iki","start":2,"end":1},{"text":7},{"text":" ","start":3,"end":4},
            {"text":"bir","start":1,"end":1.5}]},{"words":[]}]}
            """#
        try Data(damaged.utf8).write(to: file)
        let sentences = Transcript.load(from: file, isBusy: &isBusy)?.sentences ?? []
        let words = sentences.map { (sentence: SpokenSentence) -> String in
            let all = sentence.words.map { "\($0.text) \(number($0.start))-\(number($0.end))" }
            return all.joined(separator: ", ")
        }
        same("bozuk dosya toparlandı", words.joined(separator: " / "), "iki 2-2, bir 2-2")
        try Data("{".utf8).write(to: file)
        let missing = folder.appendingPathComponent("transcript-saved.jsonx")
        for unreadable in [file, missing] {
            let nothing = Transcript.load(from: unreadable, isBusy: &isBusy)
            check(nothing == nil && !isBusy, "okunamayan dosya")
        }
        let files = FileManager.default, path = file.path(percentEncoded: false)
        try files.setAttributes([.posixPermissions: 0], ofItemAtPath: path)
        let locked = Transcript.load(from: file, isBusy: &isBusy)
        check(locked == nil && isBusy, "şu an açılamayan dosya")
        try files.setAttributes([.posixPermissions: 0o644], ofItemAtPath: path)
    }

    /// Only what is in the video: without some words in the middle, and without a piece at both ends.
    private func testParts(_ recording: Recording) async throws {
        let said = recording.words, heard = recording.heard(2)
        func pause(from first: Int) -> Int {
            let place = said.indices.first { $0 >= first && said[$0].start - said[$0 - 1].end > 0.3 }
            return place ?? said.count - 1
        }
        let from = pause(from: 8), to = pause(from: from + 3)
        let parts = [Passage(start: 0.5, end: said[from - 1].end + 0.1),
                     Passage(start: said[to].start - 0.1, end: Recording.length - 1)]
        let left = said.indices.filter { $0 < from || $0 >= to }
        try publish(left.map { heard[$0] }, parts)
        let words = try await recognize(recording, "good-12345678", parts).transcript.words
        let expected = left.map { said[$0] }
        check(texts(words) == texts(expected), "yalnız videodaki bölümler: \(words.count) kelime")
        guard words.count == expected.count else { return }
        let wrong = zip(words, expected).filter { abs($0.start - $1.start) > 0.15 }.count
        check(wrong == 0, "kelimeler kayıttaki yerine döndü (\(wrong))")
        let end = words[from - 1].to ?? .infinity, begin = words[from].from ?? 0
        check(end <= parts[0].end + 0.001 && begin >= parts[1].start - 0.001, "kesilen bölüm hiçbir kelimenin değil")
        try testReceived(parts, expected[from])
        let length = SpeechTest.onTape(parts, parts[1].end), cost = TranscriptMaker.cost(of: parts)
        check(abs(cost - length * 0.00004) < 1e-6, "ücret tahmini")
    }

    /// What has arrived at the server.
    /// - word: the first one behind the cut
    private func testReceived(_ parts: [Passage], _ word: SpokenWord) throws {
        let file = try AVAudioFile(forReading: folder.appendingPathComponent("received.m4a"))
        let rate = file.processingFormat.sampleRate
        guard let buffer = AVAudioPCMBuffer(pcmFormat: file.processingFormat,
                                            frameCapacity: AVAudioFrameCount(file.length)) else {
            return check(false, "gönderilen ses okunamadı")
        }
        try file.read(into: buffer)
        guard let data = buffer.floatChannelData else { return check(false, "gönderilen ses okunamadı") }
        let samples = withExtendedLifetime(buffer) {
            Array(UnsafeBufferPointer(start: data[0], count: Int(buffer.frameLength)))
        }
        func level(_ time: Double) -> Double {
            let part = samples.dropFirst(Int(time * rate)).prefix(960)
            let power = part.reduce(0.0) { $0 + Double($1 * $1) } / Double(part.count)
            return 10 * log10(power + 1e-12)
        }
        let loud = level(SpeechTest.onTape(parts, word.start + 0.05)), quiet = level(parts[0].length + 0.2)
        let levels = String(format: "konuşma %.0f dB, kesik yer %.0f dB", loud, quiet)
        check(loud > -30 && quiet < -70, "gönderilen ses: " + levels)
        let length = Double(file.length) / rate, expected = SpeechTest.onTape(parts, parts[1].end) + 0.3
        check(abs(length - expected) < 0.06, String(format: "gönderilen ses %.2f sn, beklenen %.2f", length, expected))
    }

    private func testWriting() async throws {
        DevTools.log("Wiro: öneriler")
        let lines = [Suggestions.Line(source: 3, time: 1, text: "Merhaba.")]
        func write(_ language: String, _ key: String) async throws -> VideoTexts {
            try await Suggestions.run(lines, duration: 60, language: language, key: WiroKey(key: key, secret: ""))
        }
        let answer = #"{"titles":["Başlık"],"description":"Açıklama","chapters":[]}"#
        try Data(answer.utf8).write(to: folder.appendingPathComponent("writing.txt"))
        let made = try await write("tr", "good-12345678")
        check(made.titles == ["Başlık"] && made.description == "Açıklama", "yazıldı")
        let cost = Suggestions.cost(of: lines)
        check(cost > 0.002 && cost < 0.003, "ücreti 1 sentten az: \(String(format: "%.4f", cost))")
        let failed = await problem(.other) { _ = try await write("", "fail-12345678") }
        check(failed.count > 9, "iş hatayla bitti")
        let poor = await problem(.balance) { _ = try await write("xx", "poor-12345678") }
        check(poor.count > 9, "bakiye yetmiyor")
        var rights: [WiroAccess] = []
        for key in ["good-12345678", "run-12345678", "read-12345678", "unknown-12345678"] {
            let access = try await client(key).access()
            rights.append(access)
        }
        check(rights == [.full, .run, .read, .read], "anahtarların izinleri")
    }

    /// Cancels in the middle; how long that took (seconds), or nil if it went on.
    private func cancelled(_ recording: Recording, _ key: String, at stage: SpeechStage) async -> Double? {
        let isThere = OSAllocatedUnfairLock(initialState: false)
        let what = order(recording), account = WiroKey(key: key, secret: "")
        let work = Task.detached { () async throws -> SpeechResult in
            try await Recognizer.run(what, key: account) { now, _ in
                if now == stage { isThere.withLock { $0 = true } }
            }
        }
        var waited = 0
        while waited < 200, !isThere.withLock({ $0 }) {
            try? await Task.sleep(for: .milliseconds(100))
            waited += 1
        }
        try? await Task.sleep(for: .milliseconds(200))
        let begin = ContinuousClock.now
        work.cancel()
        let result = await RecWait.limited(to: 20) { await work.result }
        guard case .failure(let error)? = result, error is CancellationError else { return nil }
        return begin.duration(to: .now) / Duration.seconds(1)
    }

    /// What Kadraj has to say about a run that was given up: that takes a moment.
    private func notice(within seconds: Double) async -> String {
        let end = ContinuousClock.now + .seconds(seconds)
        while WiroAccount.shared.notice == nil, ContinuousClock.now < end {
            try? await Task.sleep(for: .milliseconds(20))
        }
        return WiroAccount.shared.notice ?? ""
    }

    private func testTrouble(_ recording: Recording) async throws {
        DevTools.log("Wiro: aksilikler")
        try publish(recording.heard(1), whole)
        func fails(_ key: String, _ cause: SpeechFailure.Cause = .other) async -> String {
            await problem(cause) { _ = try await recognize(recording, key) }
        }
        let poor = await fails("poor-12345678", .balance), limit = await fails("limit-12345678")
        check(poor.contains("0,50 $"), "bakiye yetmiyor")
        check(limit.contains("2027-01-01"), "harcama sınırı")
        let read = await fails("read-12345678", .key), unknown = await fails("unknown-12345678", .key)
        check(read.contains("Full Access"), "izin yetmiyor")
        check(unknown.count > 9, "bilinmeyen anahtar")
        let failed = await fails("fail-12345678")
        check(failed.contains("The input audio could not be read."), "iş hatayla bitti")
        same("başka işler bitene kadar beklendi", await fails("busy-12345678"), "")
        same("anlamsız cevaplara dayandı", await fails("broken-12345678"), "")
        try await testLostConnection { await fails("drop-12345678") }
        let stays = try await recognize(recording, "run-12345678")
        check(stays.leftFiles, "silemeyen anahtar bunu söylüyor")
        let empty = try await recognize(recording, "empty-12345678")
        check(empty.transcript.words.isEmpty, "konuşma yok")

        let moments: [(key: String, stage: SpeechStage, what: String)] = [
            ("slow-12345678", .waiting, "kuyruktayken"), ("stuck-12345678", .recognizing, "çalışırken"),
            ("silent-12345678", .sending, "cevap beklerken"), ("late-12345678", .sending, "cevap gelirken"),
            ("deaf-12345678", .recognizing, "bağlantı kesikken"), ("ending-12345678", .recognizing, "tam biterken"),
        ]
        WiroAccount.shared.notice = nil
        for moment in moments {
            if moment.key.hasPrefix("ending") {
                same("durdurulan işlerden söylenecek bir şey kalmadı", await notice(within: 0.5), "")
            }
            let time = await cancelled(recording, moment.key, at: moment.stage) ?? .infinity
            check(time < 5, "\(moment.what) vazgeçildi, \(String(format: "%.0f", time * 1000)) ms")
        }
        let told = String(localized: "Vazgeçilen bir iş durdurulamadan Wiro'da bitti.") + SpeechFormat.spent(0.0024)
        same("durdurulamayan işin ücreti söyleniyor", await notice(within: 10), told)
        await testNoInternet { await fails("good-12345678") }
        let quiet = try await Recording.make(folder.appendingPathComponent("sessiz.mov"), isSilent: true)
        let silence = await problem(.other) {
            _ = try await recognize(quiet, "good-12345678", [Passage(start: 0, end: 0.004)])
        }
        same("sessiz kayıt gönderilmedi", silence, String(localized: "Bu kayıtta hiç ses duyulmuyor."))
    }

    /// Nobody can know whether the run has begun, so it must not be started once more.
    private func testLostConnection(_ recognize: () async -> String) async throws {
        let unsure = String(localized: """
            İstek gönderildi ama Wiro'dan cevap gelmedi. İş yine de başlamış olabilir; yeniden denemeden önce \
            wiro.ai'daki işlerine bakabilirsin.
            """)
        same("bağlantı koptu", await recognize(), unsure)
        _ = try await client("drop-12345678").balance()
        let lines = [Suggestions.Line(source: 3, time: 1, text: "Merhaba.")]
        let key = WiroKey(key: "drop-12345678", secret: "")
        let writing = await problem(.other) {
            _ = try await Suggestions.run(lines, duration: 60, language: "tr", key: key)
        }
        same("öneri yazılırken bağlantı koptu", writing, unsure)
    }

    private func testNoInternet(_ recognize: () async -> String) async {
        guard let address = WiroClient.testAddress else { return }
        setenv("KADRAJ_WIRO_URL", "http://127.0.0.1:9/v1/", 1)
        let message = await recognize()
        setenv("KADRAJ_WIRO_URL", address.absoluteString, 1)
        same("internet yok", message, String(localized: """
            Wiro'ya ulaşılamadı. İnternet bağlantını kontrol edip yeniden dene.
            """))
    }

    /// What has been paid for is waited for, and nothing is paid for twice.
    private func testPatience(_ recording: Recording) async throws {
        DevTools.log("Wiro: sabır")
        try publish(recording.heard(1), whole)
        func fails(_ key: String) async -> String {
            await problem(.other) { _ = try await recognize(recording, key) }
        }
        same("internet bir süre kesildi, metin yine de geldi", await fails("offline-12345678"), "")
        same("Wiro'nun kendi hatası işi bitirmedi", await fails("hiccup-12345678"), "")
        let kept = try await recognize(recording, "keeps-12345678")
        let isWhole = kept.transcript.words.count == recording.words.count
        check(kept.leftFiles && kept.mayDelete == nil && isWhole, "ses silinemedi: söyleniyor, anahtar suçlanmıyor")
        let restricted = try await recognize(recording, "run-12345678")
        check(restricted.mayDelete == false, "silme izni olmayan anahtar biliniyor")
        do {
            _ = try await recognize(recording, "nofile-12345678")
            check(false, "indirilemeyen metin")
        } catch let failure as SpeechFailure {
            check(failure.cost == 0.0024 && failure.message.contains("wiro.ai"),
                  "indirilemeyen metin: ücreti ve nerede olduğu söyleniyor")
        }
        do {
            _ = try await recognize(recording, "riddle-12345678")
            check(false, "okunamayan metin")
        } catch let failure as SpeechFailure {
            check(failure.cost == 0.0024 && failure.message == WiroClient.unreadable.message,
                  "okunamayan metin: ücreti ve nerede olduğu söyleniyor")
        }
        let cheap = try await recognize(recording, "cheap-12345678")
        check(cheap.cost == 0.0018, "fiyat değil, alınan ücret söyleniyor")
        let other = Task {
            await self.problem(.other) { _ = try await self.recognize(recording, "single-12345678") }
        }
        let mine = await fails("single-12345678"), others = await other.value
        check(mine.isEmpty && others.isEmpty, "iki kayıt birbirini bekledi \(mine) \(others)")
    }

    /// Wiro takes an hour at a time. What was written down before something went wrong is kept.
    private func testLongRecording(_ recording: Recording) async throws {
        DevTools.log("Wiro: uzun kayıt")
        let longest = Recognizer.longestTape, before = try temporaryFolders()
        defer { Recognizer.longestTape = longest }
        Recognizer.longestTape = 7200       // 36 seconds
        let heard = recording.heard(1).filter { $0.start < 15 }
        try publish(heard, whole)
        let first = try await recognize(recording, "second-12345678")
        let count = first.transcript.words.count
        check(first.trouble?.cause == .balance && first.cost == 0.0024 && count == heard.count,
              "ilk bölüm duruyor: \(count) kelime")
        let missing = Passage.without(whole, first.transcript.covered)
        guard missing.count == 1 else { return check(false, "gerisi eksik: \(missing.count) bölüm") }
        let from = missing[0].start
        check(from > 15 && from < 37 && missing[0].end == Recording.length, "gerisi eksik: \(number(from)) sn'den sonra")
        let half = try await stopped(recording), gone = Passage.without(whole, half.transcript.covered)
        let isStopped = half.trouble?.message == "", hasFirst = half.transcript.words.count == count
        check(isStopped && hasFirst && half.cost == 0.0024 && gone == missing,
              "kalanından vazgeçilince ilk bölüm duruyor")

        Recognizer.longestTape = longest
        // Nobody says anything in the rest: that is an answer, too.
        try publish([], missing)
        var rest = order(recording, missing)
        rest.isRest = true
        var last = try await Recognizer.run(rest, key: WiroKey(key: "second-12345678", secret: "")) { _, _ in }
        last.transcript.complete(with: first.transcript)
        let isComplete = Passage.without(whole, last.transcript.covered).isEmpty
        check(last.trouble == nil && last.transcript.words.count == count && isComplete,
              "geri kalan ayrıca istendi, eksik kalmadı")
        let after = try temporaryFolders()
        check(after.isSubset(of: before), "geçici sesler silindi")
    }

    /// Somebody does not want to wait for the rest of a long recording.
    private func stopped(_ recording: Recording) async throws -> SpeechResult {
        let isThere = OSAllocatedUnfairLock(initialState: false)
        let what = order(recording), key = WiroKey(key: "halt-12345678", secret: "")
        let work = Task.detached { () async throws -> SpeechResult in
            try await Recognizer.run(what, key: key) { stage, done in
                if stage == .waiting, done > 0.1 { isThere.withLock { $0 = true } }
            }
        }
        var waited = 0
        while waited < 300, !isThere.withLock({ $0 }) {
            try await Task.sleep(for: .milliseconds(50))
            waited += 1
        }
        work.cancel()
        return try await work.value
    }

    /// What the server has seen of us
    private func requests() throws -> [[String: Any]] {
        let text = try String(contentsOf: folder.appendingPathComponent("requests.txt"), encoding: .utf8)
        return text.split(separator: "\n").compactMap { (line: Substring) -> [String: Any]? in
            let entry = try? JSONSerialization.jsonObject(with: Data(line.utf8))
            return entry as? [String: Any]
        }
    }

    private func testLog() throws {
        DevTools.log("Wiro: gönderilenler")
        let log = try requests()
        let isUnderstood = log.allSatisfy { $0["agent"] as? String == "Kadraj" && $0["wrong"] == nil }
        check(log.count > 60 && isUnderstood, "\(log.count) istek, hepsi anlaşıldı")
        let files = log.filter { $0["get"] != nil }
        check(!files.isEmpty && files.allSatisfy { $0["hasKey"] as? Bool == false }, "dosyalar anahtarsız alındı")

        let run = log.first { ($0["post"] as? String)?.hasPrefix("Run/") == true } ?? [:]
        same("model", run["post"] as? String ?? "", "Run/nvidia/nemotron-3-5-transcribe-30b-a4b")
        let fields = run["fields"] as? [String: String] ?? [:]
        let expected = ["contextTerms": "Kadraj, Ayşe", "language": language, "speakerLabels": "false",
                        "wording": "verbatim"]
        check(fields == expected, "istenenler")
        let sound = (run["files"] as? [String: Any])?["inputAudio"] as? [String: Any] ?? [:]
        check(sound["name"] as? String == "kadraj.m4a" && sound["type"] as? String == "audio/mp4", "ses dosyası")

        func posts(_ key: String) -> String {
            let names = log.compactMap { (entry: [String: Any]) -> String? in
                guard entry["key"] as? String == key, let post = entry["post"] as? String, post != "Task/Detail"
                else { return nil }
                return post.hasPrefix("Run/") ? "Run" : post.replacingOccurrences(of: "Task/", with: "")
            }
            return names.joined(separator: " ")
        }
        same("iyi anahtar", posts("good"), """
            Wallet/List Run InputOutputDelete Run InputOutputDelete Run InputOutputDelete SpendLimit/List
            """)
        same("meşgul", posts("busy"), "Run Run Run InputOutputDelete")
        same("cevapsız kalan iş yinelenmedi", posts("drop") + ", " + posts("silent"), "Run Wallet/List Run, Run")
        same("kuyrukta vazgeçilen", posts("slow"), "Run Cancel InputOutputDelete")
        same("çalışırken vazgeçilen", posts("stuck"), "Run Cancel Kill InputOutputDelete")
        same("hatayla biten", posts("fail"), "Run InputOutputDelete Run InputOutputDelete")
        same("silemeyen", posts("run"), "SpendLimit/List Run InputOutputDelete Run InputOutputDelete")
        same("cevabı geç gelen", posts("late"), "Run Cancel InputOutputDelete")
        same("tam biterken vazgeçilen", posts("ending"), """
            Run Cancel Kill Cancel Kill Cancel Kill InputOutputDelete
            """)
        same("bağlantı kesikken vazgeçilen", posts("deaf"), "Run Cancel Kill InputOutputDelete")
        same("internet kesilince yinelenmedi", posts("offline"), "Run InputOutputDelete")
        same("Wiro'nun hatasında yinelenmedi", posts("hiccup"), "Run InputOutputDelete")
        same("indirilemeyen metin silinmedi", posts("nofile"), "Run")
        same("okunamayan metin silinmedi", posts("riddle"), "Run")
        same("sırayla", posts("single"), "Run InputOutputDelete Run InputOutputDelete")
        same("uzun kayıt", posts("second"), "Run InputOutputDelete Run Run InputOutputDelete")
        same("kalanından vazgeçilen uzun kayıt", posts("halt"), "Run InputOutputDelete Run Cancel InputOutputDelete")
    }

    /// The account, with a store for the key that ends with the program.
    private func testAccount(_ recording: Recording) async throws {
        DevTools.log("Wiro: hesap")
        let before = SpeechSettings.wiroKeepsFiles
        defer { SpeechSettings.wiroKeepsFiles = before }
        let account = WiroAccount()
        let refused = [("kısa", ""), ("unknown-12345678", ""), ("read-12345678", ""),
                       ("signature-12345", "wrong-secret")]
        for (key, secret) in refused {
            let message = await problem(.key) { try await account.connect(key: key, secret: secret) }
            check(message.count > 9 && !message.contains(key) && !account.isConnected, "kabul edilmedi: \(key)")
        }
        var needsSecret = false
        do {
            try await account.connect(key: "signature-12345", secret: " ")
        } catch {
            needsSecret = (error as? SpeechFailure)?.needsSecret == true
        }
        check(needsSecret && !account.isConnected, "imza isteyen anahtar için secret isteniyor")

        let count = try requests().count
        let unconnected = await problem(.key) { _ = try await Recognizer.run(order(recording)) { _, _ in } }
        let now = try requests().count
        check(unconnected.count > 9 && now == count, "bağlanmadan hiçbir şey gönderilmiyor")

        try await account.connect(key: " “run-12345678”\n", secret: "")
        check(account.isConnected && account.balance == 12.5 && account.keepsFiles, "bağlandı, dosyalar silinemiyor")
        let other = WiroAccount(), known = try await other.key()
        check(other.isConnected && other.balance == nil, "yeniden açılınca da bağlı")
        check(known == WiroKey(key: "run-12345678", secret: ""), "saklanan anahtar")
        try await account.connect(key: "signature-12345", secret: "right-secret")
        let signed = try await account.key()
        check(signed.secret == "right-secret" && !account.keepsFiles, "yeni anahtar eskisinin yerine geçti")
        account.hasSent(signed, mayDelete: false)
        account.hasSent(WiroKey(key: "other-12345678", secret: ""), mayDelete: true)
        check(account.keepsFiles, "silinemeyen dosyalar söyleniyor, başka anahtarınki sayılmıyor")
        account.disconnect()
        let gone = await problem(.key) { _ = try await account.key() }
        check(!account.isConnected && account.balance == nil && gone.count > 9, "bağlantı kaldırıldı")
        check(!WiroAccount().isConnected, "anahtar silindi")
    }
}

extension SpeechTest {
    /// Somebody who speaks only in tones, so that everybody knows when: seconds of the recording.
    struct Recording {
        static let length = 60.0
        private static let rate = 48_000
        private static let usualText = """
            bugün size ekran kaydını anlatacağım önce düğmeye basın sonra dikkat edin şey burada ayarlar var \
            kamerayı açın ve konuşmaya başlayın
            """

        let file: URL
        let words: [SpokenWord]

        /// - text: said again and again until the time is over. There is always a little silence behind a full stop.
        static func make(_ file: URL, saying text: String? = nil, isSilent: Bool = false) async throws -> Recording {
            var random = WindowsRandom(11)
            let words = isSilent ? [] : say(text ?? usualText, &random)
            let samples = sound(of: words, &random), rate = Double(Self.rate)
            try await DevTools.writeMovie(
                url: file, width: 320, height: 240, fps: 5, duration: length, bitrate: 200_000,
                label: file.lastPathComponent,
                audio: { seconds in samples[min(Int((seconds * rate).rounded()), samples.count - 1)] },
                draw: { context, _, _ in context.clear(CGRect(x: 0, y: 0, width: 320, height: 240)) })
            return Recording(file: file, words: words)
        }

        /// Words of different lengths, many of them without a pause between them
        private static func say(_ text: String, _ random: inout WindowsRandom) -> [SpokenWord] {
            let texts = text.parts
            var words: [SpokenWord] = [], at = 1.5
            while at < length - 3 {
                let end = at + 0.15 + random.next() * 0.45, word = texts[words.count % texts.count]
                var kind = random.next()
                if word.hasSuffix(".") { kind = max(0.5, kind) }
                words.append(SpokenWord(text: word, start: at, end: end))
                at = end
                if kind >= 0.8 {
                    at += 1.2 + random.next() * 1.5
                } else if kind >= 0.45 {
                    at += 0.13 + random.next() * 0.4
                }
            }
            return words
        }

        private static func sound(of words: [SpokenWord], _ random: inout WindowsRandom) -> [Float] {
            let rate = Double(Self.rate)
            var samples = [Float](repeating: 0, count: Int(length * rate)), low = 0.0
            for i in samples.indices {
                low = low * 0.9 + (random.next() - 0.5) * 0.002
                samples[i] = Float(low)
            }
            for (n, word) in words.enumerated() {
                let first = Int(word.start * rate), count = Int((word.end - word.start) * rate)
                let pitch = 130 + random.next() * 60, time = Double(count) / rate
                // The silence in the middle of "dikkat"
                let closed = n % 3 == 0 && time > 0.35 ? 0.45 * time : .infinity
                var phase = 0.0
                for i in 0..<count {
                    let t = Double(i) / rate, left = time - t
                    var shape = min(1, t / 0.01, left / 0.03)
                    if t > closed, t < closed + 0.05 { shape = 0 }
                    let wave = 0.1 * sin(t * 9)
                    phase += pitch * (1 + wave) / rate
                    let turn = phase * 2 * Double.pi
                    let second = 0.6 * sin(turn * 2), fifth = 0.4 * sin(turn * 5)
                    samples[first + i] += Float(shape * 0.06 * (sin(turn) + second + fifth))
                }
            }
            return samples
        }

        /// As a recognition hears them: the beginnings a little off and in steps of 0.08 s, the ends only guessed.
        func heard(_ seed: Int) -> [SpokenWord] {
            var random = WindowsRandom(seed), last = 0.0
            var result: [SpokenWord] = []
            for word in words {
                let steps = (word.start + (random.next() - 0.5) * 0.12) / 0.08
                last = max(last, steps.rounded(.toNearestOrEven) * 0.08)
                result.append(SpokenWord(text: word.text, start: last, end: last + 0.96))
            }
            for i in result.indices.dropLast() { result[i].end = min(result[i].end, result[i + 1].start) }
            return result
        }
    }
}

/// The random numbers of .NET: so the tests of both versions of Kadraj hear the same recording.
struct WindowsRandom {
    private static let most = Int(Int32.max)

    private var seeds = [Int](repeating: 0, count: 56)
    private var place = 0, other = 21

    init(_ seed: Int) {
        var a = 161_803_398 - seed, b = 1
        seeds[55] = a
        for i in 1..<55 {
            let k = 21 * i % 55
            seeds[k] = b
            b = a - b
            if b < 0 { b += Self.most }
            a = seeds[k]
        }
        for _ in 0..<4 {
            for i in 1..<56 {
                seeds[i] -= seeds[1 + (i + 30) % 55]
                if seeds[i] < 0 { seeds[i] += Self.most }
            }
        }
    }

    /// 0 ..< 1
    mutating func next() -> Double {
        place = place < 55 ? place + 1 : 1
        other = other < 55 ? other + 1 : 1
        var value = seeds[place] - seeds[other]
        if value == Self.most { value -= 1 }
        if value < 0 { value += Self.most }
        seeds[place] = value
        return Double(value) * (1 / Double(Self.most))
    }
}
#endif
