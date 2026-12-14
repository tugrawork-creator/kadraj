#if KADRAJ_TOOLS
import CoreGraphics
import Foundation

/// `--make-claude-sample`: the recording with which scripts/claude_test.py tries what Claude can do. It has a screen, a
/// camera, a voice, clicks, marks and a text. The same one as "Kadraj --make-sample" makes on Windows (SampleTools.cs),
/// so that the answers about it can be compared: the numbers in the pictures count them, and the voice hums wherever the
/// text has a word.
enum ClaudeSample {
    private static let length = 12.0
    private static let fps = 30
    private static let bars = 12

    static func make(in folder: URL) async -> Int32 {
        do {
            let fm = FileManager.default
            let there = (try? fm.contentsOfDirectory(atPath: folder.path)) ?? []
            guard there.isEmpty else {
                throw DevTools.failure(90, "Klasör boş değil; üzerine yazılmaz: \(folder.path)")
            }
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            let spoken = transcript(), words = spoken.words
            let project = Project(name: "Örnek Kayıt", duration: length,
                                  screen: ScreenSource(pixelWidth: 1280, pixelHeight: 720, scale: 1, kind: "display",
                                                       title: "Örnek", hasSystemAudio: true),
                                  camera: CameraSource(hasVideo: true, hasAudio: true, pixelWidth: 640, pixelHeight: 480))
            try await DevTools.writeMovie(
                url: folder.appendingPathComponent(project.screen.file), width: 1280, height: 720, fps: fps,
                duration: length, bitrate: 1280 * 720 * 4, label: "ekran",
                audio: { computer(at: $0) }, draw: { context, number, _ in draw(context, number) })
            try await DevTools.writeMovie(
                url: folder.appendingPathComponent("camera.mov"), width: 640, height: 480, fps: fps,
                duration: length, bitrate: 640 * 480 * 4, label: "kamera",
                audio: { voice(words, at: $0) }, draw: { context, number, _ in draw(context, number) })
            try events().save(to: folder.appendingPathComponent(Project.eventsFileName))
            try spoken.save(to: folder.appendingPathComponent(Project.transcriptFileName))
            let encoder = JSONEncoder()
            encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
            try encoder.encode(project).write(to: folder.appendingPathComponent(Project.fileName), options: .atomic)
            DevTools.log("Hazır: \(folder.path)")
            return 0
        } catch {
            DevTools.log("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    // MARK: - Text and sound

    private static func transcript() -> Transcript {
        Transcript(language: "tr", engine: "wiro", covered: [Passage(start: 0, end: length)], sentences: [
            sentence(0.2, 4.4, "Merhaba, bugün size Kadraj ile ekran kaydı almayı göstereceğim."),
            sentence(5.6, 8.4, "Önce ekranı kaydediyoruz, sonra da metinden kesiyoruz."),
            sentence(9.7, 11.5, "Hadi başlayalım ve bakalım nasıl oluyor."),
        ])
    }

    /// As long words as fit between these moments, with a little air between them.
    private static func sentence(_ start: Double, _ end: Double, _ text: String) -> SpokenSentence {
        let words = text.split(separator: " ")
        let each = (end - start) / Double(words.count)
        return SpokenSentence(words: words.enumerated().map { i, word -> SpokenWord in
            let from = start + Double(i) * each
            return SpokenWord(text: String(word), start: rounded(from), end: rounded(from + each - 0.05))
        })
    }

    private static func rounded(_ seconds: Double) -> Double { (seconds * 100).rounded() / 100 }

    private static func voice(_ words: [SpokenWord], at t: Double) -> Float {
        for word in words where t >= word.start && t < word.end {
            let since = t - word.start, part = since / (word.end - word.start)
            let loudness: Double = 0.15 * sin(part * Double.pi)
            return Float(loudness * sin(since * 900))
        }
        return Float(0.0005 * sin(t * 7919))
    }

    /// It is quiet, and louder for a moment.
    private static func computer(at t: Double) -> Float {
        let loudness: Double = t > 7.5 && t < 8 ? 0.05 : 0.004
        return Float(loudness * sin(t * 1400))
    }

    // MARK: - What happens

    private static func events() -> RecordingEvents {
        var events = RecordingEvents(captureWidth: 1280, captureHeight: 720)
        // The mouse goes from the left to the right for four seconds and stays there.
        for i in 0..<Int(length * 60) {
            let t = Double(i) / 60
            events.cursor.append(CursorSample(t: t, x: 0.3 + min(t, 4) * 0.1, y: 0.6))
        }
        events.clicks = [ClickEvent(t: 1.4, x: 0.44, y: 0.6, button: 0), ClickEvent(t: 2.1, x: 0.51, y: 0.6, button: 1)]
        events.keys = [ShortcutEvent(t: 3.6, keys: ["Ctrl", "C"])]
        events.marks = [8]
        return events
    }

    /// Bars at the top say the number, colours below can be compared. Byte by byte like MediaTest.Picture on Windows.
    private static func draw(_ context: CGContext, _ number: Int) {
        guard let data = context.data else { return }
        let width = context.width, height = context.height, top = context.height / 4
        for y in 0..<height {
            let row = data.advanced(by: y * context.bytesPerRow).assumingMemoryBound(to: UInt8.self)
            let green = y < top ? 0 : (y - top) * 255 / (height - top)
            for x in 0..<width {
                let pixel = row + x * 4     // blue, green, red, alpha
                if y < top {
                    let isSet = (number >> (x * bars / width)) & 1 == 1
                    let light: UInt8 = isSet ? 235 : 20
                    pixel[0] = light
                    pixel[1] = light
                    pixel[2] = light
                } else {
                    let blue = x * 255 / width
                    pixel[0] = UInt8(blue)
                    pixel[1] = UInt8(green)
                    pixel[2] = UInt8(255 - blue)
                }
                pixel[3] = 255
            }
        }
    }
}
#endif
