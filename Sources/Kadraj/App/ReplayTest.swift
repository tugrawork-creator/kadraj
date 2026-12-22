#if KADRAJ_TOOLS
import AVFoundation
import CoreGraphics
import CoreMedia
import CoreVideo
import Foundation

/// `--replay-test <folder>`: feeds numbered pictures and a known noise into memory, as a running recording does, makes
/// films of the last seconds in between, and looks whether every picture and every sample is where it was. The same as on
/// Windows (ReplayTest.cs), and whether a clip has the colours of a recording. Nothing is seen or heard of it, and it
/// needs no permission.
final class ReplayTest: @unchecked Sendable {
    static let rate = 48_000
    /// So much is wanted of the films below.
    private static let wanted = 4.0

    private let folder: URL
    private var failures = 0

    static func run(in folder: URL) async -> Int32 {
        let test = ReplayTest(folder)
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            test.backlog()
            let made = try await test.clips()
            try await test.library(short: made.short, screen: made.screen, camera: made.camera)
            try await test.scarce(bytesPerSecond: made.bytesPerSecond)
            try await test.colours()
        } catch {
            test.check(false, "\(error)")
        }
        let count = test.failures
        DevTools.log(count == 0 ? "Son saniyeler: TÜMÜ GEÇTİ" : "Son saniyeler: \(count) HATA")
        return count == 0 ? 0 : 1
    }

    private init(_ folder: URL) { self.folder = folder }

    private func check(_ ok: Bool, _ what: String) {
        DevTools.log("  \(ok ? "✓" : "✗ HATA:") \(what)")
        if !ok { failures += 1 }
    }

    // MARK: - The memory alone

    /// Compares the backlog with a plain list of everything that went in.
    private func backlog() {
        DevTools.log("Bellek")
        var state: UInt64 = 11
        func roll(_ sides: Int) -> Int {
            state = state &* 6364136223846793005 &+ 1442695040888963407
            return Int((state >> 33) % UInt64(sides))
        }
        for most in [Int.max, 60_000] {
            let length = 500        // milliseconds, like all times here
            var log = RecBacklog(seconds: Double(length) / 1000, most: most)
            var times: [Int] = [], keys: [Bool] = [], sizes: [Int] = []
            var time = 0, wrong = 0, early = 0, late = 0, large = 0
            for n in 0..<20_000 {
                time += 1 + roll(3)
                let isKey = n == 5 || (n > 5 && roll(20) == 0)
                let size = 1 + roll(900)
                times.append(time)
                keys.append(isKey)
                sizes.append(size)
                log.append(RecBacklog.Piece(time: CMTime(value: CMTimeValue(time), timescale: 1000), isKey: isKey,
                                            data: Data(repeating: UInt8(truncatingIfNeeded: n), count: size), format: nil))
                if n < 5 {
                    // Nothing can be shown before the first key piece.
                    if !log.pieces.isEmpty { wrong += 1 }
                    continue
                }
                guard n % 7 == 0 || n == 5 else { continue }

                let kept = log.pieces, first = times.count - kept.count
                guard let oldest = kept.first, oldest.isKey else {
                    wrong += 1
                    continue
                }
                var sum = 0, isSame = true
                for (i, piece) in kept.enumerated() {
                    let k = first + i
                    let isRight = piece.time.value == CMTimeValue(times[k]) && piece.isKey == keys[k]
                        && piece.data.count == sizes[k] && piece.data.first == UInt8(truncatingIfNeeded: k)
                    if !isRight { isSame = false }
                    sum += piece.data.count
                }
                if !isSame || sum != log.bytes { wrong += 1 }
                // The next stretch begins here.
                var next: Int?
                for k in first + 1..<times.count where keys[k] {
                    next = k
                    break
                }
                if let next, time - times[next] >= length { late += 1 }
                if most == Int.max, first > 5, time - times[first] < length { early += 1 }
                if sum > most, next != nil { large += 1 }
            }
            check(wrong == 0 && early == 0 && late == 0 && large == 0,
                  "20000 parça\(most == Int.max ? "" : ", yer dar"): yanlış \(wrong), erken atılan \(early), "
                  + "geç atılan \(late), sınırı aşan \(large)")
        }
    }

    // MARK: - Films

    /// What `clips()` leaves for the other parts of the test.
    private struct Made {
        /// Of the pictures of the screen
        var bytesPerSecond = 0.0
        /// What was kept after less than half a second, and after a few of them
        var short: RecSnapshot?
        var screen: RecSnapshot?
        var camera: RecSnapshot?
    }

    /// Films of a recording that goes on meanwhile.
    private func clips() async throws -> Made {
        DevTools.log("Son saniyeler")
        let keeping = RecKeeping(seconds: Self.wanted, most: 1 << 30)
        let screen = try ReplayFilm("ekran", keeping: keeping, isScreen: true, width: 640, height: 360, fps: 60, channels: 2)
        let camera = try ReplayFilm("kamera", keeping: keeping, isScreen: false, width: 320, height: 240, fps: 24, channels: 1)
        let voice = try ReplayFilm("ses", keeping: keeping, isScreen: false, width: 0, height: 0, fps: 0, channels: 1)
        screen.still = 6.05..<7.4
        camera.quiet = 4.0..<7.5
        screen.quiet = 10.0..<99.0
        let films = [screen, camera, voice]
        let before = await screen.writer.lastSeconds(before: RecClock.now())
        check(before == nil, "kayıt başlamadan saklanacak bir şey yok")

        let begin = RecClock.now()
        films.forEach { $0.start(at: begin) }
        var taken: [(start: CMTime, end: CMTime, parts: [RecSnapshot?], written: [RecMediaWriter.Outcome?])] = []
        var times = ""
        for moment in [0.3, 2.2, 6.0, 7.2, 9.4, 12.6] {
            let end = await wait(until: moment, since: begin), clock = Date()
            async let first = screen.writer.lastSeconds(before: end)
            async let second = camera.writer.lastSeconds(before: end)
            async let third = voice.writer.lastSeconds(before: end)
            let parts = [await first, await second, await third]
            let waited = Date().timeIntervalSince(clock)
            let start = parts[0]?.beginning(for: end - CMTime(seconds: Self.wanted, preferredTimescale: 1000)) ?? end
            var written: [RecMediaWriter.Outcome?] = []
            for (film, part) in zip(films, parts) {
                let url = file(of: film, taken.count + 1)
                written.append(try await part?.write(to: url, from: start))
            }
            times += String(format: " %.0f+%.0f", waited * 1000, (Date().timeIntervalSince(clock) - waited) * 1000)
            taken.append((start: start, end: end, parts: parts, written: written))
        }
        let seconds = screen.queue.sync { screen.writer.secondsKept }
        films.forEach { $0.stop() }
        DevTools.log("  bekleme + yazma (ms):\(times)")
        for film in films where film.fps > 0 {
            DevTools.log("  \(film.name): \(film.codec), \(film.given.count) kare, yetişmeyen \(film.lost)")
        }

        var made = Made()
        made.short = taken.first?.parts[0]
        for (i, clip) in taken.enumerated() {
            let from = (clip.start - begin).seconds, until = (clip.end - begin).seconds
            let length = until - from, least = min(Self.wanted, until)
            let isWhole = abs(from - from.rounded()) < 0.000_001
            check(from >= 0 && isWhole && length >= least - 0.000_001 && length < least + 1.001,
                  "\(i + 1). klip: " + String(format: "%.3f - %.3f (%.3f sn)", from, until, length))
            for (k, film) in films.enumerated() {
                guard let part = clip.parts[k], let outcome = clip.written[k] else {
                    check(false, "\(film.name): saklanan yok")
                    continue
                }
                try await compare(film, part, file(of: film, i + 1), from: clip.start, outcome)
            }
            guard let part = clip.parts[0], let oldest = part.pictures.first else { continue }
            // No more than that is kept, whatever comes. The voice is the one that never stops.
            let voices = clip.parts[2]?.sounds ?? []
            let kept = (clip.end - oldest.time).seconds, heard = (clip.end - (voices.first?.time ?? clip.end)).seconds
            if i == taken.count - 1 {
                check(kept < Self.wanted + 4.2 && heard < Self.wanted + 6.2 && abs(seconds - kept) < 3,
                      String(format: "bellekte %.1f sn görüntü, %.1f sn ses", kept, heard))
                let bytes = part.pictures.reduce(0) { $0 + $1.data.count }
                made.bytesPerSecond = Double(bytes) / max(kept, 0.1)
                made.screen = part
                made.camera = clip.parts[1]
            }
        }
        return made
    }

    /// Clips in a library: all that belongs to a recording is there, or nothing at all.
    private func library(short: RecSnapshot?, screen: RecSnapshot?, camera: RecSnapshot?) async throws {
        DevTools.log("Kütüphane")
        guard let short, let screen, let camera else { return check(false, "saklanan yok") }
        // A busy computer has taken it a little later than it should have.
        let early = short.origin + CMTime(value: 2, timescale: 5)
        let brief = RecSnapshot(origin: short.origin, end: min(short.end, early), video: short.video, audio: short.audio,
                                pictures: short.pictures.filter { $0.time < early }, sounds: short.sounds.filter { $0.time < early },
                                rate: short.rate, channels: short.channels)
        let root = folder.appendingPathComponent("kutuphane", isDirectory: true)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        func names(in url: URL) -> [String] {
            let all = (try? FileManager.default.contentsOfDirectory(atPath: url.path)) ?? []
            return all.filter { $0 != ".DS_Store" }.sorted()
        }
        let area = CGRect(x: 0, y: 0, width: 640, height: 360)
        let geometry = ScreenCaptureGeometry(captureRect: area, pixelSize: area.size, scale: 1, title: "Deneme", kind: "display")
        let maker = ClipMaker(library: root, geometry: geometry, style: nil, seconds: Int(Self.wanted))

        let useless: [(name: String, pictures: RecSnapshot?)] = [("hiç kare yok", nil), ("yarım saniyeden kısa", brief)]
        for (name, pictures) in useless {
            var isRefused = false
            do {
                _ = try await maker.make(of: pictures, camera: nil)
            } catch RecError.nothingKept {
                isRefused = true
            }
            check(isRefused && names(in: root).isEmpty, "\(name): klip yok, geride bir şey de kalmıyor")
        }

        let whole = try await maker.make(of: screen, camera: camera)
        let home = root.appendingPathComponent(ProjectStore.folderName(for: whole.id), isDirectory: true)
        let files = names(in: home)
        check(files == ["camera.mov", "events.json", "project.json", "screen.mov", "thumbnail.jpg"] && names(in: root).count == 1,
              "klasörde: \(files.joined(separator: ", "))")
        let hasAll = whole.screen.game && whole.screen.hasSystemAudio && whole.hasCameraVideo && whole.hasMicAudio
        check(hasAll && whole.duration >= Self.wanted && whole.duration < Self.wanted + 1.001
              && whole.name == RecordingRebuilder.clipName(for: whole.createdAt),
              "\(whole.name), " + String(format: "%.3f sn, kamerası ve sesleriyle", whole.duration))

        // Pictures that nobody can make a film of.
        let useful = camera.pictures.map { RecBacklog.Piece(time: $0.time, isKey: $0.isKey, data: $0.data, format: nil) }
        let broken = RecSnapshot(origin: camera.origin, end: camera.end, video: camera.video, audio: camera.audio,
                                 pictures: useful, sounds: camera.sounds, rate: camera.rate, channels: camera.channels)
        let alone = try await maker.make(of: screen, camera: broken)
        let rest = names(in: root.appendingPathComponent(ProjectStore.folderName(for: alone.id), isDirectory: true))
        check(alone.camera == nil && rest == ["events.json", "project.json", "screen.mov", "thumbnail.jpg"],
              "kamerası bozuksa klip yine var: \(rest.joined(separator: ", "))")
    }

    /// Little memory: the clip gets shorter, and is right all the same.
    private func scarce(bytesPerSecond: Double) async throws {
        DevTools.log("Yer az")
        let most = Int(bytesPerSecond * 2.6)
        let film = try ReplayFilm("dar", keeping: RecKeeping(seconds: 60, most: most), isScreen: true, width: 640, height: 360,
                                  fps: 60, channels: 2)
        let begin = RecClock.now()
        film.start(at: begin)
        let end = await wait(until: 6.5, since: begin)
        let kept = await film.writer.lastSeconds(before: end)
        guard let kept else {
            film.stop()
            return check(false, "saklanan yok")
        }
        let start = kept.beginning(for: end - CMTime(value: 60, timescale: 1)), url = file(of: film, 1)
        let outcome = try await kept.write(to: url, from: start)
        film.stop()
        let from = (start - begin).seconds, size = kept.pictures.reduce(0) { $0 + $1.data.count }
        check(from > 0.5 && (end - start).seconds > 0.5 && size <= most,
              String(format: "kalan %.3f sn, ", (end - start).seconds) + "\(size / 1000) KB (en çok \(most / 1000))")
        try await compare(film, kept, url, from: start, outcome)
    }

    private func file(of film: ReplayFilm, _ number: Int) -> URL {
        folder.appendingPathComponent("\(film.name)-\(number).mov")
    }

    /// Returns that moment, or a later one if it is over already.
    private func wait(until seconds: Double, since begin: CMTime) async -> CMTime {
        let moment = begin + CMTime(seconds: seconds, preferredTimescale: 1000)
        while RecClock.now() < moment { try? await Task.sleep(for: .milliseconds(1)) }
        return RecClock.now()
    }

    // MARK: - Is it right?

    private func compare(_ film: ReplayFilm, _ kept: RecSnapshot, _ url: URL, from start: CMTime,
                         _ outcome: RecMediaWriter.Outcome) async throws {
        let asset = AVURLAsset(url: url, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
        let length = (kept.end - start).seconds
        let duration = try await asset.load(.duration).seconds
        var fine = abs(duration - length) < 0.02
        var text = "   \(film.name): " + String(format: "%.3f sn", duration)
        if film.fps > 0 {
            let (isRight, words) = try await comparePictures(film, kept, asset, from: start, outcome)
            fine = fine && isRight
            text += words
        } else if outcome.hasVideo {
            fine = false
            text += ", İÇİNDE GÖRÜNTÜ VAR"
        }
        let (isRight, words) = try await compareSound(film, asset, length: length, from: start)
        fine = fine && isRight && outcome.hasAudio
        check(fine, text + "; ses" + words)
    }

    private func comparePictures(_ film: ReplayFilm, _ kept: RecSnapshot, _ asset: AVAsset, from start: CMTime,
                                 _ outcome: RecMediaWriter.Outcome) async throws -> (isRight: Bool, text: String) {
        // What has to be in it: everything from the first picture of that second on.
        var expected: [RecBacklog.Piece] = []
        for piece in kept.pictures where piece.time < kept.end {
            if expected.isEmpty, !piece.isKey || piece.time + RecMemory.slack < start { continue }
            expected.append(piece)
        }
        // Every second begins with a picture that needs none of those before it.
        var unkeyed = 0, second = -1
        for piece in kept.pictures {
            let now = RecMemory.second(of: piece.time, since: kept.origin)
            if now > second, second >= 0, !piece.isKey { unkeyed += 1 }
            second = now
        }
        let shown = try await Self.pictures(in: asset)
        let gap = expected.first.map { ($0.time - start).seconds } ?? 9
        var fine = unkeyed == 0 && shown.count == expected.count && outcome.videoFrames == shown.count && !shown.isEmpty
            && gap < 0.2
        var wrong = 0, late = 0, examples = ""
        let frame = CMTime(value: 1, timescale: CMTimeScale(film.fps))
        for (i, picture) in shown.enumerated() where i < expected.count {
            let time = expected[i].time, at = i == 0 ? 0 : (time - start).seconds
            let isInTime = abs(picture.time - at) < 0.0001
            // Where nothing has come the writer repeats the last picture that it has, and dates it back by one. On a busy
            // machine others can be on their way to it at that moment.
            let made = time + frame + RecMemory.slack
            let isShown = picture.number == film.number(at: time) || picture.number == film.number(deliveredBy: made)
            if isInTime, isShown { continue }
            // A busy machine delivers some of them too late.
            if isInTime, let own = film.time(of: picture.number), own <= time, (time - own).seconds < 0.15 {
                late += 1
                continue
            }
            wrong += 1
            if wrong <= 4 {
                examples += String(format: " %.4f/%.4f: ", picture.time, at)
                examples += "\(film.number(at: time) ?? -1) yerine \(picture.number)"
            }
        }
        fine = fine && wrong == 0 && late <= shown.count / 8
        if let track = try await asset.loadTracks(withMediaType: .video).first {
            let size = try await track.load(.naturalSize)
            fine = fine && size == film.writer.pixelSize
        }
        var text = ", \(shown.count) kare"
        if shown.count != expected.count { text += " (BEKLENEN \(expected.count))" }
        if late > 0 { text += ", geciken \(late)" }
        if gap >= 0.2 { text += String(format: ", İLK KARE %.3f SN SONRA", gap) }
        if unkeyed > 0 { text += ", BAŞLANAMAYAN SANİYE \(unkeyed)" }
        return (fine, text + ", yanlış \(wrong)\(examples)")
    }

    /// Looks for the known noise at some places of the film: how many samples is it away from where it was?
    private func compareSound(_ film: ReplayFilm, _ asset: AVAsset, length: Double,
                              from start: CMTime) async throws -> (isRight: Bool, text: String) {
        let heard = try await Self.sound(in: asset)
        guard heard.channels == film.channels, heard.frames > 0 else { return (false, " KANAL \(heard.channels)") }
        var fine = abs(Double(heard.frames) / Double(Self.rate) - length) < 0.05, text = ""
        if !fine { text += String(format: " SÜRE %.3f", Double(heard.frames) / Double(Self.rate)) }
        let window = 4096, around = 300
        let origin = Int(((start - film.begin).seconds * Double(Self.rate)).rounded())
        var at = 0.06
        while at + 0.12 < length {
            let begin = Int(at * Double(Self.rate)), seconds = Double(origin + begin) / Double(Self.rate)
            at += max(0.2, length / 7)
            if seconds > film.quiet.lowerBound - 0.1, seconds < film.quiet.upperBound + 0.02, !film.quiet.isEmpty {
                if seconds < film.quiet.lowerBound + 0.05 || seconds + 0.15 > film.quiet.upperBound { continue }
                var loudest: Float = 0
                for frame in begin..<max(begin, min(begin + window, heard.frames)) {
                    for channel in 0..<film.channels { loudest = max(loudest, abs(heard.sample(frame, channel))) }
                }
                if loudest >= 0.002 { fine = false }
                text += loudest < 0.002 ? " sessiz" : String(format: " SES VAR %.3f", loudest)
                continue
            }
            for channel in 0..<film.channels {
                let near = Self.shift(heard, channel, at: begin, origin: origin, window: window, around: around)
                if abs(near.shift) <= 1, near.likeness > 0.7 {
                    text += " \(near.shift)"
                    continue
                }
                fine = false
                let far = Self.shift(heard, channel, at: begin, origin: origin, window: 2048, around: 4000)
                text += " KAYIK (\(near.shift), " + String(format: "benzerlik %.2f; uzakta ", near.likeness)
                text += "\(far.shift), " + String(format: "%.2f)", far.likeness)
            }
        }
        return (fine, text)
    }

    /// How far the noise is away from its place (samples), and how much it is like it there (1 = the same).
    private static func shift(_ heard: ReplaySound, _ channel: Int, at begin: Int, origin: Int, window: Int,
                              around: Int) -> (shift: Int, likeness: Double) {
        let own = (0..<window).map { Double(noise(origin + begin + $0, channel)) }
        let ownPower = own.reduce(0) { $0 + $1 * $1 }
        let found = (0..<window + 2 * around).map { Double(heard.sample(begin - around + $0, channel)) }
        var best = (shift: Int.max / 2, likeness: 0.0)
        for s in 0...2 * around {
            var both = 0.0, power = 0.0
            for i in 0..<window {
                let value = found[s + i]
                both += value * own[i]
                power += value * value
            }
            let likeness = power > 0 ? both / (power * ownPower).squareRoot() : 0
            if likeness > best.likeness { best = (shift: s - around, likeness: likeness) }
        }
        return best
    }

    /// The same for the same sample, and like no other part of itself. Every channel has its own.
    static func noise(_ index: Int, _ channel: Int) -> Float {
        let i = index + channel * 10_000_000
        return (random(i - 1) + 2 * random(i) + random(i + 1)) * 0.12
    }

    private static func random(_ i: Int) -> Float {
        var x = UInt64(bitPattern: Int64(i)) &* 0x9E37_79B9_7F4A_7C15
        x ^= x >> 29
        x = x &* 0xBF58_476D_1CE4_E5B9
        x ^= x >> 32
        return Float(x & 0xFFFF) / 32768 - 1
    }

    // MARK: - Reading films

    private static func pictures(in asset: AVAsset) async throws -> [(time: Double, number: Int)] {
        var shown: [(time: Double, number: Int)] = []
        try await Self.read(asset) { picture, time in
            shown.append((time: time, number: ReplayPicture.number(in: picture)))
        }
        return shown
    }

    private static func read(_ asset: AVAsset, each: (CVPixelBuffer, Double) -> Void) async throws {
        guard let track = try await asset.loadTracks(withMediaType: .video).first else { return }
        let reader = try AVAssetReader(asset: asset)
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange,
        ])
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? DevTools.failure(80, "Film okunamadı.") }
        while let sample = output.copyNextSampleBuffer() {
            guard let picture = CMSampleBufferGetImageBuffer(sample) else { continue }
            each(picture, CMSampleBufferGetPresentationTimeStamp(sample).seconds)
        }
        guard reader.status == .completed else { throw reader.error ?? DevTools.failure(81, "Film sonuna kadar okunamadı.") }
    }

    private static func sound(in asset: AVAsset) async throws -> ReplaySound {
        guard let track = try await asset.loadTracks(withMediaType: .audio).first else { return ReplaySound() }
        var channels = 0
        if let format = try await track.load(.formatDescriptions).first {
            channels = Int(CMAudioFormatDescriptionGetStreamBasicDescription(format)?.pointee.mChannelsPerFrame ?? 0)
        }
        guard channels > 0 else { return ReplaySound() }
        let reader = try AVAssetReader(asset: asset)
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            AVFormatIDKey: kAudioFormatLinearPCM, AVLinearPCMBitDepthKey: 32, AVLinearPCMIsFloatKey: true,
            AVLinearPCMIsNonInterleaved: false, AVLinearPCMIsBigEndianKey: false,
        ])
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? DevTools.failure(82, "Filmin sesi okunamadı.") }
        var sound = ReplaySound(channels: channels, samples: [])
        while let sample = output.copyNextSampleBuffer() {
            guard let data = CMSampleBufferGetDataBuffer(sample) else { continue }
            var values = [Float](repeating: 0, count: CMBlockBufferGetDataLength(data) / 4)
            guard !values.isEmpty else { continue }
            let status = values.withUnsafeMutableBytes { (bytes: UnsafeMutableRawBufferPointer) -> OSStatus in
                guard let target = bytes.baseAddress else { return kCMBlockBufferBadPointerParameterErr }
                return CMBlockBufferCopyDataBytes(data, atOffset: 0, dataLength: bytes.count, destination: target)
            }
            guard status == kCMBlockBufferNoErr else { continue }
            let time = CMSampleBufferGetPresentationTimeStamp(sample).seconds
            let frame = Int((time * Double(rate)).rounded())
            // What comes before the beginning is the run-up of the encoder.
            if frame < 0 { values.removeFirst(min(values.count, -frame * channels)) }
            let missing = frame * channels - sound.samples.count
            if missing > 0 { sound.samples += [Float](repeating: 0, count: missing) }
            sound.samples += values
        }
        guard reader.status == .completed else { throw reader.error ?? DevTools.failure(83, "Filmin sesi sonuna kadar okunamadı.") }
        return sound
    }

    // MARK: - Colours

    /// The same pictures, once as a recording and once as a clip: nobody must see a difference between the two.
    private func colours() async throws {
        DevTools.log("Renkler")
        // As ScreenCaptureKit sends them, and as a camera of another shape does.
        try await colours("ekran", codec: .hevc, width: 640, height: 360, isScreen: true)
        try await colours("ekran-h264", codec: .h264, width: 640, height: 360, isScreen: true)
        try await colours("kamera", codec: .h264, width: 480, height: 360, isScreen: false)
    }

    private func colours(_ name: String, codec: AVVideoCodecType, width: Int, height: Int, isScreen: Bool) async throws {
        let video = RecMediaWriter.Video(codec: codec, width: 640, height: 360, fps: 30, bitrate: 12_000_000,
                                         resizeAspect: !isScreen)
        let queue = DispatchQueue(label: "Kadraj.ReplayTest.colours")
        let recording = folder.appendingPathComponent("renk-\(name)-kayit.mov")
        let clip = folder.appendingPathComponent("renk-\(name)-klip.mov")
        func writer(into output: RecOutput) throws -> RecMediaWriter {
            try RecMediaWriter(into: output, video: video, audio: nil, repeatsStaticFrames: false, staleFrameLimit: nil,
                               queue: queue)
        }
        let memory: RecMediaWriter
        do {
            memory = try writer(into: .memory(RecKeeping(seconds: 10, most: 1 << 30)))
        } catch {
            // Every Mac can make H.264.
            if codec == .h264 { return check(false, "\(name): \(error.localizedDescription)") }
            return DevTools.log("  (\(name): bu makine \(codec.rawValue) kodlayamıyor)")
        }
        let disk = try writer(into: .file(recording))
        guard let picture = ReplayPicture.colours(width: width, height: height, isScreen: isScreen) else {
            return check(false, "sınama görüntüsü oluşturulamadı")
        }
        let begin = RecClock.now()
        queue.sync {
            disk.begin(at: begin)
            memory.begin(at: begin)
        }
        for n in 0..<30 {
            let time = begin + CMTime(value: CMTimeValue(n), timescale: 30)
            try await Task.sleep(for: .seconds(max(0, (time - RecClock.now()).seconds)))
            queue.sync {
                disk.receiveVideoFrame(picture, at: time)
                memory.receiveVideoFrame(picture, at: time)
            }
        }
        let stop = begin + CMTime(value: 1, timescale: 1)
        let kept = await memory.lastSeconds(before: stop)
        let finished = await withCheckedContinuation { (done: CheckedContinuation<Result<RecMediaWriter.Outcome, Error>, Never>) in
            queue.async { disk.finish(at: stop, requiresVideo: true) { done.resume(returning: $0) } }
        }
        _ = try finished.get()
        _ = try await kept?.write(to: clip, from: begin)
        queue.sync { memory.cancel() }

        let one = try await look(at: recording), other = try await look(at: clip)
        guard one.fields.count == other.fields.count, !one.fields.isEmpty else {
            return check(false, "\(name): \(one.fields.count) ve \(other.fields.count) alan")
        }
        var most = [0.0, 0.0, 0.0], count = 0
        for (a, b) in zip(one.fields, other.fields) {
            let differences = [abs(a.x - b.x), abs(a.y - b.y), abs(a.z - b.z)]
            for i in 0..<3 { most[i] = max(most[i], differences[i]) }
            if (differences.max() ?? 0) > 2 { count += 1 }
        }
        var text = "\(name): " + String(format: "en büyük fark %.1f %.1f %.1f", most[0], most[1], most[2])
        text += ", \(one.fields.count) alandan \(count) tanesi başka; " + other.tags.joined(separator: " ")
        if one.tags != other.tags { text += " (KAYITTA " + one.tags.joined(separator: " ") + ")" }
        check(count == 0 && one.tags == other.tags, text)
    }

    /// The colours of the last picture, field by field (brightness, blue, red), and what the film says about them.
    private func look(at url: URL) async throws -> (fields: [SIMD3<Double>], tags: [String]) {
        let asset = AVURLAsset(url: url)
        var fields: [SIMD3<Double>] = []
        try await Self.read(asset) { picture, _ in fields = ReplayPicture.fields(of: picture) }
        var tags: [String] = []
        if let track = try await asset.loadTracks(withMediaType: .video).first,
           let format = try await track.load(.formatDescriptions).first {
            let keys = [kCMFormatDescriptionExtension_ColorPrimaries, kCMFormatDescriptionExtension_TransferFunction,
                        kCMFormatDescriptionExtension_YCbCrMatrix]
            tags = keys.map { CMFormatDescriptionGetExtension(format, extensionKey: $0) as? String ?? "yok" }
        }
        return (fields, tags)
    }
}

/// One film of a recording that the test plays, and what went into it. Everything happens on the queue of its writer, as
/// with ScreenCaptureKit and with a camera.
private final class ReplayFilm: @unchecked Sendable {
    let name: String
    let fps: Int
    let channels: Int
    let writer: RecMediaWriter
    let queue: DispatchQueue
    /// Which encoder it has become.
    let codec: String
    /// Seconds in which nothing changes on the screen, and in which no sound comes.
    var still = 0.0..<0.0
    var quiet = 0.0..<0.0
    private(set) var begin = CMTime.zero
    /// The numbers of the pictures, when they were seen and when the writer got them.
    private(set) var given: [(time: CMTime, number: Int, came: CMTime)] = []
    private(set) var lost = 0

    private let isScreen: Bool
    private let width: Int
    private let height: Int
    private let format: AVAudioFormat?
    private var timer: DispatchSourceTimer?
    private var next = 1
    private var packet = 0

    private static let packetLength = 480

    init(_ name: String, keeping: RecKeeping, isScreen: Bool, width: Int, height: Int, fps: Int, channels: Int) throws {
        let queue = DispatchQueue(label: "Kadraj.ReplayTest.\(name)", qos: .userInteractive)
        let audio = RecMediaWriter.Audio(channels: channels, bitrate: channels == 1 ? 128_000 : 192_000,
                                         isInterleaved: !isScreen)
        var made: RecMediaWriter?, used = "", problem: Error?
        let codecs: [AVVideoCodecType] = isScreen ? [.hevc, .h264] : [.h264]
        for codec in codecs {
            let video = RecMediaWriter.Video(codec: codec, width: width, height: height, fps: fps, bitrate: 4_000_000,
                                             resizeAspect: !isScreen)
            do {
                made = try RecMediaWriter(into: .memory(keeping), video: fps > 0 ? video : nil, audio: audio,
                                          repeatsStaticFrames: isScreen, staleFrameLimit: isScreen ? nil : 0.5, queue: queue)
                used = codec.rawValue
                break
            } catch {
                problem = error
            }
        }
        guard let made else { throw problem ?? DevTools.failure(84, "Yazıcı oluşturulamadı.") }
        self.name = name
        self.isScreen = isScreen
        self.width = width
        self.height = height
        self.fps = fps
        self.channels = channels
        self.queue = queue
        self.writer = made
        self.codec = used
        // ScreenCaptureKit sends one channel after the other. A microphone has only one.
        self.format = AVAudioFormat(commonFormat: .pcmFormatFloat32, sampleRate: Double(ReplayTest.rate),
                                    channels: AVAudioChannelCount(channels), interleaved: !isScreen)
    }

    func start(at time: CMTime) {
        begin = time
        queue.sync {
            // The first picture is there before the recording begins.
            if fps > 0, let first = draw(0) {
                writer.receiveVideoFrame(first, at: time - CMTime(value: 10, timescale: 1000))
                given.append((time: time, number: 0, came: RecClock.now()))
            }
            writer.begin(at: time)
        }
        let timer = DispatchSource.makeTimerSource(flags: .strict, queue: queue)
        timer.schedule(deadline: .now(), repeating: .milliseconds(2), leeway: .microseconds(100))
        timer.setEventHandler { [weak self] in self?.feed() }
        self.timer = timer
        timer.resume()
    }

    func stop() {
        queue.sync {
            timer?.cancel()
            timer = nil
            writer.cancel()
        }
    }

    /// Delivers what has been seen and heard by now.
    private func feed() {
        let now = (RecClock.now() - begin).seconds
        while fps > 0, due(next) <= now {
            let number = next, seconds = due(number)
            next += 1
            // A screen on which nothing changes sends nothing.
            if still.contains(seconds) { continue }
            // What nobody fetches in time is gone, as it is with a real source.
            guard now - seconds < 0.08, let picture = draw(number) else {
                lost += 1
                continue
            }
            let time = begin + CMTime(seconds: seconds, preferredTimescale: 1_000_000_000)
            given.append((time: time, number: number, came: RecClock.now()))
            writer.receiveVideoFrame(picture, at: time)
        }
        // Sound comes a little later than it is heard.
        while now >= Double((packet + 1) * Self.packetLength) / Double(ReplayTest.rate) + 0.014 {
            let first = packet * Self.packetLength, seconds = Double(first) / Double(ReplayTest.rate)
            packet += 1
            if quiet.contains(seconds) { continue }
            guard let sound = hum(from: first) else {
                lost += 1
                continue
            }
            writer.receiveAudio(sound, at: begin + CMTime(seconds: seconds, preferredTimescale: 1_000_000_000))
        }
    }

    /// When a picture is seen. Not quite even, as on a real screen.
    private func due(_ number: Int) -> Double {
        Double(number) / Double(fps) + Double(number * 7919 % 900) / 1_000_000
    }

    /// A camera has twice the size that is wanted of it.
    private func draw(_ number: Int) -> CVPixelBuffer? {
        ReplayPicture.numbered(number, width: isScreen ? width : width * 2, height: isScreen ? height : height * 2,
                               isScreen: isScreen)
    }

    private func hum(from first: Int) -> CMSampleBuffer? {
        guard let format else { return nil }
        let count = Self.packetLength
        var samples = [Float](repeating: 0, count: count * channels)
        for channel in 0..<channels {
            for i in 0..<count { samples[channel * count + i] = ReplayTest.noise(first + i, channel) }
        }
        return try? DevTools.makeAudioBuffer(samples, start: first, sampleRate: ReplayTest.rate, channels: channels,
                                             format: format.formatDescription)
    }

    // MARK: What was seen when (once it has stopped)

    /// The newest picture at that time.
    func number(at time: CMTime) -> Int? {
        let limit = time + RecMemory.slack
        var low = 0, high = given.count
        while low < high {
            let middle = (low + high) / 2
            if given[middle].time <= limit { low = middle + 1 } else { high = middle }
        }
        return low > 0 ? given[low - 1].number : nil
    }

    /// The newest picture that the writer had at that moment.
    func number(deliveredBy moment: CMTime) -> Int? { given.last { $0.came <= moment }?.number }

    func time(of number: Int) -> CMTime? { given.first { $0.number == number }?.time }
}

/// What a film of the test sounds like: 32-bit samples, channel beside channel.
private struct ReplaySound {
    var channels = 0
    var samples: [Float] = []

    var frames: Int { channels > 0 ? samples.count / channels : 0 }

    func sample(_ frame: Int, _ channel: Int) -> Float {
        let i = frame * channels + channel
        return frame >= 0 && i < samples.count ? samples[i] : 0
    }
}

/// Pictures with a number in them, and one with many colours. All of them are made of a plane with the brightness and one
/// with the colours, as ScreenCaptureKit and cameras deliver them.
private enum ReplayPicture {
    private static let dark: UInt8 = 50, bright: UInt8 = 200

    private static func make(_ width: Int, _ height: Int, isScreen: Bool) -> CVPixelBuffer? {
        var made: CVPixelBuffer?
        let attributes = [kCVPixelBufferIOSurfacePropertiesKey: [String: Any]()] as CFDictionary
        guard CVPixelBufferCreate(kCFAllocatorDefault, width, height, kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange,
                                  attributes, &made) == kCVReturnSuccess, let picture = made else { return nil }
        if isScreen {
            // What Kadraj asks ScreenCaptureKit for.
            let tags: [(CFString, CFString)] = [
                (kCVImageBufferColorPrimariesKey, kCVImageBufferColorPrimaries_ITU_R_709_2),
                (kCVImageBufferTransferFunctionKey, kCVImageBufferTransferFunction_sRGB),
                (kCVImageBufferYCbCrMatrixKey, kCVImageBufferYCbCrMatrix_ITU_R_709_2),
            ]
            for (key, value) in tags { CVBufferSetAttachment(picture, key, value, .shouldPropagate) }
        }
        return picture
    }

    /// Fills both planes: `luma` is asked for every pixel of a row, `chroma` for every second one of every second row.
    private static func fill(_ picture: CVPixelBuffer, luma: (_ x: Int, _ y: Int) -> UInt8,
                             chroma: (_ x: Int, _ y: Int) -> (UInt8, UInt8), everyRow: Bool) {
        CVPixelBufferLockBaseAddress(picture, [])
        defer { CVPixelBufferUnlockBaseAddress(picture, []) }
        guard let first = CVPixelBufferGetBaseAddressOfPlane(picture, 0),
              let second = CVPixelBufferGetBaseAddressOfPlane(picture, 1) else { return }
        let width = CVPixelBufferGetWidth(picture), height = CVPixelBufferGetHeight(picture)
        let row = CVPixelBufferGetBytesPerRowOfPlane(picture, 0), colourRow = CVPixelBufferGetBytesPerRowOfPlane(picture, 1)
        // Most rows are like the one above them.
        let quarter = height / 4
        for y in 0..<height {
            let target = first.advanced(by: y * row)
            if !everyRow, y % quarter != 0, y < quarter * 4 {
                memcpy(target, target - row, width)
                continue
            }
            let bytes = target.assumingMemoryBound(to: UInt8.self)
            for x in 0..<width { bytes[x] = luma(x, y) }
        }
        for y in 0..<height / 2 {
            let target = second.advanced(by: y * colourRow)
            if !everyRow, y > 0 {
                memcpy(target, target - colourRow, width)
                continue
            }
            let bytes = target.assumingMemoryBound(to: UInt8.self)
            for x in 0..<width / 2 { (bytes[2 * x], bytes[2 * x + 1]) = chroma(2 * x, 2 * y) }
        }
    }

    /// Sixteen fields in the middle, dark or bright, say its number. Above and below them something moves along.
    static func numbered(_ number: Int, width: Int, height: Int, isScreen: Bool) -> CVPixelBuffer? {
        guard let picture = make(width, height, isScreen: isScreen) else { return nil }
        let quarter = height / 4, shade = UInt8(118 + number * 5 % 20)
        fill(picture, luma: { x, y in
            let part = y / quarter
            guard part == 1 || part == 2 else { return UInt8(40 + (x * 640 / width + number * 8) % 160) }
            let bit = (part - 1) * 8 + min(7, x * 8 / width)
            return number >> bit & 1 == 1 ? bright : dark
        }, chroma: { _, _ in (shade, 128) }, everyRow: false)
        return picture
    }

    /// -1: there is none.
    static func number(in picture: CVPixelBuffer) -> Int {
        CVPixelBufferLockBaseAddress(picture, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(picture, .readOnly) }
        guard let base = CVPixelBufferGetBaseAddressOfPlane(picture, 0) else { return -1 }
        let luma = base.assumingMemoryBound(to: UInt8.self), row = CVPixelBufferGetBytesPerRowOfPlane(picture, 0)
        let width = CVPixelBufferGetWidth(picture), height = CVPixelBufferGetHeight(picture)
        var number = 0
        for bit in 0..<16 {
            let x = (2 * (bit % 8) + 1) * width / 16, y = (bit < 8 ? 3 : 5) * height / 8
            var sum = 0
            for v in -4...4 {
                for u in -4...4 { sum += Int(luma[(y + v) * row + x + u]) }
            }
            let mean = sum / 81
            if mean > 160 {
                number |= 1 << bit
            } else if mean > 90 {
                return -1
            }
        }
        return number
    }

    /// All shades of gray above, colours of all kinds below.
    static func colours(width: Int, height: Int, isScreen: Bool) -> CVPixelBuffer? {
        guard let picture = make(width, height, isScreen: isScreen) else { return nil }
        let blues: [UInt8] = [100, 156, 128, 128, 104, 152, 104, 152], reds: [UInt8] = [128, 128, 100, 156, 104, 152, 152, 104]
        fill(picture, luma: { x, y in
            y < height / 2 ? UInt8(16 + 219 * x / (width - 1)) : UInt8(70 + 110 * (y - height / 2) / (height / 2))
        }, chroma: { x, y in
            let i = min(7, x * 8 / width)
            return y < height / 2 ? (128, 128) : (blues[i], reds[i])
        }, everyRow: true)
        return picture
    }

    /// The mean brightness and colour of fields of 16x16 pixels.
    static func fields(of picture: CVPixelBuffer) -> [SIMD3<Double>] {
        CVPixelBufferLockBaseAddress(picture, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(picture, .readOnly) }
        guard let first = CVPixelBufferGetBaseAddressOfPlane(picture, 0),
              let second = CVPixelBufferGetBaseAddressOfPlane(picture, 1) else { return [] }
        let luma = first.assumingMemoryBound(to: UInt8.self), chroma = second.assumingMemoryBound(to: UInt8.self)
        let row = CVPixelBufferGetBytesPerRowOfPlane(picture, 0), colourRow = CVPixelBufferGetBytesPerRowOfPlane(picture, 1)
        var fields: [SIMD3<Double>] = []
        for top in 0..<CVPixelBufferGetHeight(picture) / 16 {
            for left in 0..<CVPixelBufferGetWidth(picture) / 16 {
                var sums = SIMD3<Double>(repeating: 0)
                for y in 0..<16 {
                    for x in 0..<16 { sums.x += Double(luma[(top * 16 + y) * row + left * 16 + x]) / 4 }
                }
                for y in 0..<8 {
                    for x in 0..<8 {
                        let i = (top * 8 + y) * colourRow + (left * 8 + x) * 2
                        sums.y += Double(chroma[i])
                        sums.z += Double(chroma[i + 1])
                    }
                }
                fields.append(sums / 64)
            }
        }
        return fields
    }
}
#endif
