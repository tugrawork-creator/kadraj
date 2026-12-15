import AVFoundation
import Foundation

/// A video that has become a recording.
struct ImportedFilm {
    let project: Project
    /// What the user has to know about it; nil: nothing.
    let note: String?
}

/// Why a video cannot be opened.
struct FilmProblem: LocalizedError {
    let errorDescription: String?

    init(_ text: String) { errorDescription = text }

    static var broken: FilmProblem {
        FilmProblem(String(localized: "Videonun görüntüsü okunamıyor. Dosya bozuk olabilir."))
    }
}

/// Puts a video that was not recorded with Kadraj into the library, as a recording of its own. The file itself is only
/// read. The recording appears in the library all at once, or not at all.
enum FilmImport {
    /// So much stays free on the disk (bytes).
    private static let reserve: Int64 = 1 << 30
    /// The film is copied in parts of this size (bytes).
    private static let portion = 8 << 20
    /// A film with more parts is taken for broken: real ones have a few, and each costs the composition something. The same
    /// number as in FilmFile.cs on Windows.
    private static let mostParts = 10_000

    /// - id: of the new recording
    /// - copied: 0 ... 1, on any thread; not called if nothing has to be copied
    /// Throws an error whose text can be shown, or CancellationError.
    static func run(_ file: URL, into library: URL, id: UUID = UUID(),
                    copied: @escaping @Sendable (Double) -> Void) async throws -> ImportedFilm {
        let activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled],
                                                             reason: "Kadraj film")
        defer { ProcessInfo.processInfo.endActivity(activity) }
        let fm = FileManager.default
        let making = library.appendingPathComponent(ProjectStore.unfinishedName(for: id), isDirectory: true)
        do {
            // What was dropped may only point to a file that lies elsewhere.
            let alias = try? URL(resolvingAliasFileAt: file, options: [.withoutUI, .withoutMounting])
            let file = (alias ?? file).resolvingSymlinksInPath()
            let before = try state(of: file)
            try fm.createDirectory(at: making, withIntermediateDirectories: true)
            let film = try await look(at: file, thumbnail: making.appendingPathComponent(Project.thumbnailFileName))
            try Task.checkCancellation()
            let name = "film." + film.fileExtension, own = making.appendingPathComponent(name)
            try copy(file, to: own, copied: copied)
            guard try state(of: file) == before else {
                throw FilmProblem(String(localized: "Bu dosyayı şu anda başka bir program kullanıyor. Onun işi bitince yeniden dene."))
            }
            let project = try describe(film, id: id, title: title(of: file), in: making, file: name)
            try Task.checkCancellation()
            try fm.moveItem(at: making, to: library.appendingPathComponent(ProjectStore.folderName(for: id), isDirectory: true))
            return ImportedFilm(project: project, note: note(on: film))
        } catch {
            try? fm.removeItem(at: making)
            if error is FilmProblem || error is CancellationError { throw error }
            throw FilmProblem(String(localized: "Video kütüphaneye alınamadı.") + " " + error.localizedDescription)
        }
    }

    /// Nobody can be kept from writing into a file, but it can be told afterwards.
    private struct FileState: Equatable {
        let size: Int64
        let changed: Date?
    }

    private static func state(of file: URL) throws -> FileState {
        let all = try FileManager.default.attributesOfItem(atPath: file.path)
        return FileState(size: (all[.size] as? NSNumber)?.int64Value ?? 0, changed: all[.modificationDate] as? Date)
    }

    /// Old disks keep an accented letter as two characters.
    private static func title(of file: URL) -> String {
        file.deletingPathExtension().lastPathComponent.precomposedStringWithCanonicalMapping
    }

    /// Writes everything else that belongs into the folder.
    private static func describe(_ film: FilmFile, id: UUID, title: String, in folder: URL, file: String) throws -> Project {
        let events = RecordingEvents(captureWidth: Double(film.width), captureHeight: Double(film.height))
        try events.save(to: folder.appendingPathComponent(Project.eventsFileName))
        let screen = ScreenSource(file: file, pixelWidth: film.width, pixelHeight: film.height, scale: 1,
                                  kind: ScreenSource.filmKind, title: title, hasSystemAudio: false)
        // Picture and sound lie in the same file. As the sound of a microphone it can be transcribed and cut by its pauses.
        let sound = CameraSource(file: file, hasVideo: false, hasAudio: true, pixelWidth: 0, pixelHeight: 0)
        var project = RecordingRebuilder.project(id: id, createdAt: Date(), duration: film.duration, screen: screen,
                                                 camera: film.hasSound ? sound : nil, events: events, style: nil)
        project.name = title
        if film.rate > 0, film.rate < 31 { project.export.fps = min(project.export.fps, 30) }
        try ProjectStore.write(project, to: folder)
        return project
    }

    private static func note(on film: FilmFile) -> String? {
        let count = film.soundTracks
        if film.hasSound {
            return count > 1 ? String(localized: "Videoda \(count) ses kanalı var; Kadraj ilkini kullanıyor.") : nil
        }
        return count > 0 ? String(localized: "Bu Mac videonun sesini açamıyor; görüntüsü sessiz olarak eklendi.") : nil
    }

    // MARK: - Our own copy

    /// Where the disk can do it, the copy takes no room and no time: both share their blocks until one is changed.
    private static func copy(_ file: URL, to own: URL, copied: (Double) -> Void) throws {
        let fm = FileManager.default, folder = own.deletingLastPathComponent()
        if Versions.canClone(file, into: folder) {
            try fm.copyItem(at: file, to: own)
            // A locked file has locked copies, which nobody could delete later.
            try fm.setAttributes([.immutable: false], ofItemAtPath: own.path)
            try fm.setAttributes([.posixPermissions: 0o644], ofItemAtPath: own.path)
            return
        }
        let size = RecordingFolder.size(of: file)
        if let free = RecDiskSpace.free(at: folder), free < size + reserve {
            let needed = bytes(size + reserve), there = bytes(free)
            throw FilmProblem(String(localized: "Diskte yeterli yer yok: \(needed) boş yer gerekiyor, şu anda \(there) var."))
        }
        copied(0)
        guard fm.createFile(atPath: own.path, contents: nil) else { throw CocoaError(.fileWriteUnknown) }
        let source = try FileHandle(forReadingFrom: file), target = try FileHandle(forWritingTo: own)
        defer {
            try? source.close()
            try? target.close()
        }
        var done = 0
        while true {
            let count = try autoreleasepool { () throws -> Int in
                let part = try source.read(upToCount: portion) ?? Data()
                try target.write(contentsOf: part)
                return part.count
            }
            if count == 0 { return }
            try Task.checkCancellation()
            done += count
            copied(min(1, Double(done) / Double(max(size, 1))))
        }
    }

    private static func bytes(_ count: Int64) -> String {
        count.formatted(.byteCount(style: .file).locale(AppLanguage.locale))
    }

    // MARK: - What is in the file

    /// A video that was not recorded with Kadraj, as far as everything else has to know it.
    private struct FilmFile {
        /// For our own copy. Goes by what is in the file, not by its name.
        let fileExtension: String
        /// As it is shown: upright and with square pixels.
        let width: Int, height: Int
        /// Seconds
        let duration: Double
        /// Pictures per second on average; 0 = unknown.
        let rate: Double
        /// The first of its sound tracks can be read.
        let hasSound: Bool
        let soundTracks: Int
    }

    /// Throws a FilmProblem if the video cannot be used here. Being able to decode a picture is the real test, and it is
    /// the one that the library shows.
    private static func look(at file: URL, thumbnail: URL) async throws -> FilmFile {
        let boxes = try FilmBoxes(of: file)
        // macOS would go by the name, and files are often renamed.
        let type = boxes.fileExtension == "mov" ? "video/quicktime" : "video/mp4"
        let asset = AVURLAsset(url: file, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true,
                                                    AVURLAssetOverrideMIMETypeKey: type])
        // A track does not keep its file open.
        defer { withExtendedLifetime(asset) {} }
        let tracks: [AVAssetTrack]
        do {
            tracks = try await asset.load(.tracks)
        } catch {
            throw FilmProblem.broken
        }
        guard let video = tracks.first(where: { $0.mediaType == .video }) else {
            throw FilmProblem(String(localized: "Bu dosyada görüntü yok."))
        }
        if (try? await asset.load(.hasProtectedContent)) == true {
            throw FilmProblem(String(localized: "Bu video kopyalanmaya karşı korunuyor; Kadraj onu açamıyor."))
        }
        guard let (turn, rate) = try? await video.load(.preferredTransform, .nominalFrameRate),
              let (formats, isDecodable) = try? await video.load(.formatDescriptions, .isDecodable),
              let format = formats.first, let parts = try? await video.parts(),
              let first = parts.first, let last = parts.last, parts.count <= mostParts else { throw FilmProblem.broken }
        let code = CMFormatDescriptionGetMediaSubType(format)
        guard isDecodable else { throw unknownFormat(code) }

        let sounds = tracks.filter { $0.mediaType == .audio }
        for track in [video] + sounds.prefix(1) {
            if (try? await track.hasOtherSpeed()) == true {
                throw FilmProblem(String(localized: "Bu videonun bir bölümünün hızı değiştirilmiş; Kadraj böyle videoları açamıyor. Videoyu başka bir programda dışa aktarıp yeniden dene."))
            }
        }
        var duration = last.end.seconds, hasSound = false, soundTracks = 0
        for sound in sounds {
            if await !isSpatialTwin(sound) { soundTracks += 1 }
        }
        // macOS keeps quiet about a sound that it does not know in a video, for example MP3.
        if sounds.isEmpty, boxes.speaksOfSound { soundTracks = 1 }
        let heard = try? await sounds.first?.parts()
        if let heard, heard.count > mostParts { throw FilmProblem.broken }
        if let sound = sounds.first, let heard, let end = heard.last?.end, canHear(sound, in: heard, of: asset) {
            hasSound = true
            duration = max(duration, end.seconds)
        }
        guard duration > 0, duration <= Project.longestDuration else { throw FilmProblem.broken }

        let begin = first.start.seconds, middle = begin + min(1, first.duration.seconds / 2)
        guard await RecordingRebuilder.writeThumbnail(from: asset, at: [middle, begin], to: thumbnail) else {
            // Every Mac says that it can decode AV1, but only the newer ones do.
            throw names[letters(code)] == nil ? FilmProblem.broken : unknownFormat(code)
        }
        let shown = CMVideoFormatDescriptionGetPresentationDimensions(format, usePixelAspectRatio: true, useCleanAperture: true)
        let isLying = abs(turn.b) > abs(turn.a)
        let width = Int((isLying ? shown.height : shown.width).rounded())
        let height = Int((isLying ? shown.width : shown.height).rounded())
        return FilmFile(fileExtension: boxes.fileExtension, width: max(2, width), height: max(2, height), duration: duration,
                        rate: Double(rate), hasSound: hasSound, soundTracks: soundTracks)
    }

    /// iPhones record the same sound once more, in a format that only says where everything comes from.
    private static func isSpatialTwin(_ sound: AVAssetTrack) async -> Bool {
        guard let format = (try? await sound.load(.formatDescriptions))?.first else { return false }
        return letters(CMFormatDescriptionGetMediaSubType(format)) == "apac"
    }

    /// Reads a bit from the middle of its longest part. Between the parts there is nothing to read.
    private static func canHear(_ sound: AVAssetTrack, in parts: [CMTimeRange], of asset: AVAsset) -> Bool {
        guard let range = parts.max(by: { $0.duration < $1.duration }), range.duration.seconds > 0,
              let reader = try? AVAssetReader(asset: asset) else { return false }
        let output = AVAssetReaderTrackOutput(track: sound, outputSettings: [AVFormatIDKey: kAudioFormatLinearPCM])
        guard reader.canAdd(output) else { return false }
        reader.add(output)
        let middle = range.start.seconds + range.duration.seconds / 2
        reader.timeRange = CMTimeRange(start: CMTime(seconds: middle, preferredTimescale: 48_000),
                                       duration: CMTime(seconds: 0.5, preferredTimescale: 48_000))
        guard reader.startReading() else { return false }
        defer { reader.cancelReading() }
        return output.copyNextSampleBuffer() != nil
    }

    /// What not every Mac can decode.
    private static let names = ["av01": "AV1", "vp08": "VP8", "vp09": "VP9"]

    static func unknownFormat(_ code: FourCharCode) -> FilmProblem {
        guard let name = names[letters(code)] else {
            return FilmProblem(String(localized: "macOS bu videonun biçimini açamıyor. Videoyu başka bir programda H.264'e çevirip yeniden dene."))
        }
        return FilmProblem(String(localized: "Bu Mac \(name) videolarını açamıyor. Videoyu başka bir programda H.264'e çevirip yeniden dene."))
    }

    private static func letters(_ code: FourCharCode) -> String {
        String(decoding: [24, 16, 8, 0].map { UInt8(truncatingIfNeeded: code >> $0) }, as: UTF8.self)
    }
}

/// The large parts of an MP4 or MOV file. They tell whether it is one at all, and whether it is whole, in words that help
/// more than those of macOS.
private struct FilmBoxes {
    /// "mp4" or "mov"
    let fileExtension: String
    /// There is a track for sound in it.
    let speaksOfSound: Bool

    /// Throws a FilmProblem if it is another kind of file, or only a part of one.
    init(of file: URL) throws {
        let handle = try FileHandle(forReadingFrom: file)
        defer { try? handle.close() }
        let size = try handle.seekToEnd()
        var at: UInt64 = 0, seen = Set<String>(), brand = "", isCutOff = false, hasSound = false

        while at + 8 <= size {
            try handle.seek(toOffset: at)
            let head = [UInt8](try handle.read(upToCount: 16) ?? Data())
            guard head.count >= 8 else { break }
            func number(_ range: Range<Int>) -> UInt64 { head[range].reduce(0) { $0 << 8 | UInt64($1) } }
            let matroska: [UInt8] = [0x1A, 0x45, 0xDF, 0xA3]
            if at == 0, Array(head.prefix(4)) == matroska {
                throw FilmProblem(String(localized: "Kadraj Mac'te MKV ve WebM dosyalarını açamıyor. Videoyu başka bir programda MP4'e çevirip yeniden dene."))
            }
            let kind = String(decoding: head[4..<8], as: UTF8.self)
            if at == 0, head.count >= 12 { brand = String(decoding: head[8..<12], as: UTF8.self) }
            // Old cameras begin without a word about the kind.
            if at == 0, !["ftyp", "moov", "mdat", "wide", "free", "skip"].contains(kind) { throw Self.anotherKind }
            if at == 0, kind != "ftyp" { brand = "qt  " }
            var length = number(0..<4)
            if length == 1, head.count == 16 { length = number(8..<16) }
            if length == 0 { length = size - at }
            guard length >= 8 else { break }
            seen.insert(kind)
            // What cameras hang on behind the film does not count.
            if length > size - at {
                isCutOff = ["mdat", "moov", "moof"].contains(kind)
                break
            }
            // A film in pieces can be used as far as it goes.
            if kind == "moof" { break }
            if kind == "moov", length < 1 << 28 {
                try handle.seek(toOffset: at)
                hasSound = Self.speaksOfSound(try handle.read(upToCount: Int(length)) ?? Data())
            }
            at += length
        }
        if seen.isEmpty || seen.contains("meta") && !seen.contains("moov") { throw Self.anotherKind }
        guard seen.contains("moov"), !isCutOff || seen.contains("moof") else {
            throw FilmProblem(String(localized: "Video dosyası eksik. Kopyalanması ya da indirilmesi yarım kalmış olabilir."))
        }
        fileExtension = brand == "qt  " ? "mov" : "mp4"
        speaksOfSound = hasSound
    }

    /// Every track has a box that says who is to handle it.
    private static func speaksOfSound(_ index: Data) -> Bool {
        var rest = index.startIndex..<index.endIndex
        while let box = index.range(of: Data("hdlr".utf8), in: rest) {
            // Behind the name and eight other bytes.
            let kind = index[box.upperBound...].dropFirst(8).prefix(4)
            if kind.elementsEqual("soun".utf8) { return true }
            rest = box.upperBound..<index.endIndex
        }
        return false
    }

    /// Photos are made of the same parts, but have no film in them.
    private static var anotherKind: FilmProblem {
        FilmProblem(String(localized: "Kadraj Mac'te MP4 ve MOV dosyalarını açabiliyor; bu dosya onlardan biri değil."))
    }
}
