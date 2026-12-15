import AVFoundation
import CoreMedia
import CoreVideo
import Foundation

/// Where a recorder puts its film.
enum RecOutput {
    case file(URL)
    /// Not the whole of it is wanted: only its last seconds are kept, in memory, until somebody asks for them.
    case memory(RecKeeping)
}

/// What RecMediaWriter writes into: a movie on the disk (RecMovieFile) or the memory with the last seconds (RecMemory).
/// Used on the writer's queue only.
protocol RecSink: AnyObject {
    /// Whether anything can be written.
    var isWriting: Bool { get }
    /// It has broken down for good, and `error` says why, if anybody knows.
    var hasFailed: Bool { get }
    var error: Error? { get }
    /// Whether a picture or a piece of sound would be taken right now. What comes too early is left out.
    var takesPictures: Bool { get }
    var takesSound: Bool { get }

    /// The recording begins here. Nothing comes before this.
    func begin(at time: CMTime)
    /// False: it was not written.
    func append(_ picture: CVPixelBuffer, at time: CMTime) -> Bool
    func append(_ sound: CMSampleBuffer) -> Bool
    /// No more pictures will come.
    func endVideo()
    /// The recording ends at `stop`. `completion` may be called on any queue; nil = all is well.
    func finish(at stop: CMTime, completion: @escaping (RecError?) -> Void)
    /// Leaves nothing behind.
    func cancel()
}

/// A QuickTime movie that grows on the disk while it is recorded.
///
/// It is written in fragments: if the process dies or the disk fills up, the file still plays up to the last fragment.
/// AVAssetWriter only completes a fragment once every track has reached its end, which is a reason why no track may fall
/// silent.
///
/// AVFoundation deletes the file whose path it was given when the disk fills up while the movie is being finished. So it
/// gets the path of a second name (hard link) of the same file.
final class RecMovieFile: RecSink {
    private let url: URL
    /// The name AVFoundation knows the file by while it is being written. `url` itself where links don't exist.
    private let workingURL: URL
    private let writer: AVAssetWriter
    private let videoInput: AVAssetWriterInput?
    private let adaptor: AVAssetWriterInputPixelBufferAdaptor?
    private let audioInput: AVAssetWriterInput?
    private var hasVideoEnded = false

    /// A file that was cut off plays up to its last complete fragment.
    private static let fragmentInterval = CMTime(value: 5, timescale: 1)
    private static let firstFragmentInterval = CMTime(value: 1, timescale: 1)

    init(url: URL, video: RecMediaWriter.Video?, audio: RecMediaWriter.Audio?) throws {
        let volume = try? url.deletingLastPathComponent().resourceValues(forKeys: [.volumeSupportsHardLinksKey])
        let workingURL = volume?.volumeSupportsHardLinks == true ? RecordingFolder.workingURL(of: url) : url
        for file in [url, workingURL] { try? FileManager.default.removeItem(at: file) }

        let writer: AVAssetWriter
        do {
            writer = try AVAssetWriter(outputURL: workingURL, fileType: .mov)
        } catch {
            throw RecError.fileCreationFailed(error.localizedDescription)
        }
        writer.shouldOptimizeForNetworkUse = false
        writer.movieFragmentInterval = Self.fragmentInterval
        writer.initialMovieFragmentInterval = Self.firstFragmentInterval

        var videoInput: AVAssetWriterInput?
        var adaptor: AVAssetWriterInputPixelBufferAdaptor?
        if let video {
            let settings = Self.outputSettings(for: video)
            guard writer.canApply(outputSettings: settings, forMediaType: .video) else {
                throw RecError.fileCreationFailed(String(localized: "\(video.codec.rawValue) video ayarları desteklenmiyor."))
            }
            let input = AVAssetWriterInput(mediaType: .video, outputSettings: settings)
            input.expectsMediaDataInRealTime = true
            guard writer.canAdd(input) else {
                throw RecError.fileCreationFailed(String(localized: "Video izi eklenemedi."))
            }
            writer.add(input)
            videoInput = input
            adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: nil)
        }

        var audioInput: AVAssetWriterInput?
        if let audio {
            let settings = Self.outputSettings(for: audio)
            guard writer.canApply(outputSettings: settings, forMediaType: .audio) else {
                throw RecError.fileCreationFailed(String(localized: "Ses ayarları desteklenmiyor."))
            }
            let input = AVAssetWriterInput(mediaType: .audio, outputSettings: settings)
            input.expectsMediaDataInRealTime = true
            guard writer.canAdd(input) else {
                throw RecError.fileCreationFailed(String(localized: "Ses izi eklenemedi."))
            }
            writer.add(input)
            audioInput = input
        }

        guard writer.startWriting() else {
            let detail = writer.error?.localizedDescription ?? String(localized: "Yazıcı başlatılamadı.")
            try? FileManager.default.removeItem(at: workingURL)
            throw RecError.fileCreationFailed(detail)
        }
        // Not later: on a full disk no link can be made any more.
        if workingURL != url, link(workingURL.path, url.path) != 0 {
            RecLog.backend.error("\(url.lastPathComponent, privacy: .public) has no second name: error \(errno)")
        }

        self.url = url
        self.workingURL = workingURL
        self.writer = writer
        self.videoInput = videoInput
        self.adaptor = adaptor
        self.audioInput = audioInput
    }

    var isWriting: Bool { writer.status == .writing }
    var hasFailed: Bool { writer.status == .failed }
    var error: Error? { writer.error }
    var takesPictures: Bool { videoInput?.isReadyForMoreMediaData == true }
    var takesSound: Bool { audioInput?.isReadyForMoreMediaData == true }

    func begin(at time: CMTime) {
        writer.startSession(atSourceTime: time)
    }

    func append(_ picture: CVPixelBuffer, at time: CMTime) -> Bool {
        adaptor?.append(picture, withPresentationTime: time) == true
    }

    func append(_ sound: CMSampleBuffer) -> Bool {
        audioInput?.append(sound) == true
    }

    func endVideo() {
        guard !hasVideoEnded else { return }
        videoInput?.markAsFinished()
        hasVideoEnded = true
    }

    /// When writing failed the file stays: everything up to its last fragment can still be played.
    func finish(at stop: CMTime, completion: @escaping (RecError?) -> Void) {
        guard writer.status == .writing else {
            dropWorkingName()
            completion(RecError.writing(writer.error))
            return
        }
        endVideo()
        audioInput?.markAsFinished()
        writer.endSession(atSourceTime: stop)
        writer.finishWriting { [self] in
            dropWorkingName()
            switch writer.status {
            case .completed: completion(nil)
            case .cancelled: completion(RecError.diskFull)       // not by us: the disk has filled up (no error is given)
            default: completion(RecError.writing(writer.error))
            }
        }
    }

    func cancel() {
        if writer.status == .writing { writer.cancelWriting() }
        for file in [url, workingURL] { try? FileManager.default.removeItem(at: file) }
    }

    /// From now on the movie has its proper name only.
    private func dropWorkingName() {
        guard workingURL != url else { return }
        if FileManager.default.fileExists(atPath: url.path) {
            try? FileManager.default.removeItem(at: workingURL)
        } else {
            try? FileManager.default.moveItem(at: workingURL, to: url)      // the link could not be made
        }
    }

    // MARK: - Settings

    static func outputSettings(for audio: RecMediaWriter.Audio) -> [String: Any] {
        [
            AVFormatIDKey: kAudioFormatMPEG4AAC,
            AVSampleRateKey: audio.sampleRate,
            AVNumberOfChannelsKey: audio.channels,
            AVEncoderBitRateKey: audio.bitrate,
        ]
    }

    private static func outputSettings(for video: RecMediaWriter.Video) -> [String: Any] {
        var compression: [String: Any] = [
            AVVideoAverageBitRateKey: video.bitrate,
            AVVideoExpectedSourceFrameRateKey: video.fps,
            // Keyframe every 2 s keeps scrubbing in the editor fast.
            AVVideoMaxKeyFrameIntervalKey: max(1, video.fps * 2),
            AVVideoMaxKeyFrameIntervalDurationKey: 2.0,
            AVVideoAllowFrameReorderingKey: false,
        ]
        if video.codec == .h264 {
            compression[AVVideoProfileLevelKey] = AVVideoProfileLevelH264HighAutoLevel
        }
        var settings: [String: Any] = [
            AVVideoCodecKey: video.codec,
            AVVideoWidthKey: video.width,
            AVVideoHeightKey: video.height,
            AVVideoColorPropertiesKey: [
                AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
                AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
                AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2,
            ],
            AVVideoCompressionPropertiesKey: compression,
        ]
        if video.resizeAspect {
            settings[AVVideoScalingModeKey] = AVVideoScalingModeResizeAspect
        }
        return settings
    }
}

/// Confined to the queue of its RecMediaWriter; only the end of finishing comes from elsewhere.
extension RecMovieFile: @unchecked Sendable {}
