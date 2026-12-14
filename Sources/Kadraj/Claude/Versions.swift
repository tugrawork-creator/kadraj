import AppKit
import CryptoKit
import Foundation
import os

/// Beside the project of a version that Claude has made: which recording it comes from, and how Claude has left it.
/// Kadraj for Windows writes the same file.
struct VersionNote: Codable {
    static let fileName = "claude.json"

    /// The recording of the user
    var original: UUID
    /// The project as Claude has written it last, see Versions.print
    var print: String = ""
    /// The areas that Claude has covered
    var masks: [UUID] = []
}

extension VersionNote {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(original: try c.decode(UUID.self, forKey: .original), print: c.value(.print, or: ""),
                  masks: c.elements(.masks))
    }

    /// nil: this recording was not made by Claude.
    static func load(from folder: URL) -> VersionNote? {
        guard let data = try? Data(contentsOf: folder.appendingPathComponent(fileName)) else { return nil }
        return try? JSONDecoder().decode(VersionNote.self, from: data)
    }

    /// Into the file that is there, if there is one, not into a new one in its place: an editor may be waiting for the
    /// lock on it, see VersionLock. Without a readable note a version counts as the user's own, so nothing can get lost.
    func save(to folder: URL) throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(self).write(to: folder.appendingPathComponent(Self.fileName))
    }
}

/// Held by an editor as long as it has a version open. It would write its own state over any change from outside.
/// Recordings that Claude has not made need none.
final class VersionLock {
    private var file: Int32

    /// nil: this is no version, or its disk knows no locks.
    init?(folder: URL) {
        file = open(folder.appendingPathComponent(VersionNote.fileName).path, O_RDONLY | O_CLOEXEC)
        guard file >= 0 else { return nil }
        // Waits while Claude is writing the version, which takes no time.
        guard flock(file, LOCK_SH) == 0 else {
            release()
            return nil
        }
    }

    func release() {
        guard file >= 0 else { return }
        close(file)
        file = -1
    }

    deinit {
        release()
    }
}

/// What Claude edits is never the recording of the user but a version of it: a recording of its own in the library,
/// which shares the films with the original. It needs no room on the disk, and both can be deleted without the other.
enum Versions {
    /// What a version takes over besides the films.
    private static let copied = [Project.eventsFileName, Project.transcriptFileName, Project.thumbnailFileName]
    /// So much stays free on the disk if the films have to be copied (bytes).
    private static let reserve: Int64 = 2 << 30
    /// The library does not see folders that end like this.
    private static let unfinished = "part"
    private static let log = Logger(subsystem: Bundle.main.bundleIdentifier ?? "Kadraj", category: "Claude")

    /// Tells whether anything in a project was changed since, except its name.
    static func print(of p: Project) -> String {
        var unnamed = p
        unnamed.name = ""
        // What cannot be written has no print, and never was in a file.
        guard let text = try? ProjectStore.text(of: unnamed) else { return "" }
        return Data(SHA256.hash(data: text)).base64EncodedString()
    }

    /// Open in an editor, see VersionLock.
    static func isOpen(_ folder: URL) -> Bool {
        let file = openAlone(folder)
        if let file, file >= 0 { close(file) }
        return file == nil
    }

    /// Locks a version until the file is closed, so that no editor opens it. nil: one has it open. -1: there is nothing
    /// to lock, or the disk knows no locks.
    private static func openAlone(_ folder: URL) -> Int32? {
        let file = open(folder.appendingPathComponent(VersionNote.fileName).path, O_RDONLY | O_CLOEXEC)
        guard file >= 0, flock(file, LOCK_EX | LOCK_NB) != 0 else { return file }
        let isHeld = errno == EWOULDBLOCK
        close(file)
        return isHeld ? nil : -1
    }

    /// A name that no other recording has: "Name", "Name 2", "Name 3" ...
    static func freeName(_ name: String, among projects: [Project]) -> String {
        func isTaken(_ name: String) -> Bool {
            projects.contains { $0.name.caseInsensitiveCompare(name) == .orderedSame }
        }
        var start = name
        // What comes after "Name 2" is "Name 3", if there is a "Name".
        if isTaken(name), let space = name.lastIndex(of: " ") {
            let number = name[name.index(after: space)...], before = String(name[..<space])
            let isNumber = !number.isEmpty && number.allSatisfy { $0.isASCII && $0.isNumber }
            if isNumber, !before.isEmpty, isTaken(before) { start = before }
        }
        var free = start, number = 2
        while isTaken(free) {
            free = "\(start) \(number)"
            number += 1
        }
        return free
    }

    /// Puts an edited copy of a recording into the library, as one of its own. It appears there all at once.
    /// - folder: that of the recording
    /// - edited: with a new id
    /// Returns the new folder.
    static func make(in library: URL, from folder: URL, _ edited: Project, _ note: VersionNote) throws -> URL {
        let fm = FileManager.default
        let place = library.appendingPathComponent(ProjectStore.folderName(for: edited.id), isDirectory: true)
        let making = library.appendingPathComponent("\(edited.id.uuidString).\(unfinished)", isDirectory: true)
        removeUnfinished(in: library)
        do {
            try fm.createDirectory(at: making, withIntermediateDirectories: false)
            try share(edited.screen.file, from: folder, to: making)
            if let camera = edited.camera, camera.file != edited.screen.file {
                try share(camera.file, from: folder, to: making)
            }
            for name in copied {
                let file = folder.appendingPathComponent(name)
                if fm.fileExists(atPath: file.path) { try fm.copyItem(at: file, to: making.appendingPathComponent(name)) }
            }
            try write(edited, note, to: making)
            try fm.moveItem(at: making, to: place)
            return place
        } catch {
            try? fm.removeItem(at: making)
            if error is ToolProblem { throw error }
            throw ToolProblem("The new version could not be written into the library: " + error.localizedDescription)
        }
    }

    /// What is left of versions whose program was ended before they were finished.
    private static func removeUnfinished(in library: URL) {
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

    /// Writes a version again that Claude has made before. false: somebody has it open, so nothing was written.
    static func change(_ folder: URL, to edited: Project, _ note: VersionNote) throws -> Bool {
        guard let lock = openAlone(folder) else { return false }
        defer { if lock >= 0 { close(lock) } }
        do {
            try write(edited, note, to: folder)
        } catch {
            throw ToolProblem("The version could not be written: " + error.localizedDescription)
        }
        return true
    }

    private static func write(_ edited: Project, _ note: VersionNote, to folder: URL) throws {
        // As it will be read again: what is out of range is put right then.
        let project = try JSONDecoder().decode(Project.self, from: ProjectStore.text(of: edited))
        var note = note
        note.print = print(of: project)
        try note.save(to: folder)
        try ProjectStore.write(project, to: folder)
    }

    /// The library shows what was made of the recording, not the recording.
    static func drawThumbnail(_ p: Project, _ events: RecordingEvents, folder: URL) async {
        do {
            let moment = p.timeMap.sourceTime(atOutput: p.outputDuration * 0.3)
            let picture = try await Sheet.picture(p, events, folder: folder, at: moment, longSide: 640)
            let bitmap = NSBitmapImageRep(cgImage: picture)
            let jpeg = bitmap.representation(using: .jpeg, properties: [.compressionFactor: 0.82])
            try jpeg?.write(to: folder.appendingPathComponent(Project.thumbnailFileName), options: .atomic)
        } catch {
            // Then it keeps the one of the original.
            log.error("thumbnail.jpg: \(error.localizedDescription, privacy: .public)")
        }
    }

    // MARK: - The films

    /// The same film once more, without needing room for it: a clone, which shares its blocks until one of the two is
    /// changed, or else the same file under a second name. Only where the disk can do neither it is copied.
    private static func share(_ name: String, from: URL, to: URL) throws {
        let fm = FileManager.default
        let film = from.appendingPathComponent(name).resolvingSymlinksInPath(), second = to.appendingPathComponent(name)
        if canClone(film, into: to) {
            try fm.copyItem(at: film, to: second)
            return
        }
        do {
            try fm.linkItem(at: film, to: second)
            return
        } catch {
            guard let free = RecDiskSpace.free(at: to), free >= RecordingFolder.size(of: film) + reserve else {
                throw ToolProblem("There is not enough room on the disk to copy the film of this recording, and it cannot be shared here ("
                    + error.localizedDescription + ").")
            }
        }
        try fm.copyItem(at: film, to: second)
    }

    /// Only within one volume. Anywhere else copyItem would really copy, without asking how much room there is.
    private static func canClone(_ film: URL, into folder: URL) -> Bool {
        let key = URLResourceKey.volumeIdentifierKey
        guard let here = try? film.resourceValues(forKeys: [key, .volumeSupportsFileCloningKey]),
              let there = try? folder.resourceValues(forKeys: [key]),
              here.volumeSupportsFileCloning == true,
              let a = here.volumeIdentifier, let b = there.volumeIdentifier else { return false }
        return a.isEqual(b)
    }
}
