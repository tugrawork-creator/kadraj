import Foundation
import AVFoundation
import Observation
import CoreGraphics
import ImageIO
import UniformTypeIdentifiers
import os

/// Renders the edited project to MP4 (H.264/HEVC) or GIF using CompositionBuilder at export resolution.
///
/// - MP4: `CompositionBuilder.build` at the export canvas size + ExporterMovieWriter. Only on a Mac that cannot
///   write the movie that way, `AVAssetExportSession` steps in (progress is then polled every 0.1 s into `state`).
/// - GIF: 15 fps, long side at most 960 px, frames pulled one by one with `AVAssetImageGenerator`
///   (zero tolerance, same custom video composition), encoded by ImageIO in short passes and streamed
///   into one infinitely looping GIF file off the main thread (memory stays bounded for long GIFs).
///
/// Every export is written to a temporary folder; a file that already exists at the destination is replaced
/// only once the new one is complete. One that somebody puts there in the meantime stays, and the new one gets another
/// name. `cancel()` stops the running export and sets `.cancelled`.
/// A project can ask for its subtitles beside the video: see SubtitleFile.
@MainActor
@Observable
final class Exporter {
    enum State: Equatable {
        case idle
        case exporting(progress: Double)
        case finished(URL)
        case failed(String)
        case cancelled
    }

    var state: State = .idle
    /// The subtitles that lie beside the finished video; nil: there are none.
    private(set) var subtitleFile: URL?
    /// Why only they could not be written.
    private(set) var subtitleProblem: String?

    /// GIFs are always rendered at this frame rate.
    nonisolated static let gifFPS = 15
    /// The long side of a GIF canvas never exceeds this many pixels.
    nonisolated static let gifMaxLongSide: Double = 960
    /// Exports are never upscaled beyond the source recording's long side — except that tiny sources
    /// may still be exported up to this long side (the smallest quality preset).
    nonisolated static let minimumCapLongSide: Double = 1280
    /// An upright video is watched on a phone, and the places that show it expect 1080 pixels across: up to there even
    /// a narrow part of the recording grows, but never beyond 1920 in height.
    nonisolated static let uprightWidth: Double = 1080
    nonisolated static let uprightCapLongSide: Double = 1920

    /// The export that currently owns `state` (nil when idle / finished / after cancel()).
    @ObservationIgnored private var activeRun: ExporterRun?
    /// Exports whose `export(...)` call has not returned yet (a cancelled one may still be unwinding).
    @ObservationIgnored private var runsInFlight = 0

    init() {}

    /// True while an export is running.
    var isExporting: Bool {
        if case .exporting = state { return true }
        return false
    }

    // MARK: - Output geometry (shared with ExportSheet)

    /// Long side (pixels) of the exported canvas: the quality preset's long side (GIF: at most 960),
    /// capped to the long pixel side of what is shown of the recording (rounded down to even) unless that is smaller
    /// than 1280 px — i.e. never upscale beyond the source unless the source is tiny.
    nonisolated static func outputLongSide(for project: Project) -> Double {
        let quality = project.export.quality.longSide
        let requested = project.export.format == .gif ? min(gifMaxLongSide, quality) : quality
        let source = project.shownPixelSize
        let sourceLong = Double(max(source.width, source.height))
        guard sourceLong.isFinite, sourceLong > 0 else { return requested }
        let evenSource = max(2, (sourceLong / 2).rounded(.down) * 2)
        let aspect = project.canvasAspect
        let cap = aspect < 1 ? min(uprightCapLongSide, uprightWidth / aspect) : minimumCapLongSide
        return min(requested, max(cap, evenSource))
    }

    /// How wide the shown part of the recording is in its own pixels, and how wide in the exported video; nil unless
    /// the second is larger. Then pixels are made up: the video gets larger, not sharper.
    nonisolated static func enlargement(for project: Project) -> (from: Double, to: Double)? {
        let from = Double(project.shownPixelSize.width).rounded()
        guard from > 0, project.export.format != .gif else { return nil }
        let arrangement = Arrangement(project: project, placement: project.cameraStyle, canvas: renderSize(for: project))
        guard let screen = arrangement.screen else { return nil }
        let to = Double(screen.width).rounded()
        return to > from * 1.05 ? (from: from, to: to) : nil
    }

    /// Canvas size the export renders at (same aspect as the preview).
    nonisolated static func renderSize(for project: Project) -> CGSize {
        CompositionBuilder.renderSize(for: project, longSide: outputLongSide(for: project))
    }

    /// Frame rate of the exported file (GIF: always 15).
    nonisolated static func outputFPS(for project: Project) -> Int {
        if project.export.format == .gif { return gifFPS }
        let fps = project.export.fps
        return fps > 0 ? min(fps, 120) : 60
    }

    /// GIF frame delays are stored in 1/100 s. Alternating 0.07 / 0.06 s keeps the average exactly at
    /// 1/fps, so the GIF plays at real-time speed (a constant 0.07 s would drift ~5% slower).
    nonisolated static func gifFrameDelay(index: Int, fps: Int) -> Double {
        let centisecondsPerFrame = 100.0 / Double(max(fps, 1))
        let start = (Double(index) * centisecondsPerFrame).rounded()
        let end = (Double(index + 1) * centisecondsPerFrame).rounded()
        return max(2, end - start) / 100
    }

    // MARK: - Export

    /// Uses project.export settings. Replaces `url` if it exists now (only after success).
    func export(project: Project, events: RecordingEvents, folder: URL, to url: URL) async {
        // A cancelled export may still be unwinding: give it a moment to free the encoder before starting over.
        var waits = 0
        while runsInFlight > 0, activeRun == nil, waits < 100 {
            try? await Task.sleep(nanoseconds: 30_000_000)
            waits += 1
        }
        // Only one export at a time; a duplicate request while one is running is ignored.
        guard activeRun == nil else { return }

        let run = ExporterRun(url: url)
        activeRun = run
        runsInFlight += 1
        state = .exporting(progress: 0)
        subtitleFile = nil
        subtitleProblem = nil
        // A long export must not be stopped by the Mac falling asleep (or by App Nap behind other windows).
        let activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled],
                                                             reason: "Video dışa aktarılıyor")

        let outcome = await perform(run: run, project: project, events: events, folder: folder)
        ProcessInfo.processInfo.endActivity(activity)
        complete(run, with: outcome)
        runsInFlight -= 1
    }

    func cancel() {
        guard let run = activeRun else {
            if case .exporting = state { state = .cancelled }
            return
        }
        run.cancel()
        activeRun = nil
        state = .cancelled
    }

    // MARK: - Pipeline

    private func perform(run: ExporterRun, project: Project, events: RecordingEvents, folder: URL) async -> ExporterOutcome {
        // Saving through a link replaces the file it leads to.
        var destination = run.url.resolvingSymlinksInPath()
        if let problem = Self.validate(project: project, folder: folder, destination: destination) {
            return .failed(problem)
        }
        if run.isCancelled || Task.isCancelled { return .cancelled }

        let temporaryFolder: URL
        do {
            temporaryFolder = try Self.makeTemporaryFolder(for: destination)
        } catch {
            return .failed(String(localized: "Geçici dosya oluşturulamadı: \(error.localizedDescription)"))
        }
        defer { try? FileManager.default.removeItem(at: temporaryFolder) }
        let file = temporaryFolder.appendingPathComponent(destination.lastPathComponent)
        // The user was asked about it, but not about a file that somebody puts there while this one is being written.
        let mayReplace = FileManager.default.fileExists(atPath: destination.path(percentEncoded: false))

        let outcome: ExporterOutcome
        switch project.export.format {
        case .gif:
            outcome = await exportGIF(run: run, project: project, events: events, folder: folder, to: file)
        case .mp4H264, .mp4HEVC:
            outcome = await exportMovie(run: run, project: project, events: events, folder: folder, to: file)
        }
        guard case .finished = outcome else { return outcome }

        // Nothing suspends from here on, so a cancel comes either before the file is replaced or too late.
        if run.isCancelled || Task.isCancelled { return .cancelled }
        if !mayReplace, case let free = Self.free(destination), free != destination {
            destination = free
            run.url = free
        }
        if let problem = Self.problem(withDestination: destination, project: project, folder: folder) {
            return .failed(problem)
        }
        let hasReplaced = FileManager.default.fileExists(atPath: destination.path(percentEncoded: false))
        do {
            try Self.move(file, to: destination)
        } catch {
            return .failed(String(localized: "Dosya seçilen yere kaydedilemedi: \(error.localizedDescription)"))
        }
        do {
            subtitleFile = try SubtitleFile.writeBeside(run.url, hasReplaced: hasReplaced, project: project,
                                                        text: events.spoken)
        } catch {
            // The video is there, and it is what took so long.
            subtitleProblem = error.localizedDescription
        }
        return .finished
    }

    private func exportMovie(run: ExporterRun, project: Project, events: RecordingEvents, folder: URL,
                             to file: URL) async -> ExporterOutcome {
        let renderSize = Self.renderSize(for: project)
        let fps = Self.outputFPS(for: project)

        let built: BuiltComposition
        do {
            built = try await CompositionBuilder.build(project: project, events: events, folder: folder,
                                                       renderSize: renderSize, fps: fps)
        } catch {
            return .failed(String(localized: "Video hazırlanamadı: \(error.localizedDescription)"))
        }
        if run.isCancelled || Task.isCancelled { return .cancelled }

        let cancelFlag = run.cancelFlag
        let codec: AVVideoCodecType = project.export.format == .mp4HEVC ? .hevc : .h264
        if let writer = await ExporterMovieWriter(built: built, codec: codec, fps: fps, to: file,
                                                  cancelFlag: cancelFlag) {
            return await withTaskCancellationHandler {
                await writer.write { fraction in
                    Task { @MainActor in self.reportProgress(fraction, for: run) }
                }
            } onCancel: {
                cancelFlag.cancel()
            }
        }

        let preset = codec == .hevc ? AVAssetExportPresetHEVCHighestQuality : AVAssetExportPresetHighestQuality
        // HEVC can be unavailable on some configurations: fall back to H.264 instead of failing.
        guard let session = AVAssetExportSession(asset: built.composition, presetName: preset)
                ?? AVAssetExportSession(asset: built.composition, presetName: AVAssetExportPresetHighestQuality) else {
            return .failed(String(localized: "Dışa aktarma başlatılamadı. Seçilen biçim bu Mac'te desteklenmiyor olabilir."))
        }
        // Assigning an unsupported file type raises an Objective-C exception, so check first.
        let supportedTypes = session.supportedFileTypes
        guard let fileType = [AVFileType.mp4, .m4v, .mov].first(where: { supportedTypes.contains($0) }) else {
            return .failed(String(localized: "Bu Mac'te MP4 dosyası oluşturulamıyor."))
        }
        session.outputURL = file
        session.outputFileType = fileType
        session.videoComposition = built.videoComposition
        session.audioMix = built.audioMix
        session.audioTimePitchAlgorithm = .spectral
        // Time-stretched audio (clips with a speed change) can run a few frames past the picture:
        // end every track exactly where the composition ends.
        session.timeRange = CMTimeRange(start: .zero, duration: built.composition.duration)
        session.shouldOptimizeForNetworkUse = true
        run.session = session

        // The session is only touched through its thread-safe entry points (progress, cancelExport,
        // exportAsynchronously) from the closures below.
        nonisolated(unsafe) let exportSession = session

        let poller = Task { @MainActor in
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 100_000_000)
                if Task.isCancelled { break }
                self.reportProgress(Double(exportSession.progress), for: run)
            }
        }
        await withTaskCancellationHandler {
            await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
                exportSession.exportAsynchronously {
                    continuation.resume()
                }
            }
        } onCancel: {
            exportSession.cancelExport()
        }
        poller.cancel()
        run.session = nil

        if run.isCancelled || Task.isCancelled { return .cancelled }
        switch session.status {
        case .completed:
            return .finished
        case .cancelled:
            return .cancelled
        case .failed:
            let reason = session.error?.localizedDescription ?? String(localized: "Bilinmeyen bir hata oluştu.")
            return .failed(String(localized: "Video kodlanırken bir hata oluştu: \(reason)"))
        default:
            return .failed(String(localized: "Dışa aktarma beklenmedik şekilde sona erdi."))
        }
    }

    private func exportGIF(run: ExporterRun, project: Project, events: RecordingEvents, folder: URL,
                           to file: URL) async -> ExporterOutcome {
        let renderSize = Self.renderSize(for: project)
        let fps = Self.gifFPS

        let built: BuiltComposition
        do {
            built = try await CompositionBuilder.build(project: project, events: events, folder: folder,
                                                       renderSize: renderSize, fps: fps)
        } catch {
            return .failed(String(localized: "GIF hazırlanamadı: \(error.localizedDescription)"))
        }
        if run.isCancelled || Task.isCancelled { return .cancelled }

        let generator = AVAssetImageGenerator(asset: built.composition)
        generator.videoComposition = built.videoComposition
        generator.requestedTimeToleranceBefore = .zero
        generator.requestedTimeToleranceAfter = .zero
        generator.appliesPreferredTrackTransform = false
        run.generator = generator

        var duration = project.outputDuration
        if let loaded = try? await built.composition.load(.duration), loaded.isNumeric, loaded.seconds > 0 {
            duration = loaded.seconds
        }
        if run.isCancelled || Task.isCancelled {
            run.generator = nil
            return .cancelled
        }
        // Limited before the conversion: a damaged project can hold any duration.
        let frameCount = Int(min(max((duration * Double(fps) - 1e-6).rounded(.up), 1), 1e9))

        let progress: @Sendable (Double) -> Void = { fraction in
            Task { @MainActor in self.reportProgress(fraction, for: run) }
        }
        // Frame generation, GIF quantization and finalizing run off the main actor.
        let outcome = await ExporterGIFWriter.write(generator: ExporterUnchecked(value: generator),
                                                    to: file,
                                                    frameCount: frameCount,
                                                    fps: fps,
                                                    cancelFlag: run.cancelFlag,
                                                    progress: progress)
        run.generator = nil
        return outcome
    }

    // MARK: - State bookkeeping

    private func reportProgress(_ value: Double, for run: ExporterRun) {
        guard activeRun === run, !run.isCancelled, case .exporting(let current) = state,
              value.isFinite else { return }
        let clamped = min(max(value, 0), 0.999)
        if clamped > current + 0.0005 {
            state = .exporting(progress: clamped)
        }
    }

    private func complete(_ run: ExporterRun, with outcome: ExporterOutcome) {
        run.session = nil
        run.generator = nil

        let wasCancelled: Bool
        if case .cancelled = outcome { wasCancelled = true } else { wasCancelled = run.isCancelled }

        if wasCancelled {
            if activeRun === run {
                activeRun = nil
                state = .cancelled
            }
            return
        }

        guard activeRun === run else { return }
        activeRun = nil
        switch outcome {
        case .finished:
            state = .finished(run.url)
        case .failed(let message):
            state = .failed(message)
        case .cancelled:
            state = .cancelled
        }
    }

    // MARK: - Helpers

    nonisolated private static func validate(project: Project, folder: URL, destination: URL) -> String? {
        let fm = FileManager.default
        if project.outputDuration <= 0.01 {
            return String(localized: "Dışa aktarılacak içerik yok. Zaman çizelgesinde en az bir klip bulunmalı.")
        }
        if !CompositionBuilder.hasValidFileNames(project) {
            return CompositionBuilder.invalidFileNameMessage
        }
        let screenURL = folder.appendingPathComponent(project.screen.file)
        if !fm.fileExists(atPath: screenURL.path(percentEncoded: false)) {
            return String(localized: "Ekran kaydı dosyası (\(project.screen.file)) bulunamadı. Proje klasörü taşınmış ya da silinmiş olabilir.")
        }
        return problem(withDestination: destination, project: project, folder: folder)
    }

    /// What speaks against putting the exported file at `destination` (nil = nothing).
    nonisolated private static func problem(withDestination destination: URL, project: Project, folder: URL) -> String? {
        let fm = FileManager.default
        let projectFiles: [String?] = [Project.fileName, Project.eventsFileName, Project.transcriptFileName,
                                       project.screen.file, project.camera?.file]
        if projectFiles.contains(where: { $0 != nil && isSameFile(destination, folder.appendingPathComponent($0 ?? "")) }) {
            return String(localized: "Bu dosya projenin kendi dosyası, üzerine yazılamaz. Başka bir ad seç.")
        }
        var isDirectory: ObjCBool = false
        if fm.fileExists(atPath: destination.path(percentEncoded: false), isDirectory: &isDirectory) {
            if isDirectory.boolValue {
                return String(localized: "Bu adda bir klasör var. Başka bir ad seç.")
            }
            if !fm.isWritableFile(atPath: destination.path(percentEncoded: false)) {
                return String(localized: "Aynı adlı dosya kilitli, üzerine yazılamıyor. Başka bir ad seç.")
            }
        }
        let directory = destination.deletingLastPathComponent()
        guard fm.fileExists(atPath: directory.path(percentEncoded: false), isDirectory: &isDirectory),
              isDirectory.boolValue else {
            return String(localized: "Hedef klasör bulunamadı.")
        }
        if !fm.isWritableFile(atPath: directory.path(percentEncoded: false)) {
            return String(localized: "Seçilen klasöre yazma izni yok. Lütfen başka bir konum seçin.")
        }
        return nil
    }

    /// True if both paths lead to the same file, however they are spelled (upper / lower case, links).
    nonisolated private static func isSameFile(_ a: URL, _ b: URL) -> Bool {
        let a = a.resolvingSymlinksInPath(), b = b.resolvingSymlinksInPath()
        if a.path(percentEncoded: false).caseInsensitiveCompare(b.path(percentEncoded: false)) == .orderedSame {
            return true
        }
        let key = URLResourceKey.fileResourceIdentifierKey
        guard let idA = (try? a.resourceValues(forKeys: [key]))?.fileResourceIdentifier,
              let idB = (try? b.resourceValues(forKeys: [key]))?.fileResourceIdentifier else { return false }
        return idA.isEqual(idB)
    }

    /// A new folder for the unfinished file, on the volume of `destination` so that moving it there is instant.
    nonisolated private static func makeTemporaryFolder(for destination: URL) throws -> URL {
        let fm = FileManager.default
        if let folder = try? fm.url(for: .itemReplacementDirectory, in: .userDomainMask,
                                    appropriateFor: destination, create: true) {
            return folder
        }
        // Shared and external drives can refuse their common temporary folder: use one beside the destination.
        let folder = destination.deletingLastPathComponent()
            .appendingPathComponent("Kadraj geçici \(UUID().uuidString.prefix(8))", isDirectory: true)
        try fm.createDirectory(at: folder, withIntermediateDirectories: false)
        return folder
    }

    /// `url`, or one like it if something has that name already: "Video (2).mp4".
    nonisolated static func free(_ url: URL) -> URL {
        let name = url.deletingPathExtension().lastPathComponent
        var free = url, number = 2
        while FileManager.default.fileExists(atPath: free.path(percentEncoded: false)) {
            free = url.deletingLastPathComponent().appendingPathComponent("\(name) (\(number)).\(url.pathExtension)")
            number += 1
        }
        return free
    }

    /// Puts the finished file in its place. If that fails, an existing file at `destination` stays as it was.
    nonisolated private static func move(_ file: URL, to destination: URL) throws {
        let fm = FileManager.default
        if fm.fileExists(atPath: destination.path(percentEncoded: false)) {
            _ = try fm.replaceItemAt(destination, withItemAt: file, options: .usingNewMetadataOnly)
        } else {
            try fm.moveItem(at: file, to: destination)
        }
    }
}

// MARK: - Private types

enum ExporterOutcome: Sendable {
    case finished
    case cancelled
    case failed(String)
}

/// Thread-safe cancellation flag (read by the background GIF loop, set from the main actor).
final class ExporterCancelFlag: Sendable {
    private let flag = OSAllocatedUnfairLock(initialState: false)

    var isCancelled: Bool { flag.withLock { $0 } }

    func cancel() { flag.withLock { $0 = true } }
}

/// One export attempt.
@MainActor
private final class ExporterRun {
    /// Where the file goes, in the end where it is.
    var url: URL
    let cancelFlag = ExporterCancelFlag()
    var session: AVAssetExportSession?
    var generator: AVAssetImageGenerator?

    init(url: URL) {
        self.url = url
    }

    var isCancelled: Bool { cancelFlag.isCancelled }

    func cancel() {
        cancelFlag.cancel()
        session?.cancelExport()
        generator?.cancelAllCGImageGeneration()
    }
}

/// Hands an AVFoundation object to the background GIF writer. The generator is used by exactly one
/// task at a time; the main actor only calls its thread-safe `cancelAllCGImageGeneration()`.
private struct ExporterUnchecked<Value>: @unchecked Sendable {
    let value: Value
}

private enum ExporterGIFWriter {
    /// ImageIO only quantizes and encodes a GIF when its destination is finalized and keeps every added
    /// frame alive until then (several MB per frame: a one-minute GIF would need gigabytes). Frames are
    /// therefore encoded in short ImageIO passes whose blocks are streamed into a single file, which keeps
    /// memory bounded for GIFs of any length.
    static let framesPerPass = 45

    /// Pulls `frameCount` frames (t = i / fps) from the generator and writes them into an infinitely
    /// looping GIF. Runs off the main actor; honours cancellation between frames.
    static func write(generator box: ExporterUnchecked<AVAssetImageGenerator>,
                      to url: URL,
                      frameCount: Int,
                      fps: Int,
                      cancelFlag: ExporterCancelFlag,
                      progress: @escaping @Sendable (Double) -> Void) async -> ExporterOutcome {
        let generator = box.value
        let file: ExporterGIFFile
        do {
            file = try ExporterGIFFile(url: url)
        } catch {
            return .failed(String(localized: "GIF dosyası oluşturulamadı. Seçilen konuma yazılamıyor olabilir."))
        }
        defer { file.close() }

        let timescale = CMTimeScale(max(fps, 1))
        var previous: CGImage?
        var lastReported = -1.0
        var passStart = 0

        while passStart < frameCount {
            let passEnd = min(frameCount, passStart + framesPerPass)
            let encoded = NSMutableData()
            guard let destination = CGImageDestinationCreateWithData(encoded, UTType.gif.identifier as CFString,
                                                                     passEnd - passStart, nil) else {
                return .failed(String(localized: "GIF kareleri kodlanamadı."))
            }

            for index in passStart..<passEnd {
                if cancelFlag.isCancelled || Task.isCancelled { return .cancelled }

                let time = CMTime(value: CMTimeValue(index), timescale: timescale)
                var frame: CGImage?
                var failure: Error?
                do {
                    frame = try await generator.image(at: time).image
                } catch {
                    failure = error
                }
                if cancelFlag.isCancelled || Task.isCancelled { return .cancelled }

                if frame == nil && previous == nil {
                    // The very first frame can miss with zero tolerance: retry once allowing one frame of slack.
                    let slack = CMTime(value: 1, timescale: timescale)
                    generator.requestedTimeToleranceBefore = slack
                    generator.requestedTimeToleranceAfter = slack
                    do {
                        frame = try await generator.image(at: time).image
                    } catch {
                        failure = error
                    }
                    generator.requestedTimeToleranceBefore = .zero
                    generator.requestedTimeToleranceAfter = .zero
                    if cancelFlag.isCancelled || Task.isCancelled { return .cancelled }
                }

                // A single failed frame (e.g. right at the end) repeats the previous one so the
                // declared frame count and the timing stay consistent.
                guard let image = frame ?? previous else {
                    let reason = failure?.localizedDescription ?? String(localized: "bilinmeyen hata")
                    return .failed(String(localized: "GIF kareleri oluşturulamadı: \(reason)"))
                }

                let delay = Exporter.gifFrameDelay(index: index, fps: fps)
                let frameProperties: [String: Any] = [
                    kCGImagePropertyGIFDictionary as String: [
                        kCGImagePropertyGIFDelayTime as String: delay,
                        kCGImagePropertyGIFUnclampedDelayTime as String: delay,
                    ]
                ]
                CGImageDestinationAddImage(destination, image, frameProperties as CFDictionary)
                previous = image

                // Leave the last percent for encoding the final pass.
                let fraction = Double(index + 1) / Double(frameCount) * 0.99
                if fraction - lastReported >= 0.004 || index == frameCount - 1 {
                    lastReported = fraction
                    progress(fraction)
                }
            }

            if cancelFlag.isCancelled || Task.isCancelled { return .cancelled }
            guard CGImageDestinationFinalize(destination) else {
                return .failed(String(localized: "GIF kareleri kodlanamadı."))
            }
            do {
                try file.append(pass: encoded as Data)
            } catch is ExporterGIFFile.FormatError {
                return .failed(String(localized: "GIF kareleri kodlanamadı."))
            } catch {
                return .failed(String(localized: "GIF dosyası diske yazılamadı: \(error.localizedDescription)"))
            }
            passStart = passEnd
        }

        if cancelFlag.isCancelled || Task.isCancelled { return .cancelled }
        do {
            try file.finish()
        } catch is ExporterGIFFile.FormatError {
            return .failed(String(localized: "GIF kareleri kodlanamadı."))
        } catch {
            return .failed(String(localized: "GIF dosyası diske yazılamadı: \(error.localizedDescription)"))
        }
        return .finished
    }
}

/// Streams the frames of separately encoded ImageIO GIFs ("passes") into one infinitely looping GIF.
///
/// The first pass provides the logical screen descriptor and the global color table. Frames of later
/// passes get their own pass palette as a local color table (unless it equals the global one). Graphic
/// control extensions (delay, disposal, transparency) and the LZW data are copied unchanged; every pass
/// starts with a full frame, so ImageIO's inter-frame optimizations stay valid across passes.
private final class ExporterGIFFile {
    struct FormatError: Error {}

    private let handle: FileHandle
    private var globalColorTable: [UInt8]?
    private var wroteHeader = false
    private var isClosed = false

    init(url: URL) throws {
        guard FileManager.default.createFile(atPath: url.path(percentEncoded: false), contents: nil) else {
            throw CocoaError(.fileWriteUnknown)
        }
        handle = try FileHandle(forWritingTo: url)
    }

    deinit {
        close()
    }

    func append(pass: Data) throws {
        let bytes = [UInt8](pass)
        // Header (6) + logical screen descriptor (7).
        guard bytes.count >= 13, bytes[0] == 0x47, bytes[1] == 0x49, bytes[2] == 0x46 else { throw FormatError() }
        let screenPacked = bytes[10]
        let passTableLength = screenPacked & 0x80 != 0 ? 3 << (Int(screenPacked & 0x07) + 1) : 0
        var index = 13
        guard bytes.count >= index + passTableLength else { throw FormatError() }
        let passTable: [UInt8]? = passTableLength > 0 ? Array(bytes[index..<(index + passTableLength)]) : nil
        index += passTableLength

        var output: [UInt8] = []
        output.reserveCapacity(bytes.count + 1024)
        if !wroteHeader {
            output += Array("GIF89a".utf8)
            output += bytes[6..<13]
            if let passTable { output += passTable }
            // NETSCAPE2.0 application extension: loop forever.
            let loopHeader: [UInt8] = [0x21, 0xFF, 0x0B]
            let loopForever: [UInt8] = [0x03, 0x01, 0x00, 0x00, 0x00]
            output += loopHeader
            output += Array("NETSCAPE2.0".utf8)
            output += loopForever
            globalColorTable = passTable
            wroteHeader = true
        }

        parsing: while true {
            guard index < bytes.count else { throw FormatError() }
            switch bytes[index] {
            case 0x21:
                // Extension: keep graphic control extensions, drop application / comment blocks.
                guard index + 1 < bytes.count else { throw FormatError() }
                let label = bytes[index + 1]
                let end = try Self.endOfSubBlocks(bytes, from: index + 2)
                if label == 0xF9 { output += bytes[index..<end] }
                index = end
            case 0x2C:
                // Image descriptor (10 bytes) + optional local color table + LZW code size + data sub-blocks.
                guard index + 10 <= bytes.count else { throw FormatError() }
                let imagePacked = bytes[index + 9]
                let hasLocalTable = imagePacked & 0x80 != 0
                let localTableLength = hasLocalTable ? 3 << (Int(imagePacked & 0x07) + 1) : 0
                let dataStart = index + 10 + localTableLength
                guard dataStart < bytes.count else { throw FormatError() }
                let end = try Self.endOfSubBlocks(bytes, from: dataStart + 1)
                if hasLocalTable {
                    output += bytes[index..<end]
                } else {
                    // The frame uses its pass's global palette.
                    guard let passTable else { throw FormatError() }
                    if passTable == globalColorTable {
                        output += bytes[index..<end]
                    } else {
                        output += bytes[index..<(index + 9)]
                        output.append((imagePacked & 0x40) | 0x80 | (screenPacked & 0x07))
                        output += passTable
                        output += bytes[dataStart..<end]
                    }
                }
                index = end
            case 0x3B:
                break parsing
            default:
                throw FormatError()
            }
        }
        try handle.write(contentsOf: output)
    }

    func finish() throws {
        guard wroteHeader else { throw FormatError() }
        try handle.write(contentsOf: Data([0x3B]))
        try handle.close()
        isClosed = true
    }

    func close() {
        guard !isClosed else { return }
        isClosed = true
        try? handle.close()
    }

    /// Index just past the zero-length terminator of the sub-block chain starting at `start`.
    private static func endOfSubBlocks(_ bytes: [UInt8], from start: Int) throws -> Int {
        var index = start
        while true {
            guard index < bytes.count else { throw FormatError() }
            let size = Int(bytes[index])
            index += 1
            if size == 0 { return index }
            index += size
        }
    }
}
