import Foundation
import AVFoundation
import Observation
import SwiftUI
import AppKit

enum EditorSelection: Hashable {
    case clip(UUID)
    case zoom(UUID)
    case mask(UUID)
    case layout(UUID)
}

/// State + actions of one editor window. Every project mutation goes through `update(_:_:)`,
/// which registers undo, saves project.json (debounced) and refreshes the preview
/// (full composition rebuild only when clips, audio or the canvas size changed; otherwise only the video composition).
///
/// Implementation notes
/// - `currentTime` is always expressed in the OUTPUT time of the *current* `project`. The player may briefly
///   still show an older composition (while a rebuild is in flight); all player times are converted through
///   source time (`playerTime(forOutput:)` / `outputTime(forPlayer:)`), so the playhead never jumps.
/// - Preview refreshes are coalesced: at most one rebuild is in flight and the latest project state wins.
///   Clip / aspect changes rebuild the composition; style / zoom / mask / layout / cursor / camera changes only swap
///   the video composition; volume changes only swap the audio mix.
@MainActor
@Observable
final class EditorViewModel {
    private(set) var project: Project
    /// What was recorded, and what is said in it: that can come in while the editor is open.
    private(set) var events: RecordingEvents
    let folder: URL
    let player = AVPlayer()

    /// Playhead, OUTPUT seconds
    var currentTime: Double = 0
    var isPlaying: Bool = false {
        didSet { if isPlaying != oldValue { previewModeMayHaveChanged() } }
    }
    var selection: EditorSelection? {
        didSet {
            guard selection != oldValue else { return }
            if selection != nil { marked = nil }
            previewModeMayHaveChanged()
        }
    }
    /// What is chosen in the text. It and `selection` exclude each other: the Delete key has to mean one of them.
    var marked: ItemRange? {
        get { markedRange }
        set {
            let count = speech.spoken?.items.count ?? 0
            let range: ItemRange? = newValue.flatMap { $0.first >= 0 && $0.last < count ? $0 : nil }
            guard range != markedRange else { return }
            markedRange = range
            if range != nil, selection != nil { selection = nil }
            // Whoever goes on to other words has finished with these.
            if let correction = speech.correction, correction.words != markedWords { finishCorrecting() }
        }
    }
    /// The frame that is drawn while the recording is being cropped, in fractions of it; nil = not cropping.
    /// Nothing is changed before `applyCrop()`. The preview shows the whole recording meanwhile.
    var cropFrame: CGRect? {
        didSet { if (cropFrame == nil) != (oldValue == nil) { previewModeMayHaveChanged() } }
    }
    /// Width / height that the frame keeps, both of them fractions. nil: any shape.
    private(set) var cropRatio: Double?
    /// The frame is for the face, in a film that shows it together with everything else.
    private(set) var isChoosingFace = false
    /// Where the camera seems to be in the recording, while the frame for it is open. nil: not found, or not yet.
    private(set) var foundFace: CGRect?
    /// Looks for it.
    private var looking: Task<CGRect?, Never>?
    /// The mouse holds the frame.
    @ObservationIgnored private var isFrameHeld = false
    var isLoading: Bool = true
    var loadError: String?
    /// Parts of the recording in which nothing happens.
    let idle: IdleFinder
    /// How long nobody has to speak for a pause of the voice (seconds), see IdleRules. No part of the project.
    var shortestPause = IdleRules.standardPause
    /// The text of the recording: how it is made, and what of it the video has.
    @ObservationIgnored private(set) lazy var speech: Transcription = Transcription(self)
    /// Has titles, a description and chapters made from it.
    let videoTextsWriter = InsVideoTextsWriter()
    /// Horizontal timeline zoom, pixels per OUTPUT second
    var pixelsPerSecond: Double = 80
    /// The page of the settings panel that is open.
    var inspectorTab: InsTab = .background
    /// The page of its tab "Yazı" that is open once there is a text.
    var textSection: TextSection = .text

    /// Non-fatal preview problem (a rebuild after an edit failed); the last good preview stays visible.
    private(set) var previewIssue: String?

    /// Why the project could not be saved: for the user, who is told once (the view then sets this back to nil)
    /// and not again at every further attempt that fails.
    var saveIssue: String?
    /// The recording was moved to the Trash: the window closes and nothing is saved any more.
    private(set) var isDeleted = false

    /// Frame rate of the editor preview composition (also the frame-step size).
    nonisolated static let previewFPS = 30
    /// How long the preview shows a picture.
    nonisolated static let previewFrame = 1 / Double(previewFPS)
    /// Edits with the same action name closer together than this collapse into one undo step, like all those of a drag.
    nonisolated static let undoCoalescingInterval: TimeInterval = 0.6
    nonisolated static let minimumZoomLength = 0.3
    nonisolated static let newZoomLength = 2.0
    nonisolated static let minimumClipLength = 0.1
    nonisolated static let minimumMaskLength = 0.1
    nonisolated static let newMaskLength = 3.0
    nonisolated static let minimumLayoutLength = 0.3
    nonisolated static let newLayoutLength = 4.0
    /// Fractions of the recording
    nonisolated static let smallestMask = 0.01
    nonisolated static let smallestCrop = 0.05
    /// Where the face is in most streams, for a start.
    nonisolated static let usualFace = CGRect(x: 0, y: 0.7, width: 0.3, height: 0.3)
    nonisolated static let speedRange: ClosedRange<Double> = 0.25...4
    nonisolated static let zoomScaleRange: ClosedRange<Double> = 1.1...5

    // MARK: - Private state

    /// Bumped on every undo-stack change so `canUndo` / `canRedo` / titles stay observable.
    private var undoRevision = 0
    /// See `marked`.
    private var markedRange: ItemRange?
    /// The project in which somebody has chosen what is shown of the recording, see `Arrangement.keepFilled`.
    @ObservationIgnored private var chosen: Project
    /// Counts the texts that have come in: a correction only means something in the text that it was made for.
    @ObservationIgnored private var textRevision = 0

    @ObservationIgnored private let store: ProjectStore
    @ObservationIgnored private let undoManager = UndoManager()
    @ObservationIgnored private var lastUndoActionName: String?
    @ObservationIgnored private var lastUndoTimestamp: TimeInterval = 0
    @ObservationIgnored private var isDragging = false
    /// The self-test has no mouse.
    @ObservationIgnored var isMouseDown: @MainActor () -> Bool = { NSEvent.pressedMouseButtons & 1 != 0 }

    @ObservationIgnored private var built: BuiltComposition?
    /// The project state the player item currently reflects (composition + video composition + audio mix).
    @ObservationIgnored private var installedProject: Project?
    /// The `textRevision` of the subtitles in it
    @ObservationIgnored private var installedText = 0
    @ObservationIgnored private var installedRenderSize: CGSize = .zero
    @ObservationIgnored private var loadInFlight = false
    @ObservationIgnored private var syncTask: Task<Void, Never>?
    @ObservationIgnored private var syncRequested = false

    @ObservationIgnored private var saveTask: Task<Void, Never>?
    @ObservationIgnored private var hasUnsavedChanges = false
    @ObservationIgnored private var lastSaveFailed = false
    /// See `willClose`.
    @ObservationIgnored private var isClosed = false
    /// See `holdVersion`.
    @ObservationIgnored private var versionLock: VersionLock?
    /// What was typed into the field with the name and has not been confirmed yet
    @ObservationIgnored var typedName: String?
    /// The window is gone, but its changes could not be saved. The self-test has nobody to ask.
    @ObservationIgnored var tellUnsaved: @MainActor (EditorViewModel, Error) -> Void = { UnsavedChanges.ask($0, $1) }

    @ObservationIgnored private var seekInFlight = false
    /// Set by the preview. A new version of the video has nothing to show at first: until it does (false), what can be
    /// seen now has to stay (true).
    @ObservationIgnored var holdPicture: ((Bool) -> Void)?
    @ObservationIgnored private var pendingSeek: Double?
    @ObservationIgnored private var seekGeneration = 0
    /// How often the playhead was sent somewhere, or off: the text wants to know whether it was the last one to do that.
    @ObservationIgnored private(set) var seeks = 0

    private let observers = EditorPlayerObservers()

    init(project: Project, store: ProjectStore? = nil) {
        let store = store ?? ProjectStore.shared
        self.store = store
        let tidy = Self.normalized(project, fallback: project)
        self.project = tidy
        self.chosen = tidy
        let folder = store.folder(for: project), events = store.events(for: project)
        self.folder = folder
        self.events = events
        self.idle = IdleFinder(folder: folder, events: events)
        undoManager.groupsByEvent = false
        undoManager.levelsOfUndo = 200
        player.actionAtItemEnd = .pause
        // Local files only: start immediately instead of waiting to "minimize stalling".
        player.automaticallyWaitsToMinimizeStalling = false
        observers.player = player
        // Quitting does not wait for the delayed save.
        observers.quitToken = NotificationCenter.default.addObserver(
            forName: NSApplication.willTerminateNotification, object: nil, queue: nil
        ) { [weak self] _ in
            MainActor.assumeIsolated { _ = self?.saveEverything() }
        }
        store.editors.add(self)
        holdVersion()
    }

    deinit {
        observers.invalidate()
    }

    var timeMap: TimeMap { project.timeMap }
    var outputDuration: Double { project.outputDuration }

    var selectedClip: ClipSegment? {
        guard case .clip(let id)? = selection else { return nil }
        return project.clips.first { $0.id == id }
    }

    var selectedZoom: ZoomSegment? {
        guard case .zoom(let id)? = selection else { return nil }
        return project.zooms.first { $0.id == id }
    }

    var selectedMask: MaskSegment? {
        guard case .mask(let id)? = selection else { return nil }
        return project.masks.first { $0.id == id }
    }

    var selectedLayout: LayoutSegment? {
        guard case .layout(let id)? = selection else { return nil }
        return project.layouts.first { $0.id == id }
    }

    var canUndo: Bool {
        _ = undoRevision
        return undoManager.canUndo
    }

    var canRedo: Bool {
        _ = undoRevision
        return undoManager.canRedo
    }

    /// "Geri Al: Böl" — for tooltips / menus.
    var undoActionTitle: String {
        _ = undoRevision
        let name = undoManager.canUndo ? undoManager.undoActionName : ""
        return name.isEmpty ? String(localized: "Geri Al") : String(localized: "Geri Al: \(name)")
    }

    /// "Yinele: Böl" — for tooltips / menus.
    var redoActionTitle: String {
        _ = undoRevision
        let name = undoManager.canRedo ? undoManager.redoActionName : ""
        return name.isEmpty ? String(localized: "Yinele") : String(localized: "Yinele: \(name)")
    }

    /// Canvas size used for preview rendering (long side ~1600px, same aspect as export)
    var previewRenderSize: CGSize { Self.renderSize(for: previewProject) }

    /// The selected manual-focus zoom while playback is paused. The preview then shows the full, unzoomed
    /// canvas, so PreviewView can draw the focus point / zoom viewport on it and let the user move it.
    var focusEditingZoom: ZoomSegment? {
        guard !isPlaying, !isCropping, let zoom = selectedZoom, case .manual = zoom.focus else { return nil }
        return zoom
    }

    /// The selected mask while playback is paused: it can be moved and resized in the preview, which is not zoomed then.
    var editedMask: MaskSegment? { isPlaying || isCropping ? nil : selectedMask }

    var isCropping: Bool { cropFrame != nil }

    /// The camera's bubble can be moved in the preview, unless something else there takes the mouse.
    var canMoveBubble: Bool { !isPlaying && !isCropping && !isLoading && project.hasCameraVideo && focusEditingZoom == nil }

    /// SOURCE time of the picture that a paused player shows: the last one before the playhead, also at the very end.
    var shownSource: Double {
        let fps = Double(Self.previewFPS)
        // Seeking rounds to 1/6000 s.
        let picture = (currentTime * fps + fps / 12_000).rounded(.down) / fps
        return timeMap.sourceTime(atOutput: min(picture, max(0, outputDuration - 0.001)))
    }

    /// True when the clip under the playhead can be split there (not within 0.1 s of its edges).
    var canSplitAtPlayhead: Bool { splitPoint(atOutput: currentTime) != nil }

    /// True when `deleteSelection()` would remove something, or put words back.
    var canDeleteSelection: Bool {
        // Whoever writes other words for them does not want to lose them.
        if marked != nil { return speech.correction == nil }
        switch selection {
        case .clip(let id)?:
            return project.clips.count > 1 && project.clips.contains { $0.id == id }
        case .zoom(let id)?:
            return project.zooms.contains { $0.id == id }
        case .mask(let id)?:
            return project.masks.contains { $0.id == id }
        case .layout(let id)?:
            return project.layouts.contains { $0.id == id }
        case nil:
            return false
        }
    }

    // MARK: - Loading

    /// Builds the composition and attaches it to the player. Call once from the view's .task.
    func load() async {
        isClosed = false        // a window that was closed may be shown again
        holdVersion()
        startObservingTime()
        guard built == nil, !loadInFlight else { return }
        loadInFlight = true
        defer { loadInFlight = false }
        isLoading = true
        loadError = nil

        let screenURL = folder.appendingPathComponent(project.screen.file)
        guard FileManager.default.fileExists(atPath: screenURL.path) else {
            loadError = String(localized: "Ekran kaydı dosyası (\(project.screen.file)) bulunamadı. Proje klasörü taşınmış ya da silinmiş olabilir.")
            isLoading = false
            return
        }
        guard project.outputDuration > 0 else {
            loadError = String(localized: "Bu kayıtta oynatılabilir bir bölüm yok.")
            isLoading = false
            return
        }

        let snapshot = previewProject, text = textRevision
        let size = Self.renderSize(for: snapshot)
        do {
            let result = try await CompositionBuilder.build(project: snapshot, events: events, folder: folder,
                                                            renderSize: size, fps: Self.previewFPS)
            install(result, snapshot: snapshot, text: text, renderSize: size)
            isLoading = false
            // Edits made while loading (timeline / inspector are usable meanwhile).
            requestPreviewSync()
        } catch {
            // The view disappeared while loading: stay in the loading state, the next .task retries.
            if error is CancellationError || Task.isCancelled { return }
            loadError = String(localized: "Önizleme hazırlanamadı: \(error.localizedDescription)")
            isLoading = false
        }
    }

    /// As long as a version that Claude has made is open here, Claude leaves it alone, see Versions. What was changed in
    /// it until now counts: neither the library nor a window that was closed has heard of that.
    private func holdVersion() {
        guard versionLock == nil, let lock = VersionLock(folder: folder) else { return }
        versionLock = lock
        guard !hasUnsavedChanges, let saved = ProjectStore.read(folder.appendingPathComponent(Project.fileName)) else { return }
        let latest = Self.normalized(saved, fallback: saved)
        guard latest != project else { return }
        project = latest
        chosen = latest
        currentTime = clampOutput(currentTime)
        validateSelection()
        requestPreviewSync()
    }

    // MARK: - Mutation, undo / redo

    /// The only way to mutate the project. actionName is shown in Edit > Undo.
    /// `coalesce`: quick successive edits with the same name become one undo step — right for slider and
    /// drag edits, wrong for one-shot actions (two quick splits are two steps), which pass `false`.
    func update(_ actionName: LocalizedStringResource, coalesce: Bool = true, _ change: (inout Project) -> Void) {
        let old = project
        var candidate = old
        change(&candidate)
        Self.markChangedZooms(in: &candidate, comparedTo: old)
        let isChosen = candidate.crop != old.crop
        candidate = Self.normalized(candidate, fallback: old, chosen: chosen)
        guard candidate != old else { return }
        registerUndo(restoring: old, actionName: String(localized: actionName), coalesce: coalesce)
        if isChosen || !Arrangement.isFilled(chosen) { chosen = candidate }
        commit(candidate, previous: old)
    }

    /// An automatic zoom that somebody changes is theirs from then on: making the automatic ones anew leaves it alone.
    private static func markChangedZooms(in project: inout Project, comparedTo old: Project) {
        guard project.zooms != old.zooms else { return }
        for i in project.zooms.indices where project.zooms[i].isAuto {
            let zoom = project.zooms[i]
            if let before = old.zooms.first(where: { $0.id == zoom.id }), before != zoom { project.zooms[i].isAuto = false }
        }
    }

    /// Whoever goes back or forth has finished writing. Otherwise the field would bring back later what goes away now.
    func undo() {
        finishCorrecting()
        guard undoManager.canUndo else { return }
        lastUndoActionName = nil
        undoManager.undo()
        undoRevision &+= 1
    }

    func redo() {
        finishCorrecting()
        guard undoManager.canRedo else { return }
        lastUndoActionName = nil
        undoManager.redo()
        undoRevision &+= 1
    }

    /// The mouse begins to change something. Until `endDrag()` all of it is one undo step, however long the mouse rests.
    func beginDrag() {
        guard isMouseDown() else { return }
        isDragging = true
        // A slider may have sent its first change already.
        if ProcessInfo.processInfo.systemUptime - lastUndoTimestamp >= Self.undoCoalescingInterval { lastUndoActionName = nil }
    }

    func endDrag() { isDragging = false }

    /// Something is being changed with the mouse right now. SwiftUI does not tell when it gives up a gesture, but then
    /// the button is not pressed any more.
    var isHeld: Bool { isDragging && isMouseDown() }

    func rename(_ name: String) {
        let trimmed = String(name.trimmingCharacters(in: .whitespacesAndNewlines).prefix(160))
        guard !trimmed.isEmpty, trimmed != project.name else { return }
        update("Yeniden Adlandır", coalesce: false) { $0.name = trimmed }
    }

    /// Takes the name that was typed, confirmed or not.
    func finishNaming() {
        guard let name = typedName else { return }
        typedName = nil
        rename(name)
    }

    // MARK: - Playback

    func togglePlay() {
        if isPlaying { pause() } else { play() }
    }

    func play() {
        guard player.currentItem != nil, outputDuration > 0 else { return }
        cancelCropping()
        let halfFrame = 0.5 / Double(Self.previewFPS)
        var atEnd = currentTime >= outputDuration - halfFrame
        if !atEnd, !seekInFlight, pendingSeek == nil, let item = player.currentItem {
            let now = item.currentTime(), end = item.duration
            if now.isNumeric, end.isNumeric, now.seconds >= end.seconds - halfFrame { atEnd = true }
        }
        if atEnd { seek(toOutput: 0) }
        seeks &+= 1
        player.play()
        isPlaying = true
    }

    func pause() {
        player.pause()
        isPlaying = false
        guard player.currentItem != nil, !seekInFlight, pendingSeek == nil else { return }
        let now = player.currentTime()
        // Seek exactly there: the paused picture can otherwise be a frame ahead of the reported time,
        // and edits at the playhead (split, add zoom) must act on the frame the user is looking at.
        if now.isNumeric { seek(toOutput: outputTime(forPlayer: now.seconds)) }
    }

    /// OUTPUT seconds, clamped. Frame-accurate.
    func seek(toOutput t: Double) {
        let target = clampOutput(t)
        seeks &+= 1
        currentTime = target
        guard player.currentItem != nil else { return }
        enqueueSeek(toPlayerTime: playerTime(forOutput: target))
    }

    func stepFrame(forward: Bool) {
        if isPlaying { pause() }
        let fps = Double(Self.previewFPS)
        let position = currentTime * fps
        let frame = forward ? (position + 1e-6).rounded(.down) + 1 : (position - 1e-6).rounded(.up) - 1
        seek(toOutput: frame / fps)
    }

    // MARK: - Clips (cut / trim / speed)

    func splitAtPlayhead() {
        guard let point = splitPoint(atOutput: currentTime) else {
            NSSound.beep()
            return
        }
        let clipID = point.clip.id
        let cut = point.source
        update("Böl", coalesce: false) { p in
            guard let i = p.clips.firstIndex(where: { $0.id == clipID }) else { return }
            var left = p.clips[i]
            let right = ClipSegment(sourceStart: cut, sourceEnd: left.sourceEnd, speed: left.speed)
            left.sourceEnd = cut
            p.clips.replaceSubrange(i...i, with: [left, right])
        }
    }

    func deleteClip(id: UUID) {
        guard project.clips.contains(where: { $0.id == id }) else { return }
        guard project.clips.count > 1 else {
            NSSound.beep()   // the last remaining clip can't be deleted
            return
        }
        update("Klibi Sil", coalesce: false) { $0.clips.removeAll { $0.id == id } }
    }

    func setSpeed(_ speed: Double, clipID: UUID) {
        guard speed.isFinite else { return }
        let value = min(max(speed, Self.speedRange.lowerBound), Self.speedRange.upperBound)
        update("Hızı Değiştir") { p in
            guard let i = p.clips.firstIndex(where: { $0.id == clipID }) else { return }
            p.clips[i].speed = value
        }
    }

    /// New source bounds for a clip (validated: min length 0.1s, no overlap with neighbours, within 0...duration)
    func trimClip(id: UUID, sourceStart: Double, sourceEnd: Double) {
        guard sourceStart.isFinite, sourceEnd.isFinite,
              let i = project.clips.firstIndex(where: { $0.id == id }) else { return }
        let clips = project.clips
        let clip = clips[i]
        let minLength = Self.minimumClipLength
        let lower = i > 0 ? clips[i - 1].sourceEnd : 0
        let upper = i + 1 < clips.count ? clips[i + 1].sourceStart : project.duration
        let startMoved = abs(sourceStart - clip.sourceStart) > 1e-9
        let endMoved = abs(sourceEnd - clip.sourceEnd) > 1e-9
        guard startMoved || endMoved else { return }

        var start = clip.sourceStart
        var end = clip.sourceEnd
        if startMoved && endMoved {
            start = Self.clamp(sourceStart, lower, upper - minLength)
            end = Self.clamp(sourceEnd, start + minLength, upper)
        } else if startMoved {
            start = Self.clamp(sourceStart, lower, end - minLength)
        } else {
            end = Self.clamp(sourceEnd, start + minLength, upper)
        }
        guard end > start else { return }
        update("Kırp") { p in
            guard let j = p.clips.firstIndex(where: { $0.id == id }) else { return }
            p.clips[j].sourceStart = start
            p.clips[j].sourceEnd = end
        }
    }

    // MARK: - Zooms

    /// Where a new zoom would lie, OUTPUT seconds; also for the hint in the timeline.
    func newZoomRange(atOutput t: Double) -> ClosedRange<Double> {
        newRange(atOutput: t, length: Self.newZoomLength, kept: Self.newZoomLength, shortest: Self.minimumZoomLength,
                 beside: project.zooms.map { ($0.start, $0.end) })
    }

    /// From there on; earlier only if there were less than `kept` until the end of the video. Others of its kind are
    /// only covered if there is no room beside them.
    private func newRange(atOutput t: Double, length: Double, kept: Double, shortest: Double,
                          beside others: [(start: Double, end: Double)]) -> ClosedRange<Double> {
        let total = outputDuration, map = timeMap
        let time = Self.clamp(t.isFinite ? t : 0, 0, total)
        var start = max(0, min(time, total - kept)), end = min(start + length, total)
        let asked = map.sourceTime(atOutput: time), first = map.sourceTime(atOutput: start)
        var previous = first, next = Double.infinity
        for other in others {
            if other.start > asked + 1e-6 {
                next = min(next, other.start)
            } else if other.end > asked + 1e-6 {
                return start...end      // inside of another one
            } else {
                previous = max(previous, other.end)
            }
        }
        let last = map.sourceEndTime(atOutput: end)
        guard min(next, last) - previous >= shortest else { return start...end }
        if previous > first { start = map.nearestOutputTime(atSource: previous) }
        if next < last { end = map.nearestOutputTime(atSource: next) }
        return start...max(start, end)
    }

    /// Adds a zoom (default scale from settings) and selects it.
    func addZoom(atOutput t: Double) {
        guard outputDuration > 0 else { return }
        let range = newZoomRange(atOutput: t), map = timeMap
        let start = map.sourceTime(atOutput: range.lowerBound), end = map.sourceEndTime(atOutput: range.upperBound)
        // Without a pointer to follow, the middle; in what a camera has seen a little above it, where faces are.
        var focus = ZoomFocus.followCursor
        if !project.screen.hasPointer { focus = .manual(x: 0.5, y: project.screen.isCamera ? 0.42 : 0.5) }
        let zoom = ZoomSegment(start: start, end: max(end, start + Self.minimumZoomLength),
                               scale: project.zoomSettings.defaultScale, focus: focus, isAuto: false)
        update("Zoom Ekle", coalesce: false) { $0.zooms.append(zoom) }
        if project.zooms.contains(where: { $0.id == zoom.id }) {
            selection = .zoom(zoom.id)
        }
    }

    func updateZoom(_ zoom: ZoomSegment) {
        guard project.zooms.contains(where: { $0.id == zoom.id }) else { return }
        update("Zoomu Düzenle") { p in
            guard let i = p.zooms.firstIndex(where: { $0.id == zoom.id }) else { return }
            p.zooms[i] = zoom
        }
    }

    /// Where a zoom looks that has just got a fixed focus: the middle of what is shown.
    var newManualFocus: ZoomFocus { .manual(x: Double(project.shownArea.midX), y: Double(project.shownArea.midY)) }

    func deleteZoom(id: UUID) {
        guard project.zooms.contains(where: { $0.id == id }) else { return }
        update("Zoomu Sil", coalesce: false) { $0.zooms.removeAll { $0.id == id } }
    }

    /// Replaces auto zooms (isAuto == true) with freshly generated ones; keeps manual zooms.
    func regenerateAutoZooms() {
        let generated = AutoZoom.generate(from: events, duration: project.duration,
                                          scale: project.zoomSettings.defaultScale)
        update("Otomatik Zoomları Yenile", coalesce: false) { p in
            let manual = p.zooms.filter { !$0.isAuto }
            // Manual zooms win: drop generated ones that would overlap them.
            let fresh = generated
                .filter { g in !manual.contains { m in m.start < g.end && g.start < m.end } }
                .map { z -> ZoomSegment in
                    var z = z
                    z.isAuto = true
                    return z
                }
            p.zooms = manual + fresh
        }
    }

    func removeAllZooms() {
        update("Tüm Zoomları Kaldır", coalesce: false) { $0.zooms.removeAll() }
    }

    // MARK: - Masks

    /// Where a new mask would lie, OUTPUT seconds; also for the hint in the timeline.
    func newMaskRange(atOutput t: Double) -> ClosedRange<Double> {
        let length = min(Self.newMaskLength, outputDuration)
        let start = Self.clamp(t.isFinite ? t : 0, 0, outputDuration - length)
        return start...start + length
    }

    /// Adds a mask in the middle of the picture and selects it.
    func addMask(atOutput t: Double) {
        guard outputDuration > 0, !isCropping else { return }
        let range = newMaskRange(atOutput: t)
        let map = timeMap, shown = project.shownArea
        let size = CGSize(width: shown.width * 0.3, height: shown.height * 0.2)
        // One picture earlier: a paused player shows the last one BEFORE the playhead, and an export at 60 fps has one
        // more in between. What somebody wants to hide is on them too.
        let mask = MaskSegment(start: map.sourceTime(atOutput: max(0, range.lowerBound - Self.previewFrame)),
                               end: map.sourceEndTime(atOutput: range.upperBound),
                               x: shown.midX - size.width / 2, y: shown.midY - size.height / 2,
                               width: size.width, height: size.height)
        update("Maske Ekle", coalesce: false) { $0.masks.append(mask) }
        selectMask(id: mask.id)
    }

    /// Also brings the playhead to where the mask can be seen.
    func selectMask(id: UUID) {
        guard let mask = project.masks.first(where: { $0.id == id }) else { return }
        let map = timeMap, source = map.sourceTime(atOutput: currentTime)
        if !isPlaying, source < mask.start || source >= mask.end - 0.001 {
            let start = map.nearestOutputTime(atSource: mask.start), end = map.nearestOutputTime(atSource: mask.end)
            seek(toOutput: min(start + Self.previewFrame, max(start, end - 0.001)))
        }
        selection = .mask(id)
    }

    func updateMask(id: UUID, coalesce: Bool = true, _ change: (inout MaskSegment) -> Void) {
        guard project.masks.contains(where: { $0.id == id }) else { return }
        update("Maskeyi Düzenle", coalesce: coalesce) { p in
            guard let i = p.masks.firstIndex(where: { $0.id == id }) else { return }
            change(&p.masks[i])
        }
    }

    func deleteMask(id: UUID) {
        guard project.masks.contains(where: { $0.id == id }) else { return }
        update("Maskeyi Sil", coalesce: false) { $0.masks.removeAll { $0.id == id } }
    }

    // MARK: - Layouts

    /// What the controls for the layout change: the selected part, or without one the look of all the rest.
    var editedLayout: any CameraPlacement {
        if let selectedLayout { return selectedLayout }
        return project.cameraStyle
    }

    func changeLayout(_ actionName: LocalizedStringResource, coalesce: Bool = true,
                      _ change: (inout any CameraPlacement) -> Void) {
        let selected = selectedLayout?.id
        update(actionName, coalesce: coalesce) { p in
            if let selected {
                guard let i = p.layouts.firstIndex(where: { $0.id == selected }) else { return }
                p.layouts[i].edit(change)
            } else {
                p.cameraStyle.edit(change)
            }
        }
    }

    /// Where a new one would lie, OUTPUT seconds; also for the hint in the timeline.
    func newLayoutRange(atOutput t: Double) -> ClosedRange<Double> {
        newRange(atOutput: t, length: Self.newLayoutLength, kept: 1, shortest: Self.minimumLayoutLength,
                 beside: project.layouts.map { ($0.start, $0.end) })
    }

    /// It begins with something else than what is there now: beside the screen, or only the camera.
    func addLayout(atOutput t: Double) {
        guard outputDuration > 0, !isCropping else { return }
        guard project.hasCameraVideo else {
            NSSound.beep()
            return
        }
        let range = newLayoutRange(atOutput: t), map = timeMap
        let start = map.sourceTime(atOutput: range.lowerBound)
        var now: any CameraPlacement = project.cameraStyle
        if let there = LayoutTimeline.part(in: project, at: start) { now = there }
        var part = now.like(now.kind == .split ? .camera : .split, isWide: Arrangement.isWide(project))
        part.start = start
        part.end = max(map.sourceEndTime(atOutput: range.upperBound), start + Self.minimumLayoutLength)
        update("Görünüm Ekle", coalesce: false) { $0.layouts.append(part) }
        selectLayout(id: part.id)
    }

    /// Also brings the playhead to where nothing moves any more.
    func selectLayout(id: UUID) {
        guard let part = project.layouts.first(where: { $0.id == id }) else { return }
        let map = timeMap
        let start = map.nearestOutputTime(atSource: part.start), end = map.nearestOutputTime(atSource: part.end)
        let transition = project.cameraStyle.transition
        let change = transition.isFinite ? Self.clamp(transition, 0, 5) : 0.6
        // A paused player shows the last picture BEFORE the playhead.
        let complete = max(start, min(start + change + Self.previewFrame, end - 0.001))
        if !isPlaying, currentTime < complete || currentTime >= end { seek(toOutput: complete) }
        selection = .layout(id)
    }

    /// What is changed from now on is the layout that can be seen.
    func selectLayoutHere() {
        if let part = LayoutTimeline.part(in: project, at: shownSource) {
            selection = .layout(part.id)
        } else if selectedLayout != nil {
            selection = nil
        }
    }

    func updateLayout(id: UUID, coalesce: Bool = true, _ change: (inout LayoutSegment) -> Void) {
        guard project.layouts.contains(where: { $0.id == id }) else { return }
        update("Görünümü Düzenle", coalesce: coalesce) { p in
            guard let i = p.layouts.firstIndex(where: { $0.id == id }) else { return }
            change(&p.layouts[i])
        }
    }

    func deleteLayout(id: UUID) {
        guard project.layouts.contains(where: { $0.id == id }) else { return }
        update("Görünümü Sil", coalesce: false) { $0.layouts.removeAll { $0.id == id } }
    }

    /// Puts the middle of the bubble there (pixels of the preview's canvas, from the TOP left), or to the edge or the
    /// middle if that is closer than `reach`.
    func moveBubble(to middle: CGPoint, reach: CGFloat) {
        let margin = project.cameraStyle.margin, canvas = previewRenderSize
        changeLayout("Kamera konumu") {
            $0.bubblePlace = Arrangement.place($0, margin: margin, middle: middle, canvas: canvas, reach: reach)
        }
    }

    func setAspect(_ aspect: AspectRatio) {
        update("En boy oranı", coalesce: false) { Arrangement.setAspect(&$0, aspect) }
    }

    // MARK: - Crop

    func beginCropping() {
        guard !isCropping, !isLoading, loadError == nil else { return }
        if isPlaying { pause() }
        setFrame(project.shownArea, isFilling: Arrangement.isFilled(project))
    }

    /// Takes what is in the frame: as what is kept, or as the place of the face.
    func applyCrop() {
        guard let frame = cropFrame else { return }
        let isFace = isChoosingFace
        cancelCropping()
        if isFace {
            setFace(frame)
        } else {
            update("Görüntüyü Kırp", coalesce: false) { Arrangement.setCrop(&$0, CropArea(frame)) }
        }
    }

    func cancelCropping() {
        guard isCropping else { return }
        cropFrame = nil
        cropRatio = nil
        isChoosingFace = false
        isFrameHeld = false
        stopLooking()
    }

    /// The recording has a place in the video whose shape the frame can keep, so that nothing is left free beside it.
    var canFrameFill: Bool { isCropping && !isChoosingFace && Arrangement.placeAspect(project) != nil }

    /// The frame has the shape of that place from now on, or any shape again.
    func fillWithFrame(_ isFilling: Bool) {
        if let cropFrame { setFrame(cropFrame, isFilling: isFilling) }
    }

    private func setFrame(_ area: CGRect, isFilling: Bool) {
        guard isFilling, let place = Arrangement.placeAspect(project) else {
            cropRatio = nil
            cropFrame = area
            return
        }
        let frame = Arrangement.largest(project, in: area, aspect: place)
        cropRatio = Double(frame.width / frame.height)
        cropFrame = frame
    }

    /// The video or its camera has got another shape while the frame is open: if it fills its place, it goes on doing so.
    /// - old: the project before that
    private func followPlace(_ old: Project) {
        guard let cropFrame, cropRatio != nil, let was = Arrangement.placeAspect(old) else { return }
        guard let place = Arrangement.placeAspect(project) else {
            cropRatio = nil
            return
        }
        guard abs(was - place) >= 1e-9 else { return }
        setFrame(Arrangement.reshaped(project, cropFrame, from: was, to: place), isFilling: true)
    }

    /// Where the frame is as long as nobody touches it.
    private var untouchedFrame: CGRect {
        if isChoosingFace { return foundFace ?? Self.usualFace }
        guard cropRatio != nil, let place = Arrangement.placeAspect(project) else { return CropArea.everything }
        return Arrangement.largest(project, in: CropArea.everything, aspect: place)
    }

    var isFrameUntouched: Bool { cropFrame == untouchedFrame }

    func resetFrame() {
        if isChoosingFace, foundFace == nil { lookForFace() }
        cropFrame = untouchedFrame
    }

    /// The mouse takes the frame (true) or lets it go.
    func holdFrame(_ isHeld: Bool) {
        isFrameHeld = isHeld
        goToFoundFace()
    }

    /// What is shown has another shape than its place in the video, so there is room beside it.
    var canCropToCanvas: Bool { Arrangement.cropToCanvas(project) != nil }

    /// Cuts what is shown to the shape of its place, around its middle.
    func cropToCanvas() {
        guard let crop = Arrangement.cropToCanvas(project) else { return }
        cancelCropping()
        update("Görüntüyü Kırp", coalesce: false) { Arrangement.setCrop(&$0, crop) }
    }

    func removeCrop() {
        update("Görüntüyü Kırp", coalesce: false) { Arrangement.setCrop(&$0, nil) }
    }

    // MARK: - The face above, the game below

    var stackTitle: LocalizedStringResource {
        project.screen.hasPointer ? "Yüz Üstte, Ekran Altta" : "Yüz Üstte, Oyun Altta"
    }

    /// An upright video with the camera above the screen. Where the face is in a film that shows both, the user says: then
    /// a frame comes first, which goes to the face by itself if one is found.
    func stackFace() {
        cancelCropping()
        if project.screen.isCamera {
            NSSound.beep()
        } else if !project.hasCameraVideo {
            chooseFace()
        } else {
            update(stackTitle, coalesce: false) { Arrangement.stack(&$0) }
        }
    }

    /// Opens the frame for the place of the face.
    func chooseFace() {
        guard !isCropping, !isLoading, loadError == nil else { return }
        if isPlaying { pause() }
        isChoosingFace = true
        if project.isFaceInFilm { cropFrame = project.faceArea } else { resetFrame() }
    }

    /// The first time, everything else follows from it.
    private func setFace(_ area: CGRect) {
        let isFirst = !project.hasCameraVideo
        update(isFirst ? stackTitle : "Yüzün yeri", coalesce: false) {
            $0.face = CropArea(area)
            if isFirst { Arrangement.stack(&$0) }
        }
    }

    func removeFace() {
        update("Yüzün yeri", coalesce: false) {
            $0.face = nil
            if !$0.hasCameraVideo { $0.cameraStyle.visible = false }
        }
    }

    var isLookingForFace: Bool { looking != nil }

    /// What the frame for the face is waiting for.
    enum FaceFrame { case search, confirmation, hand }

    var faceFrame: FaceFrame {
        if isLookingForFace, cropFrame == Self.usualFace { return .search }
        return foundFace != nil && cropFrame == foundFace ? .confirmation : .hand
    }

    /// Looks for the camera in what is left of the recording.
    private func lookForFace() {
        guard looking == nil, !isDeleted else { return }
        let film = folder.appendingPathComponent(project.screen.file), moments = FaceFinder.moments(in: project)
        let search = Task.detached(priority: .userInitiated) { await FaceFinder.find(in: film, at: moments) }
        looking = search
        Task { [weak self] in
            let found = await search.value
            // Nobody waits for it any more, or already for another one.
            guard let self, self.looking == search else { return }
            self.looking = nil
            self.foundFace = found
            self.goToFoundFace()
        }
    }

    private func stopLooking() {
        looking?.cancel()
        looking = nil
        foundFace = nil
    }

    /// The frame goes to the camera that was found, unless the user has moved it already.
    private func goToFoundFace() {
        guard isChoosingFace, !isFrameHeld, let foundFace, cropFrame == Self.usualFace else { return }
        cropFrame = foundFace
    }

    // MARK: - Idle parts

    /// What can still be done about the idle parts: those that the video has and that are slower than this.
    func idleInVideo(slowerThan speed: Double = .infinity) -> [IdlePart] {
        IdleRules.within(project.clips, idle.parts ?? [], slowerThan: speed, worth: IdleRules.leastWorth(in: project))
    }

    func speedUpIdle(_ speed: Double) {
        guard let parts = idle.parts else { return }
        let worth = IdleRules.leastWorth(in: project)
        // In what a camera has seen and in films the pauses of the voice are the idle parts.
        update(project.screen.isAlone ? "Sessiz Bölümleri Hızlandır" : "Hareketsiz Bölümleri Hızlandır", coalesce: false) {
            $0.clips = IdleRules.apply(to: $0.clips, parts, speed: speed, worth: worth)
        }
    }

    func cutIdle() {
        guard let parts = idle.parts else { return }
        let worth = IdleRules.leastWorth(in: project)
        guard !IdleRules.apply(to: project.clips, parts, speed: 0, worth: worth).isEmpty else {
            NSSound.beep()   // nothing would be left
            return
        }
        update(project.screen.isAlone ? "Sessiz Bölümleri Kes" : "Hareketsiz Bölümleri Kes", coalesce: false) {
            $0.clips = IdleRules.apply(to: $0.clips, parts, speed: 0, worth: worth)
        }
    }

    // MARK: - Marked moments

    /// How much around a marked moment stays when the rest is cut (seconds of the recording). No part of the project.
    var beforeMark = 20.0
    var afterMark = 10.0

    /// The moments that were marked while recording and are still in the video, as seconds of the video, in order.
    var marks: [Double] {
        let map = timeMap
        return events.marks.compactMap { map.outputTime(atSource: $0) }.sorted()
    }

    /// To the next marked moment (1) or to the one before (-1).
    func seekToMark(_ direction: Int) {
        let all = marks
        let found = direction > 0 ? all.first { $0 > currentTime + 0.01 } : all.last { $0 < currentTime - 0.01 }
        guard let found else {
            NSSound.beep()
            return
        }
        seek(toOutput: found)
    }

    /// What of the recording is not near a marked moment; nil if nothing is marked.
    private func restBesideMarks() -> [IdlePart]? {
        let all = events.marks.sorted()
        guard !all.isEmpty else { return nil }
        var rest: [IdlePart] = []
        var kept = 0.0      // up to here everything is decided
        for t in all {
            let from = max(0, t - beforeMark), to = min(project.duration, t + afterMark)
            if from > kept { rest.append(IdlePart(start: kept, end: from)) }
            kept = max(kept, to)
        }
        if kept < project.duration { rest.append(IdlePart(start: kept, end: project.duration)) }
        return rest
    }

    /// How long the video would be if only the surroundings of the marked moments stayed (seconds).
    var durationAroundMarks: Double {
        guard let rest = restBesideMarks() else { return outputDuration }
        let clips = IdleRules.apply(to: project.clips, rest, speed: 0, worth: 1e-6)
        return clips.reduce(0.0) { $0 + ($1.sourceEnd - $1.sourceStart) / max($1.speed, 0.01) }
    }

    /// Something would be cut, and something would be left.
    var canKeepAroundMarks: Bool {
        let left = durationAroundMarks
        return left > 0 && left < outputDuration - 0.01
    }

    /// Keeps what is around the marked moments and cuts the rest out of the video, in one step.
    func keepAroundMarks() {
        guard canKeepAroundMarks, let rest = restBesideMarks() else {
            NSSound.beep()
            return
        }
        update("İşaretlerin Çevresini Tut", coalesce: false) {
            $0.clips = IdleRules.apply(to: $0.clips, rest, speed: 0, worth: 1e-6)
        }
    }

    // MARK: - Look

    func apply(_ style: SavedStyle) {
        update("Stili Uygula", coalesce: false) { style.apply(to: &$0) }
    }

    // MARK: - Selection, saving

    /// - showing: the playhead goes to where it can be seen, if it is not there yet.
    func select(_ item: EditorSelection, showing: Bool) {
        switch item {
        case .mask(let id) where showing: selectMask(id: id)
        case .layout(let id) where showing: selectLayout(id: id)
        default: selection = item
        }
    }

    /// Deletes the selected clip, zoom, mask or layout. Words that are marked go out of the video, or come back.
    func deleteSelection() {
        if marked != nil {
            if canDeleteSelection { cutMarked() }
            return
        }
        switch selection {
        case .clip(let id)?: deleteClip(id: id)
        case .zoom(let id)?: deleteZoom(id: id)
        case .mask(let id)?: deleteMask(id: id)
        case .layout(let id)?: deleteLayout(id: id)
        case nil: break
        }
    }

    /// Saves immediately (called on window close and on quitting too). After a failure the project stays unsaved: the
    /// next change, the next few seconds and closing the window try again.
    @discardableResult
    func saveNow() -> Error? {
        saveTask?.cancel()
        saveTask = nil
        guard hasUnsavedChanges, !isDeleted else { return nil }
        if let error = saveAll() {
            if !lastSaveFailed, !isClosed { saveIssue = error.localizedDescription }
            lastSaveFailed = true
            // The disk may have room again by then, or be there again.
            scheduleSave(after: 5)
            return error
        }
        hasUnsavedChanges = false
        lastSaveFailed = false
        saveIssue = nil
        if isClosed { versionLock = nil }
        return nil
    }

    /// The text first: it may have cost money, and the project only says what was heard wrongly in it. If one of them
    /// cannot be written, the other one shall not be lost too.
    private func saveAll() -> Error? {
        var failure: Error?
        do { try speech.save() } catch { failure = error }
        let other = store.save(project, in: folder)
        return failure ?? other
    }

    /// Nobody looks at the editor any more: what is being written still counts, but no text is waited for.
    func willClose() {
        isClosed = true
        pause()
        stopLooking()
        speech.cancel()
        videoTextsWriter.cancel()
        if let error = saveEverything() { tellUnsaved(self, error) } else { versionLock = nil }
    }

    /// Also what somebody is writing right now. Why that is not possible, or nil.
    func saveEverything() -> Error? {
        finishCorrecting()
        finishNaming()
        return saveNow()
    }

    /// Nobody wants to wait until the changes can be saved. They must not turn up in the library, either, or take the
    /// place of newer ones some time.
    func forgetChanges() {
        saveTask?.cancel()
        saveTask = nil
        hasUnsavedChanges = false
        if isClosed { versionLock = nil }
        store.reload()
    }

    /// This one, unless its window was closed and the recording has been opened again since then.
    var openEditor: EditorViewModel {
        guard isClosed else { return self }
        return store.editors.allObjects.first(where: { !$0.isClosed && $0.project.id == project.id }) ?? self
    }

    func recordingWasDeleted() {
        isDeleted = true
        versionLock = nil
        saveIssue = nil
        speech.cancel()
        videoTextsWriter.cancel()
        pause()
    }

    /// The file of the text could not be opened before; perhaps it can now.
    func loadText() {
        events.loadText(for: project, in: folder)
        guard events.spoken != nil else { return }
        textRevision &+= 1
        requestPreviewSync()
    }

    /// The recording was written down, perhaps once more. This is not a step that undo could take back.
    func take(_ made: Transcript) {
        guard !isDeleted else { return }
        // It still belongs to the old text, and goes over to the new one like all the others.
        finishCorrecting()
        // Somebody may have opened the recording again since this window was closed, changed it and closed it, too.
        if isClosed, let newest = store.project(id: project.id) {
            project = newest
            chosen = newest
        }
        // Or Claude has changed its version, and the store has not heard of it. `saveNow` lets go of it again.
        if isClosed { holdVersion() }
        var transcript = made
        if let old = events.spoken?.transcript { transcript.complete(with: old) }
        let text = SpokenText(transcript, duration: project.duration)
        marked = nil
        events.spoken = text
        textRevision &+= 1
        lastUndoActionName = nil
        var next = project
        next.corrections = text.adopt(next.corrections)
        commit(next, previous: project)
        if let error = saveNow(), isClosed { tellUnsaved(self, error) }
    }

    // MARK: - Undo internals

    private func registerUndo(restoring old: Project, actionName: String, coalesce: Bool) {
        let now = ProcessInfo.processInfo.systemUptime
        if coalesce, actionName == lastUndoActionName,
           isHeld || now - lastUndoTimestamp < Self.undoCoalescingInterval,
           undoManager.canUndo {
            // Continuous edit (slider / drag): the existing step already restores the state before it began.
            lastUndoTimestamp = now
            return
        }
        let text = textRevision, oldChosen = chosen
        undoManager.beginUndoGrouping()
        undoManager.registerUndo(withTarget: self) { target in
            target.restoreSnapshot(old, chosen: oldChosen, text: text, actionName: actionName)
        }
        undoManager.setActionName(actionName)
        undoManager.endUndoGrouping()
        lastUndoActionName = coalesce ? actionName : nil
        lastUndoTimestamp = now
        undoRevision &+= 1
    }

    /// Runs inside UndoManager.undo()/redo(): registers the symmetric step, then applies the snapshot.
    /// - oldChosen: what `chosen` was then
    /// - text: the `textRevision` that the snapshot was made under
    private func restoreSnapshot(_ snapshot: Project, chosen oldChosen: Project, text: Int, actionName: String) {
        let current = project, currentChosen = chosen, currentText = textRevision
        undoManager.registerUndo(withTarget: self) { target in
            target.restoreSnapshot(current, chosen: currentChosen, text: currentText, actionName: actionName)
        }
        undoManager.setActionName(actionName)
        chosen = oldChosen
        var restored = snapshot
        // Whoever goes back does not go back to the words of an old text.
        if text != textRevision, let spoken = events.spoken {
            restored.corrections = spoken.adopt(restored.corrections)
        }
        commit(restored, previous: current)
    }

    private func commit(_ newProject: Project, previous old: Project) {
        if old.clips != newProject.clips {
            // Keep the playhead on the same source frame: old output -> source -> new output.
            let source = old.timeMap.sourceTime(atOutput: currentTime)
            project = newProject
            currentTime = clampOutput(newProject.timeMap.nearestOutputTime(atSource: source))
        } else {
            project = newProject
        }
        followPlace(old)
        validateSelection()
        scheduleSave()
        requestPreviewSync()
    }

    private func validateSelection() {
        switch selection {
        case .clip(let id)? where !project.clips.contains(where: { $0.id == id }):
            selection = nil
        case .zoom(let id)? where !project.zooms.contains(where: { $0.id == id }):
            selection = nil
        case .mask(let id)? where !project.masks.contains(where: { $0.id == id }):
            selection = nil
        case .layout(let id)? where !project.layouts.contains(where: { $0.id == id }):
            selection = nil
        default:
            break
        }
    }

    /// - delay: seconds
    private func scheduleSave(after delay: Double = 0.5) {
        hasUnsavedChanges = true
        saveTask?.cancel()
        saveTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(delay))
            guard !Task.isCancelled else { return }
            self?.saveNow()
        }
    }

    // MARK: - Preview refresh

    private func requestPreviewSync() {
        syncRequested = true
        guard syncTask == nil else { return }
        syncTask = Task { [weak self] in
            await self?.runPreviewSync()
        }
    }

    /// Brings the player item in line with `project`. Only one instance runs at a time; edits made while it
    /// works set `syncRequested`, and the loop continues with the newest state (latest wins).
    private func runPreviewSync() async {
        while syncRequested, !Task.isCancelled {
            syncRequested = false
            guard let installed = installedProject, built != nil else { break }   // load() syncs when done
            let latest = previewProject
            if Self.needsFullRebuild(from: installed, to: latest) {
                // Let bursts of structural edits (trim drags) settle instead of building every intermediate state.
                try? await Task.sleep(nanoseconds: 40_000_000)
                if Task.isCancelled { break }
                let target = previewProject, text = textRevision
                guard Self.needsFullRebuild(from: installed, to: target) else {
                    syncRequested = true
                    continue
                }
                let size = Self.renderSize(for: target)
                do {
                    let result = try await CompositionBuilder.build(project: target, events: events, folder: folder,
                                                                    renderSize: size, fps: Self.previewFPS)
                    if Task.isCancelled { break }
                    if Self.needsFullRebuild(from: target, to: previewProject) {
                        syncRequested = true   // already outdated: build the newest state instead
                        continue
                    }
                    install(result, snapshot: target, text: text, renderSize: size)
                    previewIssue = nil
                    // Style-only edits made meanwhile, or another text.
                    if target != previewProject || text != textRevision { syncRequested = true }
                } catch {
                    if Task.isCancelled || error is CancellationError { break }
                    previewIssue = String(localized: "Önizleme güncellenemedi: \(error.localizedDescription)")
                    break   // the next edit retries
                }
            } else if installed != latest || installedText != textRevision {
                applyLightweightRefresh(from: installed, to: latest)
                // Throttle video-composition swaps during continuous edits (~30 per second).
                try? await Task.sleep(nanoseconds: 33_000_000)
            }
        }
        syncTask = nil
    }

    /// What the player should show: `project` — or, while a manual focus or a mask is being edited
    /// (`focusEditingZoom`, `editedMask`), the project without zooms, so neither that zoom nor a neighbour's
    /// transition moves the frame under the overlay. Dragging the focus therefore needs no preview refresh at all.
    /// While cropping it is the whole recording and nothing else, so that its edges are the edges of the picture.
    var previewProject: Project {
        guard isCropping || focusEditingZoom != nil || editedMask != nil else { return project }
        var p = project
        p.zooms.removeAll()
        guard isCropping else { return p }
        p.crop = nil
        p.face = nil
        p.layouts.removeAll()
        p.cameraStyle.visible = false
        p.keyStyle.visible = false
        p.subtitles.visible = false
        p.style = StyleSettings(background: BackgroundStyle(kind: .none), padding: 0, cornerRadius: 0, shadowOpacity: 0)
        return p
    }

    /// Changes of the selection, of playing and of cropping can change what the preview shows; the sync loop
    /// no-ops otherwise.
    private func previewModeMayHaveChanged() {
        guard installedProject != nil else { return }
        if installedProject != previewProject { requestPreviewSync() }
    }

    private func install(_ result: BuiltComposition, snapshot: Project, text: Int, renderSize: CGSize) {
        let resume = isPlaying
        let item = AVPlayerItem(asset: result.composition)
        item.videoComposition = result.videoComposition
        item.audioMix = result.audioMix
        item.audioTimePitchAlgorithm = .spectral
        observeEnd(of: item)
        // Seeks issued against the old item are cancelled by the replacement.
        seekGeneration &+= 1
        seekInFlight = false
        holdPicture?(true)
        player.replaceCurrentItem(with: item)
        built = result
        installedProject = snapshot
        installedText = text
        installedRenderSize = renderSize

        let t = clampOutput(currentTime)
        currentTime = t
        enqueueSeek(toPlayerTime: playerTime(forOutput: t))
        if resume { player.play() } else { player.pause() }
    }

    private func applyLightweightRefresh(from installed: Project, to latest: Project) {
        // The video composition has the text in it: a new one must be drawn although the project may be the same.
        let textChanged = installedText != textRevision
            || installed.subtitles != latest.subtitles
            || installed.corrections != latest.corrections
        installedText = textRevision
        guard let built, let item = player.currentItem else {
            installedProject = latest
            return
        }
        let styleChanged = installed.style != latest.style
            || installed.cameraStyle != latest.cameraStyle
            || installed.cursorStyle != latest.cursorStyle
            || installed.keyStyle != latest.keyStyle
            || installed.zooms != latest.zooms
            || installed.zoomSettings != latest.zoomSettings
            || installed.masks != latest.masks
            || installed.layouts != latest.layouts
            || installed.crop != latest.crop
            || installed.face != latest.face
        let videoChanged = styleChanged || textChanged
        if videoChanged {
            let (videoComposition, _) = CompositionBuilder.makeVideoComposition(
                for: built.composition, film: built.film, project: latest, events: events,
                renderSize: installedRenderSize, fps: Self.previewFPS)
            item.videoComposition = videoComposition
        }
        if installed.audio != latest.audio {
            item.audioMix = CompositionBuilder.makeAudioMix(for: built.composition, project: latest)
        }
        installedProject = latest
        if videoChanged && !isPlaying {
            // A paused player keeps showing the old frame until it is asked to redraw.
            enqueueSeek(toPlayerTime: playerTime(forOutput: currentTime))
        }
    }

    private nonisolated static func needsFullRebuild(from installed: Project, to latest: Project) -> Bool {
        installed.clips != latest.clips
            || renderSize(for: installed) != renderSize(for: latest)
            || installed.duration != latest.duration
            || installed.screen != latest.screen
            || installed.camera != latest.camera
    }

    private nonisolated static func renderSize(for project: Project) -> CGSize {
        let size = CompositionBuilder.renderSize(for: project, longSide: 1600)
        guard size.width.isFinite, size.height.isFinite, size.width >= 2, size.height >= 2 else {
            return CGSize(width: 1600, height: 900)
        }
        return size
    }

    // MARK: - Player time mapping & seeking

    /// Output time (of `project`) -> time in the composition the player currently has.
    private func playerTime(forOutput t: Double) -> Double {
        guard let installed = installedProject, installed.clips != project.clips else { return t }
        return installed.timeMap.nearestOutputTime(atSource: project.timeMap.sourceTime(atOutput: t))
    }

    /// Player composition time -> output time of `project`.
    func outputTime(forPlayer t: Double) -> Double {
        guard let installed = installedProject, installed.clips != project.clips else { return t }
        return project.timeMap.nearestOutputTime(atSource: installed.timeMap.sourceTime(atOutput: t))
    }

    private func clampOutput(_ t: Double) -> Double {
        guard t.isFinite else { return 0 }
        return min(max(t, 0), outputDuration)
    }

    /// Smooth scrubbing: one zero-tolerance seek at a time, the newest request replaces queued ones.
    private func enqueueSeek(toPlayerTime t: Double) {
        pendingSeek = t.isFinite ? max(0, t) : 0
        if !seekInFlight { startPendingSeek() }
    }

    private func startPendingSeek() {
        guard let target = pendingSeek else { return }
        pendingSeek = nil
        guard player.currentItem != nil else { return }
        seekGeneration &+= 1
        let generation = seekGeneration
        seekInFlight = true
        let time = CMTime(seconds: target, preferredTimescale: 6000)
        player.seek(to: time, toleranceBefore: .zero, toleranceAfter: .zero) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self, generation == self.seekGeneration else { return }
                self.seekInFlight = false
                self.startPendingSeek()
                if !self.seekInFlight { self.holdPicture?(false) }
            }
        }
    }

    // MARK: - Player observation

    private func startObservingTime() {
        guard observers.timeToken == nil else { return }
        let interval = CMTime(value: 1, timescale: CMTimeScale(Self.previewFPS))
        observers.timeToken = player.addPeriodicTimeObserver(forInterval: interval, queue: .main) { [weak self] time in
            MainActor.assumeIsolated {
                self?.playerTimeDidChange(time)
            }
        }
    }

    private func observeEnd(of item: AVPlayerItem) {
        if let token = observers.endToken { NotificationCenter.default.removeObserver(token) }
        observers.endToken = NotificationCenter.default.addObserver(
            forName: AVPlayerItem.didPlayToEndTimeNotification, object: item, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.playbackDidReachEnd()
            }
        }
    }

    private func playerTimeDidChange(_ time: CMTime) {
        let playing = player.rate != 0
        if isPlaying != playing { isPlaying = playing }
        // While seeking the player reports stale times; the playhead already shows the target.
        guard !seekInFlight, pendingSeek == nil, time.isNumeric else { return }
        let t = clampOutput(outputTime(forPlayer: time.seconds))
        if abs(t - currentTime) > 0.0005 { currentTime = t }
    }

    private func playbackDidReachEnd() {
        player.pause()
        isPlaying = false
        guard !seekInFlight, pendingSeek == nil else { return }
        currentTime = outputDuration
    }

    // MARK: - Helpers

    private func splitPoint(atOutput t: Double) -> (clip: ClipSegment, source: Double)? {
        let map = timeMap
        guard let i = map.entryIndex(atOutput: t) else { return nil }
        let entry = map.entries[i]
        let local = min(max(t - entry.outputStart, 0), entry.clip.outputDuration)
        let source = entry.clip.sourceStart + local * entry.clip.speed
        guard source - entry.clip.sourceStart >= Self.minimumClipLength,
              entry.clip.sourceEnd - source >= Self.minimumClipLength else { return nil }
        return (entry.clip, source)
    }

    private nonisolated static func clamp(_ value: Double, _ lower: Double, _ upper: Double) -> Double {
        guard lower <= upper else { return lower }
        return min(max(value, lower), upper)
    }

    /// Clips sorted, inside 0...duration, non-overlapping, speeds clamped; zooms, masks and layouts clamped to
    /// 0...duration with a minimum length, scale / focus / place clamped, sorted (layouts as they lie above each other);
    /// a crop of everything is none, and one that filled its place goes on filling it. Never leaves the project without
    /// a clip.
    /// - fallback: the project before the change
    /// - chosen: see `Arrangement.keepFilled`
    nonisolated static func normalized(_ input: Project, fallback: Project, chosen: Project? = nil) -> Project {
        var p = input
        let duration = max(p.duration.isFinite ? p.duration : 0, 0)

        var clips: [ClipSegment] = []
        for var clip in p.clips.sorted(by: { $0.sourceStart < $1.sourceStart }) {
            guard clip.sourceStart.isFinite, clip.sourceEnd.isFinite else { continue }
            clip.speed = clamp(clip.speed.isFinite ? clip.speed : 1, speedRange.lowerBound, speedRange.upperBound)
            clip.sourceStart = clamp(clip.sourceStart, 0, duration)
            clip.sourceEnd = clamp(clip.sourceEnd, 0, duration)
            if let last = clips.last, clip.sourceStart < last.sourceEnd { clip.sourceStart = last.sourceEnd }
            if clip.sourceEnd - clip.sourceStart > 0.001 { clips.append(clip) }
        }
        p.clips = clips.isEmpty ? fallback.clips : clips

        func range(_ a: Double, _ b: Double, shortest: Double) -> (start: Double, end: Double) {
            let length = min(shortest, duration)
            let start = clamp(min(a, b), 0, duration), end = clamp(max(a, b), 0, duration)
            if end - start >= length - 1e-9 { return (start, end) }
            return start + length > duration ? (max(0, duration - length), duration) : (start, start + length)
        }

        var zooms: [ZoomSegment] = []
        for var zoom in p.zooms {
            guard zoom.start.isFinite, zoom.end.isFinite else { continue }
            (zoom.start, zoom.end) = range(zoom.start, zoom.end, shortest: minimumZoomLength)
            zoom.scale = clamp(zoom.scale.isFinite ? zoom.scale : 2, zoomScaleRange.lowerBound, zoomScaleRange.upperBound)
            if case .manual(let x, let y) = zoom.focus {
                zoom.focus = .manual(x: clamp(x.isFinite ? x : 0.5, 0, 1), y: clamp(y.isFinite ? y : 0.5, 0, 1))
            }
            zooms.append(zoom)
        }
        zooms.sort { $0.start != $1.start ? $0.start < $1.start : $0.end < $1.end }
        p.zooms = zooms

        var masks: [MaskSegment] = []
        for var mask in p.masks {
            guard (mask.start + mask.end + mask.x + mask.y + mask.width + mask.height).isFinite else { continue }
            (mask.start, mask.end) = range(mask.start, mask.end, shortest: minimumMaskLength)
            mask.width = clamp(mask.width, smallestMask, 1)
            mask.height = clamp(mask.height, smallestMask, 1)
            mask.x = clamp(mask.x, 0, 1 - mask.width)
            mask.y = clamp(mask.y, 0, 1 - mask.height)
            mask.strength = clamp(mask.strength.isFinite ? mask.strength : 0.5, 0, 1)
            masks.append(mask)
        }
        masks.sort { $0.start != $1.start ? $0.start < $1.start : $0.end < $1.end }
        p.masks = masks

        var layouts: [LayoutSegment] = []
        for var part in p.layouts {
            guard part.start.isFinite, part.end.isFinite else { continue }
            (part.start, part.end) = range(part.start, part.end, shortest: minimumLayoutLength)
            layouts.append(part)
        }
        p.layouts = LayoutTimeline.inOrder(layouts)

        func tidy(_ area: CGRect) -> CGRect {
            let width = max(area.width, smallestCrop), height = max(area.height, smallestCrop)
            return CGRect(x: min(area.minX, 1 - width), y: min(area.minY, 1 - height), width: width, height: height)
        }
        if let face = p.face { p.face = CropArea(tidy(Project.area(of: face))) }
        Arrangement.keepFilled(&p, before: fallback, chosen: chosen)
        if p.crop != nil {
            let area = tidy(p.shownArea)
            p.crop = area.width > 0.9995 && area.height > 0.9995 ? nil : CropArea(area)
        }

        p.subtitles.size = clamp(p.subtitles.size.isFinite ? p.subtitles.size : 1, 0.5, 2)

        if p.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { p.name = fallback.name }
        return p
    }
}

/// AVFoundation observer tokens, kept outside the main-actor state so `deinit` can release them.
private final class EditorPlayerObservers: @unchecked Sendable {
    weak var player: AVPlayer?
    var timeToken: Any?
    var endToken: NSObjectProtocol?
    var quitToken: NSObjectProtocol?

    func invalidate() {
        if let token = timeToken { player?.removeTimeObserver(token) }
        timeToken = nil
        if let token = endToken { NotificationCenter.default.removeObserver(token) }
        endToken = nil
        if let token = quitToken { NotificationCenter.default.removeObserver(token) }
        quitToken = nil
    }
}

extension TimeMap {
    /// Like `sourceTime(atOutput:)`, but at an exact clip boundary returns the END of the earlier clip
    /// (the right choice for the end of a range).
    func sourceEndTime(atOutput t: Double) -> Double {
        for e in entries where t <= e.outputEnd + 1e-9 {
            let local = min(max(t - e.outputStart, 0), e.clip.outputDuration)
            return e.clip.sourceStart + local * e.clip.speed
        }
        return entries.last?.clip.sourceEnd ?? 0
    }
}
