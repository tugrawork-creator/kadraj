#if KADRAJ_TOOLS
import AppKit
import Foundation

/// `--selftest-text`: the text of a recording in an editor without a window: having it written down, cutting by it,
/// subtitles, texts for YouTube. Wiro is played by scripts/fake_wiro.py, which has to run already (KADRAJ_WIRO_URL) and
/// to look into the same folder. The same steps as on Windows (TextTest.cs).
@MainActor
final class TextSelfTest {
    private typealias Recording = SpeechTest.Recording

    private static let narration = """
        Merhaba, ııı bugün Kadraş ile ekran kaydı almayı göstereceğim. Önce şey uygulamayı açıyoruz ve sağ üstteki \
        kırmızı düğmeye basıyoruz. Eee kayıt bittikten sonra düzenleyici kendiliğinden açılıyor. Burada arka planı, \
        kamerayı ve zoomları değiştirebilirsiniz. Evet, bu kadar kolay. Şimdi dışa aktaralım. Hmm sağ üstte bir düğme \
        var. Dosya birkaç saniyede hazır oluyor.
        """
    private static let sounds: Set<String> = ["ııı", "Eee", "Hmm"]

    private let folder: URL
    private let store: ProjectStore
    private let voice: SpeechTest.Recording
    /// What is behind it is not in the video at first, SOURCE seconds.
    private let cut: Double
    private let id: UUID
    private var failures = 0

    private var account: WiroAccount { WiroAccount.shared }
    private var place: URL { store.folder(for: id) }
    private var transcript: URL { place.appendingPathComponent(Project.transcriptFileName) }
    private var whole: [Passage] { [Passage(start: 0, end: Recording.length)] }

    /// - folder: the one that the server works with, too
    static func run(in folder: URL) async -> Int32 {
        // Without it this would go to the real Wiro.
        guard WiroClient.testAddress != nil else {
            DevTools.log("KADRAJ_WIRO_URL yok")
            return 1
        }
        WiroClient.pace = 0.05
        // Whoever tries this on their own Mac keeps their settings.
        let keepsFiles = SpeechSettings.wiroKeepsFiles
        defer { SpeechSettings.wiroKeepsFiles = keepsFiles }
        do {
            let test = try await TextSelfTest(folder)
            await test.everything()
            let count = test.failures
            DevTools.log(count == 0 ? "Metin sınaması: TÜMÜ GEÇTİ" : "Metin sınaması: \(count) HATA")
            return count == 0 ? 0 : 1
        } catch {
            DevTools.log("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    /// A recording of a minute with a quiet screen and somebody who speaks.
    private init(_ folder: URL) async throws {
        let store = ProjectStore(rootURL: folder.appendingPathComponent("library")), length = Recording.length
        let screen = ScreenSource(pixelWidth: 1280, pixelHeight: 720, scale: 1, kind: "display", title: "Sınama",
                                  hasSystemAudio: false)
        let camera = CameraSource(hasVideo: false, hasAudio: true, pixelWidth: 320, pixelHeight: 240)
        var project = Project(name: "Yazı denemesi", duration: length, screen: screen, camera: camera)
        let place = store.folder(for: project.id)
        try FileManager.default.createDirectory(at: place, withIntermediateDirectories: true)
        try await DevTools.writeMovie(
            url: place.appendingPathComponent(screen.file), width: 1280, height: 720, fps: 10, duration: length,
            bitrate: 1_000_000, label: "ekran", audio: nil,
            draw: { context, _, t in
                context.setFillColor(CGColor(gray: 0.95, alpha: 1))
                context.fill(CGRect(x: 0, y: 0, width: 1280, height: 720))
                context.setFillColor(CGColor(gray: 0.3, alpha: 1))
                context.fill(CGRect(x: 100 + 15 * t, y: 300, width: 90, height: 90))
            })
        let voice = try await Recording.make(place.appendingPathComponent(camera.file), saying: Self.narration)
        // Where the text begins anew for the last time
        guard let last = voice.words.first(where: { $0.start > 40 && $0.text == "Merhaba," }) else {
            throw DevTools.failure(70, "Kayıtta beklenen söz yok.")
        }
        let cut = last.start - 0.05
        project.clips = [ClipSegment(sourceStart: 0, sourceEnd: cut, speed: 1)]
        try RecordingEvents(captureWidth: 1280, captureHeight: 720)
            .save(to: place.appendingPathComponent(Project.eventsFileName))
        if let error = store.save(project) { throw error }
        self.folder = folder
        self.store = store
        self.voice = voice
        self.cut = cut
        id = project.id
    }

    // MARK: - Helpers

    private func check(_ ok: Bool, _ what: String) {
        DevTools.log("  \(ok ? "✓" : "✗ HATA:") \(what)")
        if !ok { failures += 1 }
    }

    private func near(_ a: Double, _ b: Double, _ tolerance: Double = 0.002) -> Bool { abs(a - b) <= tolerance }

    private func pause(_ seconds: Double) async { try? await Task.sleep(for: .seconds(seconds)) }

    private func wait(_ seconds: Double, until isDone: () -> Bool) async -> Bool {
        let end = ContinuousClock.now + .seconds(seconds)
        while !isDone() {
            if ContinuousClock.now > end { return false }
            await pause(0.01)
        }
        return true
    }

    /// A part that breaks off does not keep the others from being tried.
    private func attempt(_ title: String, _ part: () async throws -> Void) async {
        DevTools.log(title)
        do {
            try await part()
        } catch {
            check(false, "yarıda kaldı: \(error.localizedDescription)")
        }
    }

    /// What was asked at Wiro with keys of this kind, or at all: "Run/nvidia/…", "Task/Cancel"
    private func requests(_ kind: String? = nil) -> [String] {
        let file = folder.appendingPathComponent("requests.txt")
        guard let log = try? String(contentsOf: file, encoding: .utf8) else { return [] }
        return log.split(separator: "\n").compactMap { line -> String? in
            let entry = (try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any]
            guard let post = entry?["post"] as? String else { return nil }
            return kind == nil || entry?["key"] as? String == kind ? post : nil
        }
    }

    /// What the Wiro of the tests will hear: the words in some parts of the recording.
    private func publish(_ parts: [Passage]) throws {
        let heard = zip(voice.heard(4), voice.words).filter { _, real in
            parts.contains { real.start >= $0.start && real.end <= $0.end }
        }
        try SpeechTest.publish(heard.map { $0.0 }, parts, language: "tr", in: folder)
    }

    /// What its language model will answer
    private func write(_ answer: String) throws {
        try Data(answer.utf8).write(to: folder.appendingPathComponent("writing.txt"))
    }

    /// The recording in an editor of its own, as it lies on the disk
    private func open() throws -> EditorViewModel {
        let store = ProjectStore(rootURL: folder.appendingPathComponent("library"))
        guard let project = store.project(id: id) else { throw DevTools.failure(71, "Proje okunamadı.") }
        return EditorViewModel(project: project, store: store)
    }

    private func listen(_ editor: EditorViewModel, to parts: [Passage]) {
        editor.speech.start(engine: .wiro, language: "tr", terms: "Kadraj", parts: parts)
    }

    /// The first word that will be corrected
    private func misheard(_ spoken: SpokenText) throws -> Int {
        guard let word = spoken.words.firstIndex(where: { $0.text == "Kadraş" }) else {
            throw DevTools.failure(72, "“Kadraş” duyulmadı.")
        }
        return word
    }

    // MARK: - The steps

    private func everything() async {
        var opened: EditorViewModel?
        await attempt("Bağlanma") {
            let editor = try open()
            await editor.load()
            check(editor.loadError == nil && editor.speech.spoken == nil, "kayıt açıldı")
            opened = editor
            await testConnecting()
        }
        guard let editor = opened else { return }
        await attempt("Yazıya dökme") { try await testTranscribing(editor) }
        guard let spoken = editor.speech.spoken else { return }
        await attempt("Metinden kesme") { try testCutting(editor, spoken) }
        await attempt("Metnin görünümü") { try testList(editor, spoken) }
        await attempt("Düzeltme") { try testCorrecting(editor, spoken) }
        await attempt("Temizleme") { testCleaning(editor, spoken) }
        await attempt("Altyazı") { try await testSubtitles(editor) }
        await attempt("YouTube") { try await testVideoTexts(editor) }
        await attempt("Eksik bölüm") { try await testMissing(editor) }
        await attempt("Yazarken gelen metin") { try await testArriving(editor) }
        await attempt("Vazgeçme ve kapatma") { try await testClosing(editor) }
        await attempt("Yeniden açma") { try await testOpening() }
        await attempt("Kaydedilemeyen değişiklik") { try await testUnsaved() }
        await attempt("Vazgeçilmişken gelen metin") { try await testLate() }
        await attempt("Silme") { try await testDeleting() }
    }

    // MARK: The account

    /// Why a key is refused; "": it was accepted.
    private func refusal(_ key: String, _ secret: String = "") async -> (message: String, needsSecret: Bool) {
        do {
            try await account.connect(key: key, secret: secret)
            return ("", false)
        } catch {
            return (error.localizedDescription, (error as? SpeechFailure)?.needsSecret == true)
        }
    }

    private func testConnecting() async {
        check(requests().isEmpty, "düzenleyici açılınca Wiro'ya bir şey gitmiyor")
        let short = await refusal("kısa")
        check(short.message.count > 9 && requests().isEmpty, "anahtara benzemeyen gönderilmiyor: \(short.message)")
        let unknown = await refusal("unknown-12345678")
        let expected = String(localized: "Wiro bu anahtarı tanımıyor. Eksik kopyalanmış ya da silinmiş olabilir.")
        check(unknown.message == expected, unknown.message)
        let reading = await refusal("read-12345678")
        check(reading.message.contains("Full Access") && !reading.needsSecret, reading.message)
        let unsigned = await refusal("signature-12345678")
        check(unsigned.needsSecret && !account.isConnected, "imza isteyen anahtarda API Secret soruluyor")
        let signed = await refusal("signature-12345678", "right-secret")
        check(signed.message.isEmpty && account.known?.secret == "right-secret" && account.balance == 12.5, "bağlandı")
        account.disconnect()
        check(!account.isConnected && account.known == nil && account.balance == nil, "bağlantı kaldırıldı")
        let running = await refusal("run-12345678")
        check(running.message.isEmpty && account.keepsFiles, "silme izni olmayan anahtar biliniyor")
        let good = await refusal("good-12345678")
        check(good.message.isEmpty && !account.keepsFiles, "tam yetkili anahtar")
    }

    // MARK: The text

    private func testTranscribing(_ editor: EditorViewModel) async throws {
        let speech = editor.speech, parts = [Passage(start: 0, end: cut)]
        try publish(parts)
        listen(editor, to: parts)
        check(speech.isRunning && speech.isPaidFor, "başladı")
        let isOver = await wait(30) { !speech.isRunning }
        check(isOver && speech.spoken != nil && speech.problem == nil, "bitti \(speech.problem ?? "")")
        guard let spoken = speech.spoken else { return }
        let count = voice.words.filter { $0.start < cut }.count
        check(spoken.words.count == count && speech.missing.isEmpty,
              "\(spoken.words.count) kelime (beklenen \(count)), eksik yok")
        check(!editor.canUndo && FileManager.default.fileExists(atPath: transcript.path),
              "geri alınacak bir adım değil, dosyası yazıldı")
        check(speech.news?.contains(SpeechFormat.dollars(0.0024)) == true, speech.news ?? "haber yok")
    }

    private func testCutting(_ editor: EditorViewModel, _ spoken: SpokenText) throws {
        let whole = editor.outputDuration, word = try misheard(spoken), first = spoken.places[word]
        editor.marked = ItemRange(first, first + 1)
        check(editor.markedWords == word...(word + 1) && editor.canDeleteSelection && !editor.isMarkedCut,
              "iki kelime seçildi")
        let gone = spoken.items[first + 1].to - spoken.items[first].from, after = editor.durationWithoutMarked
        editor.deleteSelection()
        let isShorter = near(editor.outputDuration, whole - gone) && near(after, whole - gone)
        check(isShorter && editor.isMarkedCut && editor.project.clips.count == 2, "kesildi: \(SpeechFormat.length(gone))")
        let name = String(localized: "Sözleri Kes")
        check(editor.undoActionTitle == String(localized: "Geri Al: \(name)"), editor.undoActionTitle)
        check(near(editor.durationWithoutMarked, whole), "geri gelince ne kadar olacağı biliniyor")
        editor.deleteSelection()
        check(near(editor.outputDuration, whole) && editor.project.clips.count == 1, "geri getirildi")
        editor.cutMarked()
        editor.undo()
        check(near(editor.outputDuration, whole) && editor.speech.kept[first], "geri alındı")
        editor.selection = .clip(editor.project.clips[0].id)
        check(editor.marked == nil, "çizelgede seçilen şey metindeki seçimi kaldırıyor")
        editor.marked = ItemRange(first, first)
        check(editor.selection == nil, "metinde seçilen şey çizelgedekini kaldırıyor")
        editor.marked = ItemRange(0, spoken.items.count - 1)
        check(near(editor.durationWithoutMarked, 0), "her şey seçiliyken geriye bir şey kalmıyor")
        editor.marked = nil
    }

    /// The text as it is drawn, in a window that nobody sees
    private func testList(_ editor: EditorViewModel, _ spoken: SpokenText) throws {
        _ = NSApplication.shared
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 340, height: 300), styleMask: .borderless,
                              backing: .buffered, defer: true)
        window.isReleasedWhenClosed = false
        let scroller = SpokenScrollView(SpokenListView(editor)), list = scroller.list
        window.contentView = scroller
        scroller.layoutSubtreeIfNeeded()
        defer {
            list.leave()
            window.contentView = nil
        }
        let first = spoken.places[try misheard(spoken)], sentence = spoken.sentence(at: first)
        let next = spoken.firstItem(of: sentence + 1)
        func at(_ item: Int) -> NSPoint { list.point(of: item) ?? NSPoint(x: -1, y: -1) }
        func expect(_ first: Int, _ last: Int, _ what: String) {
            let marked = editor.marked, isRight = marked == ItemRange(first, last)
            let found = marked.map { "\($0.first)–\($0.last)" } ?? "hiçbiri"
            check(isRight, isRight ? what : "\(what): \(first)–\(last) yerine \(found)")
        }
        let height = Int(list.frame.height)
        check(height > 350 && at(first).x > 47 && at(first).y > 0, "metin dizildi: \(height) nokta")
        list.bringIntoView(first)
        list.press(at: at(first), extending: false)
        expect(first, first, "tıklanan kelime seçildi")
        check(near(editor.shownSource, spoken.items[first].from, 0.04), "video oraya gitti")
        list.extend(to: at(first + 3))
        expect(first, first + 3, "sürükleyince dört kelime")
        list.press(at: at(first + 1), extending: true)
        expect(first, first + 1, "Shift ile tıklayınca iki kelime")
        editor.deleteSelection()
        editor.marked = nil
        list.press(at: at(first + 1), extending: false)
        expect(first, first + 1, "kesilen yere tıklayınca hepsi seçiliyor")
        editor.deleteSelection()
        check(editor.project.clips.count == 1, "geri getirildi")
        list.press(at: NSPoint(x: 20, y: at(first).y), extending: false)
        expect(spoken.firstItem(of: sentence), next - 1, "süresine tıklayınca bütün cümle")

        // The keys: left, right, down, and one that is none of the list's
        list.press(at: at(first), extending: false)
        _ = list.go(124, extending: false)
        expect(first + 1, first + 1, "sağ ok sonraki kelimeye gidiyor")
        _ = list.go(124, extending: true)
        _ = list.go(124, extending: true)
        expect(first + 1, first + 3, "Shift ile seçim büyüyor")
        _ = list.go(123, extending: true)
        expect(first + 1, first + 2, "ve küçülüyor")
        _ = list.go(125, extending: false)
        expect(next, next, "aşağı ok sonraki cümleye gidiyor")
        let isTaken = list.go(49, extending: false)
        check(!isTaken, "başka tuşlara karışmıyor")
        list.press(at: at(first), extending: false)
        editor.seek(toOutput: 3)
        let isBack = list.go(124, extending: false)
        check(!isBack && near(editor.currentTime, 3, 0.05), "video başka yere götürülünce sağ ok onun")
        let isLarger = list.go(124, extending: true)
        check(isLarger, "Shift ile metnin")
        expect(first, first + 1, "seçim yine büyüyor")

        if let picture = list.bitmapImageRepForCachingDisplay(in: list.visibleRect) {
            list.cacheDisplay(in: list.visibleRect, to: picture)
            let file = folder.appendingPathComponent("list.png")
            try picture.representation(using: .png, properties: [:])?.write(to: file)
        }
        list.press(at: NSPoint(x: 120, y: list.frame.height + 50), extending: false)
        check(editor.marked == nil, "boş yere tıklayınca seçim kalkıyor")
    }

    private func testCorrecting(_ editor: EditorViewModel, _ spoken: SpokenText) throws {
        let speech = editor.speech, whole = editor.outputDuration
        let word = try misheard(spoken), first = spoken.places[word]
        editor.marked = ItemRange(first, first)
        editor.beginCorrecting()
        check(speech.correction?.draft == "Kadraş" && !editor.canDeleteSelection,
              "yazarken Delete tuşu videoyu kesmiyor")
        speech.correction?.draft = "Kadraj"
        editor.finishCorrecting()
        check(speech.correction == nil && speech.texts[word] == "Kadraj" && editor.project.corrections.count == 1
              && near(editor.outputDuration, whole), "düzeltildi")
        let copied = SpokenCopy.plain(speech, word...(word + 1), onlyKept: true)
        check(copied == "Kadraj ile", "kopyalanacak metin: \(copied)")
        editor.marked = ItemRange(first + 1, first + 1)
        editor.beginCorrecting()
        speech.correction?.draft = "ile birlikte"
        editor.marked = ItemRange(first + 2, first + 2)
        check(speech.correction == nil && speech.texts[word + 1] == "ile birlikte",
              "başka kelimeye geçince yazılan kaybolmuyor")
        editor.undo()
        editor.undo()
        check(speech.texts[word] == "Kadraş" && speech.texts[word + 1] == "ile", "iki adımda geri alındı")
        editor.redo()
        check(speech.texts[word] == "Kadraj", "yinelendi")
        // The arrows in the toolbar, while somebody writes
        editor.marked = ItemRange(first, first)
        editor.beginCorrecting()
        speech.correction?.draft = "Kadro"
        editor.undo()
        check(speech.correction == nil && speech.texts[word] == "Kadraj", "yazarken geri alınca yazılan gidiyor")
        editor.redo()
        check(speech.texts[word] == "Kadro", "yineleyince geliyor")
        editor.undo()
        editor.marked = nil
    }

    private func testCleaning(_ editor: EditorViewModel, _ spoken: SpokenText) {
        let speech = editor.speech, cleaning = speech.cleaning, whole = editor.outputDuration
        let found = cleaning.findings(in: editor)
        let names = found.fillers.map { $0.name + (cleaning.isChosen($0) ? "*" : "") }
        check(names.count >= 4 && names.first?.hasSuffix("*") == true && names.contains("şey"),
              names.joined(separator: ", "))
        check(found.pauses > 2 && found.silence > 3 && !cleaning.takesSilence,
              "\(found.pauses) duraklama, \(SpeechFormat.length(found.silence))")

        /// Presses the button, and checks that the video gets as short as it says.
        func clean(_ least: Double, _ what: String) {
            let before = editor.outputDuration, promised = cleaning.duration(in: editor)
            editor.cutItems(cleaning.doomed(in: editor), name: "Metni Temizle")
            let now = editor.outputDuration
            check(near(promised, now) && now < before - least, "\(what): \(SpeechFormat.length(before - now)) kısaldı")
        }
        clean(1, "dolgu sesleri")
        let isRight = spoken.words.indices.allSatisfy { i in
            speech.kept[spoken.places[i]] != Self.sounds.contains(spoken.words[i].text)
        }
        check(isRight, "başka bir söz kesilmedi")
        check(cleaning.findings(in: editor).fillers.allSatisfy { !$0.isSound }, "kesilenler artık sayılmıyor")
        editor.undo()
        check(near(editor.outputDuration, whole), "tek adımda geri alındı")
        editor.setSpeed(2, clipID: editor.project.clips[0].id)
        clean(0.5, "iki kat hızda")
        editor.undo()
        editor.undo()
        cleaning.takesSilence = true
        clean(found.silence + 0.5, "sessizlikle birlikte")
        editor.undo()
        cleaning.takesSilence = false
        clean(1, "yine dolgu sesleri")
    }

    // MARK: What is made of it

    private func testSubtitles(_ editor: EditorViewModel) async throws {
        editor.update("Altyazıyı göster", coalesce: false) { $0.showSubtitles(true) }
        check(editor.project.subtitles.visible && editor.project.subtitles.position == .bottom, "altyazı açıldı")
        editor.update("Dışa aktarma ayarı", coalesce: false) {
            $0.export.subtitleFile = true
            $0.export.format = .mp4H264
            $0.export.quality = .hd720
            $0.export.fps = 30
            // A part of it as a small video will do.
            $0.clips.removeAll { $0.sourceStart > 34 || $0.sourceEnd < 22 }
        }
        func at(_ name: String) -> URL { folder.appendingPathComponent(name) }
        func text(_ name: String) -> String { (try? String(contentsOf: at(name), encoding: .utf8)) ?? "" }
        let video = at("Yazı.mp4"), own = "Yazı.tr.srt", other = "Yazı (2).tr.srt", exporter = Exporter()
        func export() async {
            await exporter.export(project: editor.project, events: editor.events, folder: editor.folder, to: video)
            var isDone = false
            if case .finished = exporter.state { isDone = true }
            check(isDone && exporter.subtitleProblem == nil, "dışa aktarıldı: \(exporter.state)")
        }
        for old in [video, at(own), at(other)] { try? FileManager.default.removeItem(at: old) }
        try Data("benim".utf8).write(to: at(own))
        await export()
        check(exporter.subtitleFile?.lastPathComponent == other && text(own) == "benim",
              "altyazı yanında, başka bir dosyaya dokunulmadı")
        let made = text(other)
        check(made.hasPrefix("1\r\n00:00:0") && made.contains("\r\nKayıt bittikten sonra"),
              "kesilen dolgu sesinden sonra cümle büyük harfle başlıyor")
        await export()
        check(exporter.subtitleFile?.lastPathComponent == own && text(own) == made,
              "video yenisiyle değişince altyazısı da değişiyor")
        editor.undo()
    }

    private func testVideoTexts(_ editor: EditorViewModel) async throws {
        let writer = editor.videoTextsWriter
        func ask() async {
            writer.write(for: editor)
            check(writer.isWriting, "yazılıyor")
            let isOver = await wait(20) { !writer.isWriting }
            check(isOver, "bitti")
        }
        try write("""
            {"titles":["Kadraj ile ekran kaydı nasıl alınır?"," Beş dakikada ekran kaydı ",""],\
            "description":"Bu videoda <Kadraj> ile ekran kaydı almayı gösteriyorum.\\n\\n\\n• Kaydı başlatma\\n\
            • Düzenleme\\n• Dışa aktarma","chapters":[{"sentence":1,"title":"Giriş"},\
            {"sentence":3,"title":"Düzenleme"},{"sentence":6,"title":"Dışa aktarma"},{"sentence":900,"title":"Yok"}]}
            """)
        await ask()
        guard let texts = editor.project.videoTexts else {
            check(false, "öneri gelmedi: \(writer.problem ?? "")")
            return
        }
        let titles = ["Kadraj ile ekran kaydı nasıl alınır?", "Beş dakikada ekran kaydı"]
        let lines = texts.description.components(separatedBy: "\n")
        check(texts.titles == titles && lines.count == 5 && texts.description.contains("‹Kadraj›")
              && texts.chapters.count == 3, "okundu")
        let full = texts.fullDescription(in: editor.timeMap)
        check(full.contains("\n\n00:00 Giriş\n00:"), "bölümler: " + full.replacingOccurrences(of: "\n", with: " / "))
        editor.undo()
        check(editor.project.videoTexts == nil, "geri alındı")
        editor.redo()
        try write("Üzgünüm, bunu yapamam.")
        await ask()
        let problem = writer.problem ?? ""
        check(problem.hasPrefix(String(localized: "Wiro'nun cevabı anlaşılamadı.")) && editor.project.videoTexts == texts,
              "anlamsız cevap öneriyi bozmadı: \(problem)")
    }

    private func testMissing(_ editor: EditorViewModel) async throws {
        let speech = editor.speech, state = InsTextState()
        editor.update("Kırp", coalesce: false) {
            $0.clips = [ClipSegment(sourceStart: 0, sourceEnd: Recording.length, speed: 1)]
        }
        let parts = speech.missing, corrections = editor.project.corrections
        check(parts.count == 1 && near(parts[0].start, cut, 0.01), "videonun sonu dinlenmemiş")
        try publish(parts)
        check(!state.completes(speech) && !state.isAgain, "metin görünüyor")
        state.complete(editor)
        check(speech.isRunning && state.completes(speech), "yalnızca eksik bölüm isteniyor")
        let isOver = await wait(30) { !speech.isRunning }
        check(isOver && speech.missing.isEmpty && speech.problem == nil, "eksik kalmadı \(speech.problem ?? "")")
        let count = speech.spoken?.words.count ?? 0
        check(count == voice.words.count && editor.project.corrections == corrections && corrections.count == 1,
              "metnin başı ve düzeltmeler duruyor: \(count) kelime")
        check(!state.completes(speech), "tamamlanacak bir şey kalmadı")
    }

    /// Somebody corrects a word while the recording is written down anew.
    private func testArriving(_ editor: EditorViewModel) async throws {
        guard let spoken = editor.speech.spoken else { return }
        let speech = editor.speech, word = try misheard(spoken)
        try publish(whole)
        listen(editor, to: whole)
        editor.marked = ItemRange(spoken.places[word], spoken.places[word])
        editor.beginCorrecting()
        speech.correction?.draft = "Kadraj'ı"
        let isOver = await wait(30) { !speech.isRunning }
        guard let now = speech.spoken else { return check(false, "metin yok") }
        check(isOver && now !== spoken && speech.correction == nil, "yeni metin geldi, yazma bitti")
        check(speech.texts[try misheard(now)] == "Kadraj'ı", "yazılmakta olan kaybolmadı")
        editor.undo()
        check(speech.texts[try misheard(now)] == "Kadraj", "geri alındı")
        editor.marked = nil
    }

    // MARK: Its end

    /// The first part of a long recording is there and paid for, the second one waits at Wiro.
    private func halfway(_ editor: EditorViewModel, _ key: String) async throws -> Bool {
        Recognizer.longestTape = 7200
        try await account.connect(key: key, secret: "")
        listen(editor, to: whole)
        return await wait(30) { editor.speech.stage == .waiting && editor.speech.progress > 0.1 }
    }

    /// Whoever gives up gets what is paid for, but keeps the text that is there.
    private func testLate() async throws {
        let longest = Recognizer.longestTape, cost = SpeechFormat.dollars(0.0024)
        defer { Recognizer.longestTape = longest }
        let editor = try open(), speech = editor.speech, before = speech.spoken
        var isHalfway = try await halfway(editor, "halt-12345678")
        speech.cancel()
        let isTold = await wait(10) { account.notice != nil }
        check(isHalfway && isTold && account.notice?.contains(cost) == true, account.notice ?? "haber yok")
        check(before != nil && speech.spoken === before, "duran metin değişmedi")
        editor.willClose()

        try FileManager.default.removeItem(at: transcript)
        let other = try open()
        check(other.speech.spoken == nil, "metin yok")
        isHalfway = try await halfway(other, "halt-87654321")
        other.speech.cancel()
        let isThere = await wait(10) { other.speech.spoken != nil }
        check(isHalfway && isThere && other.speech.missing.count == 1, "ilk bölüm geldi, gerisi eksik")
        check(other.speech.news?.contains(cost) == true && account.notice == nil, other.speech.news ?? "haber yok")
        other.willClose()
    }

    /// What was typed for the name, and a disk that cannot be written to
    private func testUnsaved() async throws {
        var told: [String] = []
        let editor = try open()
        editor.tellUnsaved = { _, error in told.append(error.localizedDescription) }
        editor.typedName = "Yeni ad"
        editor.willClose()
        var name = try open().project.name
        check(told.isEmpty && name == "Yeni ad", "yazılıp onaylanmayan ad kapatırken kaydedildi")

        let other = try open(), fm = FileManager.default, file = place.path
        other.tellUnsaved = { _, error in told.append(error.localizedDescription) }
        other.typedName = "Yazı denemesi"
        try fm.setAttributes([.posixPermissions: 0o500], ofItemAtPath: file)
        defer { try? fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: file) }
        other.willClose()
        name = try open().project.name
        check(told.count == 1 && name == "Yeni ad", "kaydedilemeyen değişiklik söyleniyor: \(told.first ?? "")")
        try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: file)
        let problem = other.saveNow()
        name = try open().project.name
        check(problem == nil && name == "Yazı denemesi", "yeniden deneyince kaydedildi")
    }

    private func testClosing(_ editor: EditorViewModel) async throws {
        let speech = editor.speech, before = speech.spoken
        try await account.connect(key: "slow-12345678", secret: "")
        listen(editor, to: whole)
        var isWaiting = await wait(20) { speech.stage == .waiting }
        check(isWaiting && speech.isPaidFor, "sırada bekliyor")
        speech.cancel()
        check(!speech.isRunning && !speech.isPaidFor && speech.problem == nil && speech.spoken === before,
              "vazgeçildi, metin duruyor")
        listen(editor, to: whole)
        isWaiting = await wait(20) { speech.isRunning && speech.stage == .waiting }
        check(isWaiting, "yine sırada")
        editor.willClose()
        let problem = editor.saveNow()
        check(!speech.isRunning && problem == nil, "pencere kapanınca duruyor")
        let isDone = await wait(10) { requests("slow").filter { $0 == "Task/InputOutputDelete" }.count == 2 }
        check(isDone, "Wiro'daki iki iş de durduruldu, sesleri silindi")
    }

    private func testOpening() async throws {
        let editor = try open()
        check(editor.speech.spoken?.words.count == voice.words.count && editor.project.videoTexts != nil
              && editor.project.corrections.count == 1, "metin, düzeltme ve öneriler duruyor")
        try await account.connect(key: "stuck-12345678", secret: "")
        editor.videoTextsWriter.write(for: editor)
        _ = await wait(10) { requests("stuck").contains("Task/Detail") }
        await pause(0.3)
        editor.willClose()
        _ = await wait(10) { requests("stuck").contains("Task/InputOutputDelete") }
        let steps = ["Run/", "Task/Cancel", "Task/Kill", "Task/InputOutputDelete"]
        let asked = requests("stuck").compactMap { post in steps.first { post.hasPrefix($0) } }
        check(asked == steps, "pencere kapanınca öneri de durduruldu: " + asked.joined(separator: " "))

        // Somebody else has the file of the text while the editor opens.
        let fm = FileManager.default, file = transcript
        try fm.setAttributes([.posixPermissions: 0], ofItemAtPath: file.path)
        defer { try? fm.setAttributes([.posixPermissions: 0o644], ofItemAtPath: file.path) }
        let other = try open(), speech = other.speech
        check(speech.isBusy && speech.spoken == nil, "metnin dosyası açılamıyor")
        listen(other, to: whole)
        check(!speech.isRunning, "açılamayan metnin üstüne yazdırılamıyor")
        speech.reload()
        check(speech.isBusy, "hâlâ açılamıyor")
        try fm.setAttributes([.posixPermissions: 0o644], ofItemAtPath: file.path)
        speech.reload()
        check(!speech.isBusy && speech.spoken?.words.count == voice.words.count, "açıldı")
        other.willClose()
    }

    private func testDeleting() async throws {
        let store = ProjectStore(rootURL: folder.appendingPathComponent("library"))
        guard let project = store.project(id: id) else { throw DevTools.failure(71, "Proje okunamadı.") }
        let editor = EditorViewModel(project: project, store: store), speech = editor.speech
        try await account.connect(key: "slow-87654321", secret: "")
        listen(editor, to: whole)
        let isWaiting = await wait(20) { speech.stage == .waiting }
        check(isWaiting, "sırada bekliyor")
        let problem = store.delete(project)
        check(problem == nil && editor.isDeleted && !speech.isRunning && !speech.isPaidFor,
              "yazıya dökülürken silindi \(problem?.localizedDescription ?? "")")
        editor.update("Kırp", coalesce: false) { $0.clips[0].sourceEnd = 30 }
        _ = editor.saveNow()
        await pause(0.7)
        check(!FileManager.default.fileExists(atPath: place.path), "silinen kayıt geri gelmiyor")
        account.disconnect()
    }
}
#endif
