#if KADRAJ_TOOLS
import AppKit
import AVFoundation
import Carbon.HIToolbox
import CoreGraphics
import QuartzCore
import os

/// The parts of `--selftest-recording` and `--selftest-editor` that make up their own data. They need no permission
/// and leave nothing behind.
extension DevTools {
    typealias Check = @MainActor (_ ok: Bool, _ what: String) -> Void

    // MARK: - Pauses

    @MainActor
    static func testPauses(_ check: Check) {
        func time(_ seconds: Double) -> CMTime { CMTime(seconds: seconds, preferredTimescale: 1000) }
        var pauses = RecPauses()
        pauses.pause(at: time(2))
        pauses.resume(at: time(5))
        pauses.pause(at: time(6))
        let moments: [Double] = [1, 2, 3.5, 5, 5.5, 6, 9]
        let positions = moments.map { pauses.position(of: time($0)).seconds }
        check(positions == [1, 2, 2, 2, 2.5, 3, 3], "duraklatmalar süreden düşülüyor: \(positions)")
        let left = moments.map { pauses.contains(time($0)) }
        check(left == [false, true, true, false, false, true, true] && pauses.isPaused,
              "neyin kayda girmediği belli")
    }

    /// The pointer runs to the right at a steady pace, so that its place tells when it was there.
    @MainActor
    static func testPausedTracker(_ check: Check) async {
        let start = CACurrentMediaTime()
        let tracker = InputTracker(captureRect: CGRect(x: 0, y: 0, width: 1000, height: 100),
                                   sources: steadyPointer(since: start))
        tracker.begin(atHostSeconds: start)
        func press() {
            let now = CACurrentMediaTime()
            tracker.recordClick(at: CGPoint(x: 500, y: 50), hostSeconds: now, button: 0)
            tracker.recordShortcut(["⌘", "C"], hostSeconds: now)
        }
        try? await Task.sleep(for: .milliseconds(500))
        press()
        let paused = RecClock.now()
        tracker.pause(at: paused)
        try? await Task.sleep(for: .milliseconds(700))
        press()
        let resumed = RecClock.now()
        tracker.resume(at: resumed)
        try? await Task.sleep(for: .milliseconds(500))
        press()
        let events = tracker.finish()

        let pause = (resumed - paused).seconds
        // How far the place is ahead of the time that was noted: not at all before the pause, all of it afterwards.
        let ahead = events.cursor.map { $0.x * 10 - $0.t }
        let before = ahead.filter { abs($0) < 0.05 }.count, after = ahead.filter { abs($0 - pause) < 0.05 }.count
        // Sixty times a second, but a busy machine may skip most of them.
        check(before >= 5 && after >= 5 && before + after == ahead.count,
              "imleç: duraklatmadan önce \(before), sonra \(after) konum, arada \(ahead.count - before - after)")
        check(events.clicks.count == 2 && events.keys.count == 2, "duraklatılmışken tıklama ve kısayol yazılmıyor")
    }

    private static func steadyPointer(since start: Double) -> InputTracker.Sources {
        var sources = InputTracker.Sources()
        sources.cursor = { CGPoint(x: (CACurrentMediaTime() - start) * 100, y: 50) }
        return sources
    }

    /// A film with two pauses. Its pictures carry the times they are meant for, while the writer goes by the clock: where
    /// the machine comes to a halt for a moment, it takes that for a still screen, and the film says nothing about pauses.
    @MainActor
    static func testPausedMovie(in folder: URL, _ check: Check) async throws {
        let url = folder.appendingPathComponent("duraklatma.mov")
        defer { try? FileManager.default.removeItem(at: url) }
        var delay = 0.0
        for attempt in 1...8 {
            delay = try await writePausedMovie(to: url)
            if delay < 0.06 || attempt == 8 { break }
            log("  (makine \(String(format: "%.2f", delay)) sn takıldı, film yeniden yazılıyor)")
        }

        let asset = AVURLAsset(url: url, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
        let length = try await asset.load(.duration).seconds
        check(abs(length - 2) < 0.05, "iki duraklatmalı film \(String(format: "%.2f", length)) sn (beklenen 2)")
        let shown = try await colors(in: asset)
        let first = shown.prefix { $0.color == "mavi" }, second = shown.dropFirst(first.count)
        let lastBlue = first.last?.time ?? -1, firstGreen = second.first?.time ?? -1
        // A machine that was held up showed the blue picture for that much longer, and some of the others are missing; a
        // busy one also loses a few without saying so. The red one of the pauses is not in the film in any case.
        let isHeldUp = delay >= 0.06
        let isRight = second.allSatisfy { $0.color == "yeşil" } && lastBlue < (isHeldUp ? 1 + delay : 0.99) && firstGreen >= 0.99
        var counts: [String: Int] = [:]
        for picture in shown { counts[picture.color, default: 0] += 1 }
        check(isRight && first.count >= (isHeldUp ? 10 : 20) && second.count >= (isHeldUp ? 2 : 5),
              String(format: "duraklatılmışken olanlar filmde yok: \(counts), son mavi %.2f sn, ilk yeşil %.2f sn", lastBlue, firstGreen))
        let recorded = try await loudness(of: 440, in: asset), left = try await loudness(of: 880, in: asset)
        check(abs(recorded.seconds - 2) < 0.06 && recorded.amplitude > 0.2 && left.amplitude < recorded.amplitude / 50,
              String(format: "ses de atlanıyor: %.2f sn, kaydedilen %.3f, duraklatılmışken çalan %.4f",
                     recorded.seconds, recorded.amplitude, left.amplitude))
    }

    /// Writes a film of two seconds. Blue is recorded, red is what happens during the pauses; the screen turns green
    /// before it goes on and does not change any more. Returns how late a picture came at worst, in seconds.
    @MainActor
    private static func writePausedMovie(to url: URL) async throws -> Double {
        let queue = DispatchQueue(label: "Kadraj.SelfTest")
        let writer = try RecMediaWriter(into: .file(url), video: .init(codec: .h264, width: 320, height: 240, fps: 30, bitrate: 2_000_000),
                                        audio: .init(channels: 1, bitrate: 96_000), repeatsStaticFrames: true,
                                        staleFrameLimit: nil, queue: queue)
        guard let blue = picture(red: 0, green: 0, blue: 230), let red = picture(red: 230, green: 0, blue: 0),
              let green = picture(red: 0, green: 200, blue: 0),
              let format = AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 1) else {
            throw failure(70, "Sınama görüntüleri oluşturulamadı.")
        }

        var delay = 0.0
        let begin = RecClock.now()
        queue.sync { writer.begin(at: begin) }
        for n in 0..<105 {
            let time = begin + CMTime(value: CMTimeValue(n), timescale: 30)
            try await Task.sleep(for: .seconds(max(0, (time - RecClock.now()).seconds)))
            let isPaused = (30..<60).contains(n) || n >= 90
            let sound = try tone(isPaused ? 880 : 440, part: n, format: format)
            var frame: CVPixelBuffer?
            if n < 30 { frame = blue }
            if (30..<50).contains(n) || n >= 90 { frame = red }
            if n == 50 { frame = green }
            queue.sync {
                delay = max(delay, (RecClock.now() - time).seconds)
                if n == 30 || n == 90 { writer.pause(at: time) }
                if n == 60 { writer.resume(at: time) }
                if let frame { writer.receiveVideoFrame(frame, at: time) }
                writer.receiveAudio(sound, at: time)
            }
        }
        // Stopped in the middle of the second pause.
        let stop = begin + CMTime(value: 105, timescale: 30)
        let result = await withCheckedContinuation { (done: CheckedContinuation<Result<RecMediaWriter.Outcome, Error>, Never>) in
            queue.async { writer.finish(at: stop, requiresVideo: true) { done.resume(returning: $0) } }
        }
        _ = try result.get()
        return delay
    }

    /// A thirtieth of a second of a tone.
    private static func tone(_ pitch: Double, part n: Int, format: AVAudioFormat) throws -> CMSampleBuffer {
        let samples = (0..<1600).map { i -> Float in
            let time = Double(n * 1600 + i) / 48_000
            return Float(sin(2 * Double.pi * pitch * time) * 0.3)
        }
        return try makeAudioBuffer(samples, start: n * 1600, sampleRate: 48_000, format: format.formatDescription)
    }

    private static func picture(red: UInt8, green: UInt8, blue: UInt8) -> CVPixelBuffer? {
        var made: CVPixelBuffer?
        let attributes = [kCVPixelBufferIOSurfacePropertiesKey: [String: Any]()] as CFDictionary
        guard CVPixelBufferCreate(kCFAllocatorDefault, 320, 240, kCVPixelFormatType_32BGRA, attributes, &made) == kCVReturnSuccess,
              let buffer = made else { return nil }
        CVPixelBufferLockBaseAddress(buffer, [])
        defer { CVPixelBufferUnlockBaseAddress(buffer, []) }
        guard let base = CVPixelBufferGetBaseAddress(buffer) else { return nil }
        let bytesPerRow = CVPixelBufferGetBytesPerRow(buffer)
        for y in 0..<240 {
            let row = base.advanced(by: y * bytesPerRow).assumingMemoryBound(to: UInt8.self)
            for x in 0..<320 {
                row[x * 4] = blue
                row[x * 4 + 1] = green
                row[x * 4 + 2] = red
                row[x * 4 + 3] = 255
            }
        }
        return buffer
    }

    /// How many pixels beside each place differ between two pictures of a film. The places are parts of the picture
    /// (0...1, from the top left). Empty if the film cannot be read.
    static func changes(in film: AVAsset, between first: Double, and second: Double, around places: [CGPoint]) async -> [Int] {
        let generator = AVAssetImageGenerator(asset: film)
        generator.requestedTimeToleranceBefore = .zero
        generator.requestedTimeToleranceAfter = .zero
        func pixels(at seconds: Double) async -> (bytes: [UInt8], width: Int, height: Int)? {
            guard let image = try? await generator.image(at: CMTime(seconds: seconds, preferredTimescale: 600)).image else {
                return nil
            }
            let width = image.width, height = image.height
            var bytes = [UInt8](repeating: 0, count: width * height * 4)
            let isDrawn = bytes.withUnsafeMutableBytes { raw -> Bool in
                guard let context = CGContext(data: raw.baseAddress, width: width, height: height, bitsPerComponent: 8,
                                              bytesPerRow: width * 4, space: CGColorSpaceCreateDeviceRGB(),
                                              bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return false }
                context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
                return true
            }
            return isDrawn ? (bytes, width, height) : nil
        }
        guard let a = await pixels(at: first), let b = await pixels(at: second),
              a.width == b.width, a.height == b.height else { return [] }
        // A pointer is at most 48 points tall, and a point has up to two pixels.
        return places.map { place in
            let x = Int(place.x * Double(a.width)), y = Int(place.y * Double(a.height))
            var count = 0
            for v in max(0, y - 8)..<min(a.height, y + 96) {
                for u in max(0, x - 8)..<min(a.width, x + 80) {
                    let i = (v * a.width + u) * 4
                    if abs(Int(a.bytes[i]) - Int(b.bytes[i])) > 40 || abs(Int(a.bytes[i + 1]) - Int(b.bytes[i + 1])) > 40
                        || abs(Int(a.bytes[i + 2]) - Int(b.bytes[i + 2])) > 40 { count += 1 }
                }
            }
            return count
        }
    }

    /// What is in the middle of every picture.
    private static func colors(in asset: AVAsset) async throws -> [(time: Double, color: String)] {
        guard let track = try await asset.loadTracks(withMediaType: .video).first else { return [] }
        let reader = try AVAssetReader(asset: asset)
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
        ])
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? failure(71, "Film okunamadı.") }
        var found: [(time: Double, color: String)] = []
        while let sample = output.copyNextSampleBuffer() {
            guard let buffer = CMSampleBufferGetImageBuffer(sample) else { continue }
            CVPixelBufferLockBaseAddress(buffer, .readOnly)
            defer { CVPixelBufferUnlockBaseAddress(buffer, .readOnly) }
            guard let base = CVPixelBufferGetBaseAddress(buffer) else { continue }
            let middle = 120 * CVPixelBufferGetBytesPerRow(buffer) + 160 * 4
            let pixel = base.advanced(by: middle).assumingMemoryBound(to: UInt8.self)
            let blue = pixel[0], green = pixel[1], red = pixel[2]
            var color = "başka"
            if blue > 150, red < 80 { color = "mavi" }
            if red > 150, blue < 80 { color = "kırmızı" }
            if green > 120, red < 80, blue < 80 { color = "yeşil" }
            found.append((time: CMSampleBufferGetPresentationTimeStamp(sample).seconds, color: color))
        }
        return found
    }

    /// The sound of a film, one sample after another.
    private static func samples(in asset: AVAsset) async throws -> [Float] {
        guard let track = try await asset.loadTracks(withMediaType: .audio).first else { return [] }
        let reader = try AVAssetReader(asset: asset)
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            AVFormatIDKey: kAudioFormatLinearPCM, AVLinearPCMBitDepthKey: 32, AVLinearPCMIsFloatKey: true,
            AVLinearPCMIsNonInterleaved: false, AVLinearPCMIsBigEndianKey: false,
        ])
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? failure(72, "Filmin sesi okunamadı.") }
        var all: [Float] = []
        while let sample = output.copyNextSampleBuffer() {
            guard let data = CMSampleBufferGetDataBuffer(sample) else { continue }
            var values = [Float](repeating: 0, count: CMBlockBufferGetDataLength(data) / 4)
            guard !values.isEmpty else { continue }
            let status = values.withUnsafeMutableBytes { bytes in
                CMBlockBufferCopyDataBytes(data, atOffset: 0, dataLength: bytes.count, destination: bytes.baseAddress!)
            }
            if status == kCMBlockBufferNoErr { all += values }
        }
        return all
    }

    /// How strong a tone is in the sound of a film (its amplitude if it were there all the time), and how long that lasts.
    private static func loudness(of pitch: Double, in asset: AVAsset) async throws -> (amplitude: Double, seconds: Double) {
        let values = try await samples(in: asset)
        guard !values.isEmpty else { return (0, 0) }
        var sine = 0.0, cosine = 0.0
        for (i, value) in values.enumerated() {
            let angle = 2 * Double.pi * pitch * Double(i) / 48_000
            sine += Double(value) * sin(angle)
            cosine += Double(value) * cos(angle)
        }
        let count = Double(values.count)
        return (2 * (sine * sine + cosine * cosine).squareRoot() / count, count / 48_000)
    }

    // MARK: - The camera alone

    /// What the camera of the test shows now: "mavi", "kırmızı", "yeşil", or anything else for a camera that is gone.
    private final class CameraScript: @unchecked Sendable {
        private let state = OSAllocatedUnfairLock(initialState: "mavi")

        var color: String {
            get { state.withLock { $0 } }
            set { state.withLock { $0 = newValue } }
        }
    }

    /// What the user was told.
    private final class Told {
        var titles: [String] = []
        /// Kadraj is in front, not a game.
        var isLooking = false
    }

    /// Recordings without a screen. The camera is one that the test makes itself: blue pictures, red ones while the
    /// recording is paused, green ones afterwards, and a tone for its microphone. It needs no permission.
    @MainActor
    static func testCameraAlone(in folder: URL, _ check: Check) async {
        guard let blue = picture(red: 0, green: 0, blue: 230), let red = picture(red: 230, green: 0, blue: 0),
              let green = picture(red: 0, green: 200, blue: 0),
              let format = AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 1) else {
            return check(false, "sınama görüntüleri oluşturulamadı")
        }
        let script = CameraScript()
        CameraRecorder.testSource = { number in
            let sound = try? tone(440, part: number, format: format)
            switch script.color {
            case "mavi": return (blue, sound)
            case "kırmızı": return (red, sound)
            case "yeşil": return (green, sound)
            default: return (nil, sound)
            }
        }
        defer { CameraRecorder.testSource = nil }

        let root = folder.appendingPathComponent("yalnizca-kamera")
        try? FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        let store = ProjectStore(rootURL: root), told = Told()
        var environment = RecordingEnvironment()
        environment.store = { store }
        environment.findUnfinished = {}
        environment.overlays = nil
        environment.style = { nil }
        environment.missingDevices = { _, _ in RecMissingDevices() }
        environment.show = { alert, _ in
            told.titles.append(alert.title)
            return 0
        }
        let options = RecordingOptions(target: .display(CGMainDisplayID()), cameraID: CameraRecorder.testCameraID,
                                       microphoneID: "kadraj.test.microphone", systemAudio: false, countdown: false,
                                       cameraOnly: true, cameraName: "Deneme kamerası")

        log("Yalnızca kamera:")
        let coordinator = RecordingCoordinator(environment: environment)
        await coordinator.start(options)
        guard coordinator.phase == .recording else { return check(false, "kayıt başladı (\(coordinator.phase))") }
        try? await Task.sleep(for: .milliseconds(700))
        coordinator.mark()
        try? await Task.sleep(for: .milliseconds(500))
        coordinator.togglePause()
        coordinator.mark()          // not while it waits
        // A picture that is on its way in this moment may still get into the film: the pause reaches the writer on
        // its own queue. What the camera shows a little later must not.
        try? await Task.sleep(for: .milliseconds(150))
        script.color = "kırmızı"
        try? await Task.sleep(for: .milliseconds(350))
        let pausedAt = coordinator.elapsed
        // What is in front of the camera when the recording goes on belongs to it again.
        script.color = "yeşil"
        try? await Task.sleep(for: .milliseconds(300))
        check(coordinator.isPaused && coordinator.elapsed == pausedAt && coordinator.status.camera == .on,
              String(format: "duraklatıldı, süre %.2f sn'de duruyor", pausedAt))
        coordinator.togglePause()
        try? await Task.sleep(for: .milliseconds(700))
        coordinator.mark()
        check(coordinator.marks == 2, "iki an işaretlendi, duraklatılmışken basılan sayılmadı: \(coordinator.marks)")
        try? await Task.sleep(for: .milliseconds(600))
        guard let project = await coordinator.stop() else {
            return check(false, "kayıt kaydedildi (\(coordinator.phase)) \(told.titles)")
        }

        let recording = store.folder(for: project), screen = project.screen
        let isFilm = screen.isCamera && screen.title == "Deneme kamerası" && screen.scale == 1 && !screen.hasSystemAudio
        check(isFilm && screen.pixelWidth == 320 && screen.pixelHeight == 240,
              "video kameranın filmi: \(screen.kind), \(screen.pixelWidth)x\(screen.pixelHeight)")
        let voiceFile = project.camera?.file ?? "yok"
        check(project.hasMicAudio && !project.hasCameraVideo && !project.cameraStyle.visible
              && voiceFile == RecordingFolder.cameraFileName, "ses kendi dosyasında (\(voiceFile)), ikinci bir kamera görüntüsü yok")
        check(project.duration > pausedAt + 1.1 && project.duration < pausedAt + 4 && told.titles.isEmpty,
              String(format: "süre %.2f sn, uyarı yok %@", project.duration, told.titles.joined(separator: ", ")))
        let isPlain = project.style.padding == 0 && project.style.cornerRadius == 0 && project.style.background.kind == .none
        check(isPlain && project.zooms.isEmpty && project.export.fps <= 30, "yalın görünüm, zoom yok, en çok 30 kare/sn")
        let files = RecordingFolder.contents(of: recording).map(\.lastPathComponent).sorted()
        check(files == ["camera.mov", "events.json", "project.json", "screen.mov", "thumbnail.jpg"],
              "dosyalar: \(files.joined(separator: ", "))")
        let events = store.events(for: project)
        check(events.cursor.isEmpty && events.clicks.isEmpty && events.captureWidth == 320 && events.captureHeight == 240,
              "events.json yalnızca boyutu taşıyor")
        let marked = events.marks
        let areMarksRight = marked.count == 2 && marked[0] > 0.4 && marked[0] < pausedAt && marked[1] > pausedAt + 0.4
            && marked[1] < project.duration
        check(areMarksRight, "işaretler events.json'da: " + marked.map { String(format: "%.2f", $0) }.joined(separator: " "))
        // The editor: from one to the next, and only what is around them.
        let editor = EditorViewModel(project: project, store: store)
        editor.seek(toOutput: 0)
        editor.seekToMark(1)
        let firstMark = editor.currentTime
        editor.seekToMark(1)
        let secondMark = editor.currentTime
        editor.seekToMark(-1)
        check(marked.count == 2 && abs(firstMark - marked[0]) < 0.001 && abs(secondMark - marked[1]) < 0.001
              && abs(editor.currentTime - firstMark) < 0.001, "işaretler arasında gezilebiliyor")
        editor.beforeMark = 0.3
        editor.afterMark = 0.3
        let around = editor.durationAroundMarks
        check(editor.canKeepAroundMarks && abs(around - 1.2) < 0.05, String(format: "çevreleri: %.2f sn kalacak", around))
        editor.keepAroundMarks()
        let stillMarked = editor.marks
        check(editor.project.clips.count == 2 && abs(editor.outputDuration - 1.2) < 0.05 && stillMarked.count == 2
              && abs((stillMarked.first ?? 0) - 0.3) < 0.05, "kesildi: iki klip, işaretler içlerinde")
        editor.undo()
        check(editor.project.clips.count == 1, "tek adımda geri alındı")
        editor.willClose()

        let precise = [AVURLAssetPreferPreciseDurationAndTimingKey: true]
        let film = AVURLAsset(url: recording.appendingPathComponent(screen.file), options: precise)
        let length = (try? await film.load(.duration))?.seconds ?? 0
        let ownSound = (try? await film.loadTracks(withMediaType: .audio)) ?? []
        check(abs(length - project.duration) < 0.15 && ownSound.isEmpty,
              String(format: "screen.mov %.2f sn, içinde ses yok", length))
        if let shown = try? await colors(in: film) {
            let before = shown.filter { $0.time < pausedAt - 0.15 }, after = shown.filter { $0.time > pausedAt + 0.15 }
            var counts: [String: Int] = [:]
            for picture in shown { counts[picture.color, default: 0] += 1 }
            let isBlue = before.allSatisfy { $0.color == "mavi" }, isGreen = after.allSatisfy { $0.color == "yeşil" }
            // GitHub's machines sometimes deliver only ten pictures a second.
            check(before.count > 8 && after.count > 8 && isBlue && isGreen && counts["kırmızı"] == nil,
                  "duraklatılmışken kameranın gördüğü filmde yok: \(counts)")
        } else {
            check(false, "film okunamadı")
        }
        let voice = AVURLAsset(url: recording.appendingPathComponent(RecordingFolder.cameraFileName), options: precise)
        let ownPictures = (try? await voice.loadTracks(withMediaType: .video)) ?? []
        if let heard = try? await level(in: voice) {
            check(abs(heard.seconds - project.duration) < 0.2 && heard.level > 0.1 && ownPictures.isEmpty,
                  String(format: "camera.mov yalnızca ses: %.2f sn, düzeyi %.3f", heard.seconds, heard.level))
        } else {
            check(false, "ses okunamadı")
        }

        log("Yalnızca kamera, kayıt sırasında kopuyor:")
        script.color = "mavi"
        let second = RecordingCoordinator(environment: environment)
        await second.start(options)
        guard second.phase == .recording else { return check(false, "kayıt başladı (\(second.phase))") }
        try? await Task.sleep(for: .milliseconds(1000))
        script.color = "yok"
        // The recorder takes three seconds to believe it.
        for _ in 0..<100 where second.phase != .idle { try? await Task.sleep(for: .milliseconds(100)) }
        try? await Task.sleep(for: .milliseconds(300))
        check(second.phase == .idle && told.titles == [String(localized: "Kayıt erken durdu")],
              "kayıt kendiliğinden bitti, nedeni söylendi: \(told.titles)")
        let kept = store.projects.filter { $0.id != project.id }
        check(kept.count == 1 && kept[0].screen.isCamera && kept[0].duration > 0.8,
              String(format: "o ana kadarki film kütüphanede: %.2f sn", kept.first?.duration ?? 0))

        log("Yalnızca kamera, kamera yok:")
        told.titles = []
        environment.missingDevices = { _, _ in RecMissingDevices(camera: .notConnected) }
        let third = RecordingCoordinator(environment: environment)
        await third.start(options)
        check(third.phase == .idle && told.titles == [String(localized: "Kamera bağlı değil")] && store.projects.count == 2,
              "kamerasız devam edilemiyor: \(told.titles)")
    }

    // MARK: - The last seconds of a game

    /// What the coordinator asks before every clip: a disk that has to wake up first, or is full.
    private final class TestDisk: @unchecked Sendable {
        private let lock = NSLock()
        private var delay = 0.0
        private var free: Int64 = 1 << 40

        func set(delay: Double, free: Int64 = 1 << 40) {
            lock.lock()
            defer { lock.unlock() }
            self.delay = delay
            self.free = free
        }

        func ask() -> Int64 {
            lock.lock()
            let wait = delay, room = free
            lock.unlock()
            if wait > 0 { Thread.sleep(forTimeInterval: wait) }
            return room
        }
    }

    /// The last seconds of the real display, with the camera of the test, become clips while they go on being kept. The
    /// pointer moves from one place to another on the way, and the film has to show that when it was.
    @MainActor
    static func testKeeping(in folder: URL, _ check: Check) async {
        guard let blue = picture(red: 0, green: 0, blue: 230),
              let format = AVAudioFormat(standardFormatWithSampleRate: 48_000, channels: 1) else {
            return check(false, "sınama görüntüsü oluşturulamadı")
        }
        CameraRecorder.testSource = { number in
            let sound = try? tone(440, part: number, format: format)
            return (blue, sound)
        }
        defer { CameraRecorder.testSource = nil }

        let root = folder.appendingPathComponent("son-saniyeler")
        let store = ProjectStore(rootURL: root), told = Told(), disk = TestDisk()
        var environment = RecordingEnvironment()
        environment.freeSpace = { _ in disk.ask() }
        environment.isInFront = { told.isLooking }
        environment.store = { store }
        environment.findUnfinished = {}
        environment.style = { nil }
        environment.missingDevices = { _, _ in RecMissingDevices() }
        environment.show = { alert, _ in
            told.titles.append(alert.title)
            return 0
        }
        let display = CGMainDisplayID(), whole = CGDisplayBounds(display), seconds = 3
        let options = RecordingOptions(target: .display(display), cameraID: CameraRecorder.testCameraID,
                                       microphoneID: "kadraj.test.microphone", keys: true, game: true, replay: seconds)
        let places = [CGPoint(x: 0.3, y: 0.35), CGPoint(x: 0.7, y: 0.65)]
        func movePointer(to place: CGPoint) {
            CGWarpMouseCursorPosition(CGPoint(x: whole.minX + whole.width * place.x, y: whole.minY + whole.height * place.y))
        }
        func written() -> [String] {
            let all = (try? FileManager.default.contentsOfDirectory(atPath: root.path)) ?? []
            return all.filter { $0 != ".DS_Store" }.sorted()
        }
        func isFrom(_ date: Date, _ clip: Project?) -> Bool {
            guard let clip else { return false }
            return abs(clip.createdAt.timeIntervalSince(date)) < 0.3
        }
        /// Waits until the clip is saved, or has failed.
        @MainActor
        func isAnswered(_ coordinator: RecordingCoordinator) async -> Bool {
            for _ in 0..<400 where coordinator.lastClip == .saving { try? await Task.sleep(for: .milliseconds(50)) }
            return coordinator.lastClip != .saving
        }

        log("Son saniyeler:")
        let coordinator = RecordingCoordinator(environment: environment)
        var ended: [Int] = []
        coordinator.onKeepingEnded = { ended.append($0) }
        movePointer(to: places[0])
        await coordinator.start(options)
        guard coordinator.phase == .recording, coordinator.isKeeping else {
            return check(false, "saklama başladı (\(coordinator.phase)) \(told.titles)")
        }
        RecUIFocus.shared.giveBack()
        coordinator.togglePause()
        check(!coordinator.isPaused, "saklarken duraklatılmıyor")
        try? await Task.sleep(for: .milliseconds(3800))
        movePointer(to: places[1])
        let moved = CACurrentMediaTime()
        try? await Task.sleep(for: .milliseconds(900))
        check(written().isEmpty && coordinator.kept == seconds,
              "istenmeden bir şey yazılmıyor, saklanan \(coordinator.kept) sn \(written())")

        let pressed = CACurrentMediaTime()
        coordinator.mark()
        coordinator.mark()          // in a hurry: the same once more
        let isSaved = await isAnswered(coordinator)
        let took = CACurrentMediaTime() - pressed
        check(isSaved && coordinator.lastClip == .saved && coordinator.clips == 1 && store.projects.count == 1
              && coordinator.isKeeping,
              String(format: "iki kez basınca tek klip, %.1f sn sonra kütüphanede, saklama sürüyor", took))
        if let clip = store.projects.first {
            await checkClip(clip, in: store, seconds: seconds, moved: pressed - moved, places: places, check)
        }

        // The disk is asleep, and the next thing worth keeping happens before the first one is saved.
        try? await Task.sleep(for: .milliseconds(1000))
        disk.set(delay: 1.9)
        let first = Date()
        coordinator.mark()
        try? await Task.sleep(for: .milliseconds(1150))
        let second = Date()
        coordinator.mark()
        check(coordinator.lastClip == .saving && coordinator.clips == 1, "ikinciye basınca ilki hâlâ kaydediliyor")
        let nothing = await coordinator.stop()          // waits for both of them
        check(nothing == nil && coordinator.phase == .idle && coordinator.clips == 3 && ended == [3] && store.projects.count == 3,
              "bitirince yoldaki iki klip de kütüphanede: \(ended) \(store.projects.count)")
        let later = store.projects.sorted { $0.createdAt < $1.createdAt }.suffix(2)
        let lengths = later.map(\.duration), least = Double(seconds)
        check(isFrom(first, later.first) && isFrom(second, later.last)
              && lengths.allSatisfy { $0 >= least && $0 < least + 1.001 },
              "ikisi de basıldığı andan ve tam uzunlukta: " + lengths.map { String(format: "%.3f", $0) }.joined(separator: ", "))
        let left = written()
        check(left.count == 3 && left.allSatisfy { $0.hasSuffix(".kadraj") } && told.titles.isEmpty,
              "geride yalnızca klipler var, uyarı yok: \(left.count) klasör \(told.titles)")
        disk.set(delay: 0)

        environment.overlays = nil          // nothing takes its time between the beginning and the key
        let hasty = RecordingCoordinator(environment: environment)
        hasty.onKeepingEnded = { ended.append($0) }
        await hasty.start(options)
        hasty.mark()
        let isRefused = await isAnswered(hasty)
        check(isRefused && hasty.lastClip == .failed && hasty.clips == 0 && hasty.isKeeping && told.titles.isEmpty,
              "başlar başlamaz basınca klip yok, saklama sürüyor")
        try? await Task.sleep(for: .milliseconds(1300))

        // Twice the same trouble while a game is in front: it is said once, and only when Kadraj is there again.
        disk.set(delay: 0, free: 1000)
        for _ in 1...2 {
            hasty.mark()            // trying again at once is no hurry
            _ = await isAnswered(hasty)
        }
        check(hasty.lastClip == .failed && hasty.clips == 0 && told.titles.isEmpty && written() == left,
              "disk dolu: klip yok, oyunun önünde uyarı da yok")
        told.isLooking = true
        for _ in 1...2 {
            NotificationCenter.default.post(name: NSApplication.didBecomeActiveNotification, object: nil)
            try? await Task.sleep(for: .milliseconds(200))
        }
        check(told.titles == [String(localized: "Klip kaydedilemedi")], "Kadraj'a dönünce bir kez söyleniyor: \(told.titles)")
        disk.set(delay: 0)
        hasty.mark()
        _ = await isAnswered(hasty)
        check(hasty.lastClip == .saved && hasty.clips == 1 && store.projects.count == 4,
              "yer açılınca hemen basınca klip var")
        await hasty.cancel()
        check(hasty.phase == .idle && ended == [3, 1] && written().count == left.count + 1,
              "vazgeçince geride yalnızca o klip kalıyor: \(ended)")
    }

    /// A clip whose key was pressed `moved` seconds after the pointer went from the first to the second of the places.
    @MainActor
    private static func checkClip(_ clip: Project, in store: ProjectStore, seconds: Int, moved: Double, places: [CGPoint],
                                  _ check: Check) async {
        let home = store.folder(for: clip), least = Double(seconds)
        let isNamed = clip.name == RecordingRebuilder.clipName(for: clip.createdAt)
        check(isNamed && clip.duration >= least && clip.duration < least + 1.001,
              "\(clip.name): " + String(format: "%.3f sn", clip.duration))
        let events = store.events(for: clip)
        let isGame = clip.screen.game && clip.screen.kind == "display" && events.cursor.isEmpty && events.clicks.isEmpty
            && events.keys.isEmpty && events.captureWidth > 0
        let hasAll = clip.screen.hasSystemAudio && clip.hasCameraVideo && clip.hasMicAudio
        check(isGame && hasAll, "bir oyun kaydı, kamerası ve sesleriyle")
        let files = RecordingFolder.contents(of: home).map(\.lastPathComponent).sorted()
        check(files == ["camera.mov", "events.json", "project.json", "screen.mov", "thumbnail.jpg"],
              "dosyalar: \(files.joined(separator: ", "))")

        let precise = [AVURLAssetPreferPreciseDurationAndTimingKey: true]
        let film = AVURLAsset(url: home.appendingPathComponent(clip.screen.file), options: precise)
        let face = AVURLAsset(url: home.appendingPathComponent(RecordingFolder.cameraFileName), options: precise)
        let filmLength = (try? await film.load(.duration))?.seconds ?? 0
        let faceLength = (try? await face.load(.duration))?.seconds ?? 0
        let video = try? await film.loadTracks(withMediaType: .video).first
        let size = (try? await video?.load(.naturalSize)) ?? .zero
        check(abs(filmLength - clip.duration) < 0.05 && abs(faceLength - clip.duration) < 0.05 && size == clip.screen.pixelSize,
              String(format: "screen.mov %.3f sn, camera.mov %.3f sn, ", filmLength, faceLength)
              + "\(Int(size.width))x\(Int(size.height))")
        let shown = (try? await colors(in: face)) ?? []
        let voice = (try? await level(in: face))?.level ?? 0
        check(shown.count > 45 && shown.allSatisfy { $0.color == "mavi" } && voice > 0.1,
              "camera.mov: \(shown.count) kare, " + String(format: "sesin düzeyi %.3f", voice))

        let turn = clip.duration - moved
        let before = await changes(in: film, between: 0.1, and: turn - 0.3, around: places)
        let after = await changes(in: film, between: turn - 0.3, and: turn + 0.3, around: places)
        let isCalm = before.count == 2 && before.allSatisfy { $0 < 20 }
        let hasMoved = after.count == 2 && after.allSatisfy { $0 >= 20 }
        check(isCalm && hasMoved, String(format: "imleç filmde %.2f. saniyede yer değiştiriyor: ", turn)
              + "ondan önce \(before), o anda \(after) piksel")
    }

    /// How loud the sound of a film is on average (root mean square), and how long it lasts.
    private static func level(in asset: AVAsset) async throws -> (level: Double, seconds: Double) {
        let values = try await samples(in: asset)
        guard !values.isEmpty else { return (0, 0) }
        let squares = values.reduce(0.0) { $0 + Double($1) * Double($1) }, count = Double(values.count)
        return ((squares / count).squareRoot(), count / 48_000)
    }

    // MARK: - Shortcuts

    @MainActor
    static func testShortcutNames(_ check: Check) {
        let all: CGEventFlags = [.maskCommand, .maskShift, .maskAlternate, .maskControl]
        let none: CGEventFlags = []
        let cases: [(key: Int, flags: CGEventFlags, caps: String?)] = [
            (kVK_ANSI_C, .maskCommand, "⌘C"), (kVK_ANSI_C, all, "⌃⌥⇧⌘C"), (kVK_Return, .maskCommand, "⌘↩"),
            (kVK_LeftArrow, .maskAlternate, "⌥←"), (kVK_F5, none, "F5"), (kVK_Space, .maskControl, "⌃Space"),
            // Typed text
            (kVK_ANSI_C, none, nil), (kVK_ANSI_C, .maskShift, nil), (kVK_ANSI_C, .maskAlternate, nil),
            (kVK_ANSI_C, [.maskAlternate, .maskShift], nil), (kVK_Return, none, nil), (kVK_Space, .maskShift, nil),
            (kVK_Delete, none, nil), (kVK_LeftArrow, none, nil),
        ]
        var wrong: [String] = []
        for item in cases {
            let caps = ShortcutListener.caps(keyCode: item.key, flags: item.flags, character: { _ in "C" })?.joined()
            if caps != item.caps { wrong.append("\(item.caps ?? "–") yerine \(caps ?? "–")") }
        }
        check(wrong.isEmpty, "kısayollar tanınıyor, yazılan metin sayılmıyor" + wrong.map { "; " + $0 }.joined())
        let letter = ShortcutListener.character(of: kVK_ANSI_C) ?? ""
        check(letter.count == 1 && letter == letter.uppercased(), "C tuşunun üstünde “\(letter)” yazıyor")
        check(GlobalHotKey.isOwn(keyCode: kVK_ANSI_P, flags: [.maskCommand, .maskAlternate])
              && !GlobalHotKey.isOwn(keyCode: kVK_ANSI_P, flags: .maskCommand), "Kadraj'ın kendi kısayolları ayrılıyor")
    }

    // MARK: - Idle parts

    /// An upright video may be larger than the part of the recording that it shows; nothing else may. The same
    /// answers as in the test of the Windows app (CameraFlow.cs).
    @MainActor
    static func testExportSizes(_ check: Check) {
        var p = Project(name: "Deneme", duration: 10,
                        screen: ScreenSource(pixelWidth: 1920, pixelHeight: 1080, scale: 1, kind: "display", title: "Deneme",
                                             hasSystemAudio: false),
                        camera: nil)
        p.style.padding = 0
        p.export.format = .mp4H264
        p.export.quality = .fhd1080
        func size() -> String {
            let canvas = Exporter.renderSize(for: p)
            return "\(Int(canvas.width))x\(Int(canvas.height))"
        }
        func grows() -> String {
            guard let enlarged = Exporter.enlargement(for: p) else { return "büyütülmüyor" }
            return "\(Int(enlarged.from)) px \(Int(enlarged.to)) px'e büyüyor"
        }
        check(size() == "1920x1080" && grows() == "büyütülmüyor", "dışa aktarma, yatay kayıt olduğu gibi: \(size())")
        p.style.aspect = .portrait9x16
        check(size() == "1080x1920" && grows() == "büyütülmüyor", "dikey tuvalde bütün ekran: \(size()), \(grows())")
        p.crop = CropArea(x: 656.0 / 1920, y: 0, width: 608.0 / 1920, height: 1)
        check(size() == "1080x1920" && grows() == "608 px 1080 px'e büyüyor", "9:16 kırpılınca: \(size()), \(grows())")
        p.export.quality = .hd720
        check(size() == "720x1280", "720p seçilince: \(size())")
        p.export.quality = .uhd2160
        check(size() == "1080x1920", "4K seçilse de daha büyük olmuyor: \(size())")
        p.export.format = .gif
        check(size() == "540x960" && grows() == "büyütülmüyor", "GIF: \(size())")
        p.export.format = .mp4H264
        p.export.quality = .fhd1080
        p.style.aspect = .portrait4x5
        p.crop = CropArea(x: 528.0 / 1920, y: 0, width: 864.0 / 1920, height: 1)
        check(size() == "1080x1350", "4:5 kırpılınca: \(size())")
        p.style.aspect = .auto
        p.crop = CropArea(x: 0, y: 0, width: 0.5, height: 0.5)
        check(size() == "1280x720" && grows() == "960 px 1280 px'e büyüyor", "yatayda kural aynı: \(size()), \(grows())")
        // The crop that one click makes
        p.crop = nil
        check(Arrangement.cropToCanvas(p) == nil, "tuval kendi biçimindeyken kırpılacak bir şey yok")
        p.style.aspect = .portrait9x16
        let made = Arrangement.cropToCanvas(p)
        check(made.map { abs($0.x - 0.341796875) < 1e-9 && $0.y == 0 && abs($0.width - 0.31640625) < 1e-9 && $0.height == 1 } == true,
              "16:9 kayıt 9:16 tuvale ortasından kırpılıyor")
        p.crop = made
        check(Arrangement.cropToCanvas(p) == nil && size() == "1080x1920", "sonra kırpılacak bir şey kalmıyor: \(size())")
        // What is shown already is cut further, not the whole recording again.
        p.style.aspect = .square
        p.crop = CropArea(x: 0.5, y: 0, width: 0.5, height: 1)
        let inner = Arrangement.cropToCanvas(p)
        check(inner.map { abs($0.x - 0.5) < 1e-9 && abs($0.width - 0.5) < 1e-9 && abs($0.y - 0.0555555555) < 1e-6
                          && abs($0.height - 0.8888888888) < 1e-6 } == true, "kırpılmış bölüm kare tuvale kendi içinden kırpılıyor")
        p.style.aspect = .auto
        p.crop = nil
        p.screen.pixelWidth = 3840
        p.screen.pixelHeight = 2160
        check(size() == "1920x1080" && grows() == "büyütülmüyor", "büyük kayıt küçülüyor: \(size())")
    }

    /// Nothing of the background is seen beside a recording that has the shape of its place, whatever the size of the
    /// video. The same as in the test of the Windows app (CameraFlow.cs).
    @MainActor
    static func testWholeCanvas(_ check: Check) {
        var tried = 0, broken = 0, worst = ""
        for (width, height) in [(1920, 1080), (2560, 1440), (3840, 2160), (3440, 1440), (2560, 1600), (1366, 768)] {
            for aspect in AspectRatio.allCases {
                for hasCamera in [false, true] {
                    var p = Project(name: "Deneme", duration: 10,
                                    screen: ScreenSource(pixelWidth: width, pixelHeight: height, scale: 1, kind: "display",
                                                         title: "Deneme", hasSystemAudio: false),
                                    camera: hasCamera ? CameraSource(hasVideo: true, hasAudio: false, pixelWidth: 1280,
                                                                     pixelHeight: 720) : nil)
                    p.style.aspect = aspect
                    p.style.padding = 0
                    p.cameraStyle.kind = hasCamera ? .split : .screen
                    p.cameraStyle.side = .top
                    p.cameraStyle.share = 0.35
                    // With a camera above it, the place of the screen has a shape of its own only on a canvas with one.
                    if hasCamera, Arrangement.placeAspect(p) == nil { continue }
                    p.crop = Arrangement.cropToCanvas(p) ?? p.crop
                    for side in stride(from: 120, through: 3840, by: 2) {
                        let canvas = CompositionBuilder.renderSize(for: p, longSide: Double(side))
                        let a = Arrangement(project: p, placement: p.cameraStyle, canvas: canvas)
                        // Counted from the bottom
                        guard let s = a.screen else { continue }
                        var isWhole = s.minX <= 0 && s.maxX >= canvas.width && s.minY <= 0
                        if hasCamera, let c = a.camera {
                            isWhole = isWhole && c.maxY >= canvas.height && c.minY <= s.maxY
                            // Above an upright game the camera is as wide as the video. On a broader canvas it is not: it would
                            // be a strip.
                            if aspect == .portrait9x16 { isWhole = isWhole && c.minX <= 0 && c.maxX >= canvas.width }
                        } else {
                            isWhole = isWhole && s.maxY >= canvas.height
                        }
                        tried += 1
                        if isWhole { continue }
                        broken += 1
                        if worst.isEmpty {
                            worst = ", ilk \(width)x\(height) \(aspect) \(Int(canvas.width))x\(Int(canvas.height))\(hasCamera ? " kameralı" : "")"
                        }
                    }
                }
            }
        }
        check(broken == 0 && tried > 50_000, "dolu tuvalin kenarında çizgi yok: \(tried) boyuttan \(broken) tanesinde\(worst)")
    }

    /// The same made-up recording as in the test of the Windows app (IdleTest.cs), and the same answers.
    @MainActor
    static func testIdleParts(in folder: URL, _ check: Check) async throws {
        let length = 14.0
        try await writeQuietScreen(to: folder.appendingPathComponent("bos-ekran.mov"), length: length)
        try await writeQuietRoom(to: folder.appendingPathComponent("bos-ses.mov"), length: length)

        // The mouse moves for three seconds; later it only trembles.
        var events = RecordingEvents(captureWidth: 1280, captureHeight: 720)
        events.cursor = stride(from: 0, to: length, by: 1 / 60.0).map { t in
            CursorSample(t: t, x: 0.2 + min(t, 3) * 0.1 + (t > 4 ? sin(t * 40) * 0.0008 : 0), y: 0.5)
        }
        events.clicks = [ClickEvent(t: 12.5, x: 0.5, y: 0.5)]
        var project = Project(name: "Boş", duration: length,
                              screen: ScreenSource(file: "bos-ekran.mov", pixelWidth: 1280, pixelHeight: 720, scale: 1,
                                                   kind: "display", title: "Boş", hasSystemAudio: false),
                              camera: CameraSource(file: "bos-ses.mov", hasVideo: false, hasAudio: true,
                                                   pixelWidth: 0, pixelHeight: 0))

        let finder = IdleFinder(folder: folder, events: events)
        // Pictures are compared every half second only.
        func expect(_ edges: [Double], within tolerance: Double = 0.55, _ what: String) async -> [IdlePart] {
            for _ in 0..<600 where finder.parts == nil { try? await Task.sleep(for: .milliseconds(50)) }
            let parts = finder.parts ?? []
            let found = parts.flatMap { [$0.start, $0.end] }
            let list = parts.map { String(format: "%.2f–%.2f", $0.start, $0.end) }.joined(separator: ", ")
            check(found.count == edges.count && zip(found, edges).allSatisfy { abs($0 - $1) < tolerance }, "\(what): \(list)")
            return parts
        }
        finder.look(in: project)
        let idle = await expect([3.35, 5.2, 9.8, 12.2], "hareketsiz bölümler")
        project.audio.micMuted = true
        finder.look(in: project)
        // Slow writing is noticed after the first letter or after the second one, and then it counts from two seconds before.
        _ = await expect([3.35, 6.4, 9.8, 12.2], within: 0.95, "mikrofon kapalıyken")

        let whole = project.clips
        let faster = IdleRules.apply(to: whole, idle, speed: 4)
        let hasNoGaps = zip(faster, faster.dropFirst()).allSatisfy { $0.sourceEnd == $1.sourceStart }
        let isWhole = faster.first?.sourceStart == 0 && faster.last?.sourceEnd == whole.last?.sourceEnd
        check(faster.map { $0.speed } == [1, 4, 1, 4, 1] && hasNoGaps && isWhole && Set(faster.map { $0.id }).count == 5,
              "hızlandırınca \(faster.count) klip, arada boşluk yok")
        check(IdleRules.within(faster, idle, slowerThan: 4).isEmpty && IdleRules.apply(to: faster, idle, speed: 4).count == 5,
              "ikinci kez bir şey değişmiyor")
        let cut = IdleRules.apply(to: whole, idle, speed: 0)
        let left = cut.reduce(0.0) { $0 + $1.sourceEnd - $1.sourceStart }, rest = idle.reduce(0.0) { $0 + $1.length }
        check(cut.count == 3 && abs(left - (length - rest)) < 0.001, String(format: "kesince %.2f sn kalıyor", left))
        // A recording of the camera alone: there the pauses of the voice are looked for, and the pictures not at all.
        try await writeTalk(to: folder.appendingPathComponent("konusma.mov"), length: 10)
        var talk = Project(name: "Konuşma", duration: 10,
                           screen: ScreenSource(file: "bos-ekran.mov", pixelWidth: 1280, pixelHeight: 720, scale: 1,
                                                kind: ScreenSource.cameraKind, title: "Kamera", hasSystemAudio: false),
                           camera: CameraSource(file: "konusma.mov", hasVideo: false, hasAudio: true,
                                                pixelWidth: 0, pixelHeight: 0))
        let listener = IdleFinder(folder: folder, events: RecordingEvents(captureWidth: 1280, captureHeight: 720))
        listener.look(in: talk)
        for _ in 0..<600 where listener.parts == nil { try? await Task.sleep(for: .milliseconds(50)) }
        let pauses = listener.parts ?? []
        // Speech begins and ends within some hundredths of a second, and the encoder blurs that a little.
        func areAt(_ parts: [IdlePart]?, _ expected: [Double]) -> Bool {
            let edges = (parts ?? []).flatMap { [$0.start, $0.end] }
            return edges.count == expected.count && zip(edges, expected).allSatisfy { abs($0 - $1) < 0.06 }
        }
        func list(_ parts: [IdlePart]?) -> String {
            (parts ?? []).map { String(format: "%.2f–%.2f", $0.start, $0.end) }.joined(separator: ", ")
        }
        // Behind a word 0.2 s of a pause stay, before the next one 0.1 s.
        check(areAt(pauses, [2.2, 3.4, 8.2, 10]), "yalnızca sesten, uzun susmalar bulundu, kısası değil: \(list(pauses))")
        listener.look(in: talk, shortestPause: 0.6)
        check(areAt(listener.parts, [2.16, 3.42, 6.16, 6.62, 8.16, 10]),
              "sıkı ayarda kısası da, paylar daha dar: \(list(listener.parts))")
        listener.look(in: talk, shortestPause: 1.5)
        check(areAt(listener.parts, [8.34, 10]), "sakin ayarda yalnızca en uzunu: \(list(listener.parts))")
        listener.look(in: talk)
        check(areAt(listener.parts, [2.2, 3.4, 8.2, 10]), "ayar geri alınınca ilk sonuç")
        let spoken = IdleRules.apply(to: talk.clips, pauses, speed: 0, worth: IdleRules.leastWorth(in: talk))
        let kept = spoken.reduce(0.0) { $0 + $1.sourceEnd - $1.sourceStart }, silent = pauses.reduce(0.0) { $0 + $1.length }
        check(spoken.count == 2 && abs(kept - (10 - silent)) < 0.001, String(format: "kesince %.2f sn kalıyor", kept))
        talk.audio.micMuted = true
        listener.look(in: talk)
        for _ in 0..<600 where listener.parts == nil { try? await Task.sleep(for: .milliseconds(50)) }
        check(listener.parts?.isEmpty == true, "mikrofon kapalıyken hiçbir yer susma sayılmıyor")
        // A video from elsewhere has only one sound as well.
        talk.audio.micMuted = false
        talk.screen.kind = ScreenSource.filmKind
        listener.look(in: talk)
        for _ in 0..<600 where listener.parts == nil { try? await Task.sleep(for: .milliseconds(50)) }
        check(areAt(listener.parts, [2.2, 3.4, 8.2, 10]), "hazır videoda da sesten: \(list(listener.parts))")

        for name in ["bos-ekran.mov", "bos-ses.mov", "konusma.mov"] {
            try? FileManager.default.removeItem(at: folder.appendingPathComponent(name))
        }
    }

    /// Until 3 s a window moves, from 7 s to 9.5 s somebody types, and from then on only the cursor in the text blinks.
    private static func writeQuietScreen(to url: URL, length: Double) async throws {
        try await writeMovie(url: url, width: 1280, height: 720, fps: 20, duration: length, bitrate: 6_000_000,
                             label: "boş ekran", audio: nil) { ctx, frame, _ in
            func block(_ x: Int, _ y: Int, _ width: Int, _ height: Int, _ gray: Int) {
                let value = CGFloat(gray) / 255
                ctx.setFillColor(CGColor(srgbRed: value, green: value, blue: value, alpha: 1))
                ctx.fill(CGRect(x: x, y: y, width: width, height: height))
            }
            block(0, 0, 1280, 720, 245)
            for n in 0...min(frame, 59) { block(100 + n * 8, 100, 200, 150, 60 + n) }
            for n in stride(from: 144, through: min(frame, 189), by: 12) { block(300 + (n - 140) * 3 / 4, 500, 7, 15, 30) }
            if frame >= 190 { block(420, 498, 2, 20, frame / 10 % 2 == 0 ? 20 : 245) }
        }
    }

    /// Somebody speaks three times. The pauses between are 1.5 s and 0.7 s long, and the last two seconds are silent.
    private static func writeTalk(to url: URL, length: Double) async throws {
        func sound(at t: Double) -> Float {
            let noise = (sin(t * 91_000.7) * 43_758.5453).truncatingRemainder(dividingBy: 1) / 2
            let isSpoken = t < 2 || (t >= 3.5 && t < 6) || (t >= 6.7 && t < 8)
            return Float(noise * 0.004 + (isSpoken ? sin(t * 1440) * 0.15 : 0))
        }
        try await writeMovie(url: url, width: 320, height: 240, fps: 5, duration: length, bitrate: 200_000,
                             label: "konuşma", audio: { sound(at: $0) }) { ctx, _, _ in
            ctx.clear(CGRect(x: 0, y: 0, width: 320, height: 240))
        }
    }

    /// A little noise all the time, and one word at 5.5 s.
    private static func writeQuietRoom(to url: URL, length: Double) async throws {
        func sound(at t: Double) -> Float {
            let noise = (sin(t * 91_000.7) * 43_758.5453).truncatingRemainder(dividingBy: 1) / 2
            let word = t >= 5.5 && t < 5.7 ? sin(t * 1440) * 0.15 : 0
            return Float(noise * 0.004 + word)
        }
        try await writeMovie(url: url, width: 320, height: 240, fps: 5, duration: length, bitrate: 200_000,
                             label: "boş ses", audio: { sound(at: $0) }) { ctx, _, _ in
            ctx.clear(CGRect(x: 0, y: 0, width: 320, height: 240))
        }
    }

    // MARK: - Sound

    /// The two sounds of a recording in an exported film: a quiet game that is raised beside a voice, and a voice raised
    /// too far. The same on Windows.
    @MainActor
    static func testSoundLevels(in folder: URL, _ check: Check) async throws {
        let names = ["duzey-oyun.mov", "duzey-konusma.mov", "duzey-video.mp4"]
        let files = names.map { folder.appendingPathComponent($0) }
        defer { files.forEach { try? FileManager.default.removeItem(at: $0) } }
        for (file, tone) in zip(files, [(pitch: 440.0, amplitude: 0.03), (pitch: 880.0, amplitude: 0.4)]) {
            try await writeMovie(url: file, width: 320, height: 240, fps: 5, duration: 3, bitrate: 200_000, label: "ses",
                                 audio: { Float(sin($0 * 2 * Double.pi * tone.pitch) * tone.amplitude) }) { ctx, _, _ in
                ctx.clear(CGRect(x: 0, y: 0, width: 320, height: 240))
            }
        }
        var project = Project(name: "Ses", duration: 3,
                              screen: ScreenSource(file: names[0], pixelWidth: 320, pixelHeight: 240, scale: 1,
                                                   kind: "display", title: "Ses", hasSystemAudio: true),
                              camera: CameraSource(file: names[1], hasVideo: false, hasAudio: true,
                                                   pixelWidth: 0, pixelHeight: 0))

        /// How strong the game and the voice are in the film, and its loudest sample.
        func exported() async throws -> (game: Double, voice: Double, top: Float) {
            try? FileManager.default.removeItem(at: files[2])
            let events = RecordingEvents(captureWidth: 320, captureHeight: 240)
            let built = try await CompositionBuilder.build(project: project, events: events, folder: folder,
                                                           renderSize: CGSize(width: 320, height: 240), fps: 30)
            guard let writer = await ExporterMovieWriter(built: built, codec: .h264, fps: 30, to: files[2],
                                                         cancelFlag: ExporterCancelFlag()),
                  case .finished = await writer.write(progress: { _ in }) else {
                throw failure(73, "Ses düzeyi sınaması: film yazılamadı.")
            }
            let film = AVURLAsset(url: files[2])
            let game = try await loudness(of: 440, in: film).amplitude, voice = try await loudness(of: 880, in: film).amplitude
            return (game, voice, try await samples(in: film).map { abs($0) }.max() ?? 0)
        }
        func isAbout(_ value: Double, _ expected: Double) -> Bool { abs(value - expected) < expected * 0.1 }

        let plain = try await exported()
        check(isAbout(plain.game, 0.03) && isAbout(plain.voice, 0.4),
              String(format: "kaydedildiği gibi: oyun %.3f, mikrofon %.3f", plain.game, plain.voice))
        project.audio.systemVolume = AudioSettings.loudest
        let raised = try await exported()
        check(isAbout(raised.game, 0.12) && isAbout(raised.voice, 0.4),
              String(format: "oyunun sesi 4 kat: oyun %.3f, mikrofon %.3f", raised.game, raised.voice))
        project.audio.systemMuted = true
        project.audio.micVolume = AudioSettings.loudest
        let loud = try await exported()
        // 1.6 would be over the top. The encoder may go a little beyond what it was given.
        check(loud.game < 0.002 && loud.top > 0.9 && loud.top < 1.05,
              String(format: "çok yükseltilen ses sınırın altında kalıyor: en yüksek %.3f", loud.top))
    }

    // MARK: - Names

    /// Exporting replaces the file that the user was asked about. One that somebody puts at that name while the film is
    /// being written stays, and the film gets another name. The same on Windows.
    @MainActor
    static func testTakenName(in folder: URL, _ check: Check) async throws {
        let place = folder.appendingPathComponent("adlar", isDirectory: true)
        try FileManager.default.createDirectory(at: place, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: place) }
        try await writeMovie(url: place.appendingPathComponent("ekran.mov"), width: 320, height: 240, fps: 30, duration: 6,
                             bitrate: 200_000, label: "ekran", audio: nil) { ctx, _, _ in
            ctx.clear(CGRect(x: 0, y: 0, width: 320, height: 240))
        }
        let project = Project(name: "Adlar", duration: 6,
                              screen: ScreenSource(file: "ekran.mov", pixelWidth: 320, pixelHeight: 240, scale: 1,
                                                   kind: "display", title: "Adlar", hasSystemAudio: false), camera: nil)
        let events = RecordingEvents(captureWidth: 320, captureHeight: 240)
        let wanted = place.appendingPathComponent("Video.mp4"), other = place.appendingPathComponent("Video (2).mp4")
        let theirs = Data("başkasının dosyası".utf8)

        let exporter = Exporter()
        func name() -> String {
            if case .finished(let url) = exporter.state { return url.lastPathComponent }
            return "\(exporter.state)"
        }
        let work = Task { await exporter.export(project: project, events: events, folder: place, to: wanted) }
        // Not while it is exporting: one that ends at once would never be seen.
        while exporter.state == .idle { await Task.yield() }
        try theirs.write(to: wanted)
        await work.value
        check(name() == "Video (2).mp4" && (try? Data(contentsOf: wanted)) == theirs,
              "yazarken aynı ada konan dosya duruyor, film: \(name())")
        let length = try await AVURLAsset(url: other).load(.duration).seconds
        check(abs(length - 6) < 0.1, String(format: "film bütün: %.2f sn", length))

        // This one is there before, so the user was asked about it.
        await exporter.export(project: project, events: events, folder: place, to: wanted)
        let size = (try? Data(contentsOf: wanted).count) ?? 0
        check(name() == "Video.mp4" && size > theirs.count, "önceden orada olan değişiyor: \(name()), \(size) bayt")
    }

    // MARK: - Cuts

    /// The picture at a cut is the first one of the next clip, wherever the sums of the lengths end up: the player takes
    /// it from there, so masks, zooms and the cursor have to be those of the same moment.
    @MainActor
    static func testCuts(_ check: Check) {
        let clips = [(3, 12), (30, 96), (153, 162), (200, 211), (301, 400), (430, 437), (440, 451), (500, 600)]
        let map = TimeMap(clips: clips.map { ClipSegment(sourceStart: Double($0.0) / 30, sourceEnd: Double($0.1) / 30) })
        var cut = 0
        var isRight = true
        for (i, clip) in clips.dropLast().enumerated() {
            cut += clip.1 - clip.0
            isRight = isRight && map.entryIndex(atOutput: Double(cut) / 30) == i + 1
                && map.entryIndex(atOutput: Double(cut - 1) / 30) == i
        }
        check(isRight, "kesimdeki kare sonraki klibin ilk karesi")
    }

    // MARK: - Layouts

    /// Which layout is seen where parts of the video meet, lie above each other or beside a cut. The same on Windows.
    @MainActor
    static func testLayouts(_ check: Check) throws {
        var project = Project(name: "Görünüm", duration: 12,
                              screen: ScreenSource(pixelWidth: 1920, pixelHeight: 1080, scale: 1, kind: "display",
                                                   title: "Görünüm", hasSystemAudio: false),
                              camera: CameraSource(hasVideo: true, hasAudio: false, pixelWidth: 640, pixelHeight: 480))
        func part(_ start: Double, _ end: Double, _ layout: LayoutKind) -> LayoutSegment {
            LayoutSegment(start: start, end: end, layout: layout)
        }
        /// Also what it was before, while that is still changing.
        func seen(_ time: Double) -> String {
            let state = LayoutTimeline(project: project, canvas: CGSize(width: 1920, height: 1080)).state(at: time)
            let now = state.arrangement.kind.rawValue
            guard let before = state.before else { return now }
            return before.kind.rawValue + ">" + now
        }

        // What snapping makes of numbers: the first one ends a hair before the second one begins.
        let hair = 5.0.nextDown
        project.layouts = [part(2, hair, .split), part(5, 8, .camera)]
        check(seen(hair) == "split" && seen(5.1) == "split>camera", "bitişik bölümlerde doğrudan ötekine geçiliyor")
        project.layouts = [part(2, 5, .split), part(5.2, 8, .camera)]
        check(seen(5.1) == "split>bubble" && LayoutTimeline.part(in: project, at: 5.1) == nil,
              "gerçek boşlukta videonun kendi görünümü")

        let longer = part(1, 9, .split), shorter = part(1.0.nextUp, 4, .camera)
        for parts in [[longer, shorter], [shorter, longer]] {
            project.layouts = parts
            check(LayoutTimeline.inOrder(parts) == [longer, shorter] && seen(3) == "camera" && seen(5) == "split",
                  "birlikte başlayanlardan kısa olan üstte")
        }
        project.layouts = [part(1, 9, .split), part(3, 5, .camera)]
        check(seen(2) == "split" && seen(4) == "camera" && seen(6) == "split", "sonra başlayan üstte")

        project.clips = [ClipSegment(sourceStart: 0, sourceEnd: 4), ClipSegment(sourceStart: 6, sourceEnd: 12, speed: 2)]
        project.layouts = [part(6.03, 9, .split)]
        check(seen(6) == "split" && LayoutTimeline.part(in: project, at: 6) != nil,
              "kesimin hemen arkasındaki görünüm kesimle başlıyor")
        project.clips = [ClipSegment(sourceStart: 0, sourceEnd: 12)]

        // With the aspect ratio "Auto" the crop makes the shape of the picture.
        project.cameraStyle.side = .left
        Arrangement.setCrop(&project, CropArea(x: 0.3, y: 0, width: 0.3, height: 1))
        check(project.cameraStyle.side == .top && project.layouts[0].side == .bottom, "dar kırpınca kamera üste ya da alta geçiyor")
        Arrangement.setCrop(&project, nil)
        check(project.cameraStyle.side == .left && project.layouts[0].side == .right, "kırpma kalkınca yeniden yana")

        // Kadraj 2.0 for Windows changes the corner and keeps a place that it does not know.
        func read<Value: Decodable>(_ type: Value.Type, corner: String) throws -> Value {
            let text = "{\"start\": 1, \"end\": 2, \"corner\": \"" + corner + "\", \"place\": {\"x\": 0.8, \"y\": 0.3}}"
            return try JSONDecoder().decode(type, from: Data(text.utf8))
        }
        let style = try read(CameraStyle.self, corner: "topLeft")
        let other = try read(LayoutSegment.self, corner: "bottomRight"), same = try read(LayoutSegment.self, corner: "topRight")
        check(style.corner == .topLeft && style.place == nil && other.place == nil && same.place == BubblePlace(x: 0.8, y: 0.3),
              "eski sürümde seçilen köşe geçerli")
    }

    // MARK: - Saved styles

    @MainActor
    static func testStyles(in folder: URL, _ check: Check) throws {
        let place = folder.appendingPathComponent("stil-sinamasi")
        try? FileManager.default.removeItem(at: place)
        let file = place.appendingPathComponent("styles.json")
        let styles = SavedStyles(file: file)
        let standard = SavedStyle.builtIn[0]
        check(styles.all.isEmpty && styles.standard == nil && styles.isStandard(standard), "başta kayıtlı stil yok")

        var project = Project(name: "Stil", duration: 9,
                              screen: ScreenSource(pixelWidth: 2880, pixelHeight: 1800, scale: 2, kind: "display",
                                                   title: "Stil", hasSystemAudio: true),
                              camera: CameraSource(hasVideo: true, hasAudio: true, pixelWidth: 640, pixelHeight: 480))
        check(standard.matches(project), "yeni proje varsayılan stilde")
        project.style.padding = 0.1234567
        project.style.background.grain = 1 / 3.0
        project.cursorStyle.size = 2.3
        project.zoomSettings.defaultScale = 1.7
        let own = SavedStyle(of: project, name: "Benim Stilim")
        try styles.add(own)
        try styles.setStandard(own)
        let again = SavedStyles(file: file)
        check(again.all == [own] && again.standard?.matches(project) == true, "dosyadan aynı stil okunuyor")

        var events = RecordingEvents(captureWidth: 1440, captureHeight: 900)
        events.clicks = [2.0, 2.3, 2.6].map { ClickEvent(t: $0, x: 0.3, y: 0.3) }
        let fresh = RecordingRebuilder.project(id: UUID(), createdAt: Date(), duration: 9, screen: project.screen,
                                               camera: project.camera, events: events, style: again.standard)
        check(own.matches(fresh) && fresh.zooms.map { $0.scale } == [1.7], "yeni kayıt bu stille başlıyor")
        var silent = RecordingRebuilder.project(id: UUID(), createdAt: Date(), duration: 9, screen: project.screen,
                                                camera: nil, events: events, style: again.standard)
        check(!silent.cameraStyle.visible, "kamerasız kayıtta kamera kapalı")
        let blind = SavedStyle(of: silent, name: "Kamerasız")
        check(blind.cameraStyle.visible && blind.matches(silent), "kamerasız kayıttan alınan stil kamerayı gizlemiyor")

        try styles.rename(own.id, to: " Başka Ad ")
        project.style.cornerRadius = 33
        try styles.replace(own.id, with: project)
        let changed = styles.all.first
        check(styles.all.count == 1 && changed?.name == "Başka Ad" && changed?.style.cornerRadius == 33
              && styles.standard != nil, "adı değişti, görünümü güncellendi")
        project.cameraStyle.size = 0.31
        try styles.replace(own.id, with: project)
        silent.style.cornerRadius = 12
        silent.cameraStyle.size = 0.19
        try styles.replace(own.id, with: silent)
        check(styles.all.first?.style.cornerRadius == 12 && styles.all.first?.cameraStyle == project.cameraStyle,
              "kamerasız kayıtla güncellenen stilin kamerası yerinde")
        try styles.delete(own.id)
        check(styles.all.isEmpty && styles.standard == nil, "silinince yeni kayıtlar varsayılan stile döndü")

        // A part with a layout of its own keeps it, but its camera goes where there is room for it.
        let looks = SavedStyle.builtIn
        project.layouts = [LayoutSegment(start: 1, end: 3, layout: .split, side: .left)]
        looks[7].apply(to: &project)
        check(looks.count == 8 && looks[7].matches(project) && project.cameraStyle.side == .bottom
              && project.layouts[0].side == .top, "dikey stilde bölümün kamerası da yukarı geçti")
        looks[6].apply(to: &project)
        check(looks[6].matches(project) && project.cameraStyle.kind == .split && project.layouts[0].side == .left,
              "yatay stilde yeniden sola")

        // With the aspect ratio "Auto" a style meets pictures of another shape.
        project.style.aspect = .auto
        let beside = SavedStyle(of: project, name: "Yanda")
        var tall = Project(name: "Dik", duration: 9,
                           screen: ScreenSource(pixelWidth: 1080, pixelHeight: 1920, scale: 2, kind: "window", title: "Dik",
                                                hasSystemAudio: false),
                           camera: project.camera)
        beside.apply(to: &tall)
        check(project.cameraStyle.side == .right && tall.cameraStyle.side == .bottom && beside.matches(project)
              && beside.matches(tall), "dik kayıtta yandaki kamera alta geçti")
        try? FileManager.default.removeItem(at: place)
    }
}
#endif
