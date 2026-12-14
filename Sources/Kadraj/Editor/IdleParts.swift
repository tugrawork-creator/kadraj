import Foundation
import AVFoundation
import CoreGraphics
import Observation

/// A part of a recording in which nothing happens, SOURCE seconds.
struct IdlePart: Hashable, Sendable {
    var start: Double
    var end: Double
    var length: Double { end - start }
}

/// What counts as "nothing happens": the mouse rests, nothing is clicked, nothing can be heard and the screen stays
/// as it is. The same rules as on Windows (IdleParts.cs).
enum IdleRules {
    /// Shorter rests belong to every recording (seconds).
    static let shortest = 2.0
    /// So much of a rest stays untouched where it borders on something.
    static let margin = 0.3
    /// The length of one field of the tables: true = something happens.
    static let step = 0.05
    /// Pictures are compared in this distance.
    static let pictureStep = 0.5
    /// The mouse has to move this far (points); nobody holds it quite still.
    private static let distance = 3.0
    /// A click or a key has an effect for a moment.
    private static let effect = 0.3
    /// Less than this of an idle part in a clip is not worth a cut.
    static let worth = 0.5
    // Whoever speaks into a camera pauses more briefly than a screen rests, and only the voice tells where: the picture
    // of a camera never stands still. So there the pauses of the voice are the idle parts, see WordTimes.pauses.
    /// The pauses that can be asked for, and the one that is asked for at first (seconds). Shorter ones are inside of
    /// sentences: whoever cuts them loses syllables.
    static let tightestPause = 0.6, calmestPause = 2.0, standardPause = 0.8
    /// Less than this of a pause in a clip is not worth a cut.
    static let pauseWorth = 0.3

    /// See `worth`, for this recording.
    static func leastWorth(in project: Project) -> Double {
        project.screen.isCamera ? pauseWorth : worth
    }

    static func fields(_ duration: Double) -> Int {
        max(1, Int((duration / step - 1e-9).rounded(.up)))
    }

    static func mark(_ busy: inout [Bool], from: Double, to: Double) {
        guard (from + to).isFinite, to >= 0, from < Double(busy.count) * step else { return }
        let first = Int((max(0, from) / step + 1e-9).rounded(.down))
        let last = Int(min(Double(busy.count - 1), (to / step - 1e-9).rounded(.down)))
        for i in first...max(first, last) where i < busy.count { busy[i] = true }
    }

    /// Mouse and keys.
    static func busy(_ events: RecordingEvents, duration: Double) -> [Bool] {
        var busy = [Bool](repeating: false, count: fields(duration))
        let width = events.captureWidth > 0 ? events.captureWidth : 1440
        let height = events.captureHeight > 0 ? events.captureHeight : 900
        var place: CursorSample?
        // Outside of the recorded window nobody sees it.
        for s in events.cursor where (0...1).contains(s.x) && (0...1).contains(s.y) {
            if let place {
                let dx = (s.x - place.x) * width, dy = (s.y - place.y) * height
                if dx * dx + dy * dy < distance * distance { continue }
                mark(&busy, from: s.t, to: s.t)
            }
            place = s
        }
        for click in events.clicks { mark(&busy, from: click.t, to: click.t + effect) }
        for key in events.keys { mark(&busy, from: key.t, to: key.t + effect) }
        return busy
    }

    /// `power`: the mean square of each field.
    static func addSound(_ power: [Float], to busy: inout [Bool]) {
        let levels = power.map { 10 * log10(Double($0) + 1e-10) }
        let sorted = levels.sorted()
        guard !sorted.isEmpty else { return }
        // Every room and every microphone has a noise of its own: what is clearly above it counts.
        let limit = min(max(sorted[sorted.count / 10] + 12, -55), -35)
        for i in 0..<min(busy.count, levels.count) where levels[i] > limit { busy[i] = true }
    }

    static func rests(_ busy: [Bool], duration: Double, margin: Double) -> [IdlePart] {
        var rests: [IdlePart] = []
        var i = 0
        while i < busy.count {
            guard !busy[i] else {
                i += 1
                continue
            }
            var end = i
            while end < busy.count, !busy[end] { end += 1 }
            var part = IdlePart(start: Double(i) * step, end: end == busy.count ? duration : Double(end) * step)
            if part.length >= shortest - 1e-9 {
                if i > 0 { part.start += margin }
                if end < busy.count { part.end -= margin }
                rests.append(part)
            }
            i = end
        }
        return rests
    }

    /// What of the idle parts is in these clips, if they are slower than this.
    static func within(_ clips: [ClipSegment], _ idle: [IdlePart], slowerThan speed: Double,
                       worth: Double = IdleRules.worth) -> [IdlePart] {
        clips.flatMap { clip in
            idle.compactMap { part in
                let found = IdlePart(start: max(part.start, clip.sourceStart), end: min(part.end, clip.sourceEnd))
                return found.length >= worth && clip.speed < speed - 1e-6 ? found : nil
            }
        }
    }

    /// `speed`: for the idle parts; 0 = they are taken out.
    static func apply(to clips: [ClipSegment], _ idle: [IdlePart], speed: Double,
                      worth: Double = IdleRules.worth) -> [ClipSegment] {
        var result: [ClipSegment] = []
        for clip in clips {
            var at = clip.sourceStart
            var isFirst = true
            func add(_ start: Double, _ end: Double, _ speed: Double) {
                result.append(ClipSegment(id: isFirst ? clip.id : UUID(), sourceStart: start, sourceEnd: end, speed: speed))
                isFirst = false
            }
            for part in idle {
                var from = max(part.start, at), to = min(part.end, clip.sourceEnd)
                if to - from < worth || (speed > 0 && clip.speed >= speed) { continue }
                // No crumbs that nobody could take hold of in the timeline.
                if from - at < EditorViewModel.minimumClipLength { from = at }
                if clip.sourceEnd - to < EditorViewModel.minimumClipLength { to = clip.sourceEnd }
                if from > at { add(at, from, clip.speed) }
                if speed > 0 { add(from, to, speed) }
                at = to
            }
            if clip.sourceEnd - at > 1e-6 { add(at, clip.sourceEnd, clip.speed) }
        }
        return result
    }
}

/// Finds the idle parts of one recording. The sound and some pictures have to be read for that, so it begins only
/// when somebody wants to know.
@MainActor
@Observable
final class IdleFinder {
    /// nil as long as they are looked for.
    private(set) var parts: [IdlePart]?

    @ObservationIgnored private let folder: URL
    @ObservationIgnored private let search: IdleSearch
    /// By the files that can be heard.
    @ObservationIgnored private var found: [[String]: [IdlePart]] = [:]
    @ObservationIgnored private var wanted: [String]?
    @ObservationIgnored private var task: Task<Void, Never>?
    // For a recording in which only the voice counts
    /// What was heard of it, by its file. A file that was listened to and is not here: nobody can be heard in it.
    @ObservationIgnored private var voices: [String: WordTimes] = [:]
    @ObservationIgnored private var heard: Set<String> = []
    @ObservationIgnored private var pause = IdleRules.standardPause

    init(folder: URL, events: RecordingEvents) {
        self.folder = folder
        search = IdleSearch(events: events)
    }

    deinit {
        task?.cancel()
    }

    /// Begins to look, unless it is known already. Sound that is switched off does not count.
    /// - shortestPause: for a recording of a camera alone: how long nobody has to speak (seconds)
    func look(in project: Project, shortestPause: Double = IdleRules.standardPause) {
        let audio = project.audio
        var sounds: [String] = []
        if project.screen.hasSystemAudio, !audio.systemMuted, audio.systemVolume > 0 { sounds.append(project.screen.file) }
        if project.hasMicAudio, let camera = project.camera, !audio.micMuted, audio.micVolume > 0 { sounds.append(camera.file) }
        let isVoiceOnly = project.screen.isCamera
        guard sounds != wanted || (isVoiceOnly && shortestPause != pause) else { return }
        wanted = sounds
        pause = shortestPause
        parts = isVoiceOnly ? pauses(in: project) : found[sounds]
        if parts == nil, task == nil { begin(sounds, project) }
    }

    /// Where nobody speaks. nil: nobody has listened yet.
    private func pauses(in project: Project) -> [IdlePart]? {
        // A microphone that is switched off in the video says nothing, and without a voice nothing is known.
        guard project.hasMicAudio, let file = project.camera?.file, wanted?.contains(file) == true else { return [] }
        guard heard.contains(file) else { return nil }
        let found = voices[file]?.pauses(shortest: pause) ?? []
        return found.map { IdlePart(start: $0.start, end: $0.end) }
    }

    private func begin(_ sounds: [String], _ project: Project) {
        let folder = self.folder, search = self.search, duration = project.duration
        let screen = folder.appendingPathComponent(project.screen.file)
        if project.screen.isCamera, let file = project.camera?.file {
            let url = folder.appendingPathComponent(file)
            task = Task.detached(priority: .utility) { [weak self] in
                // Without an answer nobody can be heard.
                let voice = try? await search.voice(in: url, duration: duration)
                guard !Task.isCancelled else { return }
                await self?.finish(file, voice, project)
            }
            return
        }
        task = Task.detached(priority: .utility) { [weak self] in
            // Without an answer there simply are none.
            let parts = (try? await search.find(screen: screen, duration: duration,
                                                sounds: sounds.map { folder.appendingPathComponent($0) })) ?? []
            guard !Task.isCancelled else { return }
            await self?.finish(sounds, parts, project)
        }
    }

    private func finish(_ file: String, _ voice: WordTimes?, _ project: Project) {
        task = nil
        heard.insert(file)
        voices[file] = voice
        parts = pauses(in: project)
        if parts == nil, let wanted { begin(wanted, project) }
    }

    private func finish(_ sounds: [String], _ parts: [IdlePart], _ project: Project) {
        task = nil
        found[sounds] = parts
        guard let wanted else { return }
        self.parts = found[wanted]
        if self.parts == nil { begin(wanted, project) }
    }
}

/// Reads the files. What has been heard and seen once is kept for the next search.
private actor IdleSearch {
    private enum Picture { case unknown, same, different }
    /// Each picture is also compared with the one so many before: somebody may be writing slowly.
    private static let back = 4

    private let events: RecordingEvents
    private var power: [URL: [Float]] = [:]
    /// From one picture to the next.
    private var pictures: [Picture] = []

    init(events: RecordingEvents) {
        self.events = events
    }

    /// Listens to the voice as the recognition of speech does. nil: nobody can be heard.
    func voice(in url: URL, duration: Double) async throws -> WordTimes? {
        guard duration > 0 else { return nil }
        let sound = try await SpeechSound(url, duration: duration, parts: [Passage(start: 0, end: duration)])
        let times = WordTimes(power: try sound.listen { _ in }, duration: duration)
        return times.isSilent ? nil : times
    }

    func find(screen: URL, duration: Double, sounds: [URL]) async throws -> [IdlePart] {
        guard duration > 0 else { return [] }
        var busy = IdleRules.busy(events, duration: duration)
        for url in sounds {
            if power[url] == nil { power[url] = try await listen(to: url, duration: duration) }
            if let power = power[url] { IdleRules.addSound(power, to: &busy) }
        }
        let rests = IdleRules.rests(busy, duration: duration, margin: 0)
        guard !rests.isEmpty else { return [] }
        try await watch(screen, duration: duration, rests: rests)
        for (i, picture) in pictures.enumerated() where picture == .different {
            IdleRules.mark(&busy, from: Double(i) * IdleRules.pictureStep, to: Double(i + 1) * IdleRules.pictureStep)
        }
        return IdleRules.rests(busy, duration: duration, margin: IdleRules.margin)
    }

    // MARK: Sound

    /// The mean square of each field; empty = no sound.
    private func listen(to url: URL, duration: Double) async throws -> [Float] {
        let asset = AVURLAsset(url: url)
        guard let track = try await asset.loadTracks(withMediaType: .audio).first else { return [] }
        let reader = try AVAssetReader(asset: asset)
        // As recorded, only as plain numbers.
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            AVFormatIDKey: kAudioFormatLinearPCM, AVLinearPCMBitDepthKey: 32, AVLinearPCMIsFloatKey: true,
            AVLinearPCMIsNonInterleaved: false, AVLinearPCMIsBigEndianKey: false,
        ])
        output.alwaysCopiesSampleData = false
        guard reader.canAdd(output) else { return [] }
        reader.add(output)
        guard reader.startReading() else { return [] }

        var sums = [Double](repeating: 0, count: IdleRules.fields(duration))
        var samples: [Float] = []
        var perField = 1.0
        while let buffer = output.copyNextSampleBuffer() {
            try Task.checkCancellation()
            let start = CMSampleBufferGetPresentationTimeStamp(buffer).seconds
            guard start.isFinite, let data = CMSampleBufferGetDataBuffer(buffer),
                  let format = CMSampleBufferGetFormatDescription(buffer),
                  let kind = CMAudioFormatDescriptionGetStreamBasicDescription(format)?.pointee,
                  kind.mSampleRate > 0, kind.mChannelsPerFrame > 0 else { continue }
            let channels = Int(kind.mChannelsPerFrame)
            let frames = CMBlockBufferGetDataLength(data) / (4 * channels)
            guard frames > 0 else { continue }
            if samples.count < frames * channels { samples = [Float](repeating: 0, count: frames * channels) }
            let status = samples.withUnsafeMutableBytes {
                CMBlockBufferCopyDataBytes(data, atOffset: 0, dataLength: frames * channels * 4, destination: $0.baseAddress!)
            }
            guard status == kCMBlockBufferNoErr else { continue }
            perField = kind.mSampleRate * IdleRules.step * Double(channels)
            samples.withUnsafeBufferPointer { samples in
                var frame = 0
                while frame < frames {
                    let time = start + Double(frame) / kind.mSampleRate
                    let field = Int((time / IdleRules.step + 1e-6).rounded(.down))
                    // All that belongs to the same field
                    let border = (Double(field + 1) * IdleRules.step - start) * kind.mSampleRate
                    let end = min(frames, max(frame + 1, Int(border.rounded())))
                    if sums.indices.contains(field) {
                        var sum = 0.0
                        for i in frame * channels..<end * channels { sum += Double(samples[i] * samples[i]) }
                        sums[field] += sum
                    }
                    frame = end
                }
            }
        }
        withExtendedLifetime(asset) {}
        return sums.map { Float($0 / perField) }
    }

    // MARK: Pictures

    /// Compares the pictures of the rests. Recordings have few of them where nothing moves.
    private func watch(_ url: URL, duration: Double, rests: [IdlePart]) async throws {
        let step = IdleRules.pictureStep
        if pictures.isEmpty { pictures = Array(repeating: .unknown, count: Int((duration / step).rounded(.up))) }
        let asset = AVURLAsset(url: url, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
        guard let track = try await asset.loadTracks(withMediaType: .video).first else { return }
        let (size, range) = try await track.load(.naturalSize, .timeRange)
        let longest = max(size.width, size.height)
        guard longest > 0 else { return }
        let last = max(0, min(duration, range.end.seconds) - 0.02)

        let generator = AVAssetImageGenerator(asset: asset)
        // Small enough to be quick, large enough for a single letter.
        let side = min(longest, min(max(longest / 3, 640), 1280))
        generator.maximumSize = CGSize(width: side, height: side)
        generator.requestedTimeToleranceBefore = .zero
        generator.requestedTimeToleranceAfter = .zero

        for rest in rests {
            var first = Int((rest.start / step - 1e-6).rounded(.up))
            var end = min(Int((rest.end / step + 1e-6).rounded(.down)), pictures.count)
            // What is known from an earlier search need not be looked at again.
            while first < end, pictures[first] != .unknown { first += 1 }
            while end > first, pictures[end - 1] != .unknown { end -= 1 }
            guard first < end else { continue }

            let times = (first...end).map { CMTime(seconds: min(Double($0) * step, last), preferredTimescale: 60_000) }
            var recent: [IdlePicture] = []
            var index = first
            // They arrive in this order.
            for await result in generator.images(for: times) {
                try Task.checkCancellation()
                defer { index += 1 }
                guard index <= end, case .success(_, let image, _) = result, let now = IdlePicture(image) else {
                    recent.removeAll()
                    continue
                }
                if let before = recent.last {
                    if pictures[index - 1] != .different { pictures[index - 1] = now.differs(from: before) ? .different : .same }
                    if recent.count == Self.back, now.differs(from: recent[0]),
                       !pictures[(index - Self.back)..<index].contains(.different) {
                        for i in (index - Self.back)..<index { pictures[i] = .different }
                    }
                }
                recent.append(now)
                if recent.count > Self.back { recent.removeFirst() }
            }
        }
        withExtendedLifetime(asset) {}
    }
}

/// The brightness of a picture.
private struct IdlePicture {
    let width: Int
    /// blue + 2 × green + red of each pixel
    let values: [Int16]

    init?(_ image: CGImage) {
        width = image.width
        let height = image.height
        guard width > 0, height > 0,
              let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                                      space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                      bitmapInfo: CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
        else { return nil }
        context.interpolationQuality = .none
        context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        guard let data = context.data else { return nil }
        let count = width * height
        let bytes = data.bindMemory(to: UInt8.self, capacity: count * 4)
        values = [Int16](unsafeUninitializedCapacity: count) { buffer, initialized in
            for i in 0..<count {
                buffer[i] = Int16(bytes[i * 4]) + 2 * Int16(bytes[i * 4 + 1]) + Int16(bytes[i * 4 + 2])
            }
            initialized = count
        }
    }

    /// A few letters are a difference; the blinking cursor of a text field and the noise of the encoder are not.
    func differs(from other: IdlePicture) -> Bool {
        let enough = 20, narrow = 6, low = 48
        let visible: Int16 = 14 * 4
        guard width == other.width, values.count == other.values.count else { return true }
        return values.withUnsafeBufferPointer { a in
            other.values.withUnsafeBufferPointer { b in
                var count = 0, left = Int.max, right = -1, top = -1
                for i in 0..<a.count where abs(a[i] - b[i]) > visible {
                    let x = i % width, y = i / width
                    count += 1
                    left = min(left, x)
                    right = max(right, x)
                    if top < 0 { top = y }
                    if count > enough && (right - left >= narrow || y - top >= low) { return true }
                }
                return false
            }
        }
    }
}
