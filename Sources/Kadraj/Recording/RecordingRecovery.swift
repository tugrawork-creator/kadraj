import Foundation
import Observation

/// Finds recordings that were cut short (crash, Force Quit, power cut, full disk) and turns them back into
/// normal projects.
@MainActor
@Observable
final class RecordingRecovery {
    static let shared = RecordingRecovery()

    /// One unfinished recording: a `.kadraj` folder that holds a screen.mov but no project.json.
    struct Item: Identifiable, Hashable {
        let folder: URL
        /// When the recording was started (the folder's date when that is unknown).
        let date: Date
        /// Size of everything in the folder, in bytes.
        let bytes: Int64

        var id: String { folder.lastPathComponent }
    }

    /// Newest first; empty when there is nothing to recover.
    private(set) var items: [Item] = []

    @ObservationIgnored private let customStore: ProjectStore?
    @ObservationIgnored private var recoveries: [String: Task<Project, Error>] = [:]
    /// Only the newest scan may change `items`.
    @ObservationIgnored private var scanNumber = 0

    private var store: ProjectStore { customStore ?? .shared }

    /// `store`: the library to look through (default: the user's own).
    init(store: ProjectStore? = nil) {
        customStore = store
    }

    /// Looks through the library folder again. Cheap; never lists the recording that is running right now.
    func scan() {
        scanNumber += 1
        let number = scanNumber
        let root = store.rootURL
        Task { [weak self] in
            let found = await Task.detached(priority: .utility) { Self.unfinished(in: root) }.value
            guard let self, number == self.scanNumber else { return }
            if self.items != found.items { self.items = found.items }
            guard found.hasUndecided else { return }
            // A folder that may or may not be in use: that is settled in a minute.
            DispatchQueue.main.asyncAfter(deadline: .now() + 65) { [weak self] in
                guard let self, number == self.scanNumber else { return }
                self.scan()
            }
        }
    }

    /// Rebuilds project.json (plus events and thumbnail). The returned project is already in the library.
    /// Throws an error with a Turkish `localizedDescription` when the video cannot be saved.
    func recover(_ item: Item) async throws -> Project {
        if let running = recoveries[item.id] { return try await running.value }     // a second click
        let task = Task { try await self.rebuild(item) }
        recoveries[item.id] = task
        defer { recoveries[item.id] = nil }
        return try await task.value
    }

    /// Moves the folder to the Trash.
    func discard(_ item: Item) throws {
        try FileManager.default.trashItem(at: item.folder, resultingItemURL: nil)
        items.removeAll { $0.id == item.id }
    }

    // MARK: - Private

    private func rebuild(_ item: Item) async throws -> Project {
        let name = item.folder.deletingPathExtension().lastPathComponent
        let known = UUID(uuidString: name).flatMap { $0.uuidString == name ? $0 : nil }
        let id = known ?? UUID()
        let project = try await RecordingRebuilder.rebuild(item.folder, id: id, style: SavedStyles.shared.standard)

        let folder = store.folder(for: id)
        if known == nil {
            // For example a copy made in the Finder: the library finds folders by their id.
            try FileManager.default.moveItem(at: item.folder, to: folder)
        }
        if let error = store.save(project) {
            store.reload()      // save() has listed the project although it isn't on the disk
            scan()
            throw RecError.projectNotSaved(error)
        }
        RecordingFolder.removeLeftovers(in: folder)
        items.removeAll { $0.id == item.id }
        return project
    }

    /// `hasUndecided`: there are folders that may belong to a recording in progress.
    private nonisolated static func unfinished(in root: URL) -> (items: [Item], hasUndecided: Bool) {
        var items: [Item] = []
        var hasUndecided = false
        ProjectStore.removeUnfinished(in: root)
        for folder in RecordingFolder.contents(of: root) where folder.pathExtension == "kadraj" {
            let files = RecordingFolder.contents(of: folder)
            guard !files.contains(where: { $0.lastPathComponent == Project.fileName }),
                  files.contains(where: {
                      $0.lastPathComponent == RecordingFolder.screenFileName && RecordingFolder.size(of: $0) > 0
                  }) else { continue }
            if RecordingFolder.isInUse(folder) {
                hasUndecided = true
                continue
            }
            let date = RecordingMarker.load(from: folder)?.createdAt ?? RecordingFolder.creationDate(of: folder)
            items.append(Item(folder: folder, date: date ?? .distantPast,
                              bytes: files.reduce(0) { $0 + RecordingFolder.size(of: $1) }))
        }
        return (items.sorted { $0.date > $1.date }, hasUndecided)
    }
}
