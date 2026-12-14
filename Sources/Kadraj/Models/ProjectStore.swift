import Foundation
import AppKit
import Observation

/// Owns the on-disk library: ~/Movies/Kadraj/<uuid>.kadraj/{project.json, events.json, transcript.json, screen.mov,
/// camera.mov, thumbnail.jpg}, or film.mp4 / film.mov in place of the two for a video from elsewhere
@MainActor
@Observable
final class ProjectStore {
    static let shared = ProjectStore()

    /// Newest first.
    private(set) var projects: [Project] = []
    /// Folders of recordings whose project.json is there but cannot be read.
    private(set) var unreadable: [URL] = []
    let rootURL: URL

    /// Where each project was found: its folder may have been given another name in Finder.
    private var folders: [UUID: URL] = [:]
    /// The open editors: they have to hear when their recording is renamed or deleted.
    let editors = NSHashTable<EditorViewModel>.weakObjects()

    init(rootURL: URL? = nil) {
        if let rootURL = rootURL ?? Self.testRoot {
            self.rootURL = rootURL
        } else {
            let movies = FileManager.default.urls(for: .moviesDirectory, in: .userDomainMask).first
                ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Movies")
            self.rootURL = movies.appendingPathComponent("Kadraj", isDirectory: true)
        }
        try? FileManager.default.createDirectory(at: self.rootURL, withIntermediateDirectories: true)
        reload()
    }

    /// Tests have a library of their own.
    private static var testRoot: URL? {
        #if KADRAJ_TOOLS
        let path = ProcessInfo.processInfo.environment["KADRAJ_LIBRARY"] ?? ""
        return path.isEmpty ? nil : URL(fileURLWithPath: path, isDirectory: true)
        #else
        return nil
        #endif
    }

    nonisolated static func folderName(for id: UUID) -> String { "\(id.uuidString).kadraj" }

    /// For a folder that is still being filled. The library does not see those that end like this.
    nonisolated static func unfinishedName(for id: UUID) -> String { "\(id.uuidString).\(unfinished)" }
    private nonisolated static let unfinished = "part"

    func folder(for id: UUID) -> URL {
        folders[id] ?? rootURL.appendingPathComponent(Self.folderName(for: id), isDirectory: true)
    }

    func folder(for project: Project) -> URL { folder(for: project.id) }

    func fileURL(_ name: String, in project: Project) -> URL {
        folder(for: project).appendingPathComponent(name)
    }

    /// Creates (if needed) and returns the folder for a new recording.
    func makeFolder(for id: UUID) throws -> URL {
        let url = folder(for: id)
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    func reload() {
        let fm = FileManager.default
        let names = (try? fm.contentsOfDirectory(atPath: rootURL.path)) ?? []
        var list: [Project] = []
        var folders: [UUID: URL] = [:]
        var unreadable: [URL] = []
        for name in names.sorted() {
            let dir = rootURL.appendingPathComponent(name, isDirectory: true)
            let file = dir.appendingPathComponent(Project.fileName)
            guard dir.pathExtension == "kadraj", fm.fileExists(atPath: file.path) else { continue }
            guard let project = Self.read(file) else {
                unreadable.append(dir)
                continue
            }
            if folders[project.id] != nil {
                // The same id twice: a copy made in Finder. The folder with the name given by Kadraj is the real one.
                guard name == Self.folderName(for: project.id) else { continue }
                list.removeAll { $0.id == project.id }
            }
            list.append(project)
            folders[project.id] = dir
        }
        self.folders = folders
        self.unreadable = unreadable
        projects = list.sorted { $0.createdAt > $1.createdAt }
    }

    /// What is left of folders whose program was ended before it had filled them.
    nonisolated static func removeUnfinished(in library: URL) {
        let fm = FileManager.default
        let yesterday = Date(timeIntervalSinceNow: -86_400)
        for name in (try? fm.contentsOfDirectory(atPath: library.path)) ?? [] {
            let folder = library.appendingPathComponent(name, isDirectory: true)
            guard folder.pathExtension == unfinished,
                  UUID(uuidString: folder.deletingPathExtension().lastPathComponent) != nil,
                  let changed = (try? fm.attributesOfItem(atPath: folder.path))?[.modificationDate] as? Date,
                  changed < yesterday else { continue }
            try? fm.removeItem(at: folder)
        }
    }

    func project(id: UUID) -> Project? {
        if let p = projects.first(where: { $0.id == id }) { return p }
        return Self.read(folder(for: id).appendingPathComponent(Project.fileName))
    }

    /// A project.json; nil if there is none that can be read.
    nonisolated static func read(_ file: URL) -> Project? {
        guard let data = try? Data(contentsOf: file) else { return nil }
        return try? JSONDecoder().decode(Project.self, from: data)
    }

    /// What is in a project.json: for the same project always the same.
    nonisolated static func text(of project: Project) throws -> Data {
        let enc = JSONEncoder()
        enc.outputFormatting = [.prettyPrinted, .sortedKeys]
        return try enc.encode(project)
    }

    /// Writes project.json, and nothing else. No list hears of it.
    nonisolated static func write(_ project: Project, to dir: URL) throws {
        try text(of: project).write(to: dir.appendingPathComponent(Project.fileName), options: .atomic)
    }

    /// Writes project.json and updates the in-memory list.
    /// Returns the error when the file could not be written (the caller decides how to tell the user).
    @discardableResult
    func save(_ project: Project) -> Error? {
        save(project, in: folder(for: project))
    }

    /// For editors, which stay with the folder they have opened: if that is deleted, a copy must not be overwritten.
    func save(_ project: Project, in dir: URL) -> Error? {
        // Creating the folder again would bring a deleted recording back, without its video.
        guard FileManager.default.fileExists(atPath: dir.path) else { return ProjectFolderMissing() }
        var failure: Error?
        do {
            try Self.write(project, to: dir)
        } catch {
            failure = error
        }
        if let i = projects.firstIndex(where: { $0.id == project.id }) {
            projects[i] = project
        } else {
            projects.insert(project, at: 0)
            projects.sort { $0.createdAt > $1.createdAt }
        }
        return failure
    }

    func events(for project: Project) -> RecordingEvents {
        RecordingEvents.load(for: project, in: folder(for: project))
    }

    /// Renames the recording in an open editor too: its next save would otherwise bring the old name back.
    func rename(_ project: Project, to name: String) -> Error? {
        // Claude may have changed its version since the list was made.
        var renamed = Self.read(fileURL(Project.fileName, in: project)) ?? project
        renamed.name = name
        if let error = save(renamed) {
            reload()   // the list keeps showing the old name
            return error
        }
        for editor in editors.allObjects where editor.project.id == project.id { editor.rename(name) }
        return nil
    }

    /// Moves the project folder to the Trash and closes the editor that has the recording open.
    func delete(_ project: Project) -> Error? {
        let dir = folder(for: project)
        do {
            try FileManager.default.trashItem(at: dir, resultingItemURL: nil)
        } catch {
            // Already removed in Finder is fine too.
            if FileManager.default.fileExists(atPath: dir.path) { return error }
        }
        projects.removeAll { $0.id == project.id }
        folders[project.id] = nil
        for editor in editors.allObjects where editor.project.id == project.id { editor.recordingWasDeleted() }
        return nil
    }

    func revealInFinder(_ project: Project) {
        NSWorkspace.shared.activateFileViewerSelecting([folder(for: project)])
    }
}

private struct ProjectFolderMissing: LocalizedError {
    var errorDescription: String? { String(localized: "Kaydın klasörü bulunamadı. Silinmiş ya da taşınmış olabilir.") }
}
