import Foundation
import AppKit
import Observation

/// Owns the on-disk library: ~/Movies/Kadraj/<uuid>.kadraj/{project.json, events.json, screen.mov, camera.mov, thumbnail.jpg}
@MainActor
@Observable
final class ProjectStore {
    static let shared = ProjectStore()

    /// Newest first.
    private(set) var projects: [Project] = []
    let rootURL: URL

    init(rootURL: URL? = nil) {
        if let rootURL {
            self.rootURL = rootURL
        } else {
            let movies = FileManager.default.urls(for: .moviesDirectory, in: .userDomainMask).first
                ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Movies")
            self.rootURL = movies.appendingPathComponent("Kadraj", isDirectory: true)
        }
        try? FileManager.default.createDirectory(at: self.rootURL, withIntermediateDirectories: true)
        reload()
    }

    nonisolated static func folderName(for id: UUID) -> String { "\(id.uuidString).kadraj" }

    func folder(for id: UUID) -> URL {
        rootURL.appendingPathComponent(Self.folderName(for: id), isDirectory: true)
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
        let items = (try? fm.contentsOfDirectory(at: rootURL, includingPropertiesForKeys: nil)) ?? []
        var list: [Project] = []
        let decoder = JSONDecoder()
        for dir in items where dir.pathExtension == "kadraj" {
            let file = dir.appendingPathComponent(Project.fileName)
            if let data = try? Data(contentsOf: file),
               let p = try? decoder.decode(Project.self, from: data) {
                list.append(p)
            }
        }
        projects = list.sorted { $0.createdAt > $1.createdAt }
    }

    func project(id: UUID) -> Project? {
        if let p = projects.first(where: { $0.id == id }) { return p }
        let file = folder(for: id).appendingPathComponent(Project.fileName)
        guard let data = try? Data(contentsOf: file) else { return nil }
        return try? JSONDecoder().decode(Project.self, from: data)
    }

    /// Writes project.json and updates the in-memory list.
    func save(_ project: Project) {
        let dir = folder(for: project)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let enc = JSONEncoder()
        enc.outputFormatting = [.prettyPrinted, .sortedKeys]
        if let data = try? enc.encode(project) {
            try? data.write(to: dir.appendingPathComponent(Project.fileName), options: .atomic)
        }
        if let i = projects.firstIndex(where: { $0.id == project.id }) {
            projects[i] = project
        } else {
            projects.insert(project, at: 0)
            projects.sort { $0.createdAt > $1.createdAt }
        }
    }

    func events(for project: Project) -> RecordingEvents {
        RecordingEvents.load(from: fileURL(Project.eventsFileName, in: project))
    }

    /// Moves the project folder to the Trash.
    func delete(_ project: Project) {
        try? FileManager.default.trashItem(at: folder(for: project), resultingItemURL: nil)
        projects.removeAll { $0.id == project.id }
    }

    func revealInFinder(_ project: Project) {
        NSWorkspace.shared.activateFileViewerSelecting([folder(for: project)])
    }
}
