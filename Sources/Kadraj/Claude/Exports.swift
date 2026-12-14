import Foundation

/// Exports that go on by themselves. Programs that ask for something do not wait forever, so after a while they are told
/// how far it is, and can ask again.
final class Exports: @unchecked Sendable {
    /// Most programs give up after a minute (seconds).
    private static let patience = 45.0
    /// The same as in ExpSavePanel: the folder of the last file that the user has exported.
    private static let lastDirectoryKey = "Kadraj.export.lastDirectory"

    @MainActor
    private final class Job {
        let exporter = Exporter()
        /// How it has ended; both nil: not yet.
        var file: URL?
        var problem: String?
        /// How many requests wait for it.
        var waiting = 0
        private(set) var isCancelled = false

        var isDone: Bool { file != nil || problem != nil }

        /// 0 ... 1
        var progress: Double {
            if case .exporting(let progress) = exporter.state { return progress }
            return 0
        }

        /// What has failed, or whose file is gone, is done anew.
        var isOfUse: Bool {
            if isCancelled || problem != nil { return false }
            guard let file else { return true }
            return FileManager.default.fileExists(atPath: file.path(percentEncoded: false))
        }

        func cancel() {
            isCancelled = true
            exporter.cancel()
        }
    }

    @MainActor private var jobs: [String: Job] = [:]
    /// Also those that were cancelled and have not put away their files yet.
    @MainActor private var running = 0

    init() {}

    /// Waits for the file, or tells how far it is. The same project and name mean the same export.
    /// - project: with the wanted size, pictures per second and format in its export settings
    @MainActor
    func run(_ project: Project, _ events: RecordingEvents, folder: URL, name: String,
             _ progress: ToolProgress) async throws -> String {
        // Whoever was cancelled begins nothing any more, above all when the server ends: `stop` would not know of it.
        try Task.checkCancellation()
        let key = Versions.print(of: project) + name
        let job: Job
        if let known = jobs[key], known.isOfUse {
            job = known
        } else {
            job = Job()
            jobs[key] = job
            begin(job, project, events, folder: folder, name: name)
        }
        job.waiting += 1
        defer {
            job.waiting -= 1
            // Nobody wants the file any more.
            if job.waiting == 0, Task.isCancelled, !job.isDone { job.cancel() }
        }
        let end = ProcessInfo.processInfo.systemUptime + Self.patience
        while !job.isDone, ProcessInfo.processInfo.systemUptime < end {
            try Task.checkCancellation()
            progress(job.progress, "Exporting")
            try await Task.sleep(for: .milliseconds(50))
        }
        if let problem = job.problem { throw ToolProblem(problem) }
        if let file = job.file {
            let size = Arguments.say(Double(RecordingFolder.size(of: file)) / 1e6, 1)
            return "The video is finished: \(file.path(percentEncoded: false)) (\(size) MB)"
        }
        let percent = Arguments.say(job.progress * 100, 0)
        return "Not finished yet: \(percent) %. It goes on by itself. Call export_video again with the same arguments to go on waiting."
    }

    /// Ends what is under way. Returns once the unfinished files are gone, if that does not take too long.
    @MainActor
    func stop() async {
        for job in jobs.values { job.cancel() }
        let end = ProcessInfo.processInfo.systemUptime + 4
        while running > 0, ProcessInfo.processInfo.systemUptime < end {
            try? await Task.sleep(for: .milliseconds(20))
        }
    }

    @MainActor
    private func begin(_ job: Job, _ project: Project, _ events: RecordingEvents, folder: URL, name: String) {
        running += 1
        Task { @MainActor in
            do {
                job.file = try await self.export(job, project, events, folder: folder, name: name)
            } catch is CancellationError {
                job.problem = "The export was cancelled."
            } catch let problem as ToolProblem {
                job.problem = problem.message
            } catch {
                job.problem = "The export failed: " + error.localizedDescription
            }
            self.running -= 1
        }
    }

    /// Exporter replaces a file that has the same name. Nobody was asked about that here, so it writes into a folder of
    /// its own, and the finished file gets a name that is free.
    @MainActor
    private func export(_ job: Job, _ project: Project, _ events: RecordingEvents, folder: URL,
                        name: String) async throws -> URL {
        var name = ExpSavePanel.fileBaseName(for: name)
        // File names have at most 255 bytes.
        while name.utf8.count > 200 { name.removeLast() }
        let type = project.export.format.fileExtension
        // Not on the main thread: macOS may ask the user first.
        let place = await Task.detached { Self.destination() }.value
        let unfinished = try Self.makeFolder(near: place)
        defer { try? FileManager.default.removeItem(at: unfinished) }
        if job.isCancelled { throw CancellationError() }

        let made = unfinished.appendingPathComponent("\(name).\(type)")
        await job.exporter.export(project: project, events: events, folder: folder, to: made)
        switch job.exporter.state {
        case .finished: break
        case .failed(let problem): throw ToolProblem(problem)
        default: throw CancellationError()
        }
        var file = place.appendingPathComponent("\(name).\(type)"), number = 2
        while FileManager.default.fileExists(atPath: file.path(percentEncoded: false)) {
            file = place.appendingPathComponent("\(name) (\(number)).\(type)")
            number += 1
        }
        try FileManager.default.moveItem(at: made, to: file)
        return file
    }

    /// The folder of the last export, or where videos belong.
    private static func destination() -> URL {
        if let last = UserDefaults.standard.string(forKey: lastDirectoryKey) {
            let folder = URL(fileURLWithPath: last, isDirectory: true)
            if canWrite(into: folder) { return folder }
        }
        return FileManager.default.urls(for: .moviesDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser
    }

    /// Only trying tells: some folders of the user are closed to programs that macOS has not asked the user about.
    private static func canWrite(into folder: URL) -> Bool {
        let file = folder.appendingPathComponent(".kadraj-\(UUID().uuidString)")
        do {
            try Data().write(to: file)
        } catch {
            return false
        }
        try? FileManager.default.removeItem(at: file)
        return true
    }

    /// For the unfinished file, on the same volume, so that moving it from there is instant.
    private static func makeFolder(near place: URL) throws -> URL {
        let fm = FileManager.default
        if let folder = try? fm.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: place, create: true) {
            return folder
        }
        // Shared and external drives can refuse their common temporary folder.
        let folder = place.appendingPathComponent(".kadraj-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: folder, withIntermediateDirectories: false)
        return folder
    }
}
