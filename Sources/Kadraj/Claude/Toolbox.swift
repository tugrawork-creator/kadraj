import Foundation

/// What Claude can do with the recordings. What the tools are called and what they are called with is written in
/// Resources/claude/tools.json. Several can be called at a time. Says the same as on Windows (Toolbox.cs).
final class Toolbox: @unchecked Sendable {
    private static let names = ["list_recordings", "read_recording", "look", "edit_recording", "export_video"]

    private let hearing = Hearing()
    private let exports = Exports()
    /// Versions are written one after the other.
    private let writing = Turn()

    init() {}

    func has(_ name: String) -> Bool {
        Self.names.contains(name)
    }

    /// Throws a ToolProblem whose message tells what can be done about it. The result is the "content" of the answer.
    func call(_ name: String, _ arguments: [String: Any],
              _ progress: @escaping ToolProgress) async throws -> [[String: Any]] {
        let a = Arguments(arguments)
        switch name {
        case "list_recordings": return try await list(a)
        case "read_recording": return try await read(a, progress)
        case "look": return try await look(a, progress)
        case "edit_recording": return try await edit(a, progress)
        case "export_video": return try await export(a, progress)
        default: throw ToolProblem("Unknown tool: " + name)
        }
    }

    /// Ends listening and exporting, and returns once nothing unfinished is left, if that does not take too long.
    func stop() async {
        hearing.stop()
        await exports.stop()
        let end = ProcessInfo.processInfo.systemUptime + 4
        while await writing.isTaken, ProcessInfo.processInfo.systemUptime < end {
            try? await Task.sleep(for: .milliseconds(20))
        }
    }

    private static func words(_ text: String) -> [String: Any] {
        ["type": "text", "text": text]
    }

    private static func picture(_ jpeg: Data) -> [String: Any] {
        ["type": "image", "mimeType": "image/jpeg", "data": jpeg.base64EncodedString()]
    }

    // MARK: - Recordings

    /// The library as it is now.
    private struct Library {
        var root: URL
        /// Newest first
        var projects: [Project]
        var folders: [UUID: URL]

        static func open() async -> Library {
            await MainActor.run {
                let store = ProjectStore()
                var folders: [UUID: URL] = [:]
                for p in store.projects { folders[p.id] = store.folder(for: p) }
                return Library(root: store.rootURL, projects: store.projects, folders: folders)
            }
        }

        func folder(of p: Project) -> URL {
            folders[p.id] ?? root.appendingPathComponent(ProjectStore.folderName(for: p.id), isDirectory: true)
        }
    }

    /// A recording with everything that belongs to it.
    private struct Recording {
        var project: Project
        /// What is in its project.json. It is something else as soon as somebody changes the recording. A part without an
        /// id gets another one each time it is read, so two projects could not be compared.
        var text: Data?
        var folder: URL
        var events: RecordingEvents
        /// nil: it is one of the user's.
        var note: VersionNote?
    }

    private static func exists(_ name: String, in folder: URL) -> Bool {
        FileManager.default.fileExists(atPath: folder.appendingPathComponent(name).path)
    }

    private static func find(_ a: Arguments, in library: Library) throws -> Recording {
        guard let id = a.text("recording") else {
            throw ToolProblem("Which recording? Its id belongs into the field recording. list_recordings tells the ids.")
        }
        let plain = id.replacingOccurrences(of: "-", with: "")
            .trimmingCharacters(in: CharacterSet(charactersIn: "{}")).uppercased()
        var found: [Project] = []
        if plain.count >= 4 {
            found = library.projects.filter {
                $0.id.uuidString.replacingOccurrences(of: "-", with: "").hasPrefix(plain)
            }
        }
        if found.isEmpty {
            found = library.projects.filter { $0.name.localizedCaseInsensitiveCompare(id) == .orderedSame }
        }
        guard found.count == 1, let listed = found.first else {
            let start = found.isEmpty ? "There is no recording" : "There is more than one recording"
            throw ToolProblem("\(start) \"\(id)\". list_recordings tells the ids.")
        }
        let folder = library.folder(of: listed)
        let text = try? Data(contentsOf: folder.appendingPathComponent(Project.fileName))
        let project = text.flatMap { try? JSONDecoder().decode(Project.self, from: $0) } ?? listed
        for film in [project.screen.file, project.camera?.file].compactMap({ $0 }) where !exists(film, in: folder) {
            throw ToolProblem("The film \(film) of this recording is missing, so nothing can be done with it.")
        }
        return Recording(project: project, text: text, folder: folder,
                         events: RecordingEvents.load(for: project, in: folder), note: VersionNote.load(from: folder))
    }

    /// Capital letters don't matter, and neither do the dots and hooks of Turkish.
    private static func contains(_ name: String, _ part: String) -> Bool {
        let name = name.replacingOccurrences(of: "ı", with: "i"), part = part.replacingOccurrences(of: "ı", with: "i")
        return name.range(of: part, options: [.caseInsensitive, .diacriticInsensitive], range: nil,
                          locale: Locale(identifier: "en_US_POSIX")) != nil
    }

    private func list(_ a: Arguments) async throws -> [[String: Any]] {
        let search = a.text("search")
        let limit = a.whole("limit", 1, 100) ?? 20
        try a.check()
        let library = await Library.open()
        var found = library.projects
        if let search { found = found.filter { Self.contains($0.name, search) } }
        var text: String
        if found.isEmpty {
            text = "There are no recordings yet. The user makes them with Kadraj."
            if let search { text = "No recording has \"\(search)\" in its name." }
        } else {
            text = "\(found.count)" + (found.count == 1 ? " recording" : " recordings, newest first")
            if found.count > limit { text += ", the first \(limit)" }
            text += ":"
        }
        for p in found.prefix(limit) {
            let folder = library.folder(of: p)
            text += "\n- " + Digest.card(p, original: VersionNote.load(from: folder)?.original,
                                         hasText: Self.exists(Project.transcriptFileName, in: folder))
        }
        return [Self.words(text)]
    }

    // MARK: - Reading

    private func read(_ a: Arguments, _ progress: @escaping ToolProgress) async throws -> [[String: Any]] {
        let r = try Self.find(a, in: await Library.open())
        let p = r.project
        let isPart = a.has("from") || a.has("to")
        let from = a.time("from", p.duration) ?? 0, to = a.time("to", p.duration) ?? p.duration
        if to <= from { a.complain("to", "has to be later than from") }
        try a.check()
        let microphone = self.microphone(of: r)
        var computer: Listening?
        if p.screen.hasSystemAudio {
            computer = hearing.begin(r.folder.appendingPathComponent(p.screen.file), duration: p.duration)
        }
        try await Hearing.wait(for: [microphone, computer].compactMap { $0 }, progress)
        // Once is enough: who reads a part has read all of it before.
        let camera = isPart ? nil : await Self.cameraInside(r)
        return [Self.words(Digest.write(p, r.events, original: r.note?.original, from: from, to: to, isPart: isPart,
                                        microphone: microphone, computer: computer, camera: camera))]
    }

    /// Where a film from elsewhere seems to have a camera in its picture, as streams do. nil: nowhere, or that is known
    /// already.
    private static func cameraInside(_ r: Recording) async -> CGRect? {
        guard r.project.screen.isFilm, !r.project.hasCameraVideo else { return nil }
        return await FaceFinder.find(in: r.folder.appendingPathComponent(r.project.screen.file),
                                     at: FaceFinder.moments(in: r.project))
    }

    /// nil: there is none.
    private func microphone(of r: Recording) -> Listening? {
        guard r.project.hasMicAudio, let camera = r.project.camera else { return nil }
        return hearing.begin(r.folder.appendingPathComponent(camera.file), duration: r.project.duration)
    }

    /// nil: nobody can be heard.
    private func voice(of r: Recording, _ progress: @escaping ToolProgress) async throws -> WordTimes? {
        guard let microphone = self.microphone(of: r) else { return nil }
        try await Hearing.wait(for: [microphone], progress)
        guard microphone.isDone else {
            let percent = Arguments.say(microphone.progress * 100, 0)
            throw ToolProblem("Still listening to the sound (\(percent) %), so nothing was changed yet. Call this again with the same arguments.")
        }
        return Digest.voice(of: microphone, in: r.project)
    }

    // MARK: - Looking

    private func look(_ a: Arguments, _ progress: @escaping ToolProgress) async throws -> [[String: Any]] {
        let r = try Self.find(a, in: await Library.open())
        let p = r.project, map = p.timeMap
        let view = a.choice("view", ["screen", "camera", "video"]) ?? 0
        let isVideo = view == 2
        if view == 1, !p.hasCameraVideo {
            a.complain("view", p.screen.isCamera ? "this recording is one of the camera alone: use \"screen\""
                : "there is no camera picture in this recording. If a face is seen in it, use \"screen\" with area")
        }
        var times = a.times("times", p.duration, Sheet.most) ?? []
        let from = a.time("from", p.duration) ?? 0, to = a.time("to", p.duration) ?? p.duration
        let count = a.whole("count", 1, Sheet.most) ?? 12
        if to <= from { a.complain("to", "has to be later than from") }
        let area = a.object("area")?.rectangle(0.02)
        if area != nil, view != 0 { a.complain("area", "is only for view \"screen\"") }
        try a.check()
        if times.isEmpty { times = Self.spread(from, to, count, isVideo ? map : nil) }

        var moments: [Double] = [], labels: [String] = [], places: [String] = []
        for t in times {
            // The last picture of a film stands a little before its end.
            let moment = min(t, max(0, p.duration - 0.05)), said = Arguments.say(t)
            if isVideo {
                guard let shown = map.outputTime(atSource: moment) else {
                    moments.append(.nan)
                    labels.append(said + " cut out")
                    places.append(said + " (cut out)")
                    continue
                }
                let isElsewhere = abs(shown - moment) > 0.05
                places.append(isElsewhere ? "\(said) (in the video at \(Arguments.say(shown, 1)))" : said)
            } else {
                places.append(said)
            }
            moments.append(moment)
            labels.append(said)
        }
        let drawn = view == 0 ? Sheet.screenOnly(p, area) : view == 1 ? Sheet.cameraOnly(p) : p
        let jpeg = try await Sheet.draw(drawn, r.events, folder: r.folder, times: moments, labels: labels) { done in
            progress(done, "Drawing")
        }
        let what = ["The screen", "The camera", "The edited video"][view]
        let order = times.count > 1 ? ", row by row from the left." : "."
        let text = "\(what) of \(Digest.id(of: p.id)) at \(places.joined(separator: ", ")) s\(order)"
        return [Self.words(text), Self.picture(jpeg)]
    }

    /// - map: nil = spread over the recording. Otherwise over what the video has of it.
    private static func spread(_ from: Double, _ to: Double, _ count: Int, _ map: TimeMap?) -> [Double] {
        let start = map?.nearestOutputTime(atSource: from) ?? from, end = map?.nearestOutputTime(atSource: to) ?? to
        return (0..<count).map { i in
            // The middle of each of as many equal parts: the very beginning and the very end are seldom worth a look.
            let t = start + (end - start) * (Double(i) + 0.5) / Double(count)
            let source = map?.sourceTime(atOutput: t) ?? t
            return (source * 100).rounded(.toNearestOrEven) / 100
        }
    }

    // MARK: - Editing

    private func edit(_ a: Arguments, _ progress: @escaping ToolProgress) async throws -> [[String: Any]] {
        await writing.take()
        do {
            let answer = try await change(a, progress)
            await writing.pass()
            return answer
        } catch {
            await writing.pass()
            throw error
        }
    }

    private func change(_ a: Arguments, _ progress: @escaping ToolProgress) async throws -> [[String: Any]] {
        try Task.checkCancellation()
        let library = await Library.open()
        let r = try Self.find(a, in: library)
        let plan = EditPlan(r.project, r.events, a)
        var isNew = (a.flag("new_version") ?? false) || r.note == nil
        let own = r.note?.areas(in: r.project) ?? []
        let masks = try await plan.apply(own: own) { try await self.voice(of: r, progress) }
        // Listening takes a while. If the user has changed or renamed the recording meanwhile, this begins anew with what
        // they have made of it; what was heard is remembered.
        let now = try? Data(contentsOf: r.folder.appendingPathComponent(Project.fileName))
        if now != r.text { return try await change(a, progress) }
        var edited = plan.project
        let changed = (r.note?.areas ?? []).filter { area in
            !own.contains(area.id) && r.project.masks.contains { $0.id == area.id }
        }
        if a.has("hide"), !changed.isEmpty {
            plan.notes.append("The user has changed an area that you had hidden. It stays hidden as they left it; hide does not replace it any more.")
        }
        if !isNew, let note = r.note, Versions.print(of: r.project) != note.print {
            isNew = true
            plan.notes.append("The user has changed this version since. It stays as they left it, and your changes went into a new one that begins with theirs.")
        }
        try Task.checkCancellation()

        let note = VersionNote(original: r.note?.original ?? r.project.id,
                               areas: edited.masks.filter { masks.contains($0.id) })
        var folder = r.folder
        if !isNew {
            switch try Versions.change(folder, to: edited, note, ifStill: r.text) {
            case .written:
                break
            case .open:
                isNew = true
                plan.notes.append("The user has this version open in Kadraj. Your changes went into a new one, so that nothing gets lost.")
            case .changed:
                // In this very moment. Once more, with what they have made of it.
                return try await change(a, progress)
            }
        }
        if isNew {
            edited.id = UUID()
            edited.createdAt = Date()
            let name = a.has("name") || r.note != nil ? edited.name : edited.name + " (Claude)"
            edited.name = Versions.freeName(name, among: library.projects)
            folder = try Versions.make(in: library.root, from: r.folder, edited, note)
        }
        await Versions.drawThumbnail(edited, r.events, folder: folder)

        var text = isNew ? "Made a new version" : "Changed the version"
        text += " \"\(edited.name)\", id \(Digest.id(of: edited.id)). It is in the user's Kadraj library. "
        text += "The recording \(Digest.id(of: note.original)) is as it was.\n\n"
        text += Digest.edit(edited, r.events)
        if !plan.notes.isEmpty { text += "\nPlease note:\n- " + plan.notes.joined(separator: "\n- ") + "\n" }
        text += "\nCheck it with look, view \"video\", before you tell the user that it is done."
        return [Self.words(text)]
    }

    // MARK: - Exporting

    private func export(_ a: Arguments, _ progress: @escaping ToolProgress) async throws -> [[String: Any]] {
        let r = try Self.find(a, in: await Library.open())
        let name = a.text("name") ?? r.project.name
        // In the order of ExportQuality
        let height = a.choice("height", ["720", "1080", "1440", "2160"]), fps = a.choice("fps", ["30", "60"])
        let format = a.choice("format", ["mp4", "gif"])
        try a.check()
        var p = r.project
        p.export.quality = height.map { ExportQuality.allCases[$0] } ?? .fhd1080
        p.export.fps = fps == 0 ? 30 : 60
        p.export.format = format == 1 ? .gif : .mp4H264
        // Only the video was asked for.
        p.export.subtitleFile = false
        return [Self.words(try await exports.run(p, r.events, folder: r.folder, name: name, progress))]
    }
}

/// Lets in one after the other, also while the one inside waits for something. An actor alone does not.
private actor Turn {
    private(set) var isTaken = false
    private var waiting: [CheckedContinuation<Void, Never>] = []

    func take() async {
        guard isTaken else {
            isTaken = true
            return
        }
        await withCheckedContinuation { waiting.append($0) }
    }

    /// To the next one, if there is one.
    func pass() {
        if waiting.isEmpty {
            isTaken = false
        } else {
            waiting.removeFirst().resume()
        }
    }
}
