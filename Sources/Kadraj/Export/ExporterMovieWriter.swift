import Foundation
import AVFoundation
import VideoToolbox
import os

/// Writes an edited project as an MP4 file of exactly the size, frame rate and colors of its video composition.
///
/// `AVAssetExportSession` cannot promise that: its H.264 preset stays within level 5.1 of the standard, so above
/// 1440p it silently drops to 30 or 15 frames per second and shrinks large square pictures. And it converts our sRGB
/// frames to the tone curve of BT.709, which web browsers then show too dark.
///
/// An `AVAssetReader` delivers picture and sound with the same video composition, audio mix and time pitch that
/// the editor plays, an `AVAssetWriter` compresses them. Each track is carried over on a queue of its own.
final class ExporterMovieWriter: @unchecked Sendable {
    private struct Lane {
        let output: AVAssetReaderOutput
        let input: AVAssetWriterInput
        let queue: DispatchQueue
    }

    private let reader: AVAssetReader
    private let writer: AVAssetWriter
    private let lanes: [Lane]
    private let lanesAtWork: OSAllocatedUnfairLock<Int>
    private let duration: CMTime
    private let cancelFlag: ExporterCancelFlag

    /// Average video bit rate. Follows Apple's export presets: at 1080p60 16.5 Mbit/s with H.264 and 14.5 with HEVC,
    /// at 4K60 45 (evenly on from 1440p, where Apple's H.264 preset gives up) and 32.5.
    static func bitRate(for size: CGSize, fps: Int, codec: AVVideoCodecType) -> Double {
        let megapixels = Double(size.width * size.height) / 1_000_000
        let rate = Double(max(fps, 1)) / 60
        let h264 = (7 + 4.6 * megapixels) * pow(rate, 0.57)
        let hevc = (8.5 + 2.9 * megapixels) * pow(rate, 0.65)
        return (codec == .hevc ? min(hevc, h264) : h264) * 1_000_000
    }

    /// Prepares everything; nil if this Mac cannot write the movie this way. `codec` is H.264 or HEVC.
    init?(built: BuiltComposition, codec: AVVideoCodecType, fps: Int, to url: URL,
          cancelFlag: ExporterCancelFlag) async {
        let composition = built.composition
        let size = built.videoComposition.renderSize
        guard let reader = try? AVAssetReader(asset: composition),
              let writer = try? AVAssetWriter(outputURL: url, fileType: .mp4) else { return nil }
        // Time-stretched audio (clips with a speed change) can run a few frames past the picture.
        reader.timeRange = CMTimeRange(start: .zero, duration: composition.duration)
        writer.shouldOptimizeForNetworkUse = true

        var lanes: [Lane] = []
        /// False if this is not possible here (going on anyway would raise an Objective-C exception).
        func addLane(_ type: AVMediaType, from output: AVAssetReaderOutput, settings: [String: Any]) -> Bool {
            output.alwaysCopiesSampleData = type == .audio   // Only a copy may be changed: see limit(_:)
            guard reader.canAdd(output), writer.canApply(outputSettings: settings, forMediaType: type) else { return false }
            let input = AVAssetWriterInput(mediaType: type, outputSettings: settings)
            input.expectsMediaDataInRealTime = false
            guard writer.canAdd(input) else { return false }
            reader.add(output)
            writer.add(input)
            lanes.append(Lane(output: output, input: input,
                              queue: DispatchQueue(label: "app.kadraj.export.\(type.rawValue)", qos: .userInitiated)))
            return true
        }

        let picture = AVAssetReaderVideoCompositionOutput(
            videoTracks: composition.tracks.filter { $0.mediaType == .video },
            videoSettings: [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange])
        picture.videoComposition = built.videoComposition
        guard addLane(.video, from: picture, settings: [
            AVVideoCodecKey: codec,
            AVVideoWidthKey: Int(size.width),
            AVVideoHeightKey: Int(size.height),
            // The label the frames already carry (CompositionBuilder): any other one would convert them.
            AVVideoColorPropertiesKey: [
                AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
                AVVideoTransferFunctionKey: AVVideoTransferFunction_IEC_sRGB,
                AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2,
            ],
            AVVideoCompressionPropertiesKey: [
                AVVideoProfileLevelKey: codec == .hevc ? kVTProfileLevel_HEVC_Main_AutoLevel as String
                                                       : AVVideoProfileLevelH264HighAutoLevel,
                AVVideoAverageBitRateKey: Int(Self.bitRate(for: size, fps: fps, codec: codec)),
                AVVideoExpectedSourceFrameRateKey: fps,
                AVVideoMaxKeyFrameIntervalDurationKey: 1,
            ],
        ]) else { return nil }

        let audioTracks = composition.tracks.filter { $0.mediaType == .audio }
        if !audioTracks.isEmpty {
            let channels = await Self.channelCount(of: audioTracks)
            let sound = AVAssetReaderAudioMixOutput(audioTracks: audioTracks, audioSettings: [
                AVFormatIDKey: kAudioFormatLinearPCM,
                AVSampleRateKey: 48_000,
                AVNumberOfChannelsKey: channels,
                AVLinearPCMBitDepthKey: 32,
                AVLinearPCMIsFloatKey: true,
                AVLinearPCMIsBigEndianKey: false,
                AVLinearPCMIsNonInterleaved: false,
            ])
            sound.audioMix = built.audioMix
            sound.audioTimePitchAlgorithm = .spectral
            guard addLane(.audio, from: sound, settings: [
                AVFormatIDKey: kAudioFormatMPEG4AAC,
                AVSampleRateKey: 48_000,
                AVNumberOfChannelsKey: channels,
                AVEncoderBitRateKey: 256_000,
            ]) else { return nil }
        }

        guard reader.startReading() else { return nil }
        guard writer.startWriting() else {
            reader.cancelReading()
            return nil
        }
        writer.startSession(atSourceTime: .zero)

        self.reader = reader
        self.writer = writer
        self.lanes = lanes
        self.lanesAtWork = OSAllocatedUnfairLock(initialState: lanes.count)
        self.duration = composition.duration
        self.cancelFlag = cancelFlag
    }

    /// Writes the file. Returns soon after `cancelFlag` was raised.
    func write(progress: @escaping @Sendable (Double) -> Void) async -> ExporterOutcome {
        for index in lanes.indices {
            lanes[index].queue.async {
                self.copySamples(lane: index, progress: progress)
                self.lanesAtWork.withLock { $0 -= 1 }
            }
        }
        // macOS can get stuck for good while mixing two sounds of different length and speed. A cancelled export
        // then leaves its reader behind after two seconds instead of waiting forever.
        var patience = 100
        while areLanesAtWork, patience > 0 {
            await Self.pause()
            if cancelFlag.isCancelled { patience -= 1 }
        }

        if !cancelFlag.isCancelled, reader.status != .failed, writer.status == .writing {
            writer.endSession(atSourceTime: duration)
            // Moving the index to the front rewrites the file, which takes seconds for a long movie.
            let canceller = Task.detached {
                while !Task.isCancelled, !self.cancelFlag.isCancelled { await Self.pause() }
                if self.cancelFlag.isCancelled { self.writer.cancelWriting() }
            }
            await writer.finishWriting()
            canceller.cancel()
        } else {
            if !areLanesAtWork { reader.cancelReading() }
            writer.cancelWriting()
        }

        if cancelFlag.isCancelled { return .cancelled }
        guard writer.status == .completed else {
            let reason = (reader.error ?? writer.error)?.localizedDescription ?? String(localized: "Bilinmeyen bir hata oluştu.")
            return .failed(String(localized: "Video kodlanırken bir hata oluştu: \(reason)"))
        }
        return .finished
    }

    /// Carries one track over, until it is complete, the export was cancelled or something failed.
    private func copySamples(lane index: Int, progress: @Sendable (Double) -> Void) {
        let lane = lanes[index]
        var reported = 0.0
        var hasMore = true
        while hasMore, !cancelFlag.isCancelled {
            guard lane.input.isReadyForMoreMediaData else {
                // Asking again instead of waiting for a call: after an error (disk full) none may come.
                guard writer.status == .writing else { break }
                Thread.sleep(forTimeInterval: 0.002)
                continue
            }
            hasMore = autoreleasepool {
                guard let sample = lane.output.copyNextSampleBuffer(), !cancelFlag.isCancelled else { return false }
                let fraction = sample.presentationTimeStamp.seconds / duration.seconds
                if lane.input.mediaType == .video, fraction - reported >= 0.004 {
                    reported = fraction
                    progress(fraction)
                }
                if lane.input.mediaType == .audio { Self.limit(sample) }
                return lane.input.append(sample)
            }
        }
        // Otherwise the writer would wait for more of this track and hold the other one back.
        if writer.status == .writing { lane.input.markAsFinished() }
    }

    /// Two loud sources together, or one that was raised, can go over the top: bends the loudest parts instead of cutting
    /// them off. The same curve as on Windows (AudioMix.cs).
    private static func limit(_ sample: CMSampleBuffer) {
        guard let data = CMSampleBufferGetDataBuffer(sample) else { return }
        let knee: Float = 0.85
        let length = CMBlockBufferGetDataLength(data)
        var offset = 0
        while offset < length {
            var available = 0
            var start: UnsafeMutablePointer<CChar>?
            guard CMBlockBufferGetDataPointer(data, atOffset: offset, lengthAtOffsetOut: &available, totalLengthOut: nil,
                                              dataPointerOut: &start) == kCMBlockBufferNoErr,
                  let start, available >= 4 else { return }
            let count = available / 4
            start.withMemoryRebound(to: Float.self, capacity: count) { values in
                for i in 0..<count where abs(values[i]) > knee {
                    let over = (abs(values[i]) - knee) / (1 - knee)
                    let bent = knee + (1 - knee) * (1 - 1 / (1 + over))
                    values[i] = values[i] < 0 ? -bent : bent
                }
            }
            offset += count * 4
        }
    }

    private var areLanesAtWork: Bool { lanesAtWork.withLock { $0 > 0 } }

    /// 20 ms, also in a cancelled task (where Task.sleep returns at once).
    private static func pause() async {
        await withCheckedContinuation { continuation in
            DispatchQueue.global(qos: .userInitiated).asyncAfter(deadline: .now() + 0.02) { continuation.resume() }
        }
    }

    /// Mono recordings stay mono.
    private static func channelCount(of tracks: [AVAssetTrack]) async -> Int {
        var most = 0
        for track in tracks {
            for format in (try? await track.load(.formatDescriptions)) ?? [] {
                most = max(most, Int(format.audioStreamBasicDescription?.mChannelsPerFrame ?? 0))
            }
        }
        return most == 1 ? 1 : 2
    }
}
