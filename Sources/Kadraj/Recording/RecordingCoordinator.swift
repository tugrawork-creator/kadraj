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
    /// Note keyboard shortcuts (never typed text), so that the video can show them.
    var keys: Bool = false
}

/// What the control bar tells about the running recording.
struct RecordingStatus: Equatable {
    enum Device {
        case off
        case on
        /// Chosen, but nothing comes from it any more.
        case lost
    }

    var camera = Device.off
    var microphone = Device.off
    /// camera.mov (camera and microphone) can't be written any more.
    var hasCameraFileFailed = false
    var isDiskLow = false

    /// One short line; nil = all is well.
    var warning: String? {
        if isDiskLow { return String(localized: "Diskte yer azalıyor") }
        switch (camera, microphone) {
        case (.lost, .lost):
            return hasCameraFileFailed ? String(localized: "Kamera ve sesin artık kaydedilmiyor") : String(localized: "Kamera ve mikrofon yanıt vermiyor")
        case (.lost, _):
            return hasCameraFileFailed ? String(localized: "Kamera artık kaydedilmiyor") : String(localized: "Kameradan görüntü gelmiyor")
        case (_, .lost):
            return hasCameraFileFailed ? String(localized: "Sesin artık kaydedilmiyor") : String(localized: "Mikrofondan ses gelmiyor")
        default:
            return nil
        }
    }
}

/// What the coordinator gets from the rest of the app (tests put their own here).
@MainActor
struct RecordingEnvironment {
    var store: () -> ProjectStore = { .shared }
    var overlays: RecordingOverlays? = .shared
    var makeScreen: (URL) -> ScreenRecorder = { ScreenRecorder(outputURL: $0) }
    var makeCamera: (URL) -> CameraRecorder = { CameraRecorder(outputURL: $0) }
    var makeTracker: (CGRect, CGWindowID?, _ withKeys: Bool) -> InputTracker = {
        InputTracker(captureRect: $0, windowID: $1, withKeys: $2)
    }
    /// How new recordings look.
    var style: () -> SavedStyle? = { SavedStyles.shared.standard }
    /// Free bytes on the disk of a folder, nil = unknown. Called off the main thread.
    var freeSpace: @Sendable (URL) -> Int64? = { RecDiskSpace.free(at: $0) }
    var missingDevices: (_ cameraID: String?, _ microphoneID: String?) async -> RecMissingDevices = {
        await RecMissingDevices.find(cameraID: $0, microphoneID: $1)
    }
    /// Shows an alert after a delay (seconds) and returns the index of the pressed button.
    var show: (RecAlert, TimeInterval) async -> Int = { await $0.run(after: $1) }
    var openSettings: (CaptureSources.PrivacyPane) -> Void = { CaptureSources.openPrivacySettings($0) }
    /// Lets the library look for unfinished recordings.
    var findUnfinished: () -> Void = { RecordingRecovery.shared.scan() }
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
    /// Seconds since recording began, without the pauses (updated ~10x per second while recording)
    var elapsed: TimeInterval = 0
    /// The recording waits: what happens now does not get into it. Only while `phase` is `.recording`.
    var isPaused = false
    var isBusy: Bool { phase != .idle && !{ if case .failed = phase { return true } else { return false } }() }
    /// Running camera session while preparing/recording (for preview bubble), else nil.
    var cameraSession: AVCaptureSession?
    /// Called on the main actor when a finished recording became a saved Project.
    var onProjectCreated: ((Project) -> Void)?
    /// What the control bar shows beside the clock.
    private(set) var status = RecordingStatus()
    /// How loud the microphone is right now: lit bars of the meter (0...4).
    private(set) var microphoneLevel = 0

    /// The recording attempt in progress (nil when idle / failed).
    @ObservationIgnored private var active: RecordingAttempt?
    @ObservationIgnored private var elapsedTask: Task<Void, Never>?
    @ObservationIgnored private var spaceTask: Task<Void, Never>?
    @ObservationIgnored private var countdownTask: Task<Void, Never>?
    /// Keeps the display awake and the app out of App Nap while recording.
    @ObservationIgnored private var activity: NSObjectProtocol?
    @ObservationIgnored private let environment: RecordingEnvironment

    private static let openRecorderNotification = Notification.Name("KadrajOpenRecorder")
    private static let countdownSeconds = 3

    init(environment: RecordingEnvironment? = nil) {
        self.environment = environment ?? RecordingEnvironment()
    }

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
        isPaused = false
        status = RecordingStatus()
        microphoneLevel = 0
        cameraSession = nil

        // 1. Room for the recording.
        if let free = await freeSpace(), free < RecDiskSpace.neededToStart {
            await abort(attempt, message: String(localized: "Kayıt için en az \(Self.size(RecDiskSpace.neededToStart)) boş yer gerekiyor; diskinde şu anda \(Self.size(free)) var. Biraz yer açıp tekrar dene."))
            return
        }
        guard active === attempt else { return }

        // 2. A chosen device that is not allowed or not connected is only left out if the user agrees.
        let missing = await environment.missingDevices(options.cameraID, options.microphoneID)
        guard active === attempt else { return }
        if let question = missing.question {
            let pressed = await environment.show(question.alert, 0)
            guard active === attempt else { return }
            let answer = question.answers.indices.contains(pressed) ? question.answers[pressed] : .cancel
            guard answer == .recordWithout else {
                await cancel()
                if case .openSettings(let pane) = answer {
                    try? await Task.sleep(for: .milliseconds(300))      // Kadraj's windows come back in front first
                    environment.openSettings(pane)
                }
                return
            }
        }
        attempt.cameraID = missing.camera == nil ? options.cameraID : nil
        attempt.microphoneID = missing.microphone == nil ? options.microphoneID : nil

        // 3. Project folder.
        let folder: URL
        do {
            folder = try environment.store().makeFolder(for: attempt.id)
        } catch {
            await abort(attempt, message: Self.describe(error, fallback: String(localized: "Kayıt klasörü oluşturulamadı.")))
            return
        }
        attempt.folder = folder

        // 4. Screen stream (running, not writing yet).
        let screen = environment.makeScreen(folder.appendingPathComponent(RecordingFolder.screenFileName))
        screen.onStreamStopped = { [weak self, weak attempt] _ in
            Task { @MainActor in
                guard let self, let attempt else { return }
                await self.handleStreamStopped(attempt)
            }
        }
        screen.onWriteFailed = { [weak self, weak attempt] _ in
            Task { @MainActor in
                guard let self, let attempt, self.active === attempt, self.phase == .recording else { return }
                await self.stop()
            }
        }
        screen.onContentRect = { [weak attempt] rect in
            Task { @MainActor in
                if let tracker = attempt?.tracker {
                    tracker.setContentRect(rect)
                } else {
                    attempt?.contentRects.append(rect)
                }
            }
        }
        attempt.screen = screen
        let geometry: ScreenCaptureGeometry
        do {
            geometry = try await screen.prepare(target: options.target, captureSystemAudio: options.systemAudio,
                                                fps: options.fps)
        } catch {
            await abort(attempt, message: Self.describe(error, fallback: String(localized: "Ekran kaydı başlatılamadı.")))
            return
        }
        guard active === attempt else { return }
        attempt.geometry = geometry

        // 5. Camera + microphone session.
        if attempt.cameraID != nil || attempt.microphoneID != nil {
            let camera = environment.makeCamera(folder.appendingPathComponent(RecordingFolder.cameraFileName))
            camera.onDeliveryChange = { [weak self, weak attempt] media, isDelivering in
                Task { @MainActor in
                    guard let self, let attempt, self.active === attempt else { return }
                    self.deliveryChanged(media, isDelivering: isDelivering)
                }
            }
            camera.onWriteFailed = { [weak self, weak attempt] _ in
                Task { @MainActor in
                    guard let self, let attempt, self.active === attempt else { return }
                    self.cameraFileFailed()
                }
            }
            attempt.camera = camera
            do {
                attempt.cameraSize = try await camera.prepare(cameraID: attempt.cameraID,
                                                              microphoneID: attempt.microphoneID)
            } catch {
                await abort(attempt, message: Self.describe(error, fallback: String(localized: "Kamera veya mikrofon başlatılamadı.")))
                return
            }
            guard active === attempt else { return }
            if attempt.cameraSize != nil {
                cameraSession = camera.session
            }
        }

        // 6. Camera bubble, before T0: showing it interrupts the camera and the microphone for a moment.
        if let session = cameraSession {
            environment.overlays?.showCameraBubble(session: session, over: geometry.captureRect)
        }

        // 7. Countdown.
        if options.countdown {
            phase = .countdown(Self.countdownSeconds)
            startCountdownTicker(for: attempt)
            let proceed = await environment.overlays?.runCountdown(seconds: Self.countdownSeconds,
                                                                   over: geometry.captureRect) ?? true
            countdownTask?.cancel()
            countdownTask = nil
            guard active === attempt else { return }
            guard proceed else {
                await cancel()
                return
            }
        } else if cameraSession != nil {
            await attempt.camera?.waitUntilDelivering()
            guard active === attempt else { return }
        }

        // 8. T0: one host time for screen, camera and input events.
        let startTime = CMClockGetTime(CMClockGetHostTimeClock())
        attempt.startTime = startTime
        screen.begin(at: startTime)
        attempt.camera?.begin(at: startTime)
        let tracker = environment.makeTracker(geometry.captureRect, attempt.windowID, options.keys)
        attempt.contentRects.forEach { tracker.setContentRect($0) }
        tracker.begin(atHostSeconds: CMTimeGetSeconds(startTime))
        attempt.tracker = tracker
        let journal = RecordingJournal(folder: folder)
        journal.begin(attempt.marker(for: geometry)) { tracker.snapshot() }
        attempt.journal = journal
        beginActivity()

        // 9. Control bar.
        phase = .recording
        status.camera = attempt.cameraSize == nil ? .off : .on
        status.microphone = attempt.microphoneID == nil ? .off : .on
        environment.overlays?.showControlBar(coordinator: self, over: geometry.captureRect)
        startUpdates(for: attempt, from: startTime)
    }

    /// Pauses the recording, or goes on with it. Everything keeps running meanwhile; what comes is left out.
    func togglePause() {
        guard phase == .recording, let attempt = active else { return }
        // One moment for screen, camera and input events.
        attempt.togglePause(at: RecClock.now())
        isPaused = attempt.pauses.isPaused
        if isPaused { microphoneLevel = 0 }
    }

    /// Stops, finalizes files, creates + saves the Project (with auto zooms and thumbnail),
    /// then calls onProjectCreated.
    @discardableResult
    func stop() async -> Project? {
        await stop(becauseSpaceIsLow: false)
    }

    private func stop(becauseSpaceIsLow: Bool) async -> Project? {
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
        guard let geometry = attempt.geometry, let startTime = attempt.startTime,
              let folder = attempt.folder, let journal = attempt.journal else {
            await abort(attempt, message: String(localized: "Kayıt durumu geçersiz."))
            return nil
        }

        // One shared stop time for every file and the project duration.
        let stopTime = CMClockGetTime(CMClockGetHostTimeClock())
        phase = .finishing
        let devices = status        // as they were at the end of the recording
        var events = endSession(of: attempt)
            ?? RecordingEvents(captureWidth: Double(geometry.captureRect.width),
                               captureHeight: Double(geometry.captureRect.height))
        let duration = max(0, (attempt.pauses.position(of: stopTime) - startTime).seconds)
        elapsed = duration

        let files = await attempt.closeFiles(at: stopTime)
        cameraSession = nil

        let project: Project
        /// Why the recording ends earlier than the user wanted.
        var reason = becauseSpaceIsLow ? String(localized: "Diskte yer azaldı.") : nil
        switch files.screen {
        case .success(let screenFile):
            // Events: source seconds within the recording only.
            events.trim(to: duration)
            await journal.finish(events)
            let screenSource = ScreenSource(file: RecordingFolder.screenFileName,
                                            pixelWidth: Int(screenFile.pixelSize.width),
                                            pixelHeight: Int(screenFile.pixelSize.height),
                                            scale: geometry.scale, kind: geometry.kind, title: geometry.title,
                                            hasSystemAudio: screenFile.hasAudio)
            var cameraSource: CameraSource?
            switch files.camera {
            case .success(let cameraFile?) where cameraFile.hasVideo || cameraFile.hasAudio:
                cameraSource = CameraSource(file: RecordingFolder.cameraFileName,
                                            hasVideo: cameraFile.hasVideo, hasAudio: cameraFile.hasAudio,
                                            pixelWidth: cameraFile.hasVideo ? Int(cameraFile.pixelSize.width) : 0,
                                            pixelHeight: cameraFile.hasVideo ? Int(cameraFile.pixelSize.height) : 0)
            case .success:
                break
            case .failure(let error):
                RecLog.backend.error("Camera finish failed: \(error.localizedDescription, privacy: .public)")
                cameraSource = await RecordingRebuilder.cameraSource(in: folder)     // what was written until then
            }
            project = RecordingRebuilder.project(id: attempt.id, createdAt: attempt.createdAt, duration: duration,
                                                 screen: screenSource, camera: cameraSource, events: events,
                                                 style: environment.style())
            await RecordingRebuilder.writeThumbnail(from: folder.appendingPathComponent(RecordingFolder.screenFileName),
                                                    duration: duration,
                                                    to: folder.appendingPathComponent(Project.thumbnailFileName))
        case .failure(RecError.closingTimedOut):
            keepForRecovery(attempt, events: events, message: RecError.closingTimedOut.localizedDescription)
            return nil
        case .failure(let error):
            RecLog.backend.error("Screen finish failed: \(error.localizedDescription, privacy: .public)")
            let cause = Self.sentence(Self.describe(error, fallback: String(localized: "Kayıt dosyası kaydedilemedi.")))
            reason = cause
            await journal.finish(events)
            do {
                project = try await RecordingRebuilder.rebuild(folder, id: attempt.id,
                                                               marker: attempt.marker(for: geometry), events: events,
                                                               style: environment.style())
            } catch {
                await discardUnplayable(attempt, cause: cause)
                return nil
            }
        }

        if let error = environment.store().save(project) {
            environment.store().reload()     // save() lists the project even when it could not be written
            keepForRecovery(attempt, message: RecError.projectNotSaved(error).localizedDescription)
            return nil
        }
        await journal.close(deletingMarker: true)

        let alert = Self.alert(for: project, endedEarlyBecause: reason, attempt: attempt, devices: devices)
        active = nil
        phase = .idle
        onProjectCreated?(project)
        if let alert {
            // Once the editor is open.
            Task { _ = await environment.show(alert, 0.6) }
        }
        return project
    }

    /// Aborts. Once the recording has begun its files go to the Trash, before that there is nothing worth keeping.
    func cancel() async {
        guard let attempt = active else {
            if case .failed = phase { phase = .idle }     // dismisses the last error
            return
        }
        if phase == .finishing { return }                  // too late: the project is being saved
        active = nil
        let events = endSession(of: attempt)
        cameraSession = nil
        elapsed = 0
        if attempt.startTime == nil {
            phase = .idle
            await attempt.teardown()
        } else {
            phase = .finishing      // quitting waits for that
            await trash(attempt, events: events)
            phase = .idle
        }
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
            if var options = lastOptions {
                // The shortcut may have been meant for another app: there is always time to call it off.
                options.countdown = true
                Task { await self.start(options) }
            } else {
                NotificationCenter.default.post(name: Self.openRecorderNotification, object: nil)
            }
        }
    }

    var lastOptions: RecordingOptions?

    // MARK: - Private

    /// Ends everything that runs along with a recording and returns the events recorded so far.
    private func endSession(of attempt: RecordingAttempt) -> RecordingEvents? {
        countdownTask?.cancel()
        countdownTask = nil
        isPaused = false
        stopUpdates()
        endActivity()
        let events = attempt.tracker?.finish()
        environment.overlays?.hideAll()
        return events
    }

    /// Ends an attempt that has not begun to record with an error message, removing everything it created.
    private func abort(_ attempt: RecordingAttempt, message: String) async {
        guard active === attempt else { return }
        active = nil
        _ = endSession(of: attempt)
        cameraSession = nil
        phase = .failed(message)
        await attempt.teardown()
    }

    /// The recording could not be made into a project. Everything stays where it is, and the library offers to
    /// recover it.
    private func keepForRecovery(_ attempt: RecordingAttempt, events: RecordingEvents? = nil, message: String) {
        active = nil
        phase = .failed(message)
        Task {
            if let events { await attempt.journal?.finish(events) }
            await attempt.journal?.close(deletingMarker: false)
            environment.findUnfinished()
        }
    }

    /// Nothing of the screen can be played; `cause` says why.
    private func discardUnplayable(_ attempt: RecordingAttempt, cause: String) async {
        let message = cause + String(localized: " Ekran kaydının oynatılabilir bir bölümü yok.")
        guard let folder = attempt.folder, !RecordingFolder.holdsFootage(folder) else {
            keepForRecovery(attempt, message: message
                + String(localized: " Dosyalar silinmedi; Filmler klasöründeki Kadraj klasöründe duruyorlar."))
            return
        }
        await attempt.journal?.close(deletingMarker: true)
        try? FileManager.default.removeItem(at: folder)
        active = nil
        phase = .failed(message)
    }

    /// Closes the files properly (the Trash should hold something that can be used) and moves them to the Trash.
    private func trash(_ attempt: RecordingAttempt, events: RecordingEvents?) async {
        guard let folder = attempt.folder else { return }
        _ = await attempt.closeFiles(at: CMClockGetTime(CMClockGetHostTimeClock()))
        if let events { await attempt.journal?.finish(events) }
        do {
            try FileManager.default.trashItem(at: folder, resultingItemURL: nil)
        } catch {
            // Then it stays in the library, as an unfinished recording.
            RecLog.backend.error("Trash: \(error.localizedDescription, privacy: .public)")
        }
        await attempt.journal?.close(deletingMarker: false)
        environment.findUnfinished()
    }

    /// What the user has to know about a recording that has been saved; nil = all went well.
    private static func alert(for project: Project, endedEarlyBecause reason: String?,
                              attempt: RecordingAttempt, devices: RecordingStatus) -> RecAlert? {
        let isCameraMissing = attempt.cameraID != nil && !project.hasCameraVideo
        let isSoundMissing = attempt.microphoneID != nil
            && (!project.hasMicAudio || attempt.camera?.wasMicrophoneSilent == true)
        var missing: RecAlert?
        switch (isCameraMissing, isSoundMissing) {
        case (true, true):
            missing = RecAlert(title: String(localized: "Kamera ve mikrofon kaydedilmedi"), text: String(localized: "İkisinden de bir şey alınamadı."))
        case (true, false):
            missing = RecAlert(title: String(localized: "Kamera görüntün kaydedilmedi"), text: String(localized: "Kameradan hiç görüntü alınamadı."))
        case (false, true):
            missing = RecAlert(title: String(localized: "Sesin kaydedilmedi"), text: String(localized: "Mikrofondan hiç ses alınamadı."))
        case (false, false):
            // There at first, but not until the end.
            switch (devices.camera == .lost, devices.microphone == .lost) {
            case (true, true):
                missing = RecAlert(title: String(localized: "Kameran ve sesin sonuna kadar kaydedilmedi"),
                                   text: String(localized: "Kamera ve mikrofon kayıt sırasında kesildi."))
            case (true, false):
                missing = RecAlert(title: String(localized: "Kamera görüntün sonuna kadar kaydedilmedi"),
                                   text: String(localized: "Kamera kayıt sırasında kesildi."))
            case (false, true):
                missing = RecAlert(title: String(localized: "Sesin sonuna kadar kaydedilmedi"),
                                   text: String(localized: "Mikrofon kayıt sırasında kesildi."))
            case (false, false):
                break
            }
        }
        guard let reason else {
            missing?.text += String(localized: " Kaydın geri kalanı tamam.")
            return missing
        }
        var text = String(localized: "\(reason) İlk \(RecUIFormat.words(project.duration)) kaydedildi ve kütüphanende.")
        if let missing { text += " \(missing.text)" }
        return RecAlert(title: String(localized: "Kayıt erken durdu"), text: text)
    }

    /// A chosen device stopped delivering, or is back.
    private func deliveryChanged(_ media: AVMediaType, isDelivering: Bool) {
        guard !status.hasCameraFileFailed else { return }
        let state: RecordingStatus.Device = isDelivering ? .on : .lost
        if media == .video {
            status.camera = state
        } else {
            status.microphone = state
            microphoneLevel = 0
        }
    }

    private func cameraFileFailed() {
        status.hasCameraFileFailed = true
        if status.camera == .on { status.camera = .lost }
        if status.microphone == .on { status.microphone = .lost }
        microphoneLevel = 0
    }

    /// The system ended the screen capture (e.g. "Stop Sharing" in the menu bar).
    private func handleStreamStopped(_ attempt: RecordingAttempt) async {
        guard active === attempt else { return }
        switch phase {
        case .recording:
            await stop()       // keep what has been recorded
        case .preparing, .countdown:
            await abort(attempt, message: String(localized: "Ekran yakalama sistem tarafından durduruldu. Lütfen tekrar dene."))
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

    private func startUpdates(for attempt: RecordingAttempt, from startTime: CMTime) {
        stopUpdates()
        elapsedTask = Task { @MainActor [weak self] in
            while !Task.isCancelled {
                guard let self else { return }
                self.elapsed = max(0, (attempt.pauses.position(of: RecClock.now()) - startTime).seconds)
                if self.status.microphone == .on, !self.isPaused, let camera = attempt.camera {
                    // Falls by one bar at a time, which is calmer to look at.
                    self.microphoneLevel = max(Self.meterBars(for: camera.takeMicrophonePeak()),
                                               self.microphoneLevel - 1)
                }
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
        }
        spaceTask = Task { @MainActor [weak self] in
            while !Task.isCancelled {
                guard let self else { return }
                if let free = await self.freeSpace(), !Task.isCancelled {
                    if free < RecDiskSpace.critical {
                        // Stopped while there is still room to save it properly. Not from within this task:
                        // ending the recording cancels it.
                        Task { _ = await self.stop(becauseSpaceIsLow: true) }
                        return
                    }
                    self.status.isDiskLow = free < RecDiskSpace.low
                }
                try? await Task.sleep(nanoseconds: 5_000_000_000)
            }
        }
    }

    private func stopUpdates() {
        elapsedTask?.cancel()
        elapsedTask = nil
        spaceTask?.cancel()
        spaceTask = nil
    }

    /// Lit bars of the meter for the loudest sample (0...1): from about -50, -38, -26 and -14 dB up.
    private static func meterBars(for peak: Float) -> Int {
        [0.003, 0.012, 0.05, 0.2].filter { peak >= $0 }.count
    }

    /// Free bytes on the disk that holds the library, nil = unknown. The system's answer can take a moment.
    private func freeSpace() async -> Int64? {
        let url = environment.store().rootURL
        let ask = environment.freeSpace
        return await RecWait.limited(to: 2) { @Sendable in ask(url) } ?? nil       // off the main thread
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

    private static func describe(_ error: Error, fallback: String) -> String {
        if let recError = error as? RecError, let text = recError.errorDescription {
            return text
        }
        let detail = (error as NSError).localizedDescription.trimmingCharacters(in: .whitespacesAndNewlines)
        return detail.isEmpty ? fallback : "\(fallback) (\(detail))"
    }

    /// Ends with a full stop, so that another sentence can follow.
    private static func sentence(_ text: String) -> String {
        guard let last = text.last, !".!?…)".contains(last) else { return text }
        return text + "."
    }

    /// "412 MB"
    private static func size(_ bytes: Int64) -> String {
        bytes.formatted(.byteCount(style: .file).locale(AppLanguage.locale))
    }
}

/// Everything that belongs to one recording attempt.
@MainActor
private final class RecordingAttempt {
    typealias ScreenFile = (hasAudio: Bool, pixelSize: CGSize)
    typealias CameraFile = (hasVideo: Bool, hasAudio: Bool, pixelSize: CGSize)

    let id = UUID()
    let createdAt = Date()
    let options: RecordingOptions
    /// The chosen devices, without those the user agreed to leave out.
    var cameraID: String?
    var microphoneID: String?
    var folder: URL?
    var screen: ScreenRecorder?
    var camera: CameraRecorder?
    var tracker: InputTracker?
    var journal: RecordingJournal?
    var geometry: ScreenCaptureGeometry?
    /// What ScreenRecorder.onContentRect has reported before the recording began.
    var contentRects: [CGRect] = []
    var cameraSize: CGSize?
    /// Set once the recording has really begun.
    var startTime: CMTime?
    private(set) var pauses = RecPauses()

    /// Longest wait for the files to be closed, seconds: a disk that hangs must not block Kadraj forever.
    private static let closingTimeLimit: Double = 60

    init(options: RecordingOptions) {
        self.options = options
    }

    func togglePause(at time: CMTime) {
        if pauses.isPaused {
            pauses.resume(at: time)
            screen?.resume(at: time)
            camera?.resume(at: time)
            tracker?.resume(at: time)
        } else {
            pauses.pause(at: time)
            screen?.pause(at: time)
            camera?.pause(at: time)
            tracker?.pause(at: time)
        }
    }

    /// The recorded window, if it is one.
    var windowID: CGWindowID? {
        if case .window(let id) = options.target { return id }
        return nil
    }

    func marker(for geometry: ScreenCaptureGeometry) -> RecordingMarker {
        RecordingMarker(id: id, createdAt: createdAt, kind: geometry.kind, title: geometry.title,
                        scale: geometry.scale,
                        pixelWidth: Int(geometry.pixelSize.width), pixelHeight: Int(geometry.pixelSize.height),
                        pointWidth: Double(geometry.captureRect.width),
                        pointHeight: Double(geometry.captureRect.height),
                        systemAudio: options.systemAudio, camera: cameraID != nil, microphone: microphoneID != nil)
    }

    /// Stops the recorders and finalizes both files at the same time.
    func closeFiles(at stopTime: CMTime) async -> (screen: Result<ScreenFile, Error>, camera: Result<CameraFile?, Error>) {
        let screen = self.screen, camera = self.camera
        async let cameraFile = Self.closing { try await camera?.finish(stoppingAt: stopTime) }
        let screenFile = await Self.closing { () -> ScreenFile in
            guard let screen else { throw RecError.notRecording }
            return try await screen.finish(stoppingAt: stopTime)
        }
        return (screenFile, await cameraFile)
    }

    private static func closing<T>(_ work: @escaping () async throws -> T) async -> Result<T, Error> {
        await RecWait.limited(to: closingTimeLimit) {
            do {
                return .success(try await work())
            } catch {
                return .failure(error)
            }
        } ?? .failure(RecError.closingTimedOut)
    }

    /// Stops the recorders and deletes the attempt's folder. Only for attempts that have not begun to record.
    func teardown() async {
        guard startTime == nil else { return }
        await screen?.cancel()
        await camera?.cancel()
        if let folder {
            try? FileManager.default.removeItem(at: folder)
        }
    }
}
