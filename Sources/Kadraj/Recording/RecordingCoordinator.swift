import Foundation
import AVFoundation
import Observation
import AppKit
import QuartzCore

struct RecordingOptions: Hashable {
    var target: CaptureTarget
    var cameraID: String?
    var microphoneID: String?
    var systemAudio: Bool = true
    var countdown: Bool = true
    var fps: Int = 60
}

/// Orchestrates a recording: prepare recorders -> countdown -> begin -> stop -> build Project.
/// OWNER: recording-backend agent.
@MainActor
@Observable
final class RecordingCoordinator {
    static let shared = RecordingCoordinator()

    enum Phase: Equatable {
        case idle
        case preparing
        case countdown(Int)
        case recording
        case finishing
        case failed(String)
    }

    var phase: Phase = .idle
    /// Seconds since recording began (updated ~10x per second while recording)
    var elapsed: TimeInterval = 0
    var isBusy: Bool { phase != .idle && !{ if case .failed = phase { return true } else { return false } }() }
    /// Running camera session while preparing/recording (for preview bubble), else nil.
    var cameraSession: AVCaptureSession?
    /// Called on the main actor when a finished recording became a saved Project.
    var onProjectCreated: ((Project) -> Void)?

    /// The recording attempt in progress (nil when idle / failed).
    @ObservationIgnored private var active: RecordingAttempt?
    @ObservationIgnored private var elapsedTask: Task<Void, Never>?
    @ObservationIgnored private var countdownTask: Task<Void, Never>?
    /// Keeps the display awake and the app out of App Nap while recording.
    @ObservationIgnored private var activity: NSObjectProtocol?

    private static let openRecorderNotification = Notification.Name("KadrajOpenRecorder")
    private static let countdownSeconds = 3

    init() {}

    /// Full flow. Shows countdown + recording overlays (RecordingOverlays) and returns once recording has begun
    /// (or failed). Errors are reported through `phase = .failed(message)`.
    func start(_ options: RecordingOptions) async {
        switch phase {
        case .idle, .failed: break
        default: return          // already preparing / recording / finishing
        }
        guard active == nil else { return }

        lastOptions = options
        let attempt = RecordingAttempt(options: options)
        active = attempt
        phase = .preparing
        elapsed = 0
        cameraSession = nil

        // 1. Project folder.
        let folder: URL
        do {
            folder = try ProjectStore.shared.makeFolder(for: attempt.id)
        } catch {
            await abort(attempt, message: Self.describe(error, fallback: "Kayıt klasörü oluşturulamadı."))
            return
        }
        attempt.folder = folder

        // 2. Camera / microphone permission (a denied device is simply left out).
        var cameraID = options.cameraID
        var microphoneID = options.microphoneID
        if cameraID != nil, !(await CaptureSources.requestCameraAccess()) {
            RecLog.backend.notice("Camera permission denied; recording without camera")
            cameraID = nil
        }
        guard active === attempt else { return }
        if microphoneID != nil, !(await CaptureSources.requestMicrophoneAccess()) {
            RecLog.backend.notice("Microphone permission denied; recording without microphone")
            microphoneID = nil
        }
        guard active === attempt else { return }

        // 3. Screen stream (running, not writing yet).
        let screen = ScreenRecorder(outputURL: folder.appendingPathComponent(Self.screenFileName))
        screen.onStreamStopped = { [weak self, weak attempt] _ in
            Task { @MainActor in
                guard let self, let attempt else { return }
                await self.handleStreamStopped(attempt)
            }
        }
        attempt.screen = screen
        let geometry: ScreenCaptureGeometry
        do {
            geometry = try await screen.prepare(target: options.target, captureSystemAudio: options.systemAudio,
                                                fps: options.fps)
        } catch {
            await abort(attempt, message: Self.describe(error, fallback: "Ekran kaydı başlatılamadı."))
            return
        }
        guard active === attempt else { return }
        attempt.geometry = geometry

        // 4. Camera + microphone session.
        if cameraID != nil || microphoneID != nil {
            let camera = CameraRecorder(outputURL: folder.appendingPathComponent(Self.cameraFileName))
            attempt.camera = camera
            do {
                attempt.cameraSize = try await camera.prepare(cameraID: cameraID, microphoneID: microphoneID)
            } catch {
                await abort(attempt, message: Self.describe(error, fallback: "Kamera veya mikrofon başlatılamadı."))
                return
            }
            guard active === attempt else { return }
            if attempt.cameraSize != nil {
                cameraSession = camera.session
            }
        }

        // 5. Countdown.
        if options.countdown {
            phase = .countdown(Self.countdownSeconds)
            startCountdownTicker(for: attempt)
            let proceed = await RecordingOverlays.shared.runCountdown(seconds: Self.countdownSeconds,
                                                                      over: geometry.captureRect)
            countdownTask?.cancel()
            countdownTask = nil
            guard active === attempt else { return }
            guard proceed else {
                await cancel()
                return
            }
        }

        // 6. T0: one host time for screen, camera and input events.
        let startTime = CMClockGetTime(CMClockGetHostTimeClock())
        attempt.startTime = startTime
        screen.begin(at: startTime)
        attempt.camera?.begin(at: startTime)
        let tracker = InputTracker(captureRect: geometry.captureRect)
        tracker.begin(atHostSeconds: CMTimeGetSeconds(startTime))
        attempt.tracker = tracker
        beginActivity()

        // 7. Overlays.
        phase = .recording
        if let session = cameraSession {
            RecordingOverlays.shared.showCameraBubble(session: session, over: geometry.captureRect)
        }
        RecordingOverlays.shared.showControlBar(coordinator: self, over: geometry.captureRect)
        startElapsedUpdates(from: CMTimeGetSeconds(startTime))
    }

    /// Stops, finalizes files, creates + saves the Project (with auto zooms and thumbnail),
    /// then calls onProjectCreated.
    @discardableResult
    func stop() async -> Project? {
        guard let attempt = active else { return nil }
        switch phase {
        case .recording:
            break
        case .preparing, .countdown:
            // Nothing has been recorded yet.
            await cancel()
            return nil
        default:
            return nil          // already finishing
        }
        guard let screen = attempt.screen, let geometry = attempt.geometry,
              let startTime = attempt.startTime, let folder = attempt.folder else {
            await abort(attempt, message: "Kayıt durumu geçersiz.")
            return nil
        }

        // One shared stop time for every file and the project duration.
        let stopTime = CMClockGetTime(CMClockGetHostTimeClock())
        phase = .finishing
        stopElapsedUpdates()
        endActivity()
        var events = attempt.tracker?.finish()
            ?? RecordingEvents(captureWidth: Double(geometry.captureRect.width),
                               captureHeight: Double(geometry.captureRect.height))
        RecordingOverlays.shared.hideAll()
        let duration = max(0, CMTimeGetSeconds(CMTimeSubtract(stopTime, startTime)))
        elapsed = duration

        // Finalize both files concurrently.
        let camera = attempt.camera
        let cameraTask: Task<(hasVideo: Bool, hasAudio: Bool, pixelSize: CGSize)?, Never>? = camera.map { camera in
            Task {
                do {
                    return try await camera.finish(stoppingAt: stopTime)
                } catch {
                    RecLog.backend.error("Camera finish failed: \(error.localizedDescription, privacy: .public)")
                    return nil
                }
            }
        }

        let screenResult: (hasAudio: Bool, pixelSize: CGSize)
        do {
            screenResult = try await screen.finish(stoppingAt: stopTime)
        } catch {
            _ = await cameraTask?.value
            cameraSession = nil
            active = nil
            try? FileManager.default.removeItem(at: folder)
            phase = .failed(Self.describe(error, fallback: "Kayıt dosyası kaydedilemedi."))
            return nil
        }
        let cameraResult = await cameraTask?.value ?? nil
        cameraSession = nil

        // Events: source seconds within the recording only.
        events.cursor.removeAll { $0.t > duration }
        events.clicks.removeAll { $0.t > duration }

        let screenSource = ScreenSource(file: Self.screenFileName,
                                        pixelWidth: Int(screenResult.pixelSize.width),
                                        pixelHeight: Int(screenResult.pixelSize.height),
                                        scale: geometry.scale, kind: geometry.kind, title: geometry.title,
                                        hasSystemAudio: screenResult.hasAudio)
        var cameraSource: CameraSource?
        if let cameraResult, cameraResult.hasVideo || cameraResult.hasAudio {
            cameraSource = CameraSource(file: Self.cameraFileName,
                                        hasVideo: cameraResult.hasVideo, hasAudio: cameraResult.hasAudio,
                                        pixelWidth: cameraResult.hasVideo ? Int(cameraResult.pixelSize.width) : 0,
                                        pixelHeight: cameraResult.hasVideo ? Int(cameraResult.pixelSize.height) : 0)
        } else if camera != nil {
            try? FileManager.default.removeItem(at: folder.appendingPathComponent(Self.cameraFileName))
        }

        var project = Project(id: attempt.id, name: Self.projectName(for: attempt.createdAt),
                              createdAt: attempt.createdAt, duration: duration,
                              screen: screenSource, camera: cameraSource)
        project.zooms = AutoZoom.generate(from: events, duration: duration, scale: ZoomSettings().defaultScale)
        if !project.hasCameraVideo {
            project.cameraStyle.visible = false
        }

        do {
            try events.save(to: folder.appendingPathComponent(Project.eventsFileName))
        } catch {
            RecLog.backend.error("events.json: \(error.localizedDescription, privacy: .public)")
        }
        await Self.writeThumbnail(from: folder.appendingPathComponent(Self.screenFileName), duration: duration,
                                  to: folder.appendingPathComponent(Project.thumbnailFileName))
        ProjectStore.shared.save(project)

        active = nil
        phase = .idle
        onProjectCreated?(project)
        return project
    }

    /// Aborts and deletes partial files.
    func cancel() async {
        guard let attempt = active else {
            if case .failed = phase { phase = .idle }     // dismisses the last error
            return
        }
        if phase == .finishing { return }                  // too late: the project is being saved
        active = nil
        countdownTask?.cancel()
        countdownTask = nil
        stopElapsedUpdates()
        endActivity()
        _ = attempt.tracker?.finish()
        RecordingOverlays.shared.hideAll()
        cameraSession = nil
        elapsed = 0
        phase = .idle
        await attempt.teardown()
    }

    /// Start if idle (using `lastOptions`), stop if recording. Used by the global hotkey.
    func toggle() {
        switch phase {
        case .recording:
            Task { await self.stop() }
        case .countdown:
            Task { await self.cancel() }
        case .preparing, .finishing:
            break
        case .idle, .failed:
            if let options = lastOptions {
                Task { await self.start(options) }
            } else {
                NotificationCenter.default.post(name: Self.openRecorderNotification, object: nil)
            }
        }
    }

    var lastOptions: RecordingOptions?

    // MARK: - Private

    private static let screenFileName = "screen.mov"
    private static let cameraFileName = "camera.mov"

    /// Ends an attempt with an error message, removing everything it created.
    private func abort(_ attempt: RecordingAttempt, message: String) async {
        guard active === attempt else { return }
        active = nil
        countdownTask?.cancel()
        countdownTask = nil
        stopElapsedUpdates()
        endActivity()
        _ = attempt.tracker?.finish()
        RecordingOverlays.shared.hideAll()
        cameraSession = nil
        phase = .failed(message)
        await attempt.teardown()
    }

    /// The system ended the screen capture (e.g. "Stop Sharing" in the menu bar).
    private func handleStreamStopped(_ attempt: RecordingAttempt) async {
        guard active === attempt else { return }
        switch phase {
        case .recording:
            await stop()       // keep what has been recorded
        case .preparing, .countdown:
            await abort(attempt, message: "Ekran yakalama sistem tarafından durduruldu. Lütfen tekrar deneyin.")
        default:
            break
        }
    }

    private func startCountdownTicker(for attempt: RecordingAttempt) {
        countdownTask?.cancel()
        countdownTask = Task { @MainActor [weak self] in
            var remaining = Self.countdownSeconds
            while remaining > 1 {
                try? await Task.sleep(nanoseconds: 1_000_000_000)
                guard !Task.isCancelled, let self, self.active === attempt,
                      case .countdown = self.phase else { return }
                remaining -= 1
                self.phase = .countdown(remaining)
            }
        }
    }

    private func startElapsedUpdates(from startSeconds: Double) {
        elapsedTask?.cancel()
        elapsedTask = Task { @MainActor [weak self] in
            while !Task.isCancelled {
                guard let self else { return }
                self.elapsed = max(0, CACurrentMediaTime() - startSeconds)
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
        }
    }

    private func stopElapsedUpdates() {
        elapsedTask?.cancel()
        elapsedTask = nil
    }

    private func beginActivity() {
        endActivity()
        activity = ProcessInfo.processInfo.beginActivity(
            options: [.userInitiated, .idleDisplaySleepDisabled, .latencyCritical],
            reason: "Kadraj ekran kaydı")
    }

    private func endActivity() {
        if let activity {
            ProcessInfo.processInfo.endActivity(activity)
        }
        activity = nil
    }

    /// "Kayıt 10 Ara 2026 14.32"
    private static func projectName(for date: Date) -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "tr_TR")
        formatter.calendar = Calendar(identifier: .gregorian)
        formatter.dateFormat = "d MMM yyyy HH.mm"
        return "Kayıt \(formatter.string(from: date))"
    }

    private static func describe(_ error: Error, fallback: String) -> String {
        if let recError = error as? RecError, let text = recError.errorDescription {
            return text
        }
        let detail = (error as NSError).localizedDescription.trimmingCharacters(in: .whitespacesAndNewlines)
        return detail.isEmpty ? fallback : "\(fallback) (\(detail))"
    }

    /// thumbnail.jpg: a frame at min(1 s, duration / 2), at most 640 px on the long side.
    private static func writeThumbnail(from videoURL: URL, duration: Double, to url: URL) async {
        let generator = AVAssetImageGenerator(asset: AVURLAsset(url: videoURL))
        generator.appliesPreferredTrackTransform = true
        generator.maximumSize = CGSize(width: 640, height: 640)
        let tolerance = CMTime(seconds: 0.25, preferredTimescale: 600)
        generator.requestedTimeToleranceBefore = tolerance
        generator.requestedTimeToleranceAfter = tolerance

        var image: CGImage?
        for seconds in [min(1, max(0, duration / 2)), 0] {
            if let result = try? await generator.image(at: CMTime(seconds: seconds, preferredTimescale: 600)) {
                image = result.image
                break
            }
        }
        guard let image else {
            RecLog.backend.error("Thumbnail could not be generated")
            return
        }
        let bitmap = NSBitmapImageRep(cgImage: image)
        guard let data = bitmap.representation(using: .jpeg, properties: [.compressionFactor: 0.82]) else { return }
        do {
            try data.write(to: url, options: .atomic)
        } catch {
            RecLog.backend.error("thumbnail.jpg: \(error.localizedDescription, privacy: .public)")
        }
    }
}

/// Everything that belongs to one recording attempt.
@MainActor
private final class RecordingAttempt {
    let id = UUID()
    let createdAt = Date()
    let options: RecordingOptions
    var folder: URL?
    var screen: ScreenRecorder?
    var camera: CameraRecorder?
    var tracker: InputTracker?
    var geometry: ScreenCaptureGeometry?
    var cameraSize: CGSize?
    var startTime: CMTime?

    init(options: RecordingOptions) {
        self.options = options
    }

    /// Stops the recorders and deletes the attempt's folder.
    func teardown() async {
        await screen?.cancel()
        await camera?.cancel()
        if let folder {
            try? FileManager.default.removeItem(at: folder)
        }
    }
}
