import Foundation
import CoreGraphics
import CoreMedia
import CoreVideo
import AVFoundation
import ScreenCaptureKit
import os

/// Geometry of what is being captured.
struct ScreenCaptureGeometry {
    /// Captured area in GLOBAL screen points with TOP-LEFT origin (Quartz/CG display coordinates),
    /// i.e. the same space as CGEvent locations / CGDisplayBounds.
    var captureRect: CGRect
    /// Pixel size of the frames written to screen.mov
    var pixelSize: CGSize
    /// Backing scale factor
    var scale: Double
    /// Human readable ("Yerleşik Retina Ekran", window title ...)
    var title: String
    /// "display" or "window"
    var kind: String
}

/// Records the screen (and optionally system audio) with ScreenCaptureKit into a .mov file (HEVC + AAC).
/// The system cursor is NOT captured (Kadraj draws its own smoothed cursor).
/// Kadraj's own windows are excluded from capture.
/// OWNER: recording-backend agent.
final class ScreenRecorder: NSObject {
    let outputURL: URL

    /// Called on the main queue when the system ends the capture on its own (the user chose
    /// "Stop Sharing" in the menu bar, the display disappeared ...). Everything written so far stays usable:
    /// call `finish()` to finalize the file.
    var onStreamStopped: ((Error) -> Void)?

    /// Delivery queue of the SCStream outputs; every piece of mutable state below lives on it.
    private let queue = DispatchQueue(label: "Kadraj.ScreenRecorder", qos: .userInteractive)

    private var stream: SCStream?
    private var mediaWriter: RecMediaWriter?
    /// Clock of the stream's timestamps when it isn't the host clock (nil = already host time).
    private var sourceClock: CMClock?
    private var didPrepare = false
    private var isCancelled = false
    private var isFinishing = false
    private var streamError: Error?
    private var receivedFirstFrame = false
    private var firstFrameWaiter: CheckedContinuation<Void, Never>?

    /// HEVC hardware encoders handle up to 8K, but anything above 5K only costs CPU/disk:
    /// exports top out at 4K. H.264 (fallback) is limited to 4096 px.
    private static let maxLongSideHEVC: Double = 5120
    private static let maxLongSideH264: Double = 4096

    init(outputURL: URL) {
        self.outputURL = outputURL
        super.init()
    }

    /// Starts the SCStream (frames arrive but are NOT written yet).
    func prepare(target: CaptureTarget, captureSystemAudio: Bool, fps: Int) async throws -> ScreenCaptureGeometry {
        let fps = min(max(fps, 1), 120)
        let state = await onQueue { () -> (allowed: Bool, cancelled: Bool) in
            if self.isCancelled { return (false, true) }
            if self.didPrepare { return (false, false) }
            self.didPrepare = true
            return (true, false)
        }
        guard state.allowed else { throw state.cancelled ? RecError.cancelled : RecError.busy }

        // 1. What can be captured right now (throws without Screen Recording permission).
        let content: SCShareableContent
        do {
            // Off-screen windows included so Kadraj's own (possibly hidden) windows make it into
            // `applications`; that's what lets the display filter exclude every Kadraj window.
            content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: false)
        } catch {
            throw Self.captureError(from: error)
        }

        // 2. Content filter + geometry (global top-left points).
        let filter: SCContentFilter
        let captureRect: CGRect
        let title: String
        let kind: String
        switch target {
        case .display(let displayID):
            guard let display = content.displays.first(where: { $0.displayID == displayID }) else {
                throw RecError.displayNotFound
            }
            let ownApps = await Self.ownApplications(in: content)
            if ownApps.isEmpty {
                RecLog.backend.notice("Kadraj not found in shareable applications; own windows may be captured")
            }
            filter = SCContentFilter(display: display, excludingApplications: ownApps, exceptingWindows: [])
            captureRect = CGDisplayBounds(displayID)
            title = await MainActor.run { RecDisplayNames.name(for: displayID) }
            kind = "display"
        case .window(let windowID):
            guard let window = content.windows.first(where: { $0.windowID == windowID }) else {
                throw RecError.windowNotFound
            }
            guard window.isOnScreen else { throw RecError.windowNotVisible }
            filter = SCContentFilter(desktopIndependentWindow: window)
            captureRect = window.frame
            title = Self.title(of: window)
            kind = "window"
        }
        guard captureRect.width >= 1, captureRect.height >= 1 else {
            throw RecError.captureFailed("Yakalanacak alan geçersiz.")
        }

        // Frames cover exactly captureRect (the space events are normalized to), at the display's pixel density.
        let pointSize = captureRect.size
        var backingScale = Double(filter.pointPixelScale)
        if !(backingScale > 0) { backingScale = Self.fallbackScale(for: captureRect) }

        // 3. Writer (HEVC, H.264 as a fallback). Inputs exist before startWriting; nothing is written until begin.
        let writer = try Self.makeWriter(url: outputURL, pointSize: pointSize, backingScale: backingScale,
                                         fps: fps, audio: captureSystemAudio, queue: queue)
        let pixelSize = writer.pixelSize
        let effectiveScale = Double(pixelSize.width) / Double(pointSize.width)

        // 4. Stream.
        let config = SCStreamConfiguration()
        config.width = Int(pixelSize.width)
        config.height = Int(pixelSize.height)
        config.minimumFrameInterval = CMTime(value: 1, timescale: CMTimeScale(fps))
        config.queueDepth = 8
        config.pixelFormat = kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange
        config.colorSpaceName = CGColorSpace.sRGB
        config.colorMatrix = kCVImageBufferYCbCrMatrix_ITU_R_709_2
        config.showsCursor = false
        config.capturesAudio = captureSystemAudio
        config.excludesCurrentProcessAudio = true
        config.sampleRate = 48_000
        config.channelCount = 2
        config.streamName = "Kadraj"
        if case .window = target {
            // Keep the window filling the frame even if it gets resized while recording.
            config.scalesToFit = true
            config.ignoreShadowsSingleWindow = true
        }

        let stream = SCStream(filter: filter, configuration: config, delegate: self)
        do {
            try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: queue)
            if captureSystemAudio {
                try stream.addStreamOutput(self, type: .audio, sampleHandlerQueue: queue)
            }
        } catch {
            await onQueue { writer.cancel() }
            throw RecError.captureFailed(error.localizedDescription)
        }

        let attached = await onQueue { () -> Bool in
            guard !self.isCancelled else {
                writer.cancel()
                return false
            }
            self.stream = stream
            self.mediaWriter = writer
            return true
        }
        guard attached else { throw RecError.cancelled }

        do {
            try await stream.startCapture()
        } catch {
            await onQueue {
                if self.stream === stream { self.stream = nil }
                self.mediaWriter?.cancel()
                self.mediaWriter = nil
            }
            throw Self.captureError(from: error)
        }

        let clock = stream.synchronizationClock
        await onQueue { self.sourceClock = RecClock.isHostClock(clock) ? nil : clock }

        // 5. Make sure a frame is at hand before recording starts: a static screen may not send another one.
        await waitForFirstFrame(timeout: 1.5)

        let outcome = await onQueue { (cancelled: self.isCancelled, error: self.streamError) }
        if outcome.cancelled {
            try? await stream.stopCapture()
            throw RecError.cancelled
        }
        if let error = outcome.error {
            await onQueue {
                self.mediaWriter?.cancel()
                self.mediaWriter = nil
                self.stream = nil
            }
            throw Self.captureError(from: error)
        }

        return ScreenCaptureGeometry(captureRect: captureRect, pixelSize: pixelSize,
                                     scale: effectiveScale, title: title, kind: kind)
    }

    /// Start writing. hostTime is on the host clock (CMClockGetHostTimeClock / CACurrentMediaTime).
    /// Samples with PTS < hostTime are dropped; file time 0 == hostTime.
    func begin(at hostTime: CMTime) {
        queue.async {
            guard !self.isCancelled, !self.isFinishing else { return }
            self.mediaWriter?.begin(at: hostTime)
        }
    }

    /// Stops the stream and finalizes the file. Returns whether an audio track was written.
    func finish() async throws -> (hasAudio: Bool, pixelSize: CGSize) {
        try await finish(stoppingAt: RecClock.now())
    }

    /// Same as `finish()` but with an explicit (shared) stop time on the host clock.
    /// Samples at or after `stopTime` are dropped and the session ends exactly there.
    func finish(stoppingAt stopTime: CMTime) async throws -> (hasAudio: Bool, pixelSize: CGSize) {
        let parts = await onQueue { () -> (stream: SCStream?, writer: RecMediaWriter?) in
            guard !self.isCancelled, !self.isFinishing else { return (nil, nil) }
            self.isFinishing = true
            self.mediaWriter?.markStop(at: stopTime)
            let stream = self.stream
            self.stream = nil
            return (stream, self.mediaWriter)
        }
        guard let writer = parts.writer else { throw RecError.notRecording }

        if let stream = parts.stream {
            do {
                try await stream.stopCapture()
            } catch {
                // Already stopped by the system (see didStopWithError) — what was written is still fine.
                RecLog.backend.notice("stopCapture: \(error.localizedDescription, privacy: .public)")
            }
        }

        let result: RecMediaWriter.Outcome = try await withCheckedThrowingContinuation { continuation in
            queue.async {
                writer.finish(at: stopTime, requiresVideo: true) { continuation.resume(with: $0) }
            }
        }
        await onQueue { self.mediaWriter = nil }
        return (hasAudio: result.hasAudio, pixelSize: writer.pixelSize)
    }

    /// Stops everything and deletes the partial file.
    func cancel() async {
        let parts = await onQueue { () -> (stream: SCStream?, finishing: Bool) in
            self.isCancelled = true
            self.resumeFirstFrameWaiter()
            let finishing = self.isFinishing
            if !finishing {
                self.mediaWriter?.cancel()
                self.mediaWriter = nil
            }
            let stream = self.stream
            self.stream = nil
            return (stream, finishing)
        }
        if let stream = parts.stream {
            try? await stream.stopCapture()
        }
        if !parts.finishing {
            try? FileManager.default.removeItem(at: outputURL)
        }
    }

    // MARK: - Helpers

    private func onQueue<T>(_ work: @escaping () -> T) async -> T {
        await withCheckedContinuation { continuation in
            queue.async { continuation.resume(returning: work()) }
        }
    }

    private func waitForFirstFrame(timeout: TimeInterval) async {
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            queue.async {
                if self.receivedFirstFrame || self.isCancelled || self.streamError != nil {
                    continuation.resume()
                    return
                }
                self.firstFrameWaiter = continuation
                self.queue.asyncAfter(deadline: .now() + timeout) { self.resumeFirstFrameWaiter() }
            }
        }
    }

    /// Must run on `queue`.
    private func resumeFirstFrameWaiter() {
        guard let waiter = firstFrameWaiter else { return }
        firstFrameWaiter = nil
        waiter.resume()
    }

    private static func makeWriter(url: URL, pointSize: CGSize, backingScale: Double, fps: Int,
                                   audio: Bool, queue: DispatchQueue) throws -> RecMediaWriter {
        let audioSettings = audio ? RecMediaWriter.Audio(channels: 2, bitrate: 192_000) : nil
        var firstError: Error?
        for (codec, maxLongSide) in [(AVVideoCodecType.hevc, maxLongSideHEVC), (.h264, maxLongSideH264)] {
            let size = pixelSize(pointSize: pointSize, scale: backingScale, maxLongSide: maxLongSide)
            let video = RecMediaWriter.Video(codec: codec, width: size.width, height: size.height, fps: fps,
                                             bitrate: bitrate(width: size.width, height: size.height, fps: fps))
            do {
                return try RecMediaWriter(url: url, video: video, audio: audioSettings,
                                          repeatsStaticFrames: true, staleFrameLimit: nil, queue: queue)
            } catch {
                RecLog.backend.error("Writer (\(codec.rawValue, privacy: .public)) failed: \(error.localizedDescription, privacy: .public)")
                if firstError == nil { firstError = error }
            }
        }
        throw firstError ?? RecError.fileCreationFailed("Video kodlayıcı kullanılamıyor.")
    }

    /// Captured points * backing scale, limited to `maxLongSide`, even numbers (4:2:0).
    private static func pixelSize(pointSize: CGSize, scale: Double, maxLongSide: Double) -> (width: Int, height: Int) {
        let width = Double(pointSize.width), height = Double(pointSize.height)
        var factor = scale
        let longSide = max(width, height)
        if longSide * factor > maxLongSide { factor = maxLongSide / longSide }
        return (even(width * factor), even(height * factor))
    }

    private static func even(_ value: Double) -> Int {
        max(2, Int(value.rounded()) & ~1)
    }

    /// ~0.08 bits per pixel per frame; screen content is mostly static so HEVC stays far below this.
    private static func bitrate(width: Int, height: Int, fps: Int) -> Int {
        let raw = Double(width) * Double(height) * Double(fps) * 0.08
        return Int(min(max(raw, 2_000_000), 40_000_000))
    }

    private static func title(of window: SCWindow) -> String {
        let title = (window.title ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if !title.isEmpty { return title }
        let app = (window.owningApplication?.applicationName ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        return app.isEmpty ? "Pencere" : app
    }

    /// Kadraj itself (matched by bundle id or pid) so all of its windows — overlays included — stay out of the video.
    private static func ownApplications(in content: SCShareableContent) async -> [SCRunningApplication] {
        let pid = getpid()
        let bundleID = Bundle.main.bundleIdentifier
        let isOwn: (SCRunningApplication) -> Bool = { app in
            app.processID == pid || (bundleID != nil && app.bundleIdentifier == bundleID)
        }
        var apps = content.applications.filter(isOwn)
        if apps.isEmpty, #available(macOS 14.4, *) {
            if let own = try? await SCShareableContent.currentProcess {
                apps = own.applications.filter(isOwn)
            }
        }
        return apps
    }

    /// Pixel/point ratio of the display showing `rect` (only used if the filter reports nothing).
    private static func fallbackScale(for rect: CGRect) -> Double {
        var displayID: CGDirectDisplayID = 0
        var count: UInt32 = 0
        let center = CGPoint(x: rect.midX, y: rect.midY)
        if CGGetDisplaysWithPoint(center, 1, &displayID, &count) != .success || count == 0 {
            displayID = CGMainDisplayID()
        }
        if let mode = CGDisplayCopyDisplayMode(displayID), mode.width > 0 {
            let ratio = Double(mode.pixelWidth) / Double(mode.width)
            if ratio > 0 { return ratio }
        }
        return 2
    }

    private static func captureError(from error: Error) -> Error {
        if error is RecError { return error }
        let nsError = error as NSError
        if nsError.domain == SCStreamErrorDomain, nsError.code == SCStreamError.Code.userDeclined.rawValue {
            return RecError.screenPermissionDenied
        }
        if !CGPreflightScreenCaptureAccess() {
            return RecError.screenPermissionDenied
        }
        return RecError.captureFailed(nsError.localizedDescription)
    }

    /// The image of a usable frame: `.complete` (or the stream's first `.started`) frames only.
    private static func completeFrame(in sampleBuffer: CMSampleBuffer) -> CVPixelBuffer? {
        guard let attachments = CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, createIfNecessary: false)
                as? [[SCStreamFrameInfo: Any]],
              let info = attachments.first,
              let rawStatus = info[SCStreamFrameInfo.status] as? Int,
              let status = SCFrameStatus(rawValue: rawStatus),
              status == .complete || status == .started else { return nil }
        return sampleBuffer.imageBuffer
    }
}

extension ScreenRecorder: @unchecked Sendable {}

extension ScreenRecorder: SCStreamOutput {
    func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        // Runs on `queue`.
        guard !isCancelled, sampleBuffer.isValid, let writer = mediaWriter else { return }
        switch type {
        case .screen:
            guard let pixelBuffer = Self.completeFrame(in: sampleBuffer) else { return }
            if !receivedFirstFrame {
                receivedFirstFrame = true
                resumeFirstFrameWaiter()
            }
            writer.receiveVideoFrame(pixelBuffer, at: RecClock.hostTime(sampleBuffer.presentationTimeStamp, from: sourceClock))
        case .audio:
            writer.receiveAudio(sampleBuffer, at: RecClock.hostTime(sampleBuffer.presentationTimeStamp, from: sourceClock))
        default:
            break
        }
    }
}

extension ScreenRecorder: SCStreamDelegate {
    func stream(_ stream: SCStream, didStopWithError error: Error) {
        queue.async {
            RecLog.backend.error("Screen capture stopped: \(error.localizedDescription, privacy: .public)")
            if self.streamError == nil { self.streamError = error }
            if self.stream === stream { self.stream = nil }
            self.resumeFirstFrameWaiter()
            guard !self.isCancelled, !self.isFinishing else { return }
            DispatchQueue.main.async { self.onStreamStopped?(error) }
        }
    }
}

// MARK: - Shared recording infrastructure (also used by CameraRecorder / RecordingCoordinator)

/// User facing (Turkish) errors of the recording backend.
enum RecError: LocalizedError {
    case screenPermissionDenied
    case displayNotFound
    case windowNotFound
    case windowNotVisible
    case captureFailed(String)
    case fileCreationFailed(String)
    case writeFailed(String)
    case noScreenFrames
    case notRecording
    case busy
    case noDevicesSelected
    case cameraNotFound
    case microphoneNotFound
    case cameraUnavailable(String)
    case microphoneUnavailable(String)
    case cancelled

    var errorDescription: String? {
        switch self {
        case .screenPermissionDenied:
            return "Kadraj'ın ekranı kaydetme izni yok. Sistem Ayarları › Gizlilik ve Güvenlik › Ekran Kaydı bölümünden Kadraj'a izin verin ve uygulamayı yeniden açın."
        case .displayNotFound:
            return "Seçilen ekran bulunamadı. Ekranın bağlı olduğundan emin olun ve listeyi yenileyin."
        case .windowNotFound:
            return "Seçilen pencere artık mevcut değil. Pencere listesini yenileyip tekrar deneyin."
        case .windowNotVisible:
            return "Seçilen pencere şu anda görünmüyor. Pencereyi Dock'tan geri getirip tekrar deneyin."
        case .captureFailed(let detail):
            return "Ekran yakalama başlatılamadı: \(detail)"
        case .fileCreationFailed(let detail):
            return "Kayıt dosyası oluşturulamadı: \(detail)"
        case .writeFailed(let detail):
            return "Kayıt dosyası yazılamadı: \(detail)"
        case .noScreenFrames:
            return "Ekrandan hiç görüntü alınamadı. Ekran kaydı iznini kontrol edip tekrar deneyin."
        case .notRecording:
            return "Devam eden bir kayıt yok."
        case .busy:
            return "Kayıt zaten hazırlanıyor."
        case .noDevicesSelected:
            return "Kamera veya mikrofon seçilmedi."
        case .cameraNotFound:
            return "Seçilen kamera bulunamadı. Kameranın bağlı olduğundan emin olun."
        case .microphoneNotFound:
            return "Seçilen mikrofon bulunamadı. Mikrofonun bağlı olduğundan emin olun."
        case .cameraUnavailable(let detail):
            return "Kamera başlatılamadı: \(detail)"
        case .microphoneUnavailable(let detail):
            return "Mikrofon başlatılamadı: \(detail)"
        case .cancelled:
            return "Kayıt iptal edildi."
        }
    }
}

enum RecLog {
    static let backend = Logger(subsystem: Bundle.main.bundleIdentifier ?? "Kadraj", category: "Recording")
}

/// Host clock helpers. Every recorder works in host time so screen, camera and events share one timeline.
enum RecClock {
    static func now() -> CMTime {
        CMClockGetTime(CMClockGetHostTimeClock())
    }

    static func isHostClock(_ clock: CMClock?) -> Bool {
        guard let clock else { return true }
        return CFEqual(clock, CMClockGetHostTimeClock())
    }

    /// Converts a timestamp of `clock` to host time (no-op when `clock` is nil, i.e. already host time).
    static func hostTime(_ time: CMTime, from clock: CMClock?) -> CMTime {
        guard let clock, time.isValid else { return time }
        return CMSyncConvertTime(time, from: clock, to: CMClockGetHostTimeClock())
    }
}

/// Writes one QuickTime movie from live capture callbacks (screen.mov and camera.mov).
///
/// Threading: every method except `init` must be called on `queue` — the serial queue the capture
/// callbacks arrive on — so no locking is needed.
///
/// Timing (all host-clock times): nothing is written before `begin(at:)`. The session starts at that time
/// (file time 0); samples earlier than it, or at/after the stop time, are dropped. The newest frame received
/// before `begin` is written at exactly the start time so the video has a picture from the first instant.
/// With `repeatsStaticFrames`, the latest frame is re-appended whenever nothing new arrived for 3 frame
/// intervals (ScreenCaptureKit sends nothing while the screen is static) and once more right before the stop
/// time, so the track always spans the whole recording.
///
/// Audio is laid end to end by the encoder, so it is kept on the real-time line explicitly: holes become
/// silence, overlapping buffers are skipped and long quiet stretches are filled while recording.
final class RecMediaWriter {
    struct Video {
        var codec: AVVideoCodecType
        var width: Int
        var height: Int
        var fps: Int
        var bitrate: Int
        /// Letterbox source frames whose size differs from width x height (camera) instead of stretching.
        var resizeAspect: Bool = false
    }

    struct Audio {
        var channels: Int
        var bitrate: Int
        var sampleRate: Double = 48_000
    }

    struct Outcome {
        var videoFrames: Int
        var audioBuffers: Int
        var hasVideo: Bool { videoFrames > 0 }
        var hasAudio: Bool { audioBuffers > 0 }
    }

    let url: URL
    let queue: DispatchQueue
    /// Encoded video size (zero without video).
    let pixelSize: CGSize

    private let writer: AVAssetWriter
    private let videoInput: AVAssetWriterInput?
    private let adaptor: AVAssetWriterInputPixelBufferAdaptor?
    private let audioInput: AVAssetWriterInput?
    private let frameDuration: CMTime
    private let repeatsStaticFrames: Bool
    /// Max age (seconds) of a pre-begin frame that may still be used as the first picture; nil = any age.
    private let staleFrameLimit: Double?

    private var startTime: CMTime?
    private var stopTime: CMTime?
    private var latestFrame: CVPixelBuffer?
    private var latestFrameTime = CMTime.invalid
    private var lastVideoTime = CMTime.invalid
    private var videoFrames = 0
    private var audioBuffers = 0
    /// Host time where the audio handed to the encoder so far ends.
    private var audioCursor = CMTime.invalid
    /// Format of the latest audio buffer (to synthesize matching silence).
    private var lastAudioFormat: CMFormatDescription?
    private var lastAudioDescription: AudioStreamBasicDescription?
    /// Repeats static frames (screen) and keeps quiet audio going; runs on `queue`.
    private var timer: DispatchSourceTimer?
    private var isClosed = false
    private var failureDescription: String?

    init(url: URL, video: Video?, audio: Audio?, repeatsStaticFrames: Bool, staleFrameLimit: Double?,
         queue: DispatchQueue) throws {
        guard video != nil || audio != nil else { throw RecError.noDevicesSelected }
        try? FileManager.default.removeItem(at: url)

        let writer: AVAssetWriter
        do {
            writer = try AVAssetWriter(outputURL: url, fileType: .mov)
        } catch {
            throw RecError.fileCreationFailed(error.localizedDescription)
        }
        writer.shouldOptimizeForNetworkUse = false

        var videoInput: AVAssetWriterInput?
        var adaptor: AVAssetWriterInputPixelBufferAdaptor?
        if let video {
            let settings = Self.outputSettings(for: video)
            guard writer.canApply(outputSettings: settings, forMediaType: .video) else {
                throw RecError.fileCreationFailed("\(video.codec.rawValue) video ayarları desteklenmiyor.")
            }
            let input = AVAssetWriterInput(mediaType: .video, outputSettings: settings)
            input.expectsMediaDataInRealTime = true
            guard writer.canAdd(input) else {
                throw RecError.fileCreationFailed("Video izi eklenemedi.")
            }
            writer.add(input)
            videoInput = input
            adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: nil)
        }

        var audioInput: AVAssetWriterInput?
        if let audio {
            let settings: [String: Any] = [
                AVFormatIDKey: kAudioFormatMPEG4AAC,
                AVSampleRateKey: audio.sampleRate,
                AVNumberOfChannelsKey: audio.channels,
                AVEncoderBitRateKey: audio.bitrate,
            ]
            guard writer.canApply(outputSettings: settings, forMediaType: .audio) else {
                throw RecError.fileCreationFailed("Ses ayarları desteklenmiyor.")
            }
            let input = AVAssetWriterInput(mediaType: .audio, outputSettings: settings)
            input.expectsMediaDataInRealTime = true
            guard writer.canAdd(input) else {
                throw RecError.fileCreationFailed("Ses izi eklenemedi.")
            }
            writer.add(input)
            audioInput = input
        }

        guard writer.startWriting() else {
            let detail = writer.error?.localizedDescription ?? "Yazıcı başlatılamadı."
            try? FileManager.default.removeItem(at: url)
            throw RecError.fileCreationFailed(detail)
        }

        self.url = url
        self.queue = queue
        self.writer = writer
        self.videoInput = videoInput
        self.adaptor = adaptor
        self.audioInput = audioInput
        self.repeatsStaticFrames = repeatsStaticFrames
        self.staleFrameLimit = staleFrameLimit
        self.frameDuration = CMTime(value: 1, timescale: CMTimeScale(max(1, video?.fps ?? 30)))
        self.pixelSize = video.map { CGSize(width: $0.width, height: $0.height) } ?? .zero
    }

    deinit {
        timer?.cancel()
    }

    /// Starts the session at `hostTime` (file time 0).
    func begin(at hostTime: CMTime) {
        guard !isClosed, startTime == nil, hostTime.isValid else { return }
        guard writer.status == .writing else {
            noteFailure()
            return
        }
        writer.startSession(atSourceTime: hostTime)
        startTime = hostTime

        if let frame = latestFrame {
            let age = latestFrameTime.isValid ? (hostTime - latestFrameTime).seconds : 0
            if staleFrameLimit.map({ age <= $0 }) ?? true {
                append(frame, at: hostTime)
            }
        }
        if !repeatsStaticFrames {
            latestFrame = nil
        }
        startTimer()
    }

    /// A captured frame (`time` = host time). Kept as "latest frame" and written when inside the session.
    func receiveVideoFrame(_ pixelBuffer: CVPixelBuffer, at time: CMTime) {
        guard !isClosed, time.isValid else { return }
        if startTime == nil || repeatsStaticFrames {
            latestFrame = pixelBuffer
            latestFrameTime = time
        }
        guard let start = startTime, time >= start else { return }
        if let stop = stopTime, time >= stop { return }
        append(pixelBuffer, at: time)
    }

    /// A captured audio buffer (`time` = its presentation time converted to host time).
    ///
    /// The AAC encoder lays buffers end to end and ignores gaps between their timestamps, so a hole (a dropped
    /// buffer, a source that stops sending while quiet) would pull all later audio forward. Holes are therefore
    /// filled with silence and buffers overlapping audio already written are skipped: audio stays in sync with video.
    func receiveAudio(_ sampleBuffer: CMSampleBuffer, at time: CMTime) {
        guard !isClosed, let input = audioInput, let start = startTime, time.isValid, time >= start else { return }
        if let stop = stopTime, time >= stop { return }
        guard writer.status == .writing else {
            noteFailure()
            return
        }
        guard CMSampleBufferDataIsReady(sampleBuffer),
              let format = CMSampleBufferGetFormatDescription(sampleBuffer),
              let asbd = CMAudioFormatDescriptionGetStreamBasicDescription(format)?.pointee,
              asbd.mSampleRate > 0 else { return }
        let frameCount = CMSampleBufferGetNumSamples(sampleBuffer)
        guard frameCount > 0 else { return }

        lastAudioFormat = format
        lastAudioDescription = asbd

        var position = audioCursor.isValid ? audioCursor : start
        let drift = (time - position).seconds
        if drift < -Self.audioOverlapTolerance { return }
        if !audioCursor.isValid && drift > Self.leadingSilenceLimit {
            // Audio began long after the start: the writer leaves the beginning empty (edit list) instead.
            position = time
        } else if drift > (audioCursor.isValid ? Self.audioGapTolerance : 0.5 / asbd.mSampleRate) {
            // The first buffer is placed exactly (silence from file time 0), later ones once they drift noticeably.
            guard let end = appendSilence(from: position, to: time, format: format, description: asbd,
                                          input: input) else { return }
            position = end
        }
        guard input.isReadyForMoreMediaData else { return }      // the next buffer fills the hole

        var buffer = sampleBuffer
        let original = CMSampleBufferGetPresentationTimeStamp(sampleBuffer)
        if CMTimeCompare(original, position) != 0 {
            guard let moved = Self.retime(sampleBuffer, by: position - original) else { return }
            buffer = moved
        }
        guard input.append(buffer) else {
            noteFailure()
            return
        }
        audioBuffers += 1
        audioCursor = position + Self.duration(frames: frameCount, sampleRate: asbd.mSampleRate)
    }

    /// From now on drop everything at/after `time` (called as soon as the user stops).
    func markStop(at time: CMTime) {
        guard stopTime == nil, time.isValid else { return }
        stopTime = time
        stopTimer()
    }

    /// Finalizes the file. `completion` may be called on any queue.
    /// Nothing written at all -> the file is removed and an empty outcome is returned
    /// (or `RecError.noScreenFrames` when `requiresVideo`).
    func finish(at requestedStop: CMTime, requiresVideo: Bool,
                completion: @escaping (Result<Outcome, Error>) -> Void) {
        stopTimer()
        guard !isClosed else {
            completion(.failure(RecError.cancelled))
            return
        }
        guard let start = startTime else {
            discard()
            completion(.failure(RecError.notRecording))
            return
        }

        var stop = stopTime ?? requestedStop
        if !stop.isValid || stop <= start {
            // Cannot happen with a sane clock; fall back to the last written frame.
            stop = lastVideoTime.isValid && lastVideoTime > start ? lastVideoTime + frameDuration : start + frameDuration
        }
        stopTime = stop

        if repeatsStaticFrames, let frame = latestFrame {
            // Last picture right before the stop time so the video spans the full duration.
            let finalTime = stop - frameDuration
            if finalTime > start { append(frame, at: finalTime) }
        }
        latestFrame = nil
        isClosed = true

        let outcome = Outcome(videoFrames: videoFrames, audioBuffers: audioBuffers)
        guard writer.status == .writing else {
            let detail = writer.error?.localizedDescription ?? failureDescription ?? "Bilinmeyen hata."
            discard()
            completion(.failure(RecError.writeFailed(detail)))
            return
        }
        if requiresVideo && outcome.videoFrames == 0 {
            discard()
            completion(.failure(RecError.noScreenFrames))
            return
        }
        if outcome.videoFrames == 0 && outcome.audioBuffers == 0 {
            discard()
            completion(.success(outcome))
            return
        }

        videoInput?.markAsFinished()
        audioInput?.markAsFinished()
        writer.endSession(atSourceTime: stop)
        let writer = self.writer
        let url = self.url
        writer.finishWriting {
            if writer.status == .completed {
                completion(.success(outcome))
            } else {
                let detail = writer.error?.localizedDescription ?? "Dosya tamamlanamadı."
                try? FileManager.default.removeItem(at: url)
                completion(.failure(RecError.writeFailed(detail)))
            }
        }
    }

    /// Abandons the file (no-op once finishing has started).
    func cancel() {
        guard !isClosed else { return }
        discard()
    }

    // MARK: Private

    @discardableResult
    private func append(_ pixelBuffer: CVPixelBuffer, at time: CMTime) -> Bool {
        guard let input = videoInput, let adaptor else { return false }
        guard writer.status == .writing else {
            noteFailure()
            return false
        }
        if lastVideoTime.isValid && time <= lastVideoTime { return false }
        guard input.isReadyForMoreMediaData else { return false }
        guard adaptor.append(pixelBuffer, withPresentationTime: time) else {
            noteFailure()
            return false
        }
        lastVideoTime = time
        videoFrames += 1
        return true
    }

    /// Audio may fall this far behind real time before silence is inserted …
    private static let audioGapTolerance = 0.015
    /// … and run this far ahead before a buffer is skipped (both well inside lip-sync tolerance).
    private static let audioOverlapTolerance = 0.040
    /// Longest silence put in front of the first audio buffer; a later start uses an empty edit instead.
    private static let leadingSilenceLimit = 1.0
    /// With no audio for this long (system audio sends nothing while quiet) silence is added …
    private static let quietAudioDelay = 2.0
    /// … up to this far behind real time, so audio that resumes only needs a short fill.
    private static let quietAudioLag = 1.0

    /// Appends silence for [from, to) in chunks of at most one second. Returns where the audio now ends,
    /// or nil when the encoder could not take all of it (the part written is remembered).
    private func appendSilence(from: CMTime, to: CMTime, format: CMFormatDescription,
                               description asbd: AudioStreamBasicDescription,
                               input: AVAssetWriterInput) -> CMTime? {
        // All-zero bytes are silence only for float / signed integer PCM (what both capture paths deliver).
        let zeroIsSilence = asbd.mFormatFlags & (kAudioFormatFlagIsFloat | kAudioFormatFlagIsSignedInteger) != 0
        guard asbd.mFormatID == kAudioFormatLinearPCM, zeroIsSilence,
              asbd.mBytesPerFrame > 0, asbd.mChannelsPerFrame > 0 else { return from }
        let sampleRate = asbd.mSampleRate
        let nonInterleaved = asbd.mFormatFlags & kAudioFormatFlagIsNonInterleaved != 0
        let bytesPerFrame = Int(asbd.mBytesPerFrame) * (nonInterleaved ? Int(asbd.mChannelsPerFrame) : 1)
        var remaining = Int(((to - from).seconds * sampleRate).rounded())
        var position = from
        while remaining > 0 {
            guard input.isReadyForMoreMediaData else {
                audioCursor = position
                return nil
            }
            let frames = min(remaining, max(1, Int(sampleRate)))
            guard let silence = Self.makeSilence(frames: frames, bytesPerFrame: bytesPerFrame, format: format,
                                                 at: position) else { break }
            guard input.append(silence) else {
                noteFailure()
                audioCursor = position
                return nil
            }
            position = position + Self.duration(frames: frames, sampleRate: sampleRate)
            remaining -= frames
        }
        audioCursor = position
        return position
    }

    private static func makeSilence(frames: Int, bytesPerFrame: Int, format: CMFormatDescription,
                                    at time: CMTime) -> CMSampleBuffer? {
        let length = frames * bytesPerFrame
        var block: CMBlockBuffer?
        guard CMBlockBufferCreateWithMemoryBlock(allocator: kCFAllocatorDefault, memoryBlock: nil, blockLength: length,
                                                 blockAllocator: kCFAllocatorDefault, customBlockSource: nil,
                                                 offsetToData: 0, dataLength: length,
                                                 flags: kCMBlockBufferAssureMemoryNowFlag,
                                                 blockBufferOut: &block) == kCMBlockBufferNoErr,
              let block,
              CMBlockBufferFillDataBytes(with: 0, blockBuffer: block, offsetIntoDestination: 0,
                                         dataLength: length) == kCMBlockBufferNoErr else { return nil }
        var sampleBuffer: CMSampleBuffer?
        guard CMAudioSampleBufferCreateReadyWithPacketDescriptions(allocator: kCFAllocatorDefault, dataBuffer: block,
                                                                  formatDescription: format, sampleCount: frames,
                                                                  presentationTimeStamp: time, packetDescriptions: nil,
                                                                  sampleBufferOut: &sampleBuffer) == noErr else { return nil }
        return sampleBuffer
    }

    private static func duration(frames: Int, sampleRate: Double) -> CMTime {
        let rate = sampleRate.rounded()
        if rate == sampleRate, rate >= 1, rate <= Double(Int32.max) {
            return CMTime(value: CMTimeValue(frames), timescale: CMTimeScale(rate))
        }
        return CMTime(seconds: Double(frames) / sampleRate, preferredTimescale: 1_000_000_000)
    }

    private func startTimer() {
        guard timer == nil, repeatsStaticFrames || audioInput != nil else { return }
        let interval = repeatsStaticFrames ? max(frameDuration.seconds, 1.0 / 120.0) : 0.25
        let source = DispatchSource.makeTimerSource(queue: queue)
        source.schedule(deadline: .now() + interval, repeating: interval, leeway: .milliseconds(2))
        source.setEventHandler { [weak self] in
            guard let self else { return }
            if self.repeatsStaticFrames { self.repeatLatestFrameIfIdle() }
            self.fillQuietAudio()
        }
        timer = source
        source.resume()
    }

    private func stopTimer() {
        timer?.cancel()
        timer = nil
    }

    /// Keeps the audio track following real time while the source sends nothing.
    private func fillQuietAudio() {
        guard !isClosed, stopTime == nil, let input = audioInput, audioCursor.isValid,
              let format = lastAudioFormat, let asbd = lastAudioDescription,
              writer.status == .writing else { return }
        let now = RecClock.now()
        guard (now - audioCursor).seconds > Self.quietAudioDelay else { return }
        let target = now - CMTime(seconds: Self.quietAudioLag, preferredTimescale: 1_000_000_000)
        _ = appendSilence(from: audioCursor, to: target, format: format, description: asbd, input: input)
    }

    private func repeatLatestFrameIfIdle() {
        guard !isClosed, stopTime == nil, let start = startTime, let frame = latestFrame else { return }
        let now = RecClock.now()
        let reference = lastVideoTime.isValid ? lastVideoTime : start
        guard (now - reference).seconds > 3 * frameDuration.seconds else { return }
        // One frame interval in the past leaves room for a real frame that is still in flight.
        append(frame, at: now - frameDuration)
    }

    private func discard() {
        isClosed = true
        stopTimer()
        latestFrame = nil
        if writer.status == .writing { writer.cancelWriting() }
        try? FileManager.default.removeItem(at: url)
    }

    private func noteFailure() {
        guard writer.status == .failed, failureDescription == nil else { return }
        let detail = writer.error?.localizedDescription ?? "Bilinmeyen yazma hatası."
        failureDescription = detail
        RecLog.backend.error("Writer failed (\(self.url.lastPathComponent, privacy: .public)): \(detail, privacy: .public)")
    }

    private static func outputSettings(for video: Video) -> [String: Any] {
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

    /// Copy of `sampleBuffer` with every timestamp shifted by `offset`.
    private static func retime(_ sampleBuffer: CMSampleBuffer, by offset: CMTime) -> CMSampleBuffer? {
        var count: CMItemCount = 0
        guard CMSampleBufferGetSampleTimingInfoArray(sampleBuffer, entryCount: 0, arrayToFill: nil,
                                                     entriesNeededOut: &count) == noErr, count > 0 else { return nil }
        var timing = [CMSampleTimingInfo](repeating: CMSampleTimingInfo(), count: count)
        guard CMSampleBufferGetSampleTimingInfoArray(sampleBuffer, entryCount: count, arrayToFill: &timing,
                                                     entriesNeededOut: &count) == noErr else { return nil }
        for index in timing.indices {
            if timing[index].presentationTimeStamp.isValid {
                timing[index].presentationTimeStamp = timing[index].presentationTimeStamp + offset
            }
            if timing[index].decodeTimeStamp.isValid {
                timing[index].decodeTimeStamp = timing[index].decodeTimeStamp + offset
            }
        }
        var copy: CMSampleBuffer?
        let status = CMSampleBufferCreateCopyWithNewTiming(allocator: kCFAllocatorDefault, sampleBuffer: sampleBuffer,
                                                           sampleTimingEntryCount: count, sampleTimingArray: &timing,
                                                           sampleBufferOut: &copy)
        return status == noErr ? copy : nil
    }
}

/// Confined to its queue (see the type's documentation), so handing it to that queue is safe.
extension RecMediaWriter: @unchecked Sendable {}
