import Foundation
import CoreMedia
@preconcurrency import AVFoundation

/// Records webcam video and/or microphone audio into camera.mov (H.264 + AAC) using AVCaptureSession.
/// OWNER: recording-backend agent.
final class CameraRecorder: NSObject {
    let outputURL: URL
    /// The running capture session (for live preview bubbles). nil until prepare().
    /// Only changed on the main actor, where the UI reads it.
    private(set) var session: AVCaptureSession?

    /// Sample delivery queue for both data outputs; all mutable state below lives on it.
    private let queue = DispatchQueue(label: "Kadraj.CameraRecorder.samples", qos: .userInteractive)
    /// startRunning / stopRunning block, so they run here.
    private let sessionQueue = DispatchQueue(label: "Kadraj.CameraRecorder.session", qos: .userInitiated)

    private var captureSession: AVCaptureSession?
    private var mediaWriter: RecMediaWriter?
    /// Clock of the session's timestamps when it isn't the host clock (nil = already host time).
    private var sourceClock: CMClock?
    private var didPrepare = false
    private var isCancelled = false
    private var isFinishing = false
    private var firstFrameSize: CGSize?
    private var firstFrameWaiter: CheckedContinuation<Void, Never>?

    private struct Setup {
        let session: AVCaptureSession
        let hasCamera: Bool
        /// Frame size reported by the camera's active format (used if no frame arrives in time).
        let formatSize: CGSize?
        let fps: Int
        let microphoneChannels: Int?
    }

    init(outputURL: URL) {
        self.outputURL = outputURL
        super.init()
    }

    /// Configures and starts the capture session. Either id may be nil (but not both).
    /// Returns the camera's pixel size (nil if no camera).
    func prepare(cameraID: String?, microphoneID: String?) async throws -> CGSize? {
        guard cameraID != nil || microphoneID != nil else { throw RecError.noDevicesSelected }
        let state = await onQueue { () -> (allowed: Bool, cancelled: Bool) in
            if self.isCancelled { return (false, true) }
            if self.didPrepare { return (false, false) }
            self.didPrepare = true
            return (true, false)
        }
        guard state.allowed else { throw state.cancelled ? RecError.cancelled : RecError.busy }

        // 1. Build + start the session off the caller's thread (device opening and startRunning block).
        let setup: Setup = try await withCheckedThrowingContinuation { continuation in
            sessionQueue.async {
                continuation.resume(with: Result { try self.makeSession(cameraID: cameraID, microphoneID: microphoneID) })
            }
        }

        let clock = setup.session.synchronizationClock
        let attached = await onQueue { () -> Bool in
            guard !self.isCancelled else { return false }
            self.captureSession = setup.session
            self.sourceClock = RecClock.isHostClock(clock) ? nil : clock
            return true
        }
        guard attached else {
            await stopRunning(setup.session)
            throw RecError.cancelled
        }

        // 2. The first frame tells the real output size (presets may scale the device format).
        var frameSize: CGSize?
        if setup.hasCamera {
            await waitForFirstFrame(timeout: 5)
            frameSize = await onQueue { self.firstFrameSize } ?? setup.formatSize
            if frameSize == nil {
                RecLog.backend.notice("Camera delivered no frame and reported no format size")
            }
        }

        // 3. Writer inputs exist before startWriting; nothing is written until begin(at:).
        var video: RecMediaWriter.Video?
        if setup.hasCamera {
            let size = Self.encodedSize(for: frameSize ?? CGSize(width: 1280, height: 720))
            video = RecMediaWriter.Video(codec: .h264, width: size.width, height: size.height, fps: setup.fps,
                                         bitrate: Self.bitrate(width: size.width, height: size.height, fps: setup.fps),
                                         resizeAspect: true)
        }
        let audio = setup.microphoneChannels.map {
            RecMediaWriter.Audio(channels: $0, bitrate: $0 == 1 ? 128_000 : 192_000)
        }

        let writer: RecMediaWriter
        do {
            writer = try RecMediaWriter(url: outputURL, video: video, audio: audio, repeatsStaticFrames: false,
                                        staleFrameLimit: 0.5, queue: queue)
        } catch {
            await onQueue { self.captureSession = nil }
            await stopRunning(setup.session)
            throw error
        }

        let ready = await onQueue { () -> Bool in
            guard !self.isCancelled else {
                writer.cancel()
                return false
            }
            self.mediaWriter = writer
            return true
        }
        guard ready else { throw RecError.cancelled }

        await MainActor.run { self.session = setup.session }
        if await onQueue({ self.isCancelled }) {
            // cancel() ran meanwhile and already stopped everything; don't leave the stopped session exposed.
            await MainActor.run { self.session = nil }
            throw RecError.cancelled
        }
        return setup.hasCamera ? writer.pixelSize : nil
    }

    /// Start writing; same semantics as ScreenRecorder.begin(at:).
    func begin(at hostTime: CMTime) {
        queue.async {
            guard !self.isCancelled, !self.isFinishing else { return }
            self.mediaWriter?.begin(at: hostTime)
        }
    }

    /// Stops the session and finalizes the file.
    func finish() async throws -> (hasVideo: Bool, hasAudio: Bool, pixelSize: CGSize) {
        try await finish(stoppingAt: RecClock.now())
    }

    /// Same as `finish()` with an explicit (shared) stop time on the host clock.
    func finish(stoppingAt stopTime: CMTime) async throws -> (hasVideo: Bool, hasAudio: Bool, pixelSize: CGSize) {
        let parts = await onQueue { () -> (session: AVCaptureSession?, writer: RecMediaWriter?) in
            guard !self.isCancelled, !self.isFinishing else { return (nil, nil) }
            self.isFinishing = true
            self.mediaWriter?.markStop(at: stopTime)
            let session = self.captureSession
            self.captureSession = nil
            return (session, self.mediaWriter)
        }
        if let captureSession = parts.session {
            await stopRunning(captureSession)
        }
        await MainActor.run { self.session = nil }
        guard let writer = parts.writer else { throw RecError.notRecording }

        // Queued samples (all before the stop time) are processed before this block — the queue is serial.
        let result: RecMediaWriter.Outcome = try await withCheckedThrowingContinuation { continuation in
            queue.async {
                writer.finish(at: stopTime, requiresVideo: false) { continuation.resume(with: $0) }
            }
        }
        await onQueue { self.mediaWriter = nil }
        return (hasVideo: result.hasVideo, hasAudio: result.hasAudio, pixelSize: writer.pixelSize)
    }

    func cancel() async {
        let parts = await onQueue { () -> (session: AVCaptureSession?, finishing: Bool) in
            self.isCancelled = true
            self.resumeFirstFrameWaiter()
            let finishing = self.isFinishing
            if !finishing {
                self.mediaWriter?.cancel()
                self.mediaWriter = nil
            }
            let session = self.captureSession
            self.captureSession = nil
            return (session, finishing)
        }
        if let captureSession = parts.session {
            await stopRunning(captureSession)
        }
        await MainActor.run { self.session = nil }
        if !parts.finishing {
            try? FileManager.default.removeItem(at: outputURL)
        }
    }

    // MARK: - Session

    /// Runs on `sessionQueue`.
    private func makeSession(cameraID: String?, microphoneID: String?) throws -> Setup {
        let session = AVCaptureSession()
        session.beginConfiguration()
        var committed = false
        defer {
            if !committed { session.commitConfiguration() }
        }

        var camera: AVCaptureDevice?
        if let cameraID {
            guard let device = AVCaptureDevice(uniqueID: cameraID), device.hasMediaType(.video) else {
                throw RecError.cameraNotFound
            }
            let input: AVCaptureDeviceInput
            do {
                input = try AVCaptureDeviceInput(device: device)
            } catch {
                throw RecError.cameraUnavailable(error.localizedDescription)
            }
            guard session.canAddInput(input) else {
                throw RecError.cameraUnavailable("Kamera başka bir uygulama tarafından kullanılıyor olabilir.")
            }
            session.addInput(input)

            // 1080p when the camera offers it, otherwise 720p, otherwise its best format.
            for preset in [AVCaptureSession.Preset.hd1920x1080, .hd1280x720, .high] where session.canSetSessionPreset(preset) {
                session.sessionPreset = preset
                break
            }

            let output = AVCaptureVideoDataOutput()
            output.alwaysDiscardsLateVideoFrames = true
            output.videoSettings = [
                kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange,
            ]
            output.setSampleBufferDelegate(self, queue: queue)
            guard session.canAddOutput(output) else {
                throw RecError.cameraUnavailable("Kamera görüntüsü alınamıyor.")
            }
            session.addOutput(output)
            camera = device
        }

        var microphoneChannels: Int?
        if let microphoneID {
            guard let device = AVCaptureDevice(uniqueID: microphoneID), device.hasMediaType(.audio) else {
                throw RecError.microphoneNotFound
            }
            let input: AVCaptureDeviceInput
            do {
                input = try AVCaptureDeviceInput(device: device)
            } catch {
                throw RecError.microphoneUnavailable(error.localizedDescription)
            }
            guard session.canAddInput(input) else {
                throw RecError.microphoneUnavailable("Mikrofon başka bir uygulama tarafından kullanılıyor olabilir.")
            }
            session.addInput(input)

            let channels = Self.channelCount(of: device)
            let output = AVCaptureAudioDataOutput()
            // Deliver 48 kHz float PCM regardless of the device format; the writer encodes AAC from it.
            output.audioSettings = [
                AVFormatIDKey: kAudioFormatLinearPCM,
                AVSampleRateKey: 48_000,
                AVNumberOfChannelsKey: channels,
                AVLinearPCMBitDepthKey: 32,
                AVLinearPCMIsFloatKey: true,
                AVLinearPCMIsNonInterleaved: false,
                AVLinearPCMIsBigEndianKey: false,
            ]
            output.setSampleBufferDelegate(self, queue: queue)
            guard session.canAddOutput(output) else {
                throw RecError.microphoneUnavailable("Mikrofon sesi alınamıyor.")
            }
            session.addOutput(output)
            microphoneChannels = channels
        }

        session.commitConfiguration()
        committed = true
        session.startRunning()
        guard session.isRunning else {
            if camera != nil {
                throw RecError.cameraUnavailable("Kamera oturumu başlatılamadı. Kamera başka bir uygulama tarafından kullanılıyor olabilir.")
            }
            throw RecError.microphoneUnavailable("Ses oturumu başlatılamadı.")
        }

        var formatSize: CGSize?
        var fps = 30
        if let camera {
            let dimensions = CMVideoFormatDescriptionGetDimensions(camera.activeFormat.formatDescription)
            if dimensions.width > 0, dimensions.height > 0 {
                formatSize = CGSize(width: Int(dimensions.width), height: Int(dimensions.height))
            }
            let minDuration = camera.activeVideoMinFrameDuration
            if minDuration.isValid, minDuration.seconds > 0 {
                fps = Int((1 / minDuration.seconds).rounded())
            }
            fps = min(max(fps, 15), 60)
        }
        return Setup(session: session, hasCamera: camera != nil, formatSize: formatSize, fps: fps,
                     microphoneChannels: microphoneChannels)
    }

    private func stopRunning(_ session: AVCaptureSession) async {
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            sessionQueue.async {
                if session.isRunning { session.stopRunning() }
                continuation.resume()
            }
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
                if self.firstFrameSize != nil || self.isCancelled {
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

    /// Mono or stereo, whatever the device has (multi-channel interfaces are mixed down to stereo).
    private static func channelCount(of device: AVCaptureDevice) -> Int {
        guard let description = CMAudioFormatDescriptionGetStreamBasicDescription(device.activeFormat.formatDescription)
        else { return 1 }
        return description.pointee.mChannelsPerFrame >= 2 ? 2 : 1
    }

    /// Frame size limited to 1920 on the long side, even numbers.
    private static func encodedSize(for size: CGSize) -> (width: Int, height: Int) {
        let width = max(Double(size.width), 2), height = max(Double(size.height), 2)
        let factor = min(1, 1920 / max(width, height))
        return (max(2, Int((width * factor).rounded()) & ~1), max(2, Int((height * factor).rounded()) & ~1))
    }

    /// Webcam footage is noisy, so it gets more bits per pixel than screen content.
    private static func bitrate(width: Int, height: Int, fps: Int) -> Int {
        let raw = Double(width) * Double(height) * Double(fps) * 0.15
        return Int(min(max(raw, 2_500_000), 16_000_000))
    }
}

extension CameraRecorder: @unchecked Sendable {}

extension CameraRecorder: AVCaptureVideoDataOutputSampleBufferDelegate, AVCaptureAudioDataOutputSampleBufferDelegate {
    func captureOutput(_ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer,
                       from connection: AVCaptureConnection) {
        // Runs on `queue`.
        guard !isCancelled, sampleBuffer.isValid else { return }
        let time = RecClock.hostTime(sampleBuffer.presentationTimeStamp, from: sourceClock)
        if output is AVCaptureVideoDataOutput {
            guard let pixelBuffer = sampleBuffer.imageBuffer else { return }
            if firstFrameSize == nil {
                firstFrameSize = CGSize(width: CVPixelBufferGetWidth(pixelBuffer),
                                        height: CVPixelBufferGetHeight(pixelBuffer))
                resumeFirstFrameWaiter()
            }
            mediaWriter?.receiveVideoFrame(pixelBuffer, at: time)
        } else {
            mediaWriter?.receiveAudio(sampleBuffer, at: time)
        }
    }
}
