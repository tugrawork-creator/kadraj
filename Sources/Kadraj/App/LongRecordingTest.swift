#if KADRAJ_TOOLS
import AVFoundation
import AppKit
import SwiftUI

/// `--selftest-long`: a recording of three hours in which 18,000 words are said and which has been cut 600 times, in an
/// editor with a window. Nothing that is done there may make anybody wait.
@MainActor
final class LongRecordingTest {
    private static let length = 10_800.0
    private static let stock = """
        bu kayıtta haftalık raporu hazırlıyoruz önce kaydediyor sonra dışa aktarıyoruz renk paletine geçelim ekran \
        görüntüsünü alıp düzenleyicide açtıktan sonra zoomları tek tek değiştirebilirsiniz sağ üstteki düğmeye \
        basınca pencere kapanıyor ve dosya birkaç saniyede hazır oluyor
        """.components(separatedBy: " ")
    private static let sounds = ["ııı", "eee", "hmm", "şey", "yani"]
    /// Between two words, seconds
    private static let pauses = [0.02, 0.03, 0.05, 0.08, 0.12, 0.45]

    private let editor: EditorViewModel
    private let spoken: SpokenText
    private let window: NSWindow
    private var failures = 0

    static func run(in folder: URL) async -> Int32 {
        do {
            let store = ProjectStore(rootURL: folder.appendingPathComponent("library"))
            var began = ContinuousClock.now
            let project = try await record(into: store)
            DevTools.log("Kayıt hazırlandı: \(since(began) / 1000) sn")
            began = .now
            let editor = EditorViewModel(project: project, store: store)
            await editor.load()
            if let error = editor.loadError { throw DevTools.failure(80, error) }
            guard let spoken = editor.speech.spoken else { throw DevTools.failure(81, "Metin okunamadı.") }
            let test = LongRecordingTest(editor, spoken)
            test.check(since(began) < 20_000, "düzenleyici açıldı: \(since(began)) ms")
            await test.everything(picture: folder.appendingPathComponent("long.png"))
            let count = test.failures
            DevTools.log(count == 0 ? "Uzun kayıt sınaması: TÜMÜ GEÇTİ" : "Uzun kayıt sınaması: \(count) HATA")
            return count == 0 ? 0 : 1
        } catch {
            DevTools.log("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    private init(_ editor: EditorViewModel, _ spoken: SpokenText) {
        let application = NSApplication.shared
        application.appearance = NSAppearance(named: .darkAqua)
        self.editor = editor
        self.spoken = spoken
        window = NSWindow(contentRect: NSRect(x: 0, y: 60, width: 1020, height: 660), styleMask: .borderless,
                          backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
    }

    // MARK: - The recording

    private static func record(into store: ProjectStore) async throws -> Project {
        let screen = ScreenSource(pixelWidth: 320, pixelHeight: 180, scale: 1, kind: "display", title: "Sınama",
                                  hasSystemAudio: false)
        let camera = CameraSource(file: "camera.m4a", hasVideo: false, hasAudio: true, pixelWidth: 0, pixelHeight: 0)
        var project = Project(name: "Uzun kayıt", duration: length, screen: screen, camera: camera)
        let folder = store.folder(for: project.id)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        try await DevTools.writeMovie(
            url: folder.appendingPathComponent(screen.file), width: 320, height: 180, fps: 1, duration: length,
            bitrate: 60_000, label: "ekran", audio: nil,
            draw: { context, _, t in
                context.setFillColor(CGColor(gray: 0.95, alpha: 1))
                context.fill(CGRect(x: 0, y: 0, width: 320, height: 180))
                context.setFillColor(CGColor(gray: 0.3, alpha: 1))
                context.fill(CGRect(x: t.truncatingRemainder(dividingBy: 300), y: 80, width: 20, height: 20))
            })
        try hum(into: folder.appendingPathComponent(camera.file))

        var random = WindowsRandom(7)
        let sentences = speak(&random), words = sentences.flatMap(\.words)
        try Transcript(language: "tr", engine: "wiro", covered: [Passage(start: 0, end: length)], sentences: sentences)
            .save(to: folder.appendingPathComponent(Project.transcriptFileName))
        let gone = Set((0..<600).map { _ in 5 + Int(random.next() * Double(words.count - 10)) }).sorted()
        var at = 0.0
        project.clips = []
        for word in gone.map({ words[$0] }) {
            guard let from = word.from, let to = word.to, from - at > 0.3 else { continue }
            project.clips.append(ClipSegment(sourceStart: at, sourceEnd: from, speed: 1))
            at = to
        }
        project.clips.append(ClipSegment(sourceStart: at, sourceEnd: length, speed: 1))
        project.subtitles.visible = true

        var events = RecordingEvents(captureWidth: 320, captureHeight: 180)
        events.cursor = (0..<Int(length * 20)).map { i in
            let t = Double(i) / 20
            return CursorSample(t: t, x: 0.5 + 0.3 * sin(t / 4.5), y: 0.5 + 0.3 * cos(t / 3.5))
        }
        events.clicks = (0..<1100).map { ClickEvent(t: 5 + Double($0) * 9.3, x: random.next(), y: random.next()) }
        try events.save(to: folder.appendingPathComponent(Project.eventsFileName))
        if let error = store.save(project) { throw error }
        return project
    }

    /// A microphone that has hardly anything to hear
    private static func hum(into file: URL) throws {
        let rate = 16_000.0, minute = AVAudioFrameCount(rate * 60)
        let settings: [String: Any] = [AVFormatIDKey: kAudioFormatMPEG4AAC, AVSampleRateKey: rate,
                                       AVNumberOfChannelsKey: 1, AVEncoderBitRateKey: 32_000]
        let tape = try AVAudioFile(forWriting: file, settings: settings)
        guard let sound = AVAudioPCMBuffer(pcmFormat: tape.processingFormat, frameCapacity: minute),
              let samples = sound.floatChannelData?[0] else { throw DevTools.failure(82, "Ses yazılamadı.") }
        sound.frameLength = minute
        for i in 0..<Int(minute) { samples[i] = Float(sin(Double(i) * 0.05) * 0.001) }
        for _ in 0..<Int(length / 60) { try tape.write(from: sound) }
        tape.close()
    }

    /// Words touch each other as those of WordTimes do, unless nobody says anything for a second.
    private static func speak(_ random: inout WindowsRandom) -> [SpokenSentence] {
        var sentences: [SpokenSentence] = [], at = 1.5, before = 0.1
        while at < length - 30 {
            let count = 3 + Int(random.next() * 12)
            var words: [SpokenWord] = []
            for i in 0..<count {
                let from = random.next() < 0.05 ? sounds : stock
                var text = from[Int(random.next() * Double(from.count))]
                if i == 0 { text = text.prefix(1).uppercased(with: Locale(identifier: "tr")) + text.dropFirst() }
                if i == count - 1 { text += random.next() < 0.8 ? "." : "?" }
                let end = at + 0.06 + 0.03 * Double(text.count), isLast = i == count - 1
                let isLong = random.next() < (isLast ? 0.6 : 0.03)
                let gap = isLong ? 1 + random.next() * 1.5 : pauses[Int(random.next() * Double(pauses.count))]
                let side = isLong ? 0.1 : gap / 2
                words.append(SpokenWord(text: text, start: at, end: end, from: at - before, to: end + side))
                before = side
                at = end + gap
            }
            sentences.append(SpokenSentence(words: words))
        }
        return sentences
    }

    // MARK: - Helpers

    private func check(_ ok: Bool, _ what: String) {
        DevTools.log("  \(ok ? "✓" : "✗ HATA:") \(what)")
        if !ok { failures += 1 }
    }

    /// Milliseconds
    private static func since(_ began: ContinuousClock.Instant) -> Int {
        Int(((ContinuousClock.now - began) / Duration.milliseconds(1)).rounded())
    }

    private func pause(_ seconds: Double) async { try? await Task.sleep(for: .seconds(seconds)) }

    /// Lets the window catch up with the editor: what SwiftUI has to do waits for the end of a round of the run loop.
    private func turn() async {
        for _ in 0..<3 {
            await withCheckedContinuation { (next: CheckedContinuation<Void, Never>) in
                RunLoop.main.perform { next.resume() }
            }
        }
        CATransaction.flush()
    }

    /// Does something, some times, and tells how long it takes until it can be seen.
    /// - limit: milliseconds on average, for a slow Mac
    private func took(_ what: String, _ count: Int = 1, atMost limit: Int, _ part: (Int) -> Void) async {
        var all: [Int] = []
        for i in 0..<count {
            let began = ContinuousClock.now
            part(i)
            await turn()
            all.append(Self.since(began))
        }
        let mean = all.reduce(0, +) / count
        let times = count == 1 ? "\(mean) ms" : "ortalama \(mean) ms, en çok \(all.max() ?? 0) ms (\(count) kez)"
        check(mean <= limit, "\(what): \(times)")
    }

    /// Until the preview plays what was done: it is built anew beside everything else.
    private func preview(_ what: String, atMost limit: Int, after part: () -> Void) async {
        await settle()
        let old = editor.player.currentItem, began = ContinuousClock.now
        part()
        while editor.player.currentItem === old, Self.since(began) < 60_000 { await pause(0.005) }
        check(Self.since(began) <= limit, "\(what): \(Self.since(began)) ms")
    }

    /// Until the preview has been left alone for a while
    private func settle() async {
        var last = editor.player.currentItem, since = ContinuousClock.now
        let end = since + .seconds(60)
        while ContinuousClock.now - since < .seconds(1), ContinuousClock.now < end {
            await pause(0.05)
            if editor.player.currentItem !== last {
                last = editor.player.currentItem
                since = .now
            }
        }
    }

    private func find<T: NSView>(_ type: T.Type, in view: NSView?) -> T? {
        guard let view else { return nil }
        if let found = view as? T { return found }
        for child in view.subviews {
            if let found = find(type, in: child) { return found }
        }
        return nil
    }

    private static var memory: Int {
        var info = task_vm_info_data_t()
        var count = mach_msg_type_number_t(MemoryLayout<task_vm_info_data_t>.size / MemoryLayout<natural_t>.size)
        let result = withUnsafeMutablePointer(to: &info) { place in
            place.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), $0, &count)
            }
        }
        return result == KERN_SUCCESS ? Int(info.phys_footprint / 1_048_576) : 0
    }

    /// The next word from there that the video has, as an item of the text
    private func item(from number: Int) -> Int {
        var number = number
        while !editor.speech.kept[spoken.places[number]] { number += 1 }
        return spoken.places[number]
    }

    // MARK: - The steps

    private func everything(picture: URL) async {
        let sentences = spoken.transcript.sentences.count
        DevTools.log("  \(spoken.words.count) kelime, \(sentences) cümle, \(editor.project.clips.count) klip")
        await took("pencere", atMost: 8000) { _ in
            window.contentView = NSHostingView(rootView: LongRecordingWindow(viewModel: editor))
            window.orderFrontRegardless()
        }
        defer {
            editor.willClose()
            window.orderOut(nil)
            window.contentView = nil
        }
        await pause(2)
        await took("Yazı sekmesi", atMost: 4000) { _ in editor.inspectorTab = .text }
        await pause(0.5)
        guard let list = find(SpokenListView.self, in: window.contentView) else {
            check(false, "metin görünmüyor")
            return
        }
        let half = spoken.words.count / 2
        list.bringIntoView(spoken.places[half])
        await turn()
        func press(_ item: Int) {
            if let place = list.point(of: item) { _ = list.press(at: place, extending: false) }
        }
        await took("kelime seçme", 40, atMost: 250) { i in press(item(from: half + 3 * i)) }
        await took("ok tuşu", 40, atMost: 250) { _ in _ = list.go(124, extending: false) }
        await took("Shift ile ok tuşu", 40, atMost: 250) { _ in _ = list.go(124, extending: true) }
        await took("oynarken geçen bir kare", 200, atMost: 60) { i in editor.currentTime = 3000 + Double(i) / 60 }
        await took("videoda başka yere gitme", 40, atMost: 250) { i in
            editor.seek(toOutput: editor.outputDuration * Double(i * 37 % 40) / 40)
        }

        await preview("kelime kesilince önizleme", atMost: 6000) {
            press(item(from: half))
            editor.cutMarked()
        }
        await took("kelime kesme", 10, atMost: 1500) { i in
            press(item(from: half + 40 + 7 * i))
            editor.cutMarked()
        }
        await took("geri alma", 5, atMost: 1500) { _ in editor.undo() }
        await took("yineleme", 5, atMost: 1500) { _ in editor.redo() }
        editor.marked = nil
        await took("kelime düzeltme", 5, atMost: 2500) { i in
            editor.correctText(first: 1000 + i, last: 1000 + i, text: "başka")
        }
        await settle()
        await took("altyazı ayarı", 10, atMost: 1500) { i in
            editor.update("Altyazıyı göster") { $0.subtitles.size = 1 + Double(i) * 0.05 }
        }
        await took("kaydetme", atMost: 3000) { _ in editor.saveNow() }
        for section in [TextSection.subtitles, .youtube, .text] {
            await took("sayfa: \(section.rawValue)", atMost: 4000) { _ in editor.textSection = section }
        }

        let before = editor.project.clips.count
        // One measurement of some seconds: GitHub's machines differ by half from one day to the next.
        await took("temizleme", atMost: 10_000) { _ in
            editor.speech.cleaning.takesSilence = true
            editor.cutItems(editor.speech.cleaning.doomed(in: editor), name: "Metni Temizle")
        }
        check(editor.project.clips.count > before, "\(before) klipten \(editor.project.clips.count) klip oldu")
        let one = item(from: half + 200)
        await preview("\(editor.project.clips.count) klipte önizleme", atMost: 12_000) {
            editor.cutItems(spoken.items.indices.map { $0 == one }, name: "Metni Temizle")
        }
        await settle()
        draw(to: picture)
        await play()
        DevTools.log("  bellek: \(Self.memory) MB")
    }

    private func play() async {
        editor.seek(toOutput: 2000)
        await pause(1)
        let from = editor.currentTime, began = ContinuousClock.now
        editor.play()
        await pause(5)
        let played = editor.currentTime - from, seconds = Double(Self.since(began)) / 1000
        editor.pause()
        check(played > seconds - 2.5 && played < seconds + 0.5,
              "oynatma: \(SpeechFormat.length(seconds)) içinde \(SpeechFormat.length(played)) ilerledi")
    }

    private func draw(to file: URL) {
        guard let view = window.contentView,
              let picture = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
        view.cacheDisplay(in: view.bounds, to: picture)
        try? picture.representation(using: .png, properties: [:])?.write(to: file)
    }
}

/// What the window of the editor has below its toolbar
private struct LongRecordingWindow: View {
    let viewModel: EditorViewModel

    var body: some View {
        HStack(spacing: KDS.gap) {
            VStack(spacing: KDS.gap) {
                PreviewView(viewModel: viewModel)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                TimelineView(viewModel: viewModel)
                    .frame(height: TimelineView.height(for: viewModel.project))
            }
            InspectorView(viewModel: viewModel)
                .frame(width: 320)
        }
        .padding(KDS.gap)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color.black)
    }
}
#endif
