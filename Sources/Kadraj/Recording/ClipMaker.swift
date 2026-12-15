import CoreMedia
import Foundation

/// Puts the last seconds of a game into the library, as a recording of their own.
struct ClipMaker {
    let library: URL
    /// What is recorded.
    let geometry: ScreenCaptureGeometry
    let style: SavedStyle?
    /// How much is wanted. A clip begins at a whole second of the recording, so it can be up to one second longer.
    let seconds: Int

    /// Nobody wants to have less than this. It only happens right after the beginning.
    private static let shortest = 0.5

    /// The whole memory for what is kept: enough for two minutes in 4K. A game must not go short of it, though.
    static func memory(for seconds: Int, withCamera: Bool) -> (screen: RecKeeping, camera: RecKeeping) {
        let all = Int(min(1 << 30, ProcessInfo.processInfo.physicalMemory / 8))
        let camera = withCamera ? all / 4 : 0
        return (RecKeeping(seconds: Double(seconds), most: all - camera), RecKeeping(seconds: Double(seconds), most: camera))
    }

    /// When this returns the clip is in the folder of the library, all at once. Its list has not heard of it yet.
    /// - time: when it was asked for. An earlier clip may have been in its way since then.
    func make(of screen: RecSnapshot?, camera: RecSnapshot?, at time: Date = Date()) async throws -> Project {
        guard let screen, !screen.pictures.isEmpty else { throw RecError.nothingKept }
        // The game decides where it begins, not the camera.
        let start = screen.beginning(for: screen.end - CMTime(value: CMTimeValue(seconds), timescale: 1))
        let duration = (screen.end - start).seconds
        guard duration >= Self.shortest else { throw RecError.nothingKept }

        let id = UUID(), fm = FileManager.default
        let making = library.appendingPathComponent(ProjectStore.unfinishedName(for: id), isDirectory: true)
        do {
            try fm.createDirectory(at: making, withIntermediateDirectories: true)
            let film = making.appendingPathComponent(RecordingFolder.screenFileName)
            async let face = Self.write(camera, from: start, into: making)
            let written = try await screen.write(to: film, from: start)
            guard written.hasVideo else { throw RecError.nothingKept }
            let screenSource = ScreenSource(file: RecordingFolder.screenFileName,
                                            pixelWidth: Int(geometry.pixelSize.width),
                                            pixelHeight: Int(geometry.pixelSize.height),
                                            scale: geometry.scale, kind: geometry.kind, title: geometry.title,
                                            hasSystemAudio: written.hasAudio, game: true)
            let events = RecordingEvents(captureWidth: Double(geometry.captureRect.width),
                                         captureHeight: Double(geometry.captureRect.height))
            var project = RecordingRebuilder.project(id: id, createdAt: time, duration: duration, screen: screenSource,
                                                     camera: await face, events: events, style: style)
            project.name = RecordingRebuilder.clipName(for: time)
            try events.save(to: making.appendingPathComponent(Project.eventsFileName))
            await RecordingRebuilder.writeThumbnail(from: film, duration: duration,
                                                    to: making.appendingPathComponent(Project.thumbnailFileName))
            try ProjectStore.write(project, to: making)
            try fm.moveItem(at: making, to: library.appendingPathComponent(ProjectStore.folderName(for: id), isDirectory: true))
            return project
        } catch {
            try? fm.removeItem(at: making)
            throw error
        }
    }

    /// The camera and the voice. Whatever is wrong with them must not cost the clip.
    private static func write(_ camera: RecSnapshot?, from start: CMTime, into folder: URL) async -> CameraSource? {
        guard let camera else { return nil }
        do {
            let written = try await camera.write(to: folder.appendingPathComponent(RecordingFolder.cameraFileName), from: start)
            guard written.hasVideo || written.hasAudio else { return nil }
            return CameraSource(file: RecordingFolder.cameraFileName, hasVideo: written.hasVideo, hasAudio: written.hasAudio,
                                pixelWidth: written.hasVideo ? camera.video?.width ?? 0 : 0,
                                pixelHeight: written.hasVideo ? camera.video?.height ?? 0 : 0)
        } catch {
            RecLog.backend.error("The camera of a clip: \(error.localizedDescription, privacy: .public)")
            return nil
        }
    }
}
