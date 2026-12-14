import AVFoundation
import Foundation

/// The sound of the microphone or of a film, but only those parts of the recording that are meant to be heard; everything else is
/// silent. It is read from the film while it is needed: an hour of it would fill 700 MB. For one thread at a time.
final class SpeechSound {
    /// Samples in a second
    static let rate = 48_000
    /// Samples in a step of `WordTimes`
    private static let frames = 240
    /// A word that ends together with the file would get lost (steps).
    private static let tail = 60
    /// So many steps are done at once, then somebody may say that nobody needs them any more.
    private static let block = 2000

    static var unreadable: SpeechFailure { SpeechFailure(message: String(localized: "Kaydın sesi okunamadı.")) }

    /// How many the recording has
    let steps: Int

    private let parts: [Passage]
    private let reader: SoundReader
    private var raw = [Float](repeating: 0, count: SpeechSound.frames)

    /// - parts: in order, not overlapping
    init(_ file: URL, duration: Double, parts: [Passage]) async throws {
        self.parts = parts
        steps = max(1, Int((duration / WordTimes.step - 1e-6).rounded(.up)))
        reader = try await SoundReader(file)
    }

    /// The mean square of every step.
    func listen(_ progress: (Double) -> Void) throws -> [Float] {
        var power = [Float](repeating: 0, count: steps)
        var sound = [Float](repeating: 0, count: Self.frames), part = 0
        for step in 0..<steps {
            if step % Self.block == 0 {
                try Task.checkCancellation()
                progress(Double(step) / Double(steps))
            }
            try read(step, &part, into: &sound)
            var sum = 0.0
            for sample in sound { sum += Double(sample * sample) }
            power[step] = Float(sum / Double(Self.frames))
        }
        return power
    }

    /// Writes what is on a tape into a sound file: AAC for ".m4a", plain numbers for ".wav".
    /// - gain: quiet recordings are understood badly
    func write(_ tape: Tape, to file: URL, gain: Double, _ progress: (Double) -> Void) throws {
        let format = Self.settings(for: file)
        // The file is finished when its object goes, so nothing may hold on to that one afterwards.
        try autoreleasepool {
            try fill(AVAudioFile(forWriting: file, settings: format), with: tape, gain: gain, progress)
        }
    }

    private static func settings(for file: URL) -> [String: Any] {
        guard file.pathExtension == "m4a" else {
            return [AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: rate, AVNumberOfChannelsKey: 1,
                    AVLinearPCMBitDepthKey: 16, AVLinearPCMIsFloatKey: false, AVLinearPCMIsBigEndianKey: false]
        }
        return [AVFormatIDKey: kAudioFormatMPEG4AAC, AVSampleRateKey: rate, AVNumberOfChannelsKey: 1,
                AVEncoderBitRateKey: 96_000]
    }

    private func fill(_ output: AVAudioFile, with tape: Tape, gain: Double, _ progress: (Double) -> Void) throws {
        let frames = Self.frames, steps = tape.length + Self.tail
        guard let buffer = AVAudioPCMBuffer(pcmFormat: output.processingFormat,
                                            frameCapacity: AVAudioFrameCount(Self.block * frames)),
              let samples = buffer.floatChannelData?[0] else { throw Self.unreadable }
        var sound = [Float](repeating: 0, count: frames), part = 0, piece = 0
        for first in stride(from: 0, to: steps, by: Self.block) {
            try Task.checkCancellation()
            progress(Double(first) / Double(steps))
            let end = min(first + Self.block, steps)
            for step in first..<end {
                while piece < tape.pieces.count, tape.pieces[piece].end <= step { piece += 1 }
                let place = (step - first) * frames
                guard piece < tape.pieces.count, tape.pieces[piece].at <= step else {
                    for i in 0..<frames { samples[place + i] = 0 }
                    continue
                }
                try read(tape.pieces[piece].start + step - tape.pieces[piece].at, &part, into: &sound)
                for i in 0..<frames { samples[place + i] = Float(min(max(Double(sound[i]) * gain, -1), 1)) }
            }
            buffer.frameLength = AVAudioFrameCount((end - first) * frames)
            try output.write(from: buffer)
        }
    }

    /// - part: where to look for the part that this step belongs to; moves on by itself
    private func read(_ step: Int, _ part: inout Int, into sound: inout [Float]) throws {
        let frames = Self.frames, rate = Double(Self.rate), position = Double(step * frames)
        while part < parts.count, parts[part].end * rate <= position { part += 1 }
        for i in 0..<frames { sound[i] = 0 }
        guard part < parts.count, parts[part].start * rate < position + Double(frames) else { return }
        try reader.read(at: step * frames, into: &raw)
        for each in parts[part...] {
            let start = each.start * rate - position, end = each.end * rate - position
            if start >= Double(frames) { break }
            var i = Int(max(0, start.rounded(.up)))
            while i < frames, Double(i) < end {
                // Sound that begins suddenly clicks.
                let gain = min(1, min(Double(i) - start, end - Double(i)) / Double(frames))
                sound[i] = Float(Double(raw[i]) * gain)
                i += 1
            }
        }
    }
}

/// Reads the sound of a film from its beginning to its end, as one channel with `SpeechSound.rate` samples in a second.
private final class SoundReader {
    /// Samples. What nobody wants to hear is read all the same, unless it is longer than this.
    private static let jump = 5 * SpeechSound.rate
    /// Samples. A decoder needs something before the place where it shall begin.
    private static let lead = 4800

    private let asset: AVURLAsset
    private let track: AVAssetTrack
    /// Samples. Behind this it is silent.
    private let length: Int
    private var reader: AVAssetReader?
    private var output: AVAssetReaderTrackOutput?
    private var isOver = false
    /// What was read last, and the place of its first sample
    private var block: [Float] = []
    private var first = 0
    /// Only what comes behind this can still be read.
    private var passed = 0

    init(_ file: URL) async throws {
        let asset = AVURLAsset(url: file, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
        guard let track = try? await asset.loadTracks(withMediaType: .audio).first,
              let end = try? await track.load(.timeRange).end.seconds, end > 0, end < 1e6
        else { throw SpeechSound.unreadable }
        self.asset = asset
        self.track = track
        length = Int((end * Double(SpeechSound.rate)).rounded(.up))
    }

    deinit {
        reader?.cancelReading()
    }

    /// Fills `samples` with the sound from this place on. Where the film has none it is silent.
    func read(at position: Int, into samples: inout [Float]) throws {
        for i in samples.indices { samples[i] = 0 }
        guard position < length else { return }
        if reader == nil || position < passed || !isOver && position > first + block.count + Self.jump {
            try begin(at: position)
        }
        let end = position + samples.count
        var at = position
        while at < end {
            if at < first {
                at = min(first, end)        // a gap in the film
            } else if at < first + block.count {
                let from = at - first, place = at - position
                let count = min(end - at, block.count - from)
                samples.replaceSubrange(place..<(place + count), with: block[from..<(from + count)])
                at += count
            } else if try !next() {
                break
            }
        }
        passed = end
    }

    private func begin(at position: Int) throws {
        self.reader?.cancelReading()
        guard let reader = try? AVAssetReader(asset: asset) else { throw SpeechSound.unreadable }
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: SpeechSound.rate, AVLinearPCMBitDepthKey: 32,
            AVLinearPCMIsFloatKey: true, AVLinearPCMIsNonInterleaved: false, AVLinearPCMIsBigEndianKey: false,
        ])
        output.alwaysCopiesSampleData = false
        guard reader.canAdd(output) else { throw SpeechSound.unreadable }
        reader.add(output)
        let start = CMTime(value: CMTimeValue(max(0, position - Self.lead)), timescale: CMTimeScale(SpeechSound.rate))
        reader.timeRange = CMTimeRange(start: start, duration: .positiveInfinity)
        guard reader.startReading() else { throw SpeechSound.unreadable }
        self.reader = reader
        self.output = output
        isOver = false
        block = []
        first = position
    }

    /// Goes on to the next buffer. false: there is none.
    private func next() throws -> Bool {
        while !isOver {
            guard let buffer = autoreleasepool(invoking: { output?.copyNextSampleBuffer() }) else {
                if reader?.status == .failed { throw SpeechSound.unreadable }
                isOver = true
                break
            }
            if try take(buffer) { return true }
        }
        return false
    }

    /// false: there is no sound in it.
    private func take(_ buffer: CMSampleBuffer) throws -> Bool {
        let time = CMSampleBufferGetPresentationTimeStamp(buffer).seconds
        guard time.isFinite, abs(time) < 1e6, let data = CMSampleBufferGetDataBuffer(buffer),
              let format = CMSampleBufferGetFormatDescription(buffer),
              let kind = CMAudioFormatDescriptionGetStreamBasicDescription(format)?.pointee,
              kind.mChannelsPerFrame > 0 else { return false }
        guard Int(kind.mSampleRate) == SpeechSound.rate else { throw SpeechSound.unreadable }
        let channels = Int(kind.mChannelsPerFrame)
        let count = CMBlockBufferGetDataLength(data) / (4 * channels)
        guard count > 0 else { return false }
        var samples = [Float](repeating: 0, count: count * channels)
        let status = samples.withUnsafeMutableBytes { bytes in
            CMBlockBufferCopyDataBytes(data, atOffset: 0, dataLength: bytes.count, destination: bytes.baseAddress!)
        }
        guard status == kCMBlockBufferNoErr else { throw SpeechSound.unreadable }
        first = Int((time * Double(SpeechSound.rate)).rounded())
        block = channels == 1 ? samples : Self.mixed(samples, channels)
        return true
    }

    /// All channels together
    private static func mixed(_ samples: [Float], _ channels: Int) -> [Float] {
        var sound = [Float](repeating: 0, count: samples.count / channels)
        for i in sound.indices {
            var sum: Float = 0
            for channel in 0..<channels { sum += samples[i * channels + channel] }
            sound[i] = sum / Float(channels)
        }
        return sound
    }
}
