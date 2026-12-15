import Foundation
import AppKit
import AVFoundation

// What a recording leaves in its project folder, and how to make a project out of it even when the recording
// did not end the normal way. Nothing in this file needs the main thread.

/// recording.json: everything needed to rebuild the project without the app that recorded it.
/// It exists from the moment a recording really starts until project.json has been written.
struct RecordingMarker: Codable {
    static let fileName = "recording.json"

    var version = 1
    var id: UUID
    var createdAt: Date
    /// "display", "window" or "camera", see ScreenSource
    var kind: String
    var title: String
    var scale: Double
    var pixelWidth: Int
    var pixelHeight: Int
    var pointWidth: Double
    var pointHeight: Double
    /// What was asked for, whether or not it made it into the files.
    var systemAudio: Bool
    var camera: Bool
    var microphone: Bool
    /// It was recorded as a game, see RecordingOptions. Not written for any other recording.
    var game: Bool?

    static func load(from folder: URL) -> RecordingMarker? {
        guard let data = try? Data(contentsOf: folder.appendingPathComponent(fileName)) else { return nil }
        return try? JSONDecoder().decode(RecordingMarker.self, from: data)
    }
}

/// Keeps the folder of a running recording ready for a crash: writes the marker at the start and, every now and
/// then, the cursor and the clicks recorded so far. All file work happens on one utility queue, so two saves never
/// overlap and an older one never overwrites a newer one.
final class RecordingJournal: @unchecked Sendable {
    private let folder: URL
    private let queue = DispatchQueue(label: "Kadraj.RecordingJournal", qos: .utility)

    // On `queue`.
    /// What has been recorded so far; nil once the recording is over.
    private var events: (() -> RecordingEvents)?
    /// recording.json, held open and locked while the recording lasts. The lock ends with the process, which is how
    /// RecordingRecovery (in this or another copy of Kadraj) tells a running recording from one that was cut off.
    private var lockedMarker: Int32 = -1

    private static let interval: Double = 10
    /// The saves may write this many bytes per second on average: events.json grows by about 10 MB an hour and is
    /// always written as a whole, so the pauses between saves have to grow with it.
    private static let averageRate: Double = 100_000

    init(folder: URL) {
        self.folder = folder
    }

    deinit {
        if lockedMarker >= 0 { Darwin.close(lockedMarker) }
    }

    /// `events`: what has been recorded so far; called on the journal's queue.
    func begin(_ marker: RecordingMarker, events: @escaping () -> RecordingEvents) {
        queue.async {
            self.events = events
            self.write(marker)
            self.scheduleSave(after: Self.interval)
        }
    }

    /// The recording is over: writes the final events; no save of older ones follows.
    func finish(_ events: RecordingEvents) async {
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            queue.async(qos: .userInitiated, flags: .enforceQoS) {
                self.events = nil
                _ = self.save(events)
                continuation.resume()
            }
        }
    }

    /// Lets go of the folder. The marker is deleted once project.json exists; otherwise it stays for
    /// RecordingRecovery.
    func close(deletingMarker: Bool) async {
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            queue.async(qos: .userInitiated, flags: .enforceQoS) {
                self.events = nil
                if deletingMarker {
                    let marker = self.folder.appendingPathComponent(RecordingMarker.fileName)
                    try? FileManager.default.removeItem(at: marker)
                }
                if self.lockedMarker >= 0 { Darwin.close(self.lockedMarker) }
                self.lockedMarker = -1
                continuation.resume()
            }
        }
    }

    /// Seconds until the next save after one of `bytes` bytes.
    static func pause(afterSaving bytes: Int) -> Double {
        max(interval, Double(bytes) / averageRate)
    }

    private func scheduleSave(after delay: Double) {
        queue.asyncAfter(deadline: .now() + delay) { [weak self] in
            guard let self, let events = self.events else { return }
            let bytes = self.save(events())
            self.scheduleSave(after: Self.pause(afterSaving: bytes))
        }
    }

    /// Returns the size of the file.
    private func save(_ events: RecordingEvents) -> Int {
        do {
            let data = try JSONEncoder().encode(events)
            try data.write(to: folder.appendingPathComponent(Project.eventsFileName), options: .atomic)
            return data.count
        } catch {
            RecLog.backend.error("events.json: \(error.localizedDescription, privacy: .public)")
            return 0
        }
    }

    private func write(_ marker: RecordingMarker) {
        let url = folder.appendingPathComponent(RecordingMarker.fileName)
        guard let data = try? JSONEncoder().encode(marker) else { return }
        // Created and locked in one step, so nobody ever sees it unlocked.
        let file = open(url.path, O_WRONLY | O_CREAT | O_TRUNC | O_EXLOCK | O_NONBLOCK | O_CLOEXEC, 0o644)
        guard file >= 0 else {
            // A volume without locks; RecordingRecovery then goes by the files' dates.
            try? data.write(to: url, options: .atomic)
            return
        }
        lockedMarker = file
        let written = data.withUnsafeBytes { Darwin.write(file, $0.baseAddress, $0.count) }
        if written != data.count { RecLog.backend.error("recording.json could not be written") }
    }
}

/// What the files in a recording's folder say.
enum RecordingFolder {
    static let screenFileName = "screen.mov"
    static let cameraFileName = "camera.mov"

    /// Bytes in the file (0 if there is none).
    static func size(of url: URL) -> Int64 {
        let attributes = try? FileManager.default.attributesOfItem(atPath: url.path)
        return (attributes?[.size] as? NSNumber)?.int64Value ?? 0
    }

    /// Without hidden files.
    static func contents(of folder: URL) -> [URL] {
        (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil,
                                                      options: .skipsHiddenFiles)) ?? []
    }

    /// Second name of a movie while it is being written, see RecMediaWriter.
    static func workingURL(of movie: URL) -> URL {
        movie.deletingLastPathComponent().appendingPathComponent("." + movie.lastPathComponent)
    }

    /// Deletes what only an unfinished recording needs.
    static func removeLeftovers(in folder: URL) {
        let movies = [screenFileName, cameraFileName].map { folder.appendingPathComponent($0) }
        for url in movies where FileManager.default.fileExists(atPath: url.path) {
            try? FileManager.default.removeItem(at: workingURL(of: url))
        }
        try? FileManager.default.removeItem(at: folder.appendingPathComponent(RecordingMarker.fileName))
    }

    /// Some movie in there holds more than the empty shell that every recording starts with.
    static func holdsFootage(_ folder: URL) -> Bool {
        [screenFileName, cameraFileName].contains { size(of: folder.appendingPathComponent($0)) > 16_384 }
    }

    /// A recording is being made in this folder right now, by this or another running copy of Kadraj.
    static func isInUse(_ folder: URL, now: Date = Date()) -> Bool {
        let marker = open(folder.appendingPathComponent(RecordingMarker.fileName).path, O_RDONLY | O_CLOEXEC)
        if marker >= 0 {
            defer { close(marker) }
            if flock(marker, LOCK_SH | LOCK_NB) == 0 { return false }      // nobody holds it: cut off
            if errno == EWOULDBLOCK { return true }
        }
        // No marker (Kadraj 1.0, or the countdown is still running) or a volume without locks: a running recording
        // writes all the time.
        let dates = ([folder] + contents(of: folder)).compactMap {
            (try? FileManager.default.attributesOfItem(atPath: $0.path))?[.modificationDate] as? Date
        }
        guard let newest = dates.max() else { return false }
        return now.timeIntervalSince(newest) < 60
    }

    /// When the recording was started, as far as the file system knows.
    static func creationDate(of folder: URL) -> Date? {
        (try? FileManager.default.attributesOfItem(atPath: folder.path))?[.creationDate] as? Date
    }
}

/// Turns the files of a recording into a project.
enum RecordingRebuilder {
    /// For a recording that could not be finished normally: keeps everything that can be played. The project gets
    /// the length of the playable video; it still has to be saved.
    /// Throws `RecError.notPlayable` when no picture can be read. Never deletes anything.
    static func rebuild(_ folder: URL, id: UUID, marker: RecordingMarker? = nil,
                        events knownEvents: RecordingEvents? = nil, style: SavedStyle?) async throws -> Project {
        let marker = marker ?? RecordingMarker.load(from: folder)
        let screenURL = folder.appendingPathComponent(RecordingFolder.screenFileName)
        let asset = AVURLAsset(url: screenURL, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
        guard let video = try? await asset.loadTracks(withMediaType: .video).first,
              let (range, size) = try? await video.load(.timeRange, .naturalSize),
              range.end.isNumeric, range.end.seconds > 0, size.width >= 1, size.height >= 1 else {
            throw RecError.notPlayable
        }
        let duration = range.end.seconds
        // The file may open and still be broken: being able to decode a picture is the real test.
        guard await writeThumbnail(from: screenURL, duration: duration,
                                   to: folder.appendingPathComponent(Project.thumbnailFileName)) else {
            throw RecError.notPlayable
        }
        let sound = (try? await asset.loadTracks(withMediaType: .audio)) ?? []
        withExtendedLifetime(asset) {}

        let eventsURL = folder.appendingPathComponent(Project.eventsFileName)
        let scale = marker?.scale ?? 2
        var events = knownEvents ?? RecordingEvents.load(from: eventsURL)
        if events == .empty {
            events.captureWidth = marker?.pointWidth ?? Double(size.width) / scale
            events.captureHeight = marker?.pointHeight ?? Double(size.height) / scale
        }
        events.trim(to: duration)
        do {
            try events.save(to: eventsURL)
        } catch {
            // On a full disk the version saved while recording is still there.
            RecLog.backend.error("events.json: \(error.localizedDescription, privacy: .public)")
        }

        let screen = ScreenSource(file: RecordingFolder.screenFileName,
                                  pixelWidth: Int(size.width.rounded()), pixelHeight: Int(size.height.rounded()),
                                  scale: scale, kind: marker?.kind ?? "display", title: marker?.title ?? String(localized: "Ekran"),
                                  hasSystemAudio: !sound.isEmpty, game: marker?.game ?? false)
        return project(id: id, createdAt: marker?.createdAt ?? RecordingFolder.creationDate(of: folder) ?? Date(),
                       duration: duration, screen: screen, camera: await cameraSource(in: folder), events: events,
                       style: style)
    }

    /// What can be played of camera.mov; nil if nothing.
    static func cameraSource(in folder: URL) async -> CameraSource? {
        let url = folder.appendingPathComponent(RecordingFolder.cameraFileName)
        guard RecordingFolder.size(of: url) > 0 else { return nil }
        let asset = AVURLAsset(url: url, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
        var source = CameraSource(file: RecordingFolder.cameraFileName, hasVideo: false, hasAudio: false,
                                  pixelWidth: 0, pixelHeight: 0)
        if let video = try? await asset.loadTracks(withMediaType: .video).first,
           let (range, size) = try? await video.load(.timeRange, .naturalSize), range.duration.seconds > 0 {
            source.hasVideo = true
            source.pixelWidth = Int(size.width.rounded())
            source.pixelHeight = Int(size.height.rounded())
        }
        if let audio = try? await asset.loadTracks(withMediaType: .audio).first,
           let range = try? await audio.load(.timeRange), range.duration.seconds > 0 {
            source.hasAudio = true
        }
        withExtendedLifetime(asset) {}
        return source.hasVideo || source.hasAudio ? source : nil
    }

    /// The project of a fresh recording, not saved yet. `style`: how it looks (nil = as in a new project).
    static func project(id: UUID, createdAt: Date, duration: Double, screen: ScreenSource, camera: CameraSource?,
                        events: RecordingEvents, style: SavedStyle?) -> Project {
        var project = Project(id: id, name: name(for: createdAt), createdAt: createdAt, duration: duration,
                              screen: screen, camera: camera)
        // What a camera has seen fills the picture, unless the user wants every new recording to look their way. A game
        // and a video from elsewhere always do: nobody wants a margin around those.
        let plain = SavedStyle.builtIn[SavedStyle.plain]
        let look = screen.game || screen.isFilm ? plain : style ?? (screen.isCamera ? plain : nil)
        look?.apply(to: &project)
        project.export = .last
        // Cameras are recorded with 30 pictures a second as a rule: more in the video would be the same ones twice.
        if screen.isCamera { project.export.fps = min(project.export.fps, 30) }
        project.zooms = AutoZoom.generate(from: events, duration: duration, scale: project.zoomSettings.defaultScale)
        if !project.hasCameraVideo {
            project.cameraStyle.visible = false
        }
        return project
    }

    /// "Kayıt 10 Ara 2026 14.32"
    private static func name(for date: Date) -> String {
        String(localized: "Kayıt \(text(of: date, as: "d MMM yyyy HH.mm"))")
    }

    /// "Klip 10 Ara 2026 14.32.05": there can be several in a minute.
    static func clipName(for date: Date) -> String {
        String(localized: "Klip \(text(of: date, as: "d MMM yyyy HH.mm.ss"))")
    }

    private static func text(of date: Date, as format: String) -> String {
        let formatter = DateFormatter()
        formatter.locale = AppLanguage.locale
        formatter.calendar = Calendar(identifier: .gregorian)
        formatter.dateFormat = format
        return formatter.string(from: date)
    }

    /// thumbnail.jpg: a frame at min(1 s, duration / 2), at most 640 px on the long side.
    /// Returns whether a picture could be read from the video.
    @discardableResult
    static func writeThumbnail(from videoURL: URL, duration: Double, to url: URL) async -> Bool {
        await writeThumbnail(from: AVURLAsset(url: videoURL), at: [min(1, max(0, duration / 2)), 0], to: url)
    }

    /// `moments`: where to look for a picture, the best one first (seconds)
    static func writeThumbnail(from video: AVAsset, at moments: [Double], to url: URL) async -> Bool {
        let generator = AVAssetImageGenerator(asset: video)
        generator.appliesPreferredTrackTransform = true
        generator.maximumSize = CGSize(width: 640, height: 640)
        let tolerance = CMTime(seconds: 0.25, preferredTimescale: 600)
        generator.requestedTimeToleranceBefore = tolerance
        generator.requestedTimeToleranceAfter = tolerance

        var image: CGImage?
        for seconds in moments {
            if let result = try? await generator.image(at: CMTime(seconds: seconds, preferredTimescale: 600)) {
                image = result.image
                break
            }
        }
        guard let image else {
            RecLog.backend.error("Thumbnail could not be generated")
            return false
        }
        let bitmap = NSBitmapImageRep(cgImage: image)
        guard let data = bitmap.representation(using: .jpeg, properties: [.compressionFactor: 0.82]) else { return true }
        do {
            try data.write(to: url, options: .atomic)
        } catch {
            RecLog.backend.error("thumbnail.jpg: \(error.localizedDescription, privacy: .public)")
        }
        return true
    }
}

extension RecordingEvents {
    /// Drops everything after `duration` (source seconds).
    mutating func trim(to duration: Double) {
        cursor.removeAll { $0.t > duration }
        clicks.removeAll { $0.t > duration }
        keys.removeAll { $0.t > duration }
        marks.removeAll { $0 > duration }
    }
}

/// Free space on the disk that holds the library.
enum RecDiskSpace {
    /// With less than this a recording isn't started.
    static let neededToStart: Int64 = 1_000_000_000
    /// With less than this a running recording warns …
    static let low: Int64 = 2_000_000_000
    /// … and with less than this it is stopped, while there is still room to save it properly.
    static let critical: Int64 = 500_000_000

    /// Bytes that can still be written to the volume of `url`; nil = unknown. Can take a moment: not on the main thread.
    static func free(at url: URL) -> Int64? {
        var url = URL(fileURLWithPath: url.path)
        url.removeAllCachedResourceValues()
        let values = try? url.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey,
                                                       .volumeAvailableCapacityKey])
        // Includes what macOS would purge for us; volumes other than the Mac's own often report 0.
        if let important = values?.volumeAvailableCapacityForImportantUsage, important > 0 { return important }
        return values?.volumeAvailableCapacity.map(Int64.init)
    }
}
