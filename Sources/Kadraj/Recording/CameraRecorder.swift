import Foundation
import Accelerate
import CoreMedia
import QuartzCore
import os
@preconcurrency import AVFoundation

/// Records webcam video and/or microphone audio into camera.mov (H.264 + AAC) using AVCaptureSession.
/// For a recording of the camera alone its film is the video itself (screen.mov), and the voice has a file of its own.
final class CameraRecorder: NSObject {
    private let output: RecOutput
    /// Where the microphone goes when the pictures have their own file; nil = into `output` with them.
    private let soundURL: URL?
    /// The running capture session (for live preview bubbles). nil until prepare().
    /// Only changed on the main actor, where the UI reads it.
    private(set) var session: AVCaptureSession?

    /// Called once on the main queue when camera.mov can't be written any more (full disk, encoder error).
    var onWriteFailed: ((Error) -> Void)?
    /// The same for the file of the voice, if it has one of its own.
    var onSoundWriteFailed: ((Error) -> Void)?
    /// Called on the main queue when a chosen device stops delivering while recording (unplugged, session error,
    /// interruption ...) and when it comes back.
    var onDeliveryChange: ((_ media: AVMediaType, _ isDelivering: Bool) -> Void)?

    /// Sample delivery queue for both data outputs; all mutable state below lives on it.
    private let queue = DispatchQueue(label: "Kadraj.CameraRecorder.samples", qos: .userInteractive)
    /// startRunning / stopRunning block, so they run here.
    private let sessionQueue = DispatchQueue(label: "Kadraj.CameraRecorder.session", qos: .userInitiated)

    private var captureSession: AVCaptureSession?
    private var mediaWriter: RecMediaWriter?
    /// Only if the voice has its own file.
    private var soundWriter: RecMediaWriter?
    /// Clock of the session's timestamps when it isn't the host clock (nil = already host time).
    private var sourceClock: CMClock?
    private var didPrepare = false
    private var isCancelled = false
    private var isFinishing = false
    private var firstFrameSize: CGSize?
    /// What is known about each chosen device.
    private var deliveries: [AVMediaType: Delivery] = [:]
    /// Looks every second whether the chosen devices still deliver; runs on `queue`.
    private var watchdog: DispatchSourceTimer?
    /// Loudest microphone sample (0...1): since the control bar last asked, and since recording began.
    private let peaks = OSAllocatedUnfairLock(initialState: (recent: Float(0), overall: Float(0)))
    /// Notification tokens; set once while preparing.
    private var observers: [NSObjectProtocol] = []
    private var firstFrameWaiter: CheckedContinuation<Void, Never>?

    private struct Delivery {
        let deviceID: String
        /// Host seconds of the newest sample.
        var latest: Double
        var isLost = false
        /// Unplugged: whatever still arrives is a leftover.
        var isGone = false
    }

    /// A device that delivers nothing for this long counts as lost.
    private static let lostAfter: Double = 3
    /// Longest wait for AVFoundation to stop the session, seconds.
    private static let stopTimeLimit: Double = 5

    private struct Setup {
        let session: AVCaptureSession
        let hasCamera: Bool
        /// Frame size reported by the camera's active format (used if no frame arrives in time).
        let formatSize: CGSize?
        let fps: Int
        let microphoneChannels: Int?
    }

    init(into output: RecOutput, soundURL: URL? = nil) {
        self.output = output
        self.soundURL = soundURL
        super.init()
    }

    #if KADRAJ_TOOLS
    /// The tests have a camera of their own, which is no device: they make its pictures and its sound themselves.
    static let testCameraID = "kadraj.test.camera"
    /// What that camera delivers, asked thirty times a second on the recorder's queue: the number of the picture ->
    /// the picture, and a thirtieth of a second of sound for its microphone. No picture: the camera is gone.
    nonisolated(unsafe) static var testSource: ((Int) -> (picture: CVPixelBuffer?, sound: CMSampleBuffer?))?
    private var testTimer: DispatchSourceTimer?
    #endif

    deinit {
        watchdog?.cancel()
        observers.forEach { NotificationCenter.default.removeObserver($0) }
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
        #if KADRAJ_TOOLS
        if cameraID == CameraRecorder.testCameraID { return try await prepareTest(hasMicrophone: microphoneID != nil) }
        #endif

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
            let now = CACurrentMediaTime()
            self.deliveries[.video] = cameraID.map { Delivery(deviceID: $0, latest: now) }
            self.deliveries[.audio] = microphoneID.map { Delivery(deviceID: $0, latest: now) }
            return true
        }
        guard attached else {
            await stopRunning(setup.session)
            throw RecError.cancelled
        }
        watchDevices(of: setup.session)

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
            writer = try await makeWriters(video: video, audio: audio)
        } catch {
            await onQueue { self.captureSession = nil }
            await stopRunning(setup.session)
            throw error
        }

        await MainActor.run { self.session = setup.session }
        if await onQueue({ self.isCancelled }) {
            // cancel() ran meanwhile and already stopped everything; don't leave the stopped session exposed.
            await MainActor.run { self.session = nil }
            throw RecError.cancelled
        }
        return setup.hasCamera ? writer.pixelSize : nil
    }

    /// The files exist from here on, and nothing is written into them until begin(at:). Throws RecError.cancelled if
    /// nobody wants them any more.
    private func makeWriters(video: RecMediaWriter.Video?, audio: RecMediaWriter.Audio?) async throws -> RecMediaWriter {
        // Beside a film of its own the voice has its own file, too.
        let voiceURL = video != nil && audio != nil ? soundURL : nil
        let film = try RecMediaWriter(into: output, video: video, audio: voiceURL == nil ? audio : nil,
                                      repeatsStaticFrames: false, staleFrameLimit: 0.5, queue: queue)
        var voice: RecMediaWriter?
        if let voiceURL {
            do {
                voice = try RecMediaWriter(into: .file(voiceURL), video: nil, audio: audio, repeatsStaticFrames: false,
                                           staleFrameLimit: 0.5, queue: queue)
            } catch {
                await onQueue { film.cancel() }
                throw error
            }
        }
        let sound = voice
        let ready = await onQueue { () -> Bool in
            guard !self.isCancelled else {
                film.cancel()
                sound?.cancel()
                return false
            }
            film.onFailure = { [weak self] error in
                DispatchQueue.main.async { self?.onWriteFailed?(error) }
            }
            sound?.onFailure = { [weak self] error in
                DispatchQueue.main.async { self?.onSoundWriteFailed?(error) }
            }
            self.mediaWriter = film
            self.soundWriter = sound
            return true
        }
        guard ready else { throw RecError.cancelled }
        return film
    }

    #if KADRAJ_TOOLS
    /// Like `prepare`, without a capture session: what is recorded comes from `testSource`.
    private func prepareTest(hasMicrophone: Bool) async throws -> CGSize? {
        let video = RecMediaWriter.Video(codec: .h264, width: 320, height: 240, fps: 30,
                                         bitrate: Self.bitrate(width: 320, height: 240, fps: 30), resizeAspect: true)
        let audio = hasMicrophone ? RecMediaWriter.Audio(channels: 1, bitrate: 128_000) : nil
        let writer = try await makeWriters(video: video, audio: audio)
        await onQueue { () -> Void in
            let now = CACurrentMediaTime()
            self.deliveries[.video] = Delivery(deviceID: CameraRecorder.testCameraID, latest: now)
            if hasMicrophone { self.deliveries[.audio] = Delivery(deviceID: CameraRecorder.testCameraID, latest: now) }
            var number = 0
            let timer = DispatchSource.makeTimerSource(queue: self.queue)
            timer.schedule(deadline: .now(), repeating: .nanoseconds(33_333_333), leeway: .milliseconds(1))
            timer.setEventHandler { [weak self] in
                guard let self, !self.isCancelled, let made = CameraRecorder.testSource?(number) else { return }
                number += 1
                let time = RecClock.now()
                if let picture = made.picture {
                    self.noteDelivery(.video)
                    self.mediaWriter?.receiveVideoFrame(picture, at: time)
                }
                if hasMicrophone, let sound = made.sound {
                    self.noteDelivery(.audio)
                    self.peaks.withLock { $0 = (recent: 0.3, overall: 0.3) }
                    (self.soundWriter ?? self.mediaWriter)?.receiveAudio(sound, at: time)
                }
            }
            self.testTimer = timer
            timer.resume()
        }
        return writer.pixelSize
    }
    #endif

    /// Start writing; same semantics as ScreenRecorder.begin(at:).
    func begin(at hostTime: CMTime) {
        queue.async {
            guard !self.isCancelled, !self.isFinishing else { return }
            self.peaks.withLock { $0.overall = 0 }
            self.mediaWriter?.begin(at: hostTime)
            self.soundWriter?.begin(at: hostTime)
            self.startWatchdog()
        }
    }

    /// Same semantics as ScreenRecorder.pause(at:) and resume(at:).
    func pause(at hostTime: CMTime) {
        queue.async {
            self.mediaWriter?.pause(at: hostTime)
            self.soundWriter?.pause(at: hostTime)
        }
    }

    func resume(at hostTime: CMTime) {
        queue.async {
            self.mediaWriter?.resume(at: hostTime)
            self.soundWriter?.resume(at: hostTime)
        }
    }

    /// Same semantics as ScreenRecorder.lastSeconds(before:).
    func lastSeconds(before moment: CMTime) async -> RecSnapshot? {
        let writer = await onQueue { self.mediaWriter }
        return await writer?.lastSeconds(before: moment)
    }

    /// Attaching a preview makes the session rebuild itself, and for 0.2-0.3 s it delivers nothing. Call this right
    /// after showing one: returns when every chosen device delivers again, at the latest after half a second.
    func waitUntilDelivering() async {
        let start = CACurrentMediaTime()
        while CACurrentMediaTime() - start < 0.5 {
            try? await Task.sleep(nanoseconds: 20_000_000)
            let oldest = await onQueue { self.deliveries.values.map(\.latest).min() }
            // Samples from the first moments may still be from before the rebuild.
            guard let oldest, oldest < start + 0.25 else { return }
        }
    }

    /// Loudest microphone sample (0...1) since the last call.
    func takeMicrophonePeak() -> Float {
        peaks.withLock { peaks in
            defer { peaks.recent = 0 }
            return peaks.recent
        }
    }

    /// Nothing anybody could hear has come from the microphone since recording began (muted, lid closed ...).
    var wasMicrophoneSilent: Bool { peaks.withLock { $0.overall < 0.0001 } }

    /// Stops the session and finalizes the file.
    func finish() async throws -> (hasVideo: Bool, hasAudio: Bool, pixelSize: CGSize) {
        try await finish(stoppingAt: RecClock.now())
    }

    /// Same as `finish()` with an explicit (shared) stop time on the host clock.
    func finish(stoppingAt stopTime: CMTime) async throws -> (hasVideo: Bool, hasAudio: Bool, pixelSize: CGSize) {
        let parts = await onQueue { () -> (session: AVCaptureSession?, writer: RecMediaWriter?, sound: RecMediaWriter?) in
            guard !self.isCancelled, !self.isFinishing else { return (nil, nil, nil) }
            self.isFinishing = true
            self.stopWatchdog()
            self.mediaWriter?.markStop(at: stopTime)
            self.soundWriter?.markStop(at: stopTime)
            let session = self.captureSession
            self.captureSession = nil
            return (session, self.mediaWriter, self.soundWriter)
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
        var hasAudio = result.hasAudio
        if let sound = parts.sound {
            // Whatever is wrong with the voice must not cost the film.
            typealias Ending = CheckedContinuation<Result<RecMediaWriter.Outcome, Error>, Never>
            let voice = await withCheckedContinuation { (done: Ending) in
                self.queue.async { sound.finish(at: stopTime, requiresVideo: false) { done.resume(returning: $0) } }
            }
            hasAudio = (try? voice.get())?.hasAudio == true
        }
        await onQueue { () -> Void in
            self.mediaWriter = nil
            self.soundWriter = nil
        }
        return (hasVideo: result.hasVideo, hasAudio: hasAudio, pixelSize: writer.pixelSize)
    }

    func cancel() async {
        let parts = await onQueue { () -> (session: AVCaptureSession?, finishing: Bool) in
            self.isCancelled = true
            self.stopWatchdog()
            self.resumeFirstFrameWaiter()
            let finishing = self.isFinishing
            if !finishing {
                self.mediaWriter?.cancel()
                self.mediaWriter = nil
                self.soundWriter?.cancel()
                self.soundWriter = nil
            }
            let session = self.captureSession
            self.captureSession = nil
            return (session, finishing)
        }
        if let captureSession = parts.session {
            await stopRunning(captureSession)
        }
        await MainActor.run { self.session = nil }
        if !parts.finishing, case .file(let url) = output {
            try? FileManager.default.removeItem(at: url)
            if let soundURL { try? FileManager.default.removeItem(at: soundURL) }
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
                throw RecError.cameraUnavailable(String(localized: "Kamera başka bir uygulama tarafından kullanılıyor olabilir."))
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
                throw RecError.cameraUnavailable(String(localized: "Kamera görüntüsü alınamıyor."))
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
                throw RecError.microphoneUnavailable(String(localized: "Mikrofon başka bir uygulama tarafından kullanılıyor olabilir."))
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
                throw RecError.microphoneUnavailable(String(localized: "Mikrofon sesi alınamıyor."))
            }
            session.addOutput(output)
            microphoneChannels = channels
        }

        session.commitConfiguration()
        committed = true
        session.startRunning()
        guard session.isRunning else {
            if camera != nil {
                throw RecError.cameraUnavailable(String(localized: "Kamera oturumu başlatılamadı. Kamera başka bir uygulama tarafından kullanılıyor olabilir."))
            }
            throw RecError.microphoneUnavailable(String(localized: "Ses oturumu başlatılamadı."))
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
        // Saving the file must not depend on a device that hangs.
        let done: Void? = await RecWait.limited(to: Self.stopTimeLimit) {
            await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
                self.sessionQueue.async {
                    if session.isRunning { session.stopRunning() }
                    continuation.resume()
                }
            }
        }
        if done == nil { RecLog.backend.error("stopRunning did not return") }
    }

    // MARK: - Lost devices

    private func watchDevices(of session: AVCaptureSession) {
        let center = NotificationCenter.default
        observers.append(center.addObserver(forName: AVCaptureDevice.wasDisconnectedNotification, object: nil,
                                            queue: nil) { [weak self] notification in
            guard let id = (notification.object as? AVCaptureDevice)?.uniqueID else { return }
            self?.queue.async { self?.deviceWasUnplugged(id) }
        })
        for name in [AVCaptureSession.runtimeErrorNotification, AVCaptureSession.wasInterruptedNotification] {
            observers.append(center.addObserver(forName: name, object: session, queue: nil) { [weak self] notification in
                let error = notification.userInfo?[AVCaptureSessionErrorKey] as? Error
                RecLog.backend.error("Camera session: \(error?.localizedDescription ?? name.rawValue, privacy: .public)")
                // Which device that hits shows by itself: the one whose samples stop coming. Just look sooner.
                self?.queue.async { self?.expectTrouble() }
            })
        }
    }

    /// Must run on `queue`, like everything below.
    private func deviceWasUnplugged(_ deviceID: String) {
        for (media, delivery) in deliveries where delivery.deviceID == deviceID {
            deliveries[media]?.isGone = true
        }
        if watchdog != nil { lookForLostDevices() }
    }

    private func expectTrouble() {
        let latest = CACurrentMediaTime() - Self.lostAfter + 1
        for (media, delivery) in deliveries where delivery.latest > latest {
            deliveries[media]?.latest = latest
        }
    }

    private func startWatchdog() {
        guard watchdog == nil, !deliveries.isEmpty else { return }
        let now = CACurrentMediaTime()
        for media in deliveries.keys { deliveries[media]?.latest = now }
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now(), repeating: 1, leeway: .milliseconds(100))
        timer.setEventHandler { [weak self] in self?.lookForLostDevices() }
        watchdog = timer
        timer.resume()
    }

    private func stopWatchdog() {
        watchdog?.cancel()
        watchdog = nil
        #if KADRAJ_TOOLS
        testTimer?.cancel()
        testTimer = nil
        #endif
    }

    private func lookForLostDevices() {
        let now = CACurrentMediaTime()
        for (media, delivery) in deliveries where delivery.isGone || now - delivery.latest > Self.lostAfter {
            if media == .video, delivery.isGone { mediaWriter?.endVideo() }
            guard !delivery.isLost else { continue }
            deliveries[media]?.isLost = true
            RecLog.backend.error("No more samples: \(media.rawValue, privacy: .public)")
            DispatchQueue.main.async { self.onDeliveryChange?(media, false) }
        }
    }

    /// A sample arrived.
    private func noteDelivery(_ media: AVMediaType) {
        guard let delivery = deliveries[media] else { return }
        deliveries[media]?.latest = CACurrentMediaTime()
        if delivery.isLost, !delivery.isGone {
            deliveries[media]?.isLost = false
            DispatchQueue.main.async { self.onDeliveryChange?(media, true) }
        }
    }

    /// Loudest sample of a buffer (32-bit float, see `makeSession`).
    private static func peak(of sampleBuffer: CMSampleBuffer) -> Float {
        guard let block = CMSampleBufferGetDataBuffer(sampleBuffer) else { return 0 }
        var length = 0
        var bytes: UnsafeMutablePointer<CChar>?
        guard CMBlockBufferGetDataPointer(block, atOffset: 0, lengthAtOffsetOut: &length, totalLengthOut: nil,
                                          dataPointerOut: &bytes) == kCMBlockBufferNoErr, let bytes else { return 0 }
        let count = length / MemoryLayout<Float>.size
        return bytes.withMemoryRebound(to: Float.self, capacity: count) { samples in
            var peak: Float = 0
            vDSP_maxmgv(samples, 1, &peak, vDSP_Length(count))
            return peak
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
            noteDelivery(.video)
            mediaWriter?.receiveVideoFrame(pixelBuffer, at: time)
        } else {
            noteDelivery(.audio)
            let peak = Self.peak(of: sampleBuffer)
            peaks.withLock { $0 = (recent: max($0.recent, peak), overall: max($0.overall, peak)) }
            (soundWriter ?? mediaWriter)?.receiveAudio(sampleBuffer, at: time)
        }
    }
}
