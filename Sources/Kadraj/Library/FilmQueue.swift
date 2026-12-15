import Foundation
import Observation

/// Films on their way into the library, one after the other. Goes on when the window of the library is closed.
@MainActor
@Observable
final class FilmQueue {
    static let shared = FilmQueue()

    struct News: Equatable {
        let title: String
        let detail: String
        /// Some film could not be opened.
        let isBad: Bool
    }

    /// So many files of a kind are named in the news; the others are counted.
    private static let mostNamed = 3

    /// The name of the file that it is about at the moment; nil: nothing is done.
    private(set) var current: String?
    /// Which of how many it is.
    private(set) var number = 0
    private(set) var count = 0
    /// How much of the file is copied (0 ... 1); nil: nothing is copied (yet).
    private(set) var copied: Double?
    /// What there is to tell about the films of the last time.
    private(set) var news: News?
    /// The only film that was asked for, once it is in the library.
    private(set) var ready: UUID?

    @ObservationIgnored private var waiting: [URL] = []
    @ObservationIgnored private var refused: [String] = []
    @ObservationIgnored private var remarks: [String] = []
    @ObservationIgnored private var added: [UUID] = []
    @ObservationIgnored private var work: Task<Void, Never>?
    /// The new recording that is being made.
    @ObservationIgnored private var making: UUID?

    var isBusy: Bool { current != nil }

    func add(_ files: [URL]) {
        guard !files.isEmpty else { return }
        if !isBusy {
            forget()
            (number, count, added, ready) = (0, 0, [], nil)
        }
        waiting += files
        count += files.count
        if !isBusy { next() }
    }

    /// The user has read the news.
    func forget() {
        (news, refused, remarks) = (nil, [], [])
    }

    /// What is in the library already stays there.
    func cancel() {
        guard isBusy else { return }
        work?.cancel()
        (work, making, current, copied, waiting) = (nil, nil, nil, nil, [])
        summarize()
    }

    /// Kadraj quits: nobody is there any more to clean up behind a film that is only half there.
    func leave() {
        guard let making else { return }
        work?.cancel()
        let folder = ProjectStore.shared.rootURL.appendingPathComponent(ProjectStore.unfinishedName(for: making))
        // The copy only stops at its next piece, and may be making its file in this very moment: a folder that is being
        // deleted stays then. So once more a little later, before Kadraj is gone.
        for round in 0..<4 {
            try? FileManager.default.removeItem(at: folder)
            if round > 0, !FileManager.default.fileExists(atPath: folder.path) { return }
            Thread.sleep(forTimeInterval: 0.1)
        }
    }

    private func next() {
        copied = nil
        guard !waiting.isEmpty else {
            (work, making, current) = (nil, nil, nil)
            summarize()
            if count == 1 { ready = added.first }
            return
        }
        let file = waiting.removeFirst(), id = UUID(), library = ProjectStore.shared.rootURL
        (making, current) = (id, file.lastPathComponent)
        number += 1
        work = Task {
            do {
                let film = try await FilmImport.run(file, into: library, id: id) { done in
                    Task { @MainActor in self.hasCopied(done, of: id) }
                }
                finish(film, id)
            } catch {
                finish(error, id)
            }
        }
    }

    /// Late news of a film that nobody wants any more would show up with the next one.
    private func hasCopied(_ done: Double, of id: UUID) {
        if making == id { copied = done }
    }

    private func finish(_ film: ImportedFilm, _ id: UUID) {
        guard making == id else {
            // It was finished before it heard that it is not wanted. The file it came from is still there.
            try? FileManager.default.removeItem(at: ProjectStore.shared.folder(for: id))
            return
        }
        added.append(id)
        if let note = film.note { remarks.append(line(note)) }
        ProjectStore.shared.reload()
        next()
    }

    private func finish(_ error: Error, _ id: UUID) {
        guard making == id else { return }
        refused.append(line(error.localizedDescription))
        next()
    }

    private func line(_ text: String) -> String { "“\(current ?? "")”: \(text)" }

    private func summarize() {
        var lines: [String] = []
        for all in [refused, remarks] {
            lines += all.prefix(Self.mostNamed)
            let others = all.count - Self.mostNamed
            if others > 0 { lines.append(String(localized: "ve \(others) video daha")) }
        }
        guard !lines.isEmpty else { return }
        let failed = refused.count
        var title = String(localized: "Video kütüphanede")
        if failed == 1 { title = String(localized: "Video açılamadı") }
        if failed > 1 { title = String(localized: "\(failed) video açılamadı") }
        news = News(title: title, detail: lines.joined(separator: "\n"), isBad: failed > 0)
    }
}
