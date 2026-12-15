import Foundation
import AVFoundation
import Observation
import AppKit
import QuartzCore
import os

struct RecordingOptions: Hashable {
    var target: CaptureTarget
    var cameraID: String?
    var microphoneID: String?
    var systemAudio: Bool = true
    var countdown: Bool = true
    var fps: Int = 60
    /// Note keyboard shortcuts (never typed text), so that the video can show them.
    var keys: Bool = false
    /// No screen: the film of the camera is the video. `target` is then only the display on which the countdown and
    /// the bar appear.
    var cameraOnly: Bool = false
    /// What the camera is called, for a recording of it alone.
    var cameraName: String = ""
    /// A game is recorded: nothing of Kadraj stands on the screen but a small sign, the pointer and the keys are left
    /// alone, and afterwards no window comes to the front by itself.
    var game: Bool = false
    /// Seconds; 0 = the whole game is recorded. Otherwise nothing is written: so much of it waits in memory until the
    /// user wants to have it as a clip. Only together with `game`.
    var replay: Int = 0
    var isKeeping: Bool { replay > 0 && game && !cameraOnly }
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
    var makeScreen: (RecOutput) -> ScreenRecorder = { ScreenRecorder(into: $0) }
    var makeCamera: (RecOutput) -> CameraRecorder = { CameraRecorder(into: $0) }
    /// For a recording of the camera alone: the file of its film, and that of the voice.
    var makeFilm: (URL, URL) -> CameraRecorder = { CameraRecorder(into: .file($0), soundURL: $1) }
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
    /// Kadraj is what the user is looking at, not a game.
    var isInFront: () -> Bool = { NSApp.isActive }
    var openSettings: (CaptureSources.PrivacyPane) -> Void = { CaptureSources.openPrivacySettings($0) }
    /// Lets the library look for unfinished recordings.
    var findUnfinished: () -> Void = { RecordingRecovery.shared.scan() }
}

/// Orchestrates a recording: prepare recorders -> countdown -> begin -> stop -> build Project.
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
    /// How many moments the user has marked in the running recording.
    private(set) var marks = 0
    /// Not the whole game is recorded: so many of its last seconds wait in memory until the user wants to have them as a
    /// clip. 0 = all of it is recorded.
    private(set) var replay = 0
    var isKeeping: Bool { replay > 0 && phase == .recording }
    /// How many seconds there are by now.
    private(set) var kept = 0
    /// How many clips were made of them.
    private(set) var clips = 0
    /// What has become of the latest one; nil = there was none yet.
    private(set) var lastClip: Clip?
    /// Called on the main actor when the last seconds are not kept any more, with the number of clips.
    @ObservationIgnored var onKeepingEnded: ((Int) -> Void)?

    enum Clip: Equatable {
        case saving
        case saved
        case failed
    }

    /// The recording attempt in progress (nil when idle / failed).
    @ObservationIgnored private var active: RecordingAttempt?
    /// What has to be said about the recording of a game, once Kadraj is in front again. The first one may be on the
    /// screen already.
    @ObservationIgnored private var waitingAlerts: [RecAlert] = []
    @ObservationIgnored private var isShowingAlerts = false
    @ObservationIgnored private var frontToken: NSObjectProtocol?
    @ObservationIgnored private var elapsedTask: Task<Void, Never>?
    /// Watches the room on the disk, or how much is kept when nothing goes there.
    @ObservationIgnored private var roomTask: Task<Void, Never>?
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
        marks = 0
        replay = options.isKeeping ? options.replay : 0
        kept = 0
        clips = 0
        lastClip = nil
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
        var question = missing.question
        if options.cameraOnly, missing.camera != nil || options.cameraID == nil { question = missing.refusal }
        if let question {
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

        // 3. Project folder. The last seconds of a game need none: every clip of them gets its own.
        let screenOutput: RecOutput, cameraOutput: RecOutput
        if options.isKeeping {
            let memory = ClipMaker.memory(for: options.replay, withCamera: attempt.cameraID != nil)
            (screenOutput, cameraOutput) = (.memory(memory.screen), .memory(memory.camera))
        } else {
            do {
                let folder = try environment.store().makeFolder(for: attempt.id)
                attempt.folder = folder
                screenOutput = .file(folder.appendingPathComponent(RecordingFolder.screenFileName))
                cameraOutput = .file(folder.appendingPathComponent(RecordingFolder.cameraFileName))
            } catch {
                await abort(attempt, message: Self.describe(error, fallback: String(localized: "Kayıt klasörü oluşturulamadı.")))
                return
            }
        }

        // 4. Screen stream (running, not writing yet). A recording of the camera alone has none: what the camera sees
        // is the video then, and how large that is shows only when the camera runs.
        var geometry = Self.stage(for: options)
        var screen: ScreenRecorder?
        if !options.cameraOnly {
            let recorder = environment.makeScreen(screenOutput)
            recorder.onStreamStopped = { [weak self, weak attempt] _ in
                Task { @MainActor in
                    guard let self, let attempt else { return }
                    await self.handleStreamStopped(attempt)
                }
            }
            recorder.onWriteFailed = { [weak self, weak attempt] _ in
                Task { @MainActor in
                    guard let self, let attempt, self.active === attempt, self.phase == .recording else { return }
                    await self.stopUnasked(attempt)
                }
            }
            recorder.onContentRect = { [weak attempt] rect in
                Task { @MainActor in
                    if let tracker = attempt?.tracker {
                        tracker.setContentRect(rect)
                    } else {
                        attempt?.contentRects.append(rect)
                    }
                }
            }
            attempt.screen = recorder
            do {
                // Nobody follows the mouse in a game, so its film takes the pointer as the game shows it.
                geometry = try await recorder.prepare(target: options.target, captureSystemAudio: options.systemAudio,
                                                      fps: options.fps, showsPointer: options.game)
            } catch {
                await abort(attempt, message: Self.describe(error, fallback: String(localized: "Ekran kaydı başlatılamadı.")))
                return
            }
            guard active === attempt else { return }
            screen = recorder
        }
        attempt.geometry = geometry

        // 5. Camera + microphone session.
        if attempt.cameraID != nil || attempt.microphoneID != nil {
            let camera: CameraRecorder
            if options.cameraOnly, case .file(let film) = screenOutput, case .file(let voice) = cameraOutput {
                camera = environment.makeFilm(film, voice)
            } else {
                camera = environment.makeCamera(cameraOutput)
            }
            camera.onDeliveryChange = { [weak self, weak attempt] media, isDelivering in
                Task { @MainActor in
                    guard let self, let attempt, self.active === attempt else { return }
                    self.deliveryChanged(media, isDelivering: isDelivering)
                }
            }
            camera.onWriteFailed = { [weak self, weak attempt] _ in
                Task { @MainActor in
                    guard let self, let attempt, self.active === attempt else { return }
                    guard attempt.options.cameraOnly else { return self.cameraFileFailed() }
                    // It is the film itself that cannot be written any more.
                    if self.phase == .recording { await self.stop() }
                }
            }
            camera.onSoundWriteFailed = { [weak self, weak attempt] _ in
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
        if options.cameraOnly {
            guard let size = attempt.cameraSize, size.width > 0, size.height > 0 else {
                await abort(attempt, message: String(localized: "Kameradan hiç görüntü alınamadı. Tekrar dene."))
                return
            }
            geometry.pixelSize = size
            attempt.geometry = geometry
        }

        // 6. Camera bubble, before T0: showing it interrupts the camera and the microphone for a moment. The camera
        // alone is shown large: whoever speaks into it wants to see what it sees.
        if let session = cameraSession {
            if options.cameraOnly {
                let proportions = geometry.pixelSize.width / geometry.pixelSize.height
                environment.overlays?.showCameraStage(session: session, proportions: proportions, over: geometry.captureRect)
            } else if !options.game {
                environment.overlays?.showCameraBubble(session: session, over: geometry.captureRect)
            }
        }

        // 7. Countdown. Over a game nothing appears that could push it out of the front.
        if options.countdown, !options.game {
            phase = .countdown(Self.countdownSeconds)
            startCountdownTicker(for: attempt)
            let proceed = await environment.overlays?.runCountdown(seconds: Self.countdownSeconds,
                                                                   over: geometry.captureRect,
                                                                   isLow: options.cameraOnly) ?? true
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
        screen?.begin(at: startTime)
        attempt.camera?.begin(at: startTime)
        if let folder = attempt.folder { keepJournal(of: attempt, in: folder, geometry: geometry, from: startTime) }
        beginActivity(staysAwake: !options.isKeeping)

        // 9. Control bar.
        phase = .recording
        status.camera = attempt.cameraSize == nil ? .off : .on
        status.microphone = attempt.microphoneID == nil ? .off : .on
        if options.game {
            environment.overlays?.showSign(coordinator: self, over: geometry.captureRect)
        } else {
            environment.overlays?.showControlBar(coordinator: self, over: geometry.captureRect)
        }
        startUpdates(for: attempt, from: startTime)
    }

    /// Writes down on the way what a crash would otherwise take along.
    private func keepJournal(of attempt: RecordingAttempt, in folder: URL, geometry: ScreenCaptureGeometry,
                             from startTime: CMTime) {
        let options = attempt.options
        let journal = RecordingJournal(folder: folder)
        // What is marked on the way belongs to what has been recorded so far.
        let marked = attempt.marks
        if options.cameraOnly || options.game {
            // A camera has no pointer and no keys, and a game keeps its own to itself: only how large the pictures are.
            let events = attempt.emptyEvents
            journal.begin(attempt.marker(for: geometry)) {
                var all = events
                all.marks = marked.all
                return all
            }
        } else {
            let tracker = environment.makeTracker(geometry.captureRect, attempt.windowID, options.keys)
            attempt.contentRects.forEach { tracker.setContentRect($0) }
            tracker.begin(atHostSeconds: CMTimeGetSeconds(startTime))
            attempt.tracker = tracker
            journal.begin(attempt.marker(for: geometry)) {
                var all = tracker.snapshot()
                all.marks = marked.all
                return all
            }
        }
        attempt.journal = journal
    }

    /// The shortcut for a moment worth finding again: notes where the recording is now. Not while it waits.
    /// When only the last seconds are kept, it makes a clip of them.
    func mark() {
        if isKeeping { return saveClip() }
        guard phase == .recording, !isPaused, let attempt = active, let startTime = attempt.startTime else { return }
        let seconds = (attempt.pauses.position(of: RecClock.now()) - startTime).seconds
        guard seconds.isFinite, seconds >= 0 else { return }
        marks = attempt.marks.add(seconds)
    }

    /// Makes a clip of what was seen and heard until now. The last seconds go on being kept. While another clip is being
    /// saved it waits for its turn.
    private func saveClip() {
        guard phase == .recording, let attempt = active, let geometry = attempt.geometry else { return }
        let moment = RecClock.now(), time = Date()
        let isHurried = attempt.lastPress.map { (moment - $0).seconds < 1 } ?? false
        attempt.lastPress = moment
        // Pressed twice to be sure: that is one clip.
        guard !isHurried else { return }
        // Every clip that waits holds what it needs in memory. A disk that does not answer any more must not fill it up.
        if let oldest = attempt.wanted.first, (moment - oldest).seconds > Double(attempt.options.replay) { return }
        let maker = ClipMaker(library: environment.store().rootURL, geometry: geometry, style: environment.style(),
                              seconds: attempt.options.replay)
        let earlier = attempt.saving
        attempt.wanted.append(moment)
        lastClip = .saving
        attempt.saving = Task { @MainActor in
            await self.makeClip(with: maker, of: attempt, until: moment, at: time, after: earlier)
            attempt.wanted.removeFirst()
            // Trying again at once is no hurry.
            if self.lastClip == .failed, attempt.wanted.isEmpty { attempt.lastPress = nil }
        }
    }

    private func makeClip(with maker: ClipMaker, of attempt: RecordingAttempt, until moment: CMTime, at time: Date,
                          after earlier: Task<Void, Never>?) async {
        let screen = attempt.screen, camera = attempt.camera
        // First of all, even before an earlier clip is done: they are gone soon.
        async let pictures = screen?.lastSeconds(before: moment)
        async let face = camera?.lastSeconds(before: moment)
        let kept = (screen: await pictures, camera: await face)
        await earlier?.value
        lastClip = .saving
        do {
            if let free = await freeSpace(), free < RecDiskSpace.critical { throw RecError.diskFull }
            let project = try await maker.make(of: kept.screen, camera: kept.camera, at: time)
            // It is there already: this only tells the list.
            environment.store().save(project)
            clips += 1
            lastClip = .saved
        } catch {
            RecLog.backend.error("Clip: \(error.localizedDescription, privacy: .public)")
            lastClip = .failed
            // The key was pressed too early. The sign says that it did not work, and a moment later it does.
            if case RecError.nothingKept = error { return }
            let text = RecError.isDiskFull(error) ? RecError.diskFull.localizedDescription
                : Self.describe(error, fallback: String(localized: "Klip kaydedilemedi."))
            showWhenInFront(RecAlert(title: String(localized: "Klip kaydedilemedi"), text: text))
        }
    }

    /// Pauses the recording, or goes on with it. Everything keeps running meanwhile; what comes is left out.
    func togglePause() {
        guard phase == .recording, !isKeeping, let attempt = active else { return }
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

    /// - cause: why it ends although the user did not want it; nil = they did, or the disk is full
    private func stop(becauseSpaceIsLow: Bool, becauseOf cause: String? = nil) async -> Project? {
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
        if attempt.options.isKeeping {
            await endKeeping(attempt, becauseOf: cause)
            return nil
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
        var events = endSession(of: attempt) ?? attempt.emptyEvents
        events.marks = attempt.marks.all
        let duration = max(0, (attempt.pauses.position(of: stopTime) - startTime).seconds)
        elapsed = duration

        let files = await attempt.closeFiles(at: stopTime)
        cameraSession = nil

        let project: Project
        /// Why the recording ends earlier than the user wanted.
        var reason = becauseSpaceIsLow ? String(localized: "Diskte yer azaldı.") : cause
        switch files.screen {
        case .success(let screenFile):
            // Events: source seconds within the recording only.
            events.trim(to: duration)
            await journal.finish(events)
            let screenSource = ScreenSource(file: RecordingFolder.screenFileName,
                                            pixelWidth: Int(screenFile.pixelSize.width),
                                            pixelHeight: Int(screenFile.pixelSize.height),
                                            scale: geometry.scale, kind: geometry.kind, title: geometry.title,
                                            hasSystemAudio: screenFile.hasAudio, game: attempt.options.game)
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
            if project.screen.game {
                showWhenInFront(alert)
            } else {
                // Once the editor is open.
                Task { _ = await environment.show(alert, 0.6) }
            }
        }
        return project
    }

    /// The film cannot go on although the user did not want it to end: what there is of it is kept.
    private func stopUnasked(_ attempt: RecordingAttempt) async {
        let cause = attempt.options.isKeeping ? String(localized: "Ekran kaydı kesildi.") : nil
        _ = await stop(becauseSpaceIsLow: false, becauseOf: cause)
    }

    /// The last seconds are not kept any more. Nothing is left of them but the clips.
    private func endKeeping(_ attempt: RecordingAttempt, becauseOf cause: String?) async {
        phase = .finishing
        _ = endSession(of: attempt)
        await attempt.saving?.value         // those that are on their way are still wanted; the last one waits for all
        cameraSession = nil
        await attempt.teardown()
        let made = clips
        active = nil
        phase = .idle
        onKeepingEnded?(made)
        guard let cause else { return }
        let text = made > 0 ? "\(cause) " + String(localized: "\(made) klip kütüphanede") + "." : cause
        showWhenInFront(RecAlert(title: String(localized: "Son saniyeler artık saklanmıyor"), text: text))
    }

    /// Nobody wants an alert in front of a game: it waits until Kadraj is in front again. The same one is shown only once.
    private func showWhenInFront(_ alert: RecAlert) {
        if !waitingAlerts.contains(alert) { waitingAlerts.append(alert) }
        if frontToken == nil {
            frontToken = NotificationCenter.default.addObserver(forName: NSApplication.didBecomeActiveNotification,
                                                                object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    guard let self else { return }
                    self.showWaitingAlerts(after: 0.3)
                }
            }
        }
        showWaitingAlerts(after: 0.6)
    }

    /// One after the other, as long as Kadraj stays in front.
    private func showWaitingAlerts(after delay: TimeInterval) {
        guard !isShowingAlerts, environment.isInFront() else { return }
        isShowingAlerts = true
        Task {
            while environment.isInFront(), let alert = waitingAlerts.first {
                _ = await environment.show(alert, delay)
                waitingAlerts.removeFirst()
            }
            isShowingAlerts = false
        }
    }

    /// Aborts. Once the recording has begun its files go to the Trash, before that there is nothing worth keeping.
    func cancel() async {
        guard let attempt = active else {
            if case .failed = phase { phase = .idle }     // dismisses the last error
            return
        }
        if phase == .finishing { return }                  // too late: the project is being saved
        if attempt.options.isKeeping, attempt.startTime != nil {
            await endKeeping(attempt, becauseOf: nil)
            return
        }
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

    #if KADRAJ_TOOLS
    /// For a look at the sign, without recording anything.
    func pretendToKeep(seconds: Int, clips: Int) {
        replay = seconds
        kept = seconds
        self.clips = clips
    }
    #endif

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
        // A recording of the camera alone ends with its camera, and that is said where it ends.
        let isAlone = attempt.options.cameraOnly
        let isCameraMissing = attempt.cameraID != nil && !project.hasCameraVideo && !isAlone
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
            switch (devices.camera == .lost && !isAlone, devices.microphone == .lost) {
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
        if media == .video, !isDelivering, active?.options.cameraOnly == true, phase == .recording {
            // Without its camera this recording has nothing more to show: it ends, and what there is of it is kept.
            status.camera = .lost
            let cause = String(localized: "Kameranın bağlantısı kesildi.")
            Task { _ = await self.stop(becauseSpaceIsLow: false, becauseOf: cause) }
            return
        }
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
        // Beside a film of the camera that file holds only the voice.
        if status.camera == .on, active?.options.cameraOnly != true { status.camera = .lost }
        if status.microphone == .on { status.microphone = .lost }
        microphoneLevel = 0
    }

    /// The system ended the screen capture (e.g. "Stop Sharing" in the menu bar).
    private func handleStreamStopped(_ attempt: RecordingAttempt) async {
        guard active === attempt else { return }
        switch phase {
        case .recording:
            await stopUnasked(attempt)       // keep what has been recorded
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
        if attempt.options.isKeeping {
            // They take no room on the disk, and every clip asks for itself.
            roomTask = Task { @MainActor [weak self] in
                while !Task.isCancelled {
                    let seconds = await attempt.screen?.secondsKept() ?? 0
                    guard let self, !Task.isCancelled else { return }
                    self.kept = min(attempt.options.replay, Int(seconds))
                    try? await Task.sleep(nanoseconds: 250_000_000)
                }
            }
            return
        }
        roomTask = Task { @MainActor [weak self] in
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
        roomTask?.cancel()
        roomTask = nil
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

    /// `staysAwake`: not while only the last seconds are kept. That may be forgotten, and the Mac may go to sleep over it.
    private func beginActivity(staysAwake: Bool) {
        endActivity()
        let options: ProcessInfo.ActivityOptions = staysAwake
            ? [.userInitiated, .idleDisplaySleepDisabled, .latencyCritical]
            : [.userInitiatedAllowingIdleSystemSleep, .latencyCritical]
        activity = ProcessInfo.processInfo.beginActivity(options: options, reason: "Kadraj ekran kaydı")
    }

    private func endActivity() {
        if let activity {
            ProcessInfo.processInfo.endActivity(activity)
        }
        activity = nil
    }

    /// Where the countdown and the bar of a recording of the camera alone appear, and what it is called. How large
    /// its pictures are is known only when the camera runs. For every other recording this is replaced by what the
    /// screen recorder says.
    private static func stage(for options: RecordingOptions) -> ScreenCaptureGeometry {
        var display = CGMainDisplayID()
        if case .display(let chosen) = options.target { display = chosen }
        let title = options.cameraName.isEmpty ? String(localized: "Kamera") : options.cameraName
        return ScreenCaptureGeometry(captureRect: CGDisplayBounds(display), pixelSize: .zero, scale: 1, title: title,
                                     kind: ScreenSource.cameraKind)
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
    /// The latest clip of the last seconds. It waits for those before it, and may be done by now.
    var saving: Task<Void, Never>?
    /// When the key was pressed for the clips that are not saved yet.
    var wanted: [CMTime] = []
    /// When it was pressed last, whether there was a clip or not.
    var lastPress: CMTime?
    let marks = RecMarks()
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
        let points = captureSize
        return RecordingMarker(id: id, createdAt: createdAt, kind: geometry.kind, title: geometry.title,
                               scale: geometry.scale,
                               pixelWidth: Int(geometry.pixelSize.width), pixelHeight: Int(geometry.pixelSize.height),
                               pointWidth: Double(points.width), pointHeight: Double(points.height),
                               systemAudio: options.systemAudio && !options.cameraOnly,
                               camera: cameraID != nil && !options.cameraOnly, microphone: microphoneID != nil,
                               game: options.game ? true : nil)
    }

    /// What the places of the pointer are measured in: the recorded area in points, or the pictures of the camera.
    private var captureSize: CGSize {
        guard let geometry else { return .zero }
        return options.cameraOnly ? geometry.pixelSize : geometry.captureRect.size
    }

    /// No pointer, no clicks, no keys.
    var emptyEvents: RecordingEvents {
        RecordingEvents(captureWidth: Double(captureSize.width), captureHeight: Double(captureSize.height))
    }

    /// Stops the recorders and finalizes both files at the same time.
    func closeFiles(at stopTime: CMTime) async -> (screen: Result<ScreenFile, Error>, camera: Result<CameraFile?, Error>) {
        let screen = self.screen, camera = self.camera
        if options.cameraOnly {
            // The film of the camera is what the screen's is otherwise, and the voice beside it what the camera's is.
            let film = await Self.closing { () -> CameraFile in
                guard let camera else { throw RecError.notRecording }
                return try await camera.finish(stoppingAt: stopTime)
            }
            switch film {
            case .success(let file):
                guard file.hasVideo else { return (.failure(RecError.noScreenFrames), .success(nil)) }
                let voice: CameraFile? = file.hasAudio ? (hasVideo: false, hasAudio: true, pixelSize: CGSize.zero) : nil
                return (.success((hasAudio: false, pixelSize: file.pixelSize)), .success(voice))
            case .failure(let error):
                return (.failure(error), .success(nil))
            }
        }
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

    /// Stops the recorders and deletes the attempt's folder. Only for attempts that have not begun to record, or that
    /// have kept nothing but the last seconds.
    func teardown() async {
        guard startTime == nil || options.isKeeping else { return }
        await screen?.cancel()
        await camera?.cancel()
        if let folder {
            try? FileManager.default.removeItem(at: folder)
        }
    }
}

/// The moments that the user marks while a recording runs, seconds of the recording. The journal reads them from a
/// queue of its own.
final class RecMarks: Sendable {
    private let times = OSAllocatedUnfairLock(initialState: [Double]())

    /// Returns how many there are now.
    func add(_ seconds: Double) -> Int {
        times.withLock { all in
            all.append(seconds)
            return all.count
        }
    }

    var all: [Double] { times.withLock { $0 } }
}
