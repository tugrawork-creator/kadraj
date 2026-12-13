import Foundation

/// The subtitles as a file of their own: YouTube takes it, and players show it if it lies beside the video.
enum SubtitleFile {
    static let fileExtension = "srt"

    /// "Video" -> "Video.tr.srt": the language in the name is how players tell several files apart.
    static func name(for video: String, text: SpokenText) -> String {
        // Whatever a damaged or prepared project says its language is, the name must not lead into another folder.
        let language: String = text.transcript.language.filter { c in
            c.isASCII && (c.isLetter || c.isNumber || c == "-")
        }
        return language.isEmpty ? "\(video).\(fileExtension)" : "\(video).\(language).\(fileExtension)"
    }

    /// false if all that is said was cut out of the video, or is too fast to be read.
    static func hasLines(_ project: Project, _ text: SpokenText) -> Bool {
        !Subtitles.forFile(project: project, text: text).cues.isEmpty
    }

    static func write(_ project: Project, _ text: SpokenText, to url: URL) throws {
        let content = Subtitles.forFile(project: project, text: text).srt()
        try Data(content.utf8).write(to: url, options: .atomic)
    }

    /// Beside a finished video, if the project asks for it. nil = there is nothing to write.
    ///
    /// hasReplaced: the video has taken the place of an older one. Then the subtitles of that one go too, or players
    /// would show them with the new video; but into the Trash, for somebody may have worked on them. Any other file
    /// that has this name is left alone: nobody was asked about it.
    static func writeBeside(_ video: URL, hasReplaced: Bool, project: Project, text: SpokenText?) throws -> URL? {
        guard project.export.format != .gif, let text else { return nil }
        let fm = FileManager.default
        let folder = video.deletingLastPathComponent(), start = video.deletingPathExtension().lastPathComponent
        var url = folder.appendingPathComponent(name(for: start, text: text))
        let isWanted = project.export.subtitleFile && hasLines(project, text)
        var isFolder: ObjCBool = false
        if hasReplaced, fm.fileExists(atPath: url.path(percentEncoded: false), isDirectory: &isFolder), !isFolder.boolValue,
           isWanted || !fits(url, Subtitles.forFile(project: project, text: text).srt()) {
            do { try fm.trashItem(at: url, resultingItemURL: nil) } catch { setAside(url) }
        }
        guard isWanted else { return nil }
        var number = 2
        while fm.fileExists(atPath: url.path(percentEncoded: false)) {
            url = folder.appendingPathComponent(name(for: "\(start) (\(number))", text: text))
            number += 1
        }
        try write(project, text, to: url)
        return url
    }

    /// Whether a file has the times of this cut. Its words may be others: somebody may have corrected them by hand.
    private static func fits(_ file: URL, _ content: String) -> Bool {
        guard let data = try? Data(contentsOf: file) else { return false }
        return times(String(decoding: data, as: UTF8.self)) == times(content)
    }

    private static func times(_ content: String) -> [Substring] {
        content.split(whereSeparator: \.isNewline).filter { $0.contains(" --> ") }
    }

    /// Where there is no Trash the old file stays, under a name that no player takes.
    private static func setAside(_ file: URL) {
        let path = file.path(percentEncoded: false)
        var old = path + ".bak", number = 2
        while FileManager.default.fileExists(atPath: old) {
            old = "\(path) (\(number)).bak"
            number += 1
        }
        try? FileManager.default.moveItem(atPath: path, toPath: old)
    }
}
