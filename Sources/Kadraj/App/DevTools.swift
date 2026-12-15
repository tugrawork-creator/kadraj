#if KADRAJ_TOOLS
import Foundation
import AppKit
import SwiftUI
import AVFoundation
import VideoToolbox
import Carbon.HIToolbox
import CoreGraphics
import CoreImage
import CoreText
import ImageIO
import UniformTypeIdentifiers

/// Only in an app that is built with KADRAJ_TOOLS=1 (see build.sh), never in the one that is published.
///
/// Headless command-line helpers for testing without UI / permissions:
///   Kadraj --make-sample <outFolder>                 synthetic recording project (screen.mov, camera.mov, events.json,
///                                                    transcript.json, project.json)
///   Kadraj --frame <projectFolder> <outputSeconds> <out.png> [longSide]   render one composed frame (1920)
///   Kadraj --render <projectFolder> <out.mp4>         export the whole project (1080p, 30 fps) with AVAssetExportSession
///   Kadraj --timeline <projectFolder> [step]          print zoom / cursor state and how the cursor is framed
///   Kadraj --text <cases.json> <out.txt>              what a text makes of a video, see TextTools
///   Kadraj --speech-test <folder>                     from the sound to the text, with a server that plays wiro.ai
///   Kadraj --recognize <sound> <language>             writes down a sound file with the recognition of this Mac
///   Kadraj --make-claude-sample <outFolder>           the recording for scripts/claude_test.py, see ClaudeSample
///   Kadraj --claude-extension <out.mcpb>              writes the extension for the Claude app, prints the command for Claude Code
///   Kadraj --film <video> <library>                   puts a video into that library that was not recorded with Kadraj
///   Kadraj --selftest-films <folder> <video>...       the same with the queue of the library window, see FilmTest
enum DevTools {
    /// Returns true if a dev command was handled (app should exit).
    static func handleCommandLine() -> Bool {
        let args = CommandLine.arguments
        guard args.count >= 2, args[1].hasPrefix("--") else { return false }
        let rest = Array(args.dropFirst(2))
        let code: Int32
        switch args[1] {
        case "--make-sample":
            guard let folder = rest.first else { return usageError() }
            let url = fileURL(folder)
            code = runBlocking { await makeSample(folder: url) }
        case "--frame":
            guard rest.count >= 3, let seconds = Double(rest[1].replacingOccurrences(of: ",", with: ".")) else {
                return usageError()
            }
            let folder = fileURL(rest[0]), output = fileURL(rest[2])
            let longSide = rest.count > 3 ? Int(rest[3]) ?? 1920 : 1920
            code = runBlocking { await renderFrame(folder: folder, outputSeconds: seconds, longSide: longSide, output: output) }
        case "--render":
            guard rest.count >= 2 else { return usageError() }
            let folder = fileURL(rest[0]), output = fileURL(rest[1])
            code = runBlocking { await renderMovie(folder: folder, output: output) }
        case "--export":
            guard rest.count >= 2 else { return usageError() }
            let folder = fileURL(rest[0]), output = fileURL(rest[1])
            let options = Array(rest.dropFirst(2).prefix { !$0.hasPrefix("-") })   // what follows is for macOS
            code = runBlocking { await exportWithExporter(folder: folder, output: output, options: options) }
        case "--selftest-editor":
            guard let folder = rest.first else { return usageError() }
            let url = fileURL(folder)
            code = runBlocking { await selfTestEditor(folder: url) }
        case "--selftest-recording":
            guard !rest.isEmpty else { return usageError() }
            return false            // see `recordingTestFolder`
        case "--snapshot-export":
            guard rest.count >= 2 else { return usageError() }
            let folder = fileURL(rest[0]), output = fileURL(rest[1])
            code = MainActor.assumeIsolated { snapshotExportSheet(folder: folder, output: output) }
        case "--gradients":
            guard let output = rest.first else { return usageError() }
            code = renderGradientSheet(output: fileURL(output), grain: rest.count >= 2 ? Double(rest[1]) : nil)
        case "--timeline":
            guard let folder = rest.first else { return usageError() }
            var step = 0.1
            if rest.count >= 2 {
                guard let value = Double(rest[1].replacingOccurrences(of: ",", with: ".")), value >= 0.01 else {
                    return usageError()
                }
                step = value
            }
            code = printTimeline(folder: fileURL(folder), step: step)
        case "--text":
            guard rest.count >= 2 else { return usageError() }
            code = TextTools.run(cases: fileURL(rest[0]), output: fileURL(rest[1]))
        case "--speech-test":
            guard let folder = rest.first else { return usageError() }
            let url = fileURL(folder)
            code = runBlocking { await SpeechTest.run(folder: url) }
        case "--selftest-text":
            guard let folder = rest.first else { return usageError() }
            let url = fileURL(folder)
            code = runBlocking { await TextSelfTest.run(in: url) }
        case "--selftest-long":
            guard let folder = rest.first else { return usageError() }
            let url = fileURL(folder)
            code = runBlocking { await LongRecordingTest.run(in: url) }
        case "--recognize":
            guard rest.count >= 2 else { return usageError() }
            let sound = fileURL(rest[0]), language = rest[1]
            code = runBlocking { await SpeechTest.recognize(sound, language: language) }
        case "--make-claude-sample":
            guard let folder = rest.first else { return usageError() }
            let url = fileURL(folder)
            code = runBlocking { await ClaudeSample.make(in: url) }
        case "--claude-extension":
            guard let file = rest.first else { return usageError() }
            code = writeClaudeExtension(to: fileURL(file))
        case "--film":
            guard rest.count >= 2 else { return usageError() }
            let film = fileURL(rest[0]), library = fileURL(rest[1])
            code = runBlocking { await openFilm(film, library: library) }
        case "--selftest-films":
            guard let folder = rest.first else { return usageError() }
            let url = fileURL(folder)
            let films = rest.dropFirst().prefix { !$0.hasPrefix("-") }.map { fileURL($0) }   // what follows is for macOS
            code = runBlocking { await FilmTest.run(in: url, films: films) }
        case "--help", "--yardim":
            print(usage)
            return true
        default:
            // Not one of ours: let the app start normally.
            return false
        }
        if code != 0 { exit(code) }
        return true
    }

    // MARK: - Plumbing

    private static let usage = """
    Kadraj geliştirici araçları
      Kadraj --make-sample <klasör>                       12 sn'lik sentetik örnek proje üretir
      Kadraj --frame <proje-klasörü> <saniye> <çıktı.png> [uzun-kenar]  tek kare çizer (çıktı zamanı; yoksa 1920 px)
      Kadraj --render <proje-klasörü> <çıktı.mp4>          projeyi 1080p / 30 fps MP4 olarak dışa aktarır
      Kadraj --timeline <proje-klasörü> [adım-sn]          zoom / imleç zaman çizelgesini ve kadrajlamayı yazdırır
      Kadraj --gradients <çıktı.png> [gren 0-1]           tüm gradyan ön ayarlarını tek görselde çizer
      Kadraj --text <örnekler.json> <çıktı.txt>           metinden kesme ve altyazı kurallarını yazdırır (scripts/compat_text.py)
      Kadraj --speech-test <klasör>                       yazıya dökmenin kurallarını ve Wiro ile konuşmayı sınar (*)
      Kadraj --recognize <ses-dosyası> <dil>              bir ses dosyasını bu Mac'in tanımasıyla yazıya döker
      Kadraj --snapshot-export <kütüphane-projesi> <çıktı.png>  dışa aktarma penceresinin görüntüsünü alır
      Kadraj --selftest-editor <kütüphane-projesi-KOPYASI>  düzenleyici işlemlerini penceresiz sınar (projeyi değiştirir)
      Kadraj --selftest-text <klasör>                     düzenleyicide metni, altyazıyı ve önerileri penceresiz sınar (*)
      Kadraj --selftest-long <klasör>                     üç saatlik bir kayıtta düzenleyicinin hızını ölçer (pencere açar)
      Kadraj --selftest-recording <klasör>                gerçek ekran kaydı yapıp sonucu sınar (imleci oynatır, izin ister)
      Kadraj --export <proje-klasörü> <çıktı> [mp4|hevc|gif] [720|1080|1440|2160] [30|60]
                                                          uygulamanın gerçek Exporter sınıfıyla dışa aktarır
      Kadraj --make-claude-sample <klasör>                scripts/claude_test.py için 12 sn'lik örnek kaydı üretir
      Kadraj --claude-extension <çıktı.mcpb>              Claude uygulamasının uzantısını yazar, Claude Code komutunu yazdırır
      Kadraj --film <video> <kütüphane>                   Kadraj'la çekilmemiş bir videoyu o kütüphaneye alır
      Kadraj --selftest-films <klasör> <video>...         aynısını kütüphanenin sırasıyla sınar (KADRAJ_LIBRARY gerekli)
    (*) scripts/fake_wiro.py aynı klasörle çalışırken; KADRAJ_WIRO_URL onun adresi olmalı. Gerçek hesaba hiçbir şey
        gitmez.
    """

    private static func usageError() -> Bool {
        printError(usage)
        exit(2)
    }

    private static func fileURL(_ path: String) -> URL {
        URL(fileURLWithPath: (path as NSString).expandingTildeInPath).standardizedFileURL
    }

    static func log(_ message: String) {
        print(message)
        fflush(stdout)
    }

    private static func printError(_ message: String) {
        FileHandle.standardError.write(Data((message + "\n").utf8))
    }

    private final class BlockingResult: @unchecked Sendable {
        private let lock = NSLock()
        private var code: Int32?
        func set(_ value: Int32) { lock.lock(); code = value; lock.unlock() }
        var value: Int32? { lock.lock(); defer { lock.unlock() }; return code }
    }

    /// Runs async work to completion while keeping the main run loop alive.
    private static func runBlocking(_ work: @escaping @Sendable () async -> Int32) -> Int32 {
        let result = BlockingResult()
        Task.detached(priority: .userInitiated) {
            result.set(await work())
        }
        while result.value == nil {
            if !RunLoop.current.run(mode: .default, before: Date(timeIntervalSinceNow: 0.02)) {
                usleep(10_000)
            }
        }
        return result.value ?? 1
    }

    static func failure(_ code: Int, _ message: String) -> NSError {
        NSError(domain: "Kadraj.DevTools", code: code, userInfo: [NSLocalizedDescriptionKey: message])
    }

    private static func loadProject(_ folder: URL) throws -> (Project, RecordingEvents) {
        let url = folder.appendingPathComponent(Project.fileName)
        guard let data = try? Data(contentsOf: url) else {
            throw failure(10, "project.json okunamadı: \(url.path)")
        }
        let project: Project
        do {
            project = try JSONDecoder().decode(Project.self, from: data)
        } catch {
            throw failure(11, "project.json çözümlenemedi: \(error.localizedDescription)")
        }
        return (project, RecordingEvents.load(for: project, in: folder))
    }

    /// Refuses an output path where something would be lost: a command replaces whatever is there.
    private static func checkOutput(_ output: URL, folder: URL, project: Project) throws {
        var isFolder: ObjCBool = false
        guard FileManager.default.fileExists(atPath: output.path, isDirectory: &isFolder) else { return }
        guard !isFolder.boolValue else {
            throw failure(22, "Çıktı yolu bir klasör; üzerine yazılmaz: \(output.path)")
        }
        // Compares the files, not their paths: "SCREEN.MOV" or a link can be the same file as "screen.mov".
        func identity(_ url: URL) -> NSObjectProtocol? {
            try? url.resolvingSymlinksInPath().resourceValues(forKeys: [.fileResourceIdentifierKey]).fileResourceIdentifier
        }
        let outputIdentity = identity(output)
        for name in [Project.fileName, Project.eventsFileName, Project.transcriptFileName, Project.thumbnailFileName,
                     project.screen.file, project.camera?.file].compactMap({ $0 }) {
            if let own = identity(folder.appendingPathComponent(name)), own.isEqual(outputIdentity) {
                throw failure(23, "Çıktı yolu projenin kendi dosyası; üzerine yazılmaz: \(output.path)")
            }
        }
    }

    private static func format(_ value: Double, _ digits: Int = 2) -> String {
        String(format: "%.\(digits)f", value)
    }

    // MARK: - --claude-extension

    /// Only the command may go to the standard output: the test compares it.
    private static func writeClaudeExtension(to file: URL) -> Int32 {
        do {
            try Introduction.writeExtension(to: file)
            log(Introduction.commandLine)
            return 0
        } catch {
            printError("Hata: \(error)")
            return 1
        }
    }

    // MARK: - --film

    /// The same lines as the Windows version prints, for scripts/film_test.py. 3: the video cannot be opened.
    private static func openFilm(_ file: URL, library: URL) async -> Int32 {
        let started = Date(), copied = BlockingResult()
        do {
            try FileManager.default.createDirectory(at: library, withIntermediateDirectories: true)
            let film = try await FilmImport.run(file, into: library) { _ in copied.set(1) }
            let project = film.project, screen = project.screen
            log("Proje: \(project.id.uuidString)")
            log("Görüntü: \(screen.pixelWidth)x\(screen.pixelHeight), \(format(project.duration, 3)) sn, "
                + "dışa aktarma \(project.export.fps) fps")
            log("Ses: " + (project.hasMicAudio ? "var" : "yok"))
            log("Dosya: \(screen.file), " + (copied.value == nil ? "paylaşıldı" : "kopyalandı"))
            if let note = film.note { log("Not: " + note) }
            let colors = await colorsOf(file)
            log("Renkler: " + colors)
            log("Geçen süre: \(Int(Date().timeIntervalSince(started) * 1000)) ms")
            return 0
        } catch {
            log("Açılamadı: " + error.localizedDescription)
            return error is FilmProblem ? 3 : 1
        }
    }

    /// What a Mac makes of the colours of a film, for film_test: whether its file says that the numbers go from 0 to 255,
    /// and which kind of picture the decoder hands over by itself.
    private static func colorsOf(_ file: URL) async -> String {
        let asset = AVURLAsset(url: file)
        guard let track = try? await asset.loadTracks(withMediaType: .video).first,
              let format = try? await track.load(.formatDescriptions).first else { return "?" }
        let labels = CMFormatDescriptionGetExtensions(format) as? [String: Any] ?? [:]
        var told = FilmRange.isFull(labels) ? "dosya tam aralık diyor" : "dosya tam aralık demiyor"
        told += ", FullRangeVideo " + String(describing: labels[kCMFormatDescriptionExtension_FullRangeVideo as String])
        told += ", ISO " + String(labels[kCMFormatDescriptionExtension_VerbatimISOSampleEntry as String] != nil)
        told += ", QT " + String(labels[kCMFormatDescriptionExtension_VerbatimSampleDescription as String] != nil)
        guard let reader = try? AVAssetReader(asset: asset) else { return told }
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: nil)
        guard reader.canAdd(output) else { return told }
        reader.add(output)
        guard reader.startReading(), let sample = output.copyNextSampleBuffer() else { return told }
        // Its pictures may stay where the reader has them.
        defer { reader.cancelReading() }
        var made: VTDecompressionSession?
        let status = VTDecompressionSessionCreate(allocator: nil, formatDescription: format, decoderSpecification: nil,
                                                  imageBufferAttributes: nil, outputCallback: nil,
                                                  decompressionSessionOut: &made)
        guard status == 0, let session = made else { return told + ", çözücü yok (\(status))" }
        let kind = BlockingResult()
        let decoded = VTDecompressionSessionDecodeFrame(session, sampleBuffer: sample, flags: [], infoFlagsOut: nil) { status, _, picture, _, _ in
            if status == 0, let picture { kind.set(Int32(bitPattern: CVPixelBufferGetPixelFormatType(picture))) }
        }
        _ = VTDecompressionSessionWaitForAsynchronousFrames(session)
        VTDecompressionSessionInvalidate(session)
        guard let value = kind.value else { return told + ", çözücü resim vermedi (\(decoded))" }
        let code = UInt32(bitPattern: value)
        return told + ", çözücü " + String(decoding: [24, 16, 8, 0].map { UInt8(truncatingIfNeeded: code >> $0) }, as: UTF8.self)
    }

    // MARK: - --frame

    private static func renderFrame(folder: URL, outputSeconds: Double, longSide: Int, output: URL) async -> Int32 {
        do {
            let (project, events) = try loadProject(folder)
            try checkOutput(output, folder: folder, project: project)
            let size = CompositionBuilder.renderSize(for: project, longSide: Double(longSide))
            let built = try await CompositionBuilder.build(project: project, events: events, folder: folder,
                                                           renderSize: size, fps: 30)
            let total = built.composition.duration.seconds
            let t = min(max(outputSeconds, 0), max(0, total - 1.0 / 60))
            let image = try await composedFrame(built, atOutput: t)
            try writeImage(image, to: output, type: .png)

            let context = built.renderContext
            let source = context.timeMap.sourceTime(atOutput: t)
            let zoom = context.zoom.state(at: source)
            let cursor = context.cursor.state(at: source)
            let tracks = built.composition.tracks.map { "\($0.trackID):\($0.mediaType == .video ? "video" : "ses")" }
            log("Kare kaydedildi: \(output.path) (\(image.width)x\(image.height)), izler [\(tracks.joined(separator: " "))]")
            log("  çıktı zamanı \(format(t, 3)) sn -> kaynak zamanı \(format(source, 3)) sn (toplam \(format(total)) sn)")
            log("  zoom x\(format(zoom.scale)) merkez (\(format(Double(zoom.center.x), 3)), \(format(Double(zoom.center.y), 3)))")
            log("  imleç (\(format(Double(cursor.position.x), 3)), \(format(Double(cursor.position.y), 3))) "
                + "opaklık \(format(cursor.opacity)) basma \(format(cursor.pressScale)) dalga \(cursor.ripples.count)")
            return 0
        } catch {
            printError("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    // MARK: - --timeline

    /// Prints zoom and cursor state over OUTPUT time plus where the cursor sits inside the visible viewport
    /// (-1 ... 1 per axis, 0 = centered, same math as FrameRenderer) to check zoom framing without rendering.
    private static func printTimeline(folder: URL, step: Double) -> Int32 {
        let project: Project, events: RecordingEvents
        do {
            (project, events) = try loadProject(folder)
        } catch {
            printError("Hata: \(error.localizedDescription)")
            return 1
        }
        let size = CompositionBuilder.renderSize(for: project, longSide: 1920)
        let context = RenderContext(project: project, events: events, renderSize: size)
        let layout = FrameRenderer.layout(project: project, renderSize: size)
        let canvas = layout.canvas
        guard layout.screenRect.width >= 1, layout.screenRect.height >= 1, canvas.width >= 1, canvas.height >= 1 else {
            printError("Hata: geçersiz tuval boyutu")
            return 1
        }
        let total = context.timeMap.outputDuration
        log("Çıktı \(Int(size.width))x\(Int(size.height)), süre \(format(total)) sn, \(project.zooms.count) zoom, "
            + "\(events.clicks.count) tıklama")
        log("çıktı-sn kaynak-sn  zoom  merkez(x,y)     imleç(x,y)      görünümde(x,y)  ekran x,y gxy  kamera x,y gxy")
        // Counted from the top, like in Kadraj for Windows (scripts/compare_timelines.py).
        func place(_ rect: CGRect, _ radius: CGFloat) -> String {
            String(format: "%.1f,%.1f %.1fx%.1f r%.1f", rect.minX, canvas.height - rect.maxY, rect.width, rect.height, radius)
        }
        var worst = 0.0
        var t = 0.0
        while t <= total + 1e-9 {
            let source = context.timeMap.sourceTime(atOutput: t)
            let zoom = context.zoom.state(at: source)
            let cursor = context.cursor.state(at: source)
            let pose = context.pose(at: source)
            let point = pose.screen?.point(cursor.position) ?? CGPoint(x: 0, y: canvas.height)
            let inX = Double(point.x / canvas.width * 2 - 1)
            let inY = Double(1 - point.y / canvas.height * 2)   // + = down, like the screen coordinates
            if zoom.scale > 1.5 && cursor.opacity > 0.5 { worst = max(worst, max(abs(inX), abs(inY))) }
            let screen = pose.screen.map { place($0.frame, $0.radius) } ?? "-"
            let camera = pose.camera.map { place($0.rect, $0.radius) } ?? "-"
            let numbers = String(format: "%7.2f %8.2f  x%.2f  (%.3f, %.3f)  (%.3f, %.3f)  (%+.2f, %+.2f)  ",
                                 t, source, zoom.scale, zoom.center.x, zoom.center.y,
                                 cursor.position.x, cursor.position.y, inX, inY)
            let clicked = cursor.ripples.isEmpty ? "" : "  tıklama"
            log("\(numbers)\(screen)  \(camera)\(clicked)\(said(context.subtitles, at: source))")
            t += step
        }
        log("En uç imleç konumu (zoom > x1.5, görünür imleç): \(format(worst)) (1 = görüntü kenarı)")
        return 0
    }

    /// The subtitle at a moment of the recording, in the form in which Kadraj for Windows prints it.
    private static func said(_ subtitles: Subtitles?, at source: Double) -> String {
        guard let subtitles else { return "" }
        let time = subtitles.videoTime(atSource: source)
        guard let cue = subtitles.cue(at: time) else { return "" }
        let upper = subtitles.line(of: cue, isLower: false).text, lower = subtitles.line(of: cue, isLower: true).text
        return "  altyazı \(cue.start) \(cue.end) \(upper) / \(lower) / \(subtitles.spokenWord(of: cue, at: time))"
    }

    private static func composedFrame(_ built: BuiltComposition, atOutput t: Double, maximumSize: CGSize? = nil) async throws -> CGImage {
        let generator = AVAssetImageGenerator(asset: built.composition)
        generator.videoComposition = built.videoComposition
        generator.requestedTimeToleranceBefore = .zero
        generator.requestedTimeToleranceAfter = .zero
        if let maximumSize { generator.maximumSize = maximumSize }
        let (image, _) = try await generator.image(at: CMTime(seconds: t, preferredTimescale: 60000))
        return image
    }

    private static func writeImage(_ image: CGImage, to url: URL, type: UTType, quality: Double = 0.9) throws {
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        guard let destination = CGImageDestinationCreateWithURL(url as CFURL, type.identifier as CFString, 1, nil) else {
            throw failure(20, "Görsel dosyası oluşturulamadı: \(url.path)")
        }
        CGImageDestinationAddImage(destination, image, [kCGImageDestinationLossyCompressionQuality: quality] as CFDictionary)
        guard CGImageDestinationFinalize(destination) else {
            throw failure(21, "Görsel yazılamadı: \(url.path)")
        }
    }

    // MARK: - --selftest-editor

    /// Drives the editor's view model without a window — split, delete, speed, trim, zooms, undo / redo,
    /// playback and save — and checks every result. Run it on a COPY of a project: it saves its edits.
    @MainActor
    private static func selfTestEditor(folder: URL) async -> Int32 {
        var failures = 0
        func check(_ ok: Bool, _ what: String) {
            log("  \(ok ? "✓" : "✗ HATA:") \(what)")
            if !ok { failures += 1 }
        }
        func near(_ a: Double, _ b: Double, _ tolerance: Double = 0.02) -> Bool { abs(a - b) <= tolerance }
        func pause(_ seconds: Double) async {
            try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
        }
        do {
            let (project, _) = try loadProject(folder)
            let store = ProjectStore(rootURL: folder.deletingLastPathComponent())
            guard store.folder(for: project).standardizedFileURL.path == folder.standardizedFileURL.path else {
                throw failure(60, "Proje klasörü <kimlik>.kadraj biçiminde bir kütüphane klasörü olmalı.")
            }
            let vm = EditorViewModel(project: project, store: store)
            await vm.load()
            check(vm.loadError == nil && !vm.isLoading, "önizleme yüklendi")
            let original = vm.project
            let total = vm.outputDuration
            guard original.clips.count == 1, total >= 6 else {
                throw failure(61, "Sınama tek klipli, en az 6 sn'lik bir proje ister.")
            }
            check(!vm.canUndo && !vm.canRedo, "başlangıçta geri alınacak adım yok")

            // Every change that should be its own undo step is counted here.
            var expectedSteps = 0
            func step(_ body: () -> Void) {
                let before = vm.project
                body()
                if vm.project != before { expectedSteps += 1 }
            }

            // Split twice in quick succession: two clips more, two separate undo steps.
            let split = String(localized: "Böl")
            step { vm.seek(toOutput: total / 3); vm.splitAtPlayhead() }
            step { vm.seek(toOutput: total * 2 / 3); vm.splitAtPlayhead() }
            check(vm.project.clips.count == 3, "iki kez böl → 3 klip")
            check(near(vm.outputDuration, total), "bölmek toplam süreyi değiştirmez")
            check(vm.undoActionTitle == String(localized: "Geri Al: \(split)"), "menü başlığı: \(vm.undoActionTitle)")
            vm.undo()
            check(vm.project.clips.count == 2, "geri al yalnızca son bölmeyi geri alır")
            check(vm.redoActionTitle == String(localized: "Yinele: \(split)"), "menü başlığı: \(vm.redoActionTitle)")
            vm.redo()
            check(vm.project.clips.count == 3, "yinele bölmeyi geri getirir")

            // Delete the middle clip.
            let middle = vm.project.clips[1]
            vm.selection = .clip(middle.id)
            check(vm.canDeleteSelection, "seçili klip silinebilir")
            step { vm.deleteSelection() }
            check(vm.project.clips.count == 2 && near(vm.outputDuration, total * 2 / 3),
                  "ortadaki klibi sil → süre \(String(format: "%.2f", vm.outputDuration)) sn")

            // Speed up the last clip, trim the first one.
            let last = vm.project.clips[1]
            step { vm.setSpeed(2, clipID: last.id) }
            check(near(vm.outputDuration, total / 3 + total / 6),
                  "son klip 2× hız → süre \(String(format: "%.2f", vm.outputDuration)) sn")
            let first = vm.project.clips[0]
            step { vm.trimClip(id: first.id, sourceStart: first.sourceStart + 1, sourceEnd: first.sourceEnd) }
            check(near(vm.outputDuration, total / 3 + total / 6 - 1),
                  "ilk klibi baştan 1 sn kırp → süre \(String(format: "%.2f", vm.outputDuration)) sn")
            let clips = vm.project.clips
            let ordered = zip(clips, clips.dropFirst()).allSatisfy { $0.sourceEnd <= $1.sourceStart + 1e-6 }
            check(ordered && clips.allSatisfy { $0.sourceStart >= -1e-6 && $0.sourceEnd <= vm.project.duration + 1e-6
                                                && $0.sourceEnd > $0.sourceStart },
                  "klipler sıralı, çakışmıyor, kaynak süresinin içinde")

            // Zooms.
            step { vm.removeAllZooms() }
            check(vm.project.zooms.isEmpty, "tüm zoomları kaldır")
            step { vm.addZoom(atOutput: 0.5) }
            check(vm.project.zooms.count == 1, "zoom ekle")
            if case .zoom(let id)? = vm.selection {
                check(vm.project.zooms.first?.id == id, "eklenen zoom seçili")
            } else {
                check(false, "eklenen zoom seçili")
            }
            step { vm.deleteSelection() }
            check(vm.project.zooms.isEmpty, "seçili zoomu sil")
            step { vm.regenerateAutoZooms() }
            check(vm.project.zooms.allSatisfy { $0.isAuto }, "otomatik zoomları yenile → \(vm.project.zooms.count) zoom")
            if var zoom = vm.project.zooms.first {
                let count = vm.project.zooms.count
                zoom.scale = 3.3
                step { vm.updateZoom(zoom) }
                step { vm.regenerateAutoZooms() }
                let kept = vm.project.zooms.first { $0.id == zoom.id }
                check(kept?.scale == 3.3 && kept?.isAuto == false && vm.project.zooms.count == count,
                      "elle değiştirilen otomatik zoom yenilenince yerinde kalıyor")
            }

            // Style: a gradient pick is one step; a slider drag (many quick changes) is one step too.
            step {
                vm.update("Arka plan gradyanı") {
                    $0.style.background.kind = .gradient
                    $0.style.background.gradientIndex = 16
                }
            }
            let grainBefore = vm.project.style.background.grain
            step {
                for value in 1...5 {
                    vm.update("Arka plan greni") { $0.style.background.grain = Double(value) * 0.08 }
                }
            }
            check(near(vm.project.style.background.grain ?? 0, 0.40), "gren sürgüsü 0,40")
            vm.undo()
            check(vm.project.style.background.grain == grainBefore && vm.project.style.background.gradientIndex == 16,
                  "sürgü hareketi tek adımda geri alınır, gradyan seçimi yerinde kalır")
            vm.redo()
            check(near(vm.project.style.background.grain ?? 0, 0.40), "yinele greni geri getirir")

            // Crop.
            let frame = CGRect(x: 0.1, y: 0.2, width: 0.5, height: 0.4)
            vm.beginCropping()
            check(vm.isCropping && vm.cropFrame == CropArea.everything, "kırpma başladı")
            vm.cropFrame = frame
            vm.cancelCropping()
            check(!vm.isCropping && vm.project.crop == nil, "vazgeçince bir şey kırpılmadı")
            vm.beginCropping()
            vm.cropFrame = frame
            step { vm.applyCrop() }
            let shown = vm.project.shownArea
            check(near(shown.minX, 0.1, 1e-9) && near(shown.minY, 0.2, 1e-9) && near(shown.width, 0.5, 1e-9)
                  && near(shown.height, 0.4, 1e-9), "kırpıldı: \(vm.project.shownPixelSize)")

            // Masks: a new one lies in what is left of the picture; dragging its slider is one step.
            step { vm.addMask(atOutput: 1) }
            if let mask = vm.selectedMask {
                check(shown.contains(mask.rect) && mask.end > mask.start, "eklenen maske seçili ve görüntünün içinde")
                step {
                    for value in 1...5 { vm.updateMask(id: mask.id) { $0.strength = Double(value) / 5 } }
                }
                check(vm.selectedMask?.strength == 1, "maskenin yoğunluğu 1")
                vm.undo()
                check(vm.selectedMask?.strength == mask.strength, "yoğunluk tek adımda geri alınır")
                vm.redo()
                step { vm.deleteSelection() }
                check(vm.project.masks.isEmpty, "seçili maskeyi sil")
                step { vm.addMask(atOutput: 1) }
            } else {
                check(false, "eklenen maske seçili")
            }

            // Layouts: what is changed while one is selected concerns nothing but this part.
            if original.hasCameraVideo {
                let everywhere = vm.project.cameraStyle
                step { vm.addLayout(atOutput: 1) }
                if let part = vm.selectedLayout {
                    let shown = Pose(project: vm.project, canvas: vm.previewRenderSize, at: vm.shownSource)
                    check(part.kind == .split && part.side == .right && near(part.start, vm.timeMap.sourceTime(atOutput: 1), 1e-6),
                          "eklenen görünüm seçili, oynatma başlığından başlıyor, kamera yanda")
                    check(shown.still?.kind == .split && vm.shownSource < part.end, "geçişin bittiği kareye gidildi")
                    step {
                        for value in 1...5 { vm.changeLayout("Kameranın payı") { $0.share = 0.3 + Double(value) * 0.05 } }
                    }
                    check(near(vm.selectedLayout?.share ?? 0, 0.55) && vm.project.cameraStyle == everywhere,
                          "kameranın payı yalnızca burada değişti")
                    vm.undo()
                    check(vm.selectedLayout == part, "pay tek adımda geri alınır")
                    vm.redo()

                    step { vm.setAspect(.portrait9x16) }
                    check(vm.selectedLayout?.side == .bottom, "dikey videoda kamera altta")
                    step { vm.setAspect(.landscape16x9) }
                    check(vm.selectedLayout?.side == .right, "yatay videoda yeniden sağda")

                    step { vm.updateLayout(id: part.id, coalesce: false) { $0.become(.bubble, isWide: true) } }
                    let canvas = vm.previewRenderSize
                    step { vm.moveBubble(to: CGPoint(x: canvas.width / 2 + 5, y: canvas.height * 0.4), reach: 10) }
                    let place = vm.selectedLayout?.bubblePlace ?? .zero
                    check(place.x == 0.5 && place.y > 0.2 && place.y < 0.5 && vm.project.cameraStyle == everywhere,
                          "sürüklenen balon ortaya yapıştı: \(String(format: "%.2f %.2f", place.x, place.y))")

                    // However long the mouse rests in between: what is moved in one go is one step.
                    await pause(0.7)
                    vm.isMouseDown = { true }
                    step {
                        vm.beginDrag()
                        vm.moveBubble(to: CGPoint(x: canvas.width * 0.3, y: canvas.height * 0.3), reach: 10)
                    }
                    await pause(0.8)
                    vm.moveBubble(to: CGPoint(x: canvas.width * 0.7, y: canvas.height * 0.6), reach: 10)
                    let wasHeld = vm.isHeld
                    vm.endDrag()
                    let moved = vm.selectedLayout?.bubblePlace ?? .zero
                    vm.undo()
                    check(wasHeld && !vm.isHeld && moved.x > 0.5 && vm.selectedLayout?.bubblePlace == place,
                          "beklenerek yapılan sürükleme tek adımda geri alınır")
                    vm.redo()
                    vm.isMouseDown = { false }

                    step { vm.updateLayout(id: part.id, coalesce: false) { $0.end = original.duration } }
                    vm.selection = nil
                    vm.seek(toOutput: vm.outputDuration)
                    vm.selectLayoutHere()
                    check(vm.selectedLayout?.id == part.id, "videonun sonunda son karede görünen bölüm seçiliyor")
                    step { vm.deleteSelection() }
                    check(vm.project.layouts.isEmpty, "seçili görünümü sil")
                    step { vm.addLayout(atOutput: 1) }
                } else {
                    check(false, "eklenen görünüm seçili")
                }
            }

            // Looks.
            let parts = vm.project.layouts.count
            step { vm.apply(SavedStyle.builtIn[2]) }
            check(SavedStyle.builtIn[2].matches(vm.project) && vm.project.crop != nil && vm.project.masks.count == 1
                  && vm.project.layouts.count == parts, "hazır stil uygulandı; kırpma, maske ve görünüm yerinde")

            // Let the preview catch up with the edits, then play and pause.
            await pause(1.5)
            check(vm.previewIssue == nil, "düzenlemelerden sonra önizleme sorunsuz yenilendi")
            vm.seek(toOutput: 0)
            await pause(0.4)
            vm.play()
            check(vm.isPlaying, "oynat")
            await pause(1.5)
            vm.pause()
            await pause(0.4)
            let playerOutput = vm.outputTime(forPlayer: vm.player.currentTime().seconds)
            check(!vm.isPlaying && vm.currentTime > 0.5 && vm.currentTime < 2.6,
                  "oynatma ilerledi ve duraklatıldı (konum \(String(format: "%.3f", vm.currentTime)) sn)")
            check(near(playerOutput, vm.currentTime, 0.04),
                  "duraklatınca gösterilen zaman oynatıcının karesiyle aynı (\(String(format: "%.3f", playerOutput)) sn)")
            vm.stepFrame(forward: true)
            let interval = 1.0 / Double(EditorViewModel.previewFPS)
            check(near((vm.currentTime / interval).rounded() * interval, vm.currentTime, 1e-6),
                  "kare ilerletme kare sınırına oturuyor (\(String(format: "%.3f", vm.currentTime)) sn)")

            // A paused player shows the last picture before the playhead. A mask added there has to be on that one too.
            let pictures = AVPlayerItemVideoOutput(pixelBufferAttributes: nil)
            vm.player.currentItem?.add(pictures)
            vm.seek(toOutput: 0.6543)
            step { vm.addMask(atOutput: vm.currentTime) }
            await pause(0.8)
            if let mask = vm.selectedMask {
                func isHidden(at output: Double) -> Bool {
                    let source = vm.timeMap.sourceTime(atOutput: output)
                    return source >= mask.start && source < mask.end
                }
                func lastPicture() -> Double { (vm.currentTime / interval + 1e-6).rounded(.down) * interval }
                check(near(vm.currentTime, 0.6543, 1e-6) && isHidden(at: lastPicture()), "yeni maske gösterilen karede de var")
                var shownAt = CMTime.invalid
                if pictures.copyPixelBuffer(forItemTime: vm.player.currentTime(), itemTimeForDisplay: &shownAt) != nil {
                    check(isHidden(at: shownAt.seconds),
                          "oynatıcı \(String(format: "%.4f", shownAt.seconds)) sn'deki kareyi gösteriyor, maske orada")
                } else {
                    log("  (oynatıcı bu makinede karesini vermiyor)")
                }
                vm.seek(toOutput: 0)
                vm.selectMask(id: mask.id)
                check(isHidden(at: lastPicture()), "seçilen maskenin göründüğü kareye gidiliyor")
                step { vm.deleteSelection() }
            } else {
                check(false, "eklenen maske seçili")
            }
            vm.player.currentItem?.remove(pictures)

            // Undo everything, redo everything.
            let edited = vm.project
            var undone = 0
            while vm.canUndo && undone < 200 { vm.undo(); undone += 1 }
            check(vm.project == original, "tüm adımları geri al → özgün proje")
            check(undone == expectedSteps, "geri alma adımı sayısı \(undone) (beklenen \(expectedSteps))")
            var redone = 0
            while vm.canRedo && redone < 200 { vm.redo(); redone += 1 }
            check(vm.project == edited && redone == undone, "tüm adımları yinele → düzenlenmiş proje")

            // Save, and read it back from disk.
            await pause(0.8)
            vm.saveNow()
            let (saved, _) = try loadProject(folder)
            check(saved == vm.project, "kaydet → diskteki project.json düzenlenmiş projeyle aynı")

            let scratch = folder.deletingLastPathComponent()
            testCuts(check)
            try testLayouts(check)
            try testStyles(in: scratch, check)
            try await testIdleParts(in: scratch, check)
            testExportSizes(check)
            log(failures == 0 ? "Düzenleyici sınaması: TÜMÜ GEÇTİ (çıktı süresi \(String(format: "%.3f", vm.outputDuration)) sn)"
                              : "Düzenleyici sınaması: \(failures) HATA")
            return failures == 0 ? 0 : 1
        } catch {
            printError("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    // MARK: - --selftest-recording

    /// The folder of `--selftest-recording <folder>`. The test needs the running app (overlays, event monitors), so
    /// the app delegate begins it.
    static var recordingTestFolder: URL? {
        let args = CommandLine.arguments
        guard args.count >= 3, args[1] == "--selftest-recording" else { return nil }
        return fileURL(args[2])
    }

    /// Makes real recordings — the main display and, if there is one, a window — while the pointer moves and clicks,
    /// and checks what ends up in `folder`. Each of them is paused once; what happens then must not show up in it.
    /// Needs the Screen Recording permission; without Accessibility nothing is clicked or pressed. It really moves the
    /// pointer, so leave the mouse alone meanwhile.
    @MainActor
    static func selfTestRecording(in folder: URL) async -> Int32 {
        var failures = 0
        func check(_ ok: Bool, _ what: String) {
            log("  \(ok ? "✓" : "✗ HATA:") \(what)")
            if !ok { failures += 1 }
        }
        func near(_ a: Double, _ b: Double, _ tolerance: Double) -> Bool { abs(a - b) <= tolerance }

        log("Duraklatma ve kısayollar:")
        testPauses(check)
        testShortcutNames(check)
        await testPausedTracker(check)
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try await testPausedMovie(in: folder, check)
        } catch {
            check(false, "duraklatılan film: \(error.localizedDescription)")
        }

        let sources = CaptureSources()
        await sources.refresh()
        log("Ekran kaydı sınaması: \(sources.displays.count) ekran, \(sources.windows.count) pencere")
        check(sources.screenPermissionGranted, "ekran kaydı izni var")
        let display = CGMainDisplayID()
        var targets: [(target: CaptureTarget, area: CGRect)] = [(.display(display), CGDisplayBounds(display))]
        for window in sources.windows {
            guard let area = InputTracker.Sources().windowBounds(window.id) else { continue }
            targets.append((.window(window.id), area))
            break
        }

        let store = ProjectStore(rootURL: folder)
        var environment = RecordingEnvironment()
        environment.store = { store }
        environment.findUnfinished = {}
        environment.show = { alert, _ in
            log("  uyarı: \(alert.title). \(alert.text)")
            return 0
        }
        let canClick = CGPreflightPostEventAccess(), canListen = canClick && ShortcutListener.isAllowed
        if !canClick { log("  (Erişilebilirlik izni yok: tıklama sınanmıyor)") }
        if !canListen { log("  (Klavye izni yok: kısayollar sınanmıyor)") }
        func click(at point: CGPoint) {
            guard canClick else { return }
            for type in [CGEventType.leftMouseDown, .leftMouseUp] {
                let event = CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: point, mouseButton: .left)
                event?.flags = []       // otherwise ⌃ from the shortcut before it makes this a right click
                event?.post(tap: .cghidEventTap)
            }
        }
        // With all four modifiers no app does anything; without any of them it is typed text.
        func press(_ keyCode: Int, _ flags: CGEventFlags = [.maskCommand, .maskControl, .maskAlternate, .maskShift]) {
            guard canListen else { return }
            for isDown in [true, false] {
                let event = CGEvent(keyboardEventSource: nil, virtualKey: CGKeyCode(keyCode), keyDown: isDown)
                event?.flags = flags
                event?.post(tap: .cghidEventTap)
            }
        }

        for (target, area) in targets {
            let isDisplay = target == .display(display)
            log(isDisplay ? "Ekran:" : "Pencere:")
            let coordinator = RecordingCoordinator(environment: environment)
            let called = CACurrentMediaTime()
            await coordinator.start(RecordingOptions(target: target, countdown: isDisplay, keys: true))
            // ⌥⌘M marks a moment and is no shortcut of the recording.
            GlobalHotKey.shared.register(.mark) {
                MainActor.assumeIsolated { coordinator.mark() }
            }
            defer { GlobalHotKey.shared.unregister(.mark) }
            guard coordinator.phase == .recording else {
                check(false, "kayıt başladı (\(coordinator.phase))")
                continue
            }
            RecUIFocus.shared.giveBack()        // Kadraj's own shortcuts are not noted

            // Four seconds: the pointer crosses the picture in three of them, with a click and a shortcut on the way.
            let start = CGPoint(x: 0.3, y: 0.35), end = CGPoint(x: 0.7, y: 0.65), away = CGPoint(x: 0.9, y: 0.9)
            func place(_ point: CGPoint) -> CGPoint {
                CGPoint(x: area.minX + area.width * point.x, y: area.minY + area.height * point.y)
            }
            let began = CACurrentMediaTime()
            var hasClicked = false, pause = 0.0
            while CACurrentMediaTime() - began - pause < 4 {
                let t = CACurrentMediaTime() - began - pause
                let u = min(t / 3, 1)
                let point = place(CGPoint(x: start.x + (end.x - start.x) * u, y: start.y + (end.y - start.y) * u))
                CGWarpMouseCursorPosition(point)
                if t >= 1, pause == 0 {
                    let paused = CACurrentMediaTime()
                    coordinator.togglePause()
                    try? await Task.sleep(for: .milliseconds(300))
                    let elapsed = coordinator.elapsed
                    click(at: point)
                    press(kVK_ANSI_J)
                    try? await Task.sleep(for: .milliseconds(200))
                    CGWarpMouseCursorPosition(place(away))
                    try? await Task.sleep(for: .milliseconds(700))
                    check(coordinator.isPaused && coordinator.elapsed == elapsed, "duraklatıldı, süre \(format(elapsed)) sn'de duruyor")
                    CGWarpMouseCursorPosition(point)
                    try? await Task.sleep(for: .milliseconds(100))
                    coordinator.togglePause()
                    pause = CACurrentMediaTime() - paused
                    check(!coordinator.isPaused, "devam ediyor")
                }
                if !hasClicked, t >= 2 {
                    hasClicked = true
                    click(at: point)
                    press(kVK_ANSI_K)
                    press(kVK_ANSI_K, [])
                    press(kVK_ANSI_M, [.maskCommand, .maskAlternate])
                }
                try? await Task.sleep(for: .milliseconds(16))
            }
            // The recording begins somewhere in start(): after the countdown, before the control bar appears.
            let stopped = CACurrentMediaTime()
            let shortest = stopped - began - pause, longest = stopped - called - pause - (isDisplay ? 3 : 0)
            if !isDisplay {
                // Stopped while it is paused.
                coordinator.togglePause()
                CGWarpMouseCursorPosition(place(away))
                try? await Task.sleep(for: .milliseconds(700))
            }
            guard let project = await coordinator.stop() else {
                check(false, "kayıt kaydedildi (\(coordinator.phase))")
                continue
            }

            let recording = store.folder(for: project)
            check(coordinator.phase == .idle, "kayıt kaydedildi: \(recording.lastPathComponent)")
            check(project.duration >= shortest - 0.05 && project.duration <= longest + 0.1,
                  "süre \(format(project.duration)) sn (\(format(shortest)) … \(format(longest)))")
            let files = RecordingFolder.contents(of: recording).map(\.lastPathComponent).sorted()
            check(files == ["events.json", "project.json", "screen.mov", "thumbnail.jpg"],
                  "dosyalar: \(files.joined(separator: ", "))")

            let movie = AVURLAsset(url: recording.appendingPathComponent(project.screen.file))
            let length = (try? await movie.load(.duration))?.seconds ?? 0
            let video = try? await movie.loadTracks(withMediaType: .video).first
            let size = (try? await video?.load(.naturalSize)) ?? .zero
            check(size.width > 0 && size == project.screen.pixelSize, "görüntü \(Int(size.width))x\(Int(size.height))")
            check(near(length, project.duration, 0.1), "screen.mov \(format(length)) sn")
            let audio = (try? await movie.loadTracks(withMediaType: .audio)) ?? []
            check(project.screen.hasSystemAudio && audio.count == 1, "sistem sesi izi var")

            let events = store.events(for: project)
            // Only told: whether a key that this test presses reaches the shortcut depends on the machine.
            log("  (⌥⌘M ile işaretlenen an: \(events.marks.count))")
            // Sixty times a second, but a busy machine skips some of them.
            check(events.cursor.count > Int(project.duration * 20), "\(events.cursor.count) imleç konumu")
            let last = events.cursor.last ?? CursorSample(t: 0, x: -1, y: -1)
            check(near(last.x, end.x, 0.02) && near(last.y, end.y, 0.02),
                  "imleç en son (\(format(last.x)), \(format(last.y))) konumunda")
            check(!events.cursor.contains { near($0.x, away.x, 0.02) && near($0.y, away.y, 0.02) },
                  "imlecin duraklatılmışken gittiği yer kayıtta yok")
            if canClick {
                check(events.clicks.count == 1 && project.zooms.count == 1,
                      "\(events.clicks.count) tıklama → \(project.zooms.count) otomatik zoom")
            }
            if canListen {
                // Those of a window only count while its app is in front, which it need not be here.
                let keys = events.keys.map { $0.keys.joined() }
                check(keys == ["⌃⌥⇧⌘K"] || (!isDisplay && keys.isEmpty), "kısayollar: \(keys.joined(separator: ", "))")
            }
        }
        // A game: the same display, but nobody follows the pointer and nothing counts down.
        log("Oyun kaydı:")
        let game = RecordingCoordinator(environment: environment)
        // The pointer rests in one place first and in another one later: the film has to show it in both.
        let whole = CGDisplayBounds(display)
        let early = CGPoint(x: whole.minX + whole.width * 0.3, y: whole.minY + whole.height * 0.35)
        let late = CGPoint(x: whole.minX + whole.width * 0.7, y: whole.minY + whole.height * 0.65)
        CGWarpMouseCursorPosition(early)
        let asked = CACurrentMediaTime()
        await game.start(RecordingOptions(target: .display(display), countdown: true, keys: true, game: true))
        check(game.phase == .recording && CACurrentMediaTime() - asked < 2.5, "geri sayımsız başladı (\(game.phase))")
        if game.phase == .recording {
            RecUIFocus.shared.giveBack()
            let area = CGDisplayBounds(display)
            for step in 0..<60 {
                if step == 30 {
                    click(at: CGPoint(x: area.midX, y: area.midY))
                    press(kVK_ANSI_K)
                }
                CGWarpMouseCursorPosition(step < 30 ? early : late)
                try? await Task.sleep(for: .milliseconds(25))
            }
            if let project = await game.stop() {
                let events = store.events(for: project)
                check(project.screen.game && !project.screen.hasPointer && project.screen.kind == "display",
                      "proje bir oyun kaydı")
                check(events.cursor.isEmpty && events.clicks.isEmpty && events.keys.isEmpty && events.captureWidth > 0,
                      "imleç, tıklama ve tuşlar izlenmedi")
                let isPlain = project.style.padding == 0 && project.style.background.kind == .none
                check(isPlain && project.zooms.isEmpty && project.duration > 1.2, String(format: "yalın görünüm, zoom yok, %.2f sn", project.duration))
                let marker = RecordingMarker.load(from: store.folder(for: project))
                check(marker == nil, "recording.json kaldırıldı")
                // The pointer is in the film where it was: it moves, so both places change between the two pictures.
                let film = AVURLAsset(url: store.folder(for: project).appendingPathComponent(project.screen.file))
                let places = [early, late].map {
                    CGPoint(x: ($0.x - whole.minX) / whole.width, y: ($0.y - whole.minY) / whole.height)
                }
                let changed = await changes(in: film, between: 0.2, and: project.duration - 0.2, around: places)
                check((changed.first ?? 0) >= 20 && (changed.last ?? 0) >= 20,
                      "imleç oyunun filminde: ilk yerinde \(changed.first ?? -1), ikinci yerinde \(changed.last ?? -1) piksel değişti")
            } else {
                check(false, "kayıt kaydedildi (\(game.phase))")
            }
        }

        await testCameraAlone(in: folder, check)
        log(failures == 0 ? "Ekran kaydı sınaması: TÜMÜ GEÇTİ" : "Ekran kaydı sınaması: \(failures) HATA")
        return failures == 0 ? 0 : 1
    }

    // MARK: - --snapshot-export / --gradients

    /// Draws the export sheet into an image without showing a window (layout check; materials are not drawn).
    @MainActor
    private static func snapshotExportSheet(folder: URL, output: URL) -> Int32 {
        do {
            let (project, _) = try loadProject(folder)
            let store = ProjectStore(rootURL: folder.deletingLastPathComponent())
            guard store.folder(for: project).standardizedFileURL.path == folder.standardizedFileURL.path else {
                throw failure(60, "Proje klasörü <kimlik>.kadraj biçiminde bir kütüphane klasörü olmalı.")
            }
            let dark = NSAppearance(named: .darkAqua)
            NSApplication.shared.appearance = dark
            let model = EditorViewModel(project: project, store: store)
            let host = NSHostingView(rootView: ExportSheet(viewModel: model)
                .background(Color(nsColor: NSColor.windowBackgroundColor))
                .environment(\.colorScheme, .dark))
            let size = host.fittingSize
            let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless],
                                  backing: .buffered, defer: false)
            window.appearance = dark
            window.contentView = host
            host.frame = NSRect(origin: .zero, size: size)
            host.layoutSubtreeIfNeeded()
            RunLoop.current.run(until: Date(timeIntervalSinceNow: 0.8))      // let SwiftUI settle
            host.layoutSubtreeIfNeeded()
            guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else {
                throw failure(62, "Görüntü oluşturulamadı.")
            }
            host.cacheDisplay(in: host.bounds, to: rep)
            guard let image = rep.cgImage else { throw failure(62, "Görüntü oluşturulamadı.") }
            try writeImage(image, to: output, type: .png)
            log("Dışa aktarma penceresi: \(image.width)x\(image.height) → \(output.path)")
            return 0
        } catch {
            printError("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    /// Contact sheet of every gradient preset, drawn by the real background renderer.
    private static func renderGradientSheet(output: URL, grain: Double?) -> Int32 {
        let presets = BackgroundLibrary.gradients
        let tileW = 320, tileH = 200, columns = 6, gap = 14, label = 24
        let rows = (presets.count + columns - 1) / columns
        let width = columns * tileW + (columns + 1) * gap
        let height = rows * (tileH + label) + (rows + 1) * gap
        let sRGB = CGColorSpace(name: CGColorSpace.sRGB)!
        guard let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: sRGB, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return 1 }
        ctx.setFillColor(CGColor(srgbRed: 0.09, green: 0.09, blue: 0.11, alpha: 1))
        ctx.fill(CGRect(x: 0, y: 0, width: width, height: height))
        let ci = CIContext()
        for (index, preset) in presets.enumerated() {
            var style = BackgroundStyle()
            style.kind = .gradient
            style.gradientIndex = preset.id
            style.grain = grain
            let rect = CGRect(x: 0, y: 0, width: tileW, height: tileH)
            let image = BackgroundLibrary.image(for: style, size: rect.size)
            guard let tile = ci.createCGImage(image, from: rect, format: .RGBA8, colorSpace: sRGB) else { continue }
            let x = gap + (index % columns) * (tileW + gap)
            let top = gap + (index / columns) * (tileH + label + gap)
            let y = height - top - tileH
            ctx.saveGState()
            ctx.addPath(CGPath(roundedRect: CGRect(x: x, y: y, width: tileW, height: tileH),
                               cornerWidth: 12, cornerHeight: 12, transform: nil))
            ctx.clip()
            ctx.draw(tile, in: CGRect(x: x, y: y, width: tileW, height: tileH))
            ctx.restoreGState()
            let text = NSAttributedString(string: "\(preset.id) · \(preset.name) · \(preset.category.title)", attributes: [
                .font: NSFont.systemFont(ofSize: 13, weight: .medium),
                NSAttributedString.Key(kCTForegroundColorAttributeName as String): CGColor(gray: 0.85, alpha: 1),
            ])
            ctx.textMatrix = .identity
            ctx.textPosition = CGPoint(x: CGFloat(x + 4), y: CGFloat(y - 17))
            CTLineDraw(CTLineCreateWithAttributedString(text), ctx)
        }
        do {
            guard let sheet = ctx.makeImage() else { throw failure(50, "Görsel oluşturulamadı.") }
            try writeImage(sheet, to: output, type: .png)
            log("\(presets.count) gradyan: \(output.path)")
            return 0
        } catch {
            printError("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    // MARK: - --export / --render

    /// Runs the app's real export pipeline (Export/Exporter.swift) headlessly.
    private static func exportWithExporter(folder: URL, output: URL, options: [String]) async -> Int32 {
        do {
            var (project, events) = try loadProject(folder)
            for option in options {
                switch option.lowercased() {
                case "mp4", "h264": project.export.format = .mp4H264
                case "hevc": project.export.format = .mp4HEVC
                case "gif": project.export.format = .gif
                case "720": project.export.quality = .hd720
                case "1080": project.export.quality = .fhd1080
                case "1440": project.export.quality = .qhd1440
                case "2160", "4k": project.export.quality = .uhd2160
                case "30": project.export.fps = 30
                case "60": project.export.fps = 60
                default: throw failure(40, "Bilinmeyen seçenek: \(option)")
                }
            }
            try checkOutput(output, folder: folder, project: project)
            try FileManager.default.createDirectory(at: output.deletingLastPathComponent(),
                                                    withIntermediateDirectories: true)
            let size = Exporter.renderSize(for: project)
            log("Dışa aktarılıyor: \(project.export.format.title), \(Int(size.width))x\(Int(size.height)), \(Exporter.outputFPS(for: project)) fps")

            let started = Date()
            let exporter = await MainActor.run { Exporter() }
            let progress = Task { @MainActor in
                var last = -1
                while !Task.isCancelled {
                    if case .exporting(let value) = exporter.state {
                        let percent = Int((value * 100).rounded())
                        if percent / 10 != last / 10 {
                            last = percent
                            log("  %\(percent)")
                        }
                    }
                    try? await Task.sleep(nanoseconds: 100_000_000)
                }
            }
            await exporter.export(project: project, events: events, folder: folder, to: output)
            progress.cancel()

            switch await exporter.state {
            case .finished(let url):
                let bytes = (try? FileManager.default.attributesOfItem(atPath: url.path)[.size] as? NSNumber)?.int64Value ?? 0
                let megabytes = String(format: "%.1f", Double(bytes) / 1_048_576)
                log("Bitti (\(String(format: "%.1f", Date().timeIntervalSince(started))) sn): \(url.path) — \(megabytes) MB")
                if let problem = await exporter.subtitleProblem {
                    throw failure(45, "Altyazı dosyası kaydedilemedi: \(problem)")
                }
                if let file = await exporter.subtitleFile { log("Altyazı dosyası: \(file.path)") }
                if project.export.format != .gif {
                    let asset = AVURLAsset(url: url)
                    let duration = try await asset.load(.duration).seconds
                    let videoTracks = try await asset.loadTracks(withMediaType: .video)
                    let audioTracks = try await asset.loadTracks(withMediaType: .audio)
                    var description = "süre \(String(format: "%.3f", duration)) sn (beklenen \(String(format: "%.3f", project.outputDuration)) sn), ses izi \(audioTracks.count)"
                    if let track = videoTracks.first {
                        let natural = try await track.load(.naturalSize)
                        let rate = try await track.load(.nominalFrameRate)
                        description += ", video \(Int(natural.width))x\(Int(natural.height)) @ \(String(format: "%.1f", rate)) fps"
                    }
                    log("Doğrulama: " + description)
                    if abs(duration - project.outputDuration) > 0.25 || videoTracks.isEmpty {
                        throw failure(41, "Çıktı beklenenle uyuşmuyor.")
                    }
                }
                return 0
            case .failed(let message):
                throw failure(42, "Dışa aktarma başarısız: \(message)")
            case .cancelled:
                throw failure(43, "Dışa aktarma iptal edildi.")
            case .idle, .exporting:
                throw failure(44, "Dışa aktarma beklenmedik durumda bitti.")
            }
        } catch {
            printError("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    private static func renderMovie(folder: URL, output: URL) async -> Int32 {
        do {
            let (project, events) = try loadProject(folder)
            try checkOutput(output, folder: folder, project: project)
            let size = CompositionBuilder.renderSize(for: project, longSide: 1920)
            let built = try await CompositionBuilder.build(project: project, events: events, folder: folder,
                                                           renderSize: size, fps: 30)
            try FileManager.default.createDirectory(at: output.deletingLastPathComponent(), withIntermediateDirectories: true)
            if FileManager.default.fileExists(atPath: output.path) {
                try FileManager.default.removeItem(at: output)
            }
            guard let session = AVAssetExportSession(asset: built.composition,
                                                     presetName: AVAssetExportPresetHighestQuality) else {
                throw failure(30, "Dışa aktarma oturumu oluşturulamadı.")
            }
            session.videoComposition = built.videoComposition
            session.audioMix = built.audioMix
            session.audioTimePitchAlgorithm = .spectral
            session.shouldOptimizeForNetworkUse = true

            let expected = built.composition.duration.seconds
            log("Dışa aktarılıyor: \(Int(size.width))x\(Int(size.height)) @30 fps, \(format(expected)) sn -> \(output.path)")
            let started = Date()
            try await export(session, to: output)
            log("Dışa aktarma bitti (\(format(Date().timeIntervalSince(started), 1)) sn).")

            let asset = AVURLAsset(url: output)
            let duration = try await asset.load(.duration).seconds
            var resolution = "?"
            if let track = try await asset.loadTracks(withMediaType: .video).first {
                let natural = try await track.load(.naturalSize)
                resolution = "\(Int(natural.width))x\(Int(natural.height))"
            }
            let audioTracks = try await asset.loadTracks(withMediaType: .audio).count
            let bytes = (try? FileManager.default.attributesOfItem(atPath: output.path)[.size] as? NSNumber)??.int64Value ?? 0
            log("Doğrulama: süre \(format(duration, 3)) sn (beklenen \(format(expected, 3)) sn), video \(resolution), "
                + "ses izi \(audioTracks), boyut \(ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file))")
            guard abs(duration - expected) <= 0.15 else {
                printError("Hata: çıktı süresi beklenenden farklı.")
                return 1
            }
            log("Tamam.")
            return 0
        } catch {
            printError("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    private static func export(_ session: AVAssetExportSession, to url: URL) async throws {
        let forceLegacy = ProcessInfo.processInfo.environment["KADRAJ_LEGACY_EXPORT"] == "1"
        if #available(macOS 15, *), !forceLegacy {
            let monitor = Task {
                var last = -1
                for await state in session.states(updateInterval: 0.25) {
                    if case .exporting(let progress) = state {
                        let percent = Int(progress.fractionCompleted * 100)
                        if percent != last && (percent - last >= 5 || percent == 100) {
                            last = percent
                            log("  %\(percent)")
                        }
                    }
                }
            }
            defer { monitor.cancel() }
            try await session.export(to: url, as: .mp4)
        } else {
            session.outputURL = url
            session.outputFileType = .mp4
            let monitor = Task {
                var last = -1
                while !Task.isCancelled {
                    let percent = Int(session.progress * 100)
                    if percent != last && percent - last >= 5 {
                        last = percent
                        log("  %\(percent)")
                    }
                    try? await Task.sleep(nanoseconds: 250_000_000)
                }
            }
            await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
                session.exportAsynchronously { continuation.resume() }
            }
            monitor.cancel()
            guard session.status == .completed else {
                throw session.error ?? failure(31, "Dışa aktarma tamamlanamadı.")
            }
            log("  %100")
        }
    }

    // MARK: - --make-sample

    private static func makeSample(folder: URL) async -> Int32 {
        do {
            let fm = FileManager.default
            // A sample's files have the same names as a real recording's, and would replace them.
            let contents = (try? fm.contentsOfDirectory(atPath: folder.path)) ?? []
            if contents.contains(where: { $0 != ".DS_Store" }),
               (try? loadProject(folder))?.0.screen.title != SampleScene.title {
                throw failure(51, "Klasör boş değil ve eski bir örnek proje de değil; üzerine yazılmaz: \(folder.path)")
            }
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            let duration = SampleScene.duration
            log("Örnek proje oluşturuluyor: \(folder.path)")

            let events = SampleScene.events()
            let screenURL = folder.appendingPathComponent("screen.mov")
            let cameraURL = folder.appendingPathComponent("camera.mov")

            log("1/4 Ekran videosu (2880x1800, 30 fps, H.264 + sistem sesi)...")
            let staticLayer = SampleScene.makeStaticDesktop()
            try await writeMovie(url: screenURL, width: 2880, height: 1800, fps: 30, duration: duration,
                                 bitrate: 18_000_000, label: "ekran",
                                 audio: { SampleScene.systemAudioSample(at: $0) },
                                 draw: { ctx, frame, t in SampleScene.drawDesktopFrame(ctx, staticLayer: staticLayer, frame: frame, t: t) })

            log("2/4 Kamera videosu (640x480, 30 fps, H.264 + mikrofon sesi)...")
            try await writeMovie(url: cameraURL, width: 640, height: 480, fps: 30, duration: duration,
                                 bitrate: 2_500_000, label: "kamera",
                                 audio: { SampleScene.microphoneSample(at: $0) },
                                 draw: { ctx, _, t in SampleScene.drawCameraFrame(ctx, t: t) })

            log("3/4 Olaylar ve proje dosyası...")
            try events.save(to: folder.appendingPathComponent(Project.eventsFileName))
            try SampleScene.transcript().save(to: folder.appendingPathComponent(Project.transcriptFileName))
            var project = Project(name: "Kadraj Örnek Kayıt", duration: duration,
                                  screen: ScreenSource(pixelWidth: 2880, pixelHeight: 1800, scale: 2, kind: "display",
                                                       title: SampleScene.title, hasSystemAudio: true),
                                  camera: CameraSource(hasVideo: true, hasAudio: true, pixelWidth: 640, pixelHeight: 480))
            project.zooms = AutoZoom.generate(from: events, duration: duration, scale: project.zoomSettings.defaultScale)
            let encoder = JSONEncoder()
            encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
            try encoder.encode(project).write(to: folder.appendingPathComponent(Project.fileName), options: .atomic)

            log("4/4 Küçük resim...")
            do {
                let size = CompositionBuilder.renderSize(for: project, longSide: 960)
                let built = try await CompositionBuilder.build(project: project, events: events, folder: folder,
                                                               renderSize: size, fps: 30)
                let thumb = try await composedFrame(built, atOutput: 3.3)
                try writeImage(thumb, to: folder.appendingPathComponent(Project.thumbnailFileName), type: .jpeg, quality: 0.85)
            } catch {
                printError("Uyarı: küçük resim oluşturulamadı: \(error.localizedDescription)")
            }

            let zoomList = project.zooms.map { "[\(format($0.start, 1))–\(format($0.end, 1)) sn x\(format($0.scale, 1))]" }
            log("Hazır: \(format(duration, 0)) sn, \(events.cursor.count) imleç örneği, \(events.clicks.count) tıklama, "
                + "\(project.zooms.count) otomatik zoom \(zoomList.joined(separator: " "))")
            return 0
        } catch {
            printError("Hata: \(error.localizedDescription)")
            return 1
        }
    }

    /// Writes an H.264 .mov (+ optional mono AAC track) from a per-frame drawing callback.
    static func writeMovie(url: URL, width: Int, height: Int, fps: Int, duration: Double, bitrate: Int,
                           label: String, audio: ((Double) -> Float)?,
                           draw: (CGContext, Int, Double) -> Void) async throws {
        let fm = FileManager.default
        if fm.fileExists(atPath: url.path) { try fm.removeItem(at: url) }
        let writer = try AVAssetWriter(outputURL: url, fileType: .mov)

        let videoSettings: [String: Any] = [
            AVVideoCodecKey: AVVideoCodecType.h264,
            AVVideoWidthKey: width,
            AVVideoHeightKey: height,
            AVVideoCompressionPropertiesKey: [
                AVVideoAverageBitRateKey: bitrate,
                AVVideoMaxKeyFrameIntervalKey: fps,
                AVVideoProfileLevelKey: AVVideoProfileLevelH264HighAutoLevel,
            ] as [String: Any],
            AVVideoColorPropertiesKey: [
                AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
                AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
                AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2,
            ],
        ]
        let videoInput = AVAssetWriterInput(mediaType: .video, outputSettings: videoSettings)
        videoInput.expectsMediaDataInRealTime = false
        let adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: videoInput, sourcePixelBufferAttributes: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
            kCVPixelBufferWidthKey as String: width,
            kCVPixelBufferHeightKey as String: height,
            kCVPixelBufferIOSurfacePropertiesKey as String: [String: Any](),
        ])
        guard writer.canAdd(videoInput) else { throw failure(40, "Video izi eklenemedi (\(label)).") }
        writer.add(videoInput)

        let sampleRate = 48_000
        var audioInput: AVAssetWriterInput?
        var audioFormat: CMAudioFormatDescription?
        if audio != nil {
            var layout = AudioChannelLayout()
            layout.mChannelLayoutTag = kAudioChannelLayoutTag_Mono
            let layoutData = Data(bytes: &layout, count: MemoryLayout<AudioChannelLayout>.size)
            let settings: [String: Any] = [
                AVFormatIDKey: kAudioFormatMPEG4AAC,
                AVSampleRateKey: sampleRate,
                AVNumberOfChannelsKey: 1,
                AVEncoderBitRateKey: 128_000,
                AVChannelLayoutKey: layoutData,
            ]
            let input = AVAssetWriterInput(mediaType: .audio, outputSettings: settings)
            input.expectsMediaDataInRealTime = false
            guard writer.canAdd(input) else { throw failure(41, "Ses izi eklenemedi (\(label)).") }
            writer.add(input)
            audioInput = input

            var asbd = AudioStreamBasicDescription(mSampleRate: Float64(sampleRate), mFormatID: kAudioFormatLinearPCM,
                                                   mFormatFlags: kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked,
                                                   mBytesPerPacket: 4, mFramesPerPacket: 1, mBytesPerFrame: 4,
                                                   mChannelsPerFrame: 1, mBitsPerChannel: 32, mReserved: 0)
            guard CMAudioFormatDescriptionCreate(allocator: kCFAllocatorDefault, asbd: &asbd, layoutSize: 0, layout: nil,
                                                 magicCookieSize: 0, magicCookie: nil, extensions: nil,
                                                 formatDescriptionOut: &audioFormat) == noErr else {
                throw failure(42, "Ses biçimi oluşturulamadı.")
            }
        }

        guard writer.startWriting() else {
            throw writer.error ?? failure(43, "Yazıcı başlatılamadı (\(label)).")
        }
        writer.startSession(atSourceTime: .zero)

        let frameCount = Int((duration * Double(fps)).rounded())
        let totalSamples = Int(duration * Double(sampleRate))
        let chunk = 1024
        var frame = 0
        var sampleCursor = 0
        var idleSince = Date()

        // AVAssetWriter interleaves the tracks itself (it toggles isReadyForMoreMediaData), so simply feed
        // whichever input is ready; the encoders buffer differently, extra pacing here could deadlock.
        while frame < frameCount || (audioInput != nil && sampleCursor < totalSamples) {
            var progressed = false
            let videoTime = Double(frame) / Double(fps)

            if let input = audioInput, let generator = audio, let format = audioFormat, sampleCursor < totalSamples,
               input.isReadyForMoreMediaData {
                let count = min(chunk, totalSamples - sampleCursor)
                var samples = [Float](repeating: 0, count: count)
                for i in 0..<count {
                    samples[i] = generator(Double(sampleCursor + i) / Double(sampleRate))
                }
                let buffer = try makeAudioBuffer(samples, start: sampleCursor, sampleRate: sampleRate, format: format)
                guard input.append(buffer) else {
                    throw writer.error ?? failure(44, "Ses örneği yazılamadı (\(label)).")
                }
                sampleCursor += count
                progressed = true
                // Finish each input as soon as its data ends, otherwise the writer keeps waiting to interleave.
                if sampleCursor >= totalSamples { input.markAsFinished() }
            }

            if frame < frameCount, videoInput.isReadyForMoreMediaData {
                guard let pool = adaptor.pixelBufferPool else { throw failure(45, "Piksel havuzu yok (\(label)).") }
                var pixelBuffer: CVPixelBuffer?
                guard CVPixelBufferPoolCreatePixelBuffer(kCFAllocatorDefault, pool, &pixelBuffer) == kCVReturnSuccess,
                      let buffer = pixelBuffer else {
                    throw failure(46, "Piksel arabelleği ayrılamadı (\(label)).")
                }
                CVPixelBufferLockBaseAddress(buffer, [])
                if let base = CVPixelBufferGetBaseAddress(buffer),
                   let ctx = CGContext(data: base, width: width, height: height, bitsPerComponent: 8,
                                       bytesPerRow: CVPixelBufferGetBytesPerRow(buffer), space: RenderContext.sRGB,
                                       bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue
                                           | CGBitmapInfo.byteOrder32Little.rawValue) {
                    draw(ctx, frame, videoTime)
                }
                CVPixelBufferUnlockBaseAddress(buffer, [])
                guard adaptor.append(buffer, withPresentationTime: CMTime(value: CMTimeValue(frame),
                                                                          timescale: CMTimeScale(fps))) else {
                    throw writer.error ?? failure(47, "Kare yazılamadı (\(label)).")
                }
                frame += 1
                progressed = true
                if frame >= frameCount { videoInput.markAsFinished() }
                if frame % 60 == 0 || frame == frameCount {
                    log("  \(label): \(frame)/\(frameCount) kare")
                }
            }

            if progressed {
                idleSince = Date()
            } else {
                if writer.status == .failed { throw writer.error ?? failure(48, "Yazıcı hata verdi (\(label)).") }
                if Date().timeIntervalSince(idleSince) > 20 {
                    let state = "kare \(frame)/\(frameCount), ses \(sampleCursor)/\(totalSamples), "
                        + "video hazır \(videoInput.isReadyForMoreMediaData), ses hazır \(audioInput?.isReadyForMoreMediaData ?? false)"
                    throw failure(49, "Yazıcı yanıt vermiyor (\(label); \(state)).")
                }
                usleep(1000)
            }
        }

        writer.endSession(atSourceTime: CMTime(seconds: duration, preferredTimescale: 600))
        await writer.finishWriting()
        guard writer.status == .completed else {
            throw writer.error ?? failure(50, "Video dosyası tamamlanamadı (\(label)).")
        }
    }

    static func makeAudioBuffer(_ samples: [Float], start: Int, sampleRate: Int,
                                format: CMAudioFormatDescription) throws -> CMSampleBuffer {
        let byteCount = samples.count * MemoryLayout<Float>.size
        var block: CMBlockBuffer?
        guard CMBlockBufferCreateWithMemoryBlock(allocator: kCFAllocatorDefault, memoryBlock: nil, blockLength: byteCount,
                                                 blockAllocator: kCFAllocatorDefault, customBlockSource: nil,
                                                 offsetToData: 0, dataLength: byteCount, flags: 0,
                                                 blockBufferOut: &block) == kCMBlockBufferNoErr, let block else {
            throw failure(60, "Ses arabelleği ayrılamadı.")
        }
        let copied = samples.withUnsafeBytes { raw -> OSStatus in
            guard let base = raw.baseAddress else { return -1 }
            return CMBlockBufferReplaceDataBytes(with: base, blockBuffer: block, offsetIntoDestination: 0, dataLength: byteCount)
        }
        guard copied == kCMBlockBufferNoErr else { throw failure(61, "Ses verisi kopyalanamadı.") }
        var sampleBuffer: CMSampleBuffer?
        guard CMAudioSampleBufferCreateReadyWithPacketDescriptions(
            allocator: kCFAllocatorDefault, dataBuffer: block, formatDescription: format,
            sampleCount: samples.count,
            presentationTimeStamp: CMTime(value: CMTimeValue(start), timescale: CMTimeScale(sampleRate)),
            packetDescriptions: nil, sampleBufferOut: &sampleBuffer) == noErr, let sampleBuffer else {
            throw failure(62, "Ses örneği oluşturulamadı.")
        }
        return sampleBuffer
    }
}

// MARK: - Synthetic sample content

/// Deterministic fake desktop + webcam + audio + cursor script used by `--make-sample`.
/// Coordinates are desktop POINTS (1440 x 900, TOP-LEFT origin); the video is rendered at 2x.
private enum SampleScene {
    /// Also tells a sample from a real recording.
    static let title = "Örnek Ekran"
    static let duration: Double = 12
    static let desktopSize = CGSize(width: 1440, height: 900)
    static let pixelScale: CGFloat = 2

    // Layout (points)
    static let windowA = CGRect(x: 150, y: 80, width: 820, height: 560)
    static let windowB = CGRect(x: 1010, y: 140, width: 360, height: 430)
    static let saveButton = CGRect(x: 370, y: 550, width: 120, height: 36)
    static let shareButton = CGRect(x: 505, y: 550, width: 120, height: 36)
    static let exportButton = CGRect(x: 640, y: 550, width: 130, height: 36)
    static let swatchOrigin = CGPoint(x: 1030, y: 190)
    static let swatchSize = CGSize(width: 96, height: 72)
    static let swatchGap: CGFloat = 14
    static let dock = CGRect(x: 511, y: 828, width: 418, height: 60)
    static let dockIconSize: CGFloat = 46
    static let bouncingIcon = 2

    static func swatchRect(row: Int, col: Int) -> CGRect {
        CGRect(x: swatchOrigin.x + CGFloat(col) * (swatchSize.width + swatchGap),
               y: swatchOrigin.y + CGFloat(row) * (swatchSize.height + swatchGap),
               width: swatchSize.width, height: swatchSize.height)
    }

    static func dockIconRect(_ i: Int) -> CGRect {
        CGRect(x: dock.minX + 12 + CGFloat(i) * 58, y: dock.minY + 7, width: dockIconSize, height: dockIconSize)
    }

    static let swatchColors: [UInt32] = [0xFF6B6B, 0xFFB347, 0xFFD93D, 0x6BCB77, 0x4D96FF, 0x9D4EDD, 0x2EC4B6, 0xF15BB5, 0x8D99AE]
    static let swatchNames = ["Mercan", "Turuncu", "Limon", "Yaprak", "Gök", "Mor", "Turkuaz", "Pembe", "Kurşun"]

    // MARK: Cursor script

    struct Stop {
        var point: CGPoint
        var arrive: Double
        var leave: Double
    }

    static var stops: [Stop] {
        let s1 = CGPoint(x: saveButton.midX, y: saveButton.midY)
        let s2 = CGPoint(x: shareButton.midX, y: shareButton.midY)
        let s3 = CGPoint(x: exportButton.midX, y: exportButton.midY)
        let sw1 = CGPoint(x: swatchRect(row: 0, col: 1).midX, y: swatchRect(row: 0, col: 1).midY)
        let sw2 = CGPoint(x: swatchRect(row: 1, col: 2).midX, y: swatchRect(row: 1, col: 2).midY)
        let icon = dockIconRect(bouncingIcon)
        return [
            Stop(point: CGPoint(x: 720, y: 430), arrive: 0, leave: 0.35),
            Stop(point: s1, arrive: 1.15, leave: 1.6),
            Stop(point: s2, arrive: 1.95, leave: 2.35),
            Stop(point: s3, arrive: 2.6, leave: 3.5),
            Stop(point: CGPoint(x: 900, y: 380), arrive: 4.6, leave: 4.9),
            Stop(point: sw1, arrive: 5.95, leave: 6.45),
            Stop(point: sw2, arrive: 6.75, leave: 7.6),
            Stop(point: CGPoint(x: 980, y: 640), arrive: 8.7, leave: 8.9),
            Stop(point: CGPoint(x: icon.midX, y: icon.midY), arrive: 10.2, leave: 10.9),
            Stop(point: CGPoint(x: 760, y: 700), arrive: 11.6, leave: 12.5),
        ]
    }

    /// (time, stop index) of every left click.
    static let clickPlan: [(t: Double, stop: Int)] = [(1.4, 1), (2.1, 2), (2.8, 3), (6.3, 5), (6.9, 6), (10.6, 8)]

    static func cursorPoint(at t: Double, stops: [Stop]) -> CGPoint {
        guard let first = stops.first else { return CGPoint(x: 720, y: 450) }
        if t <= first.leave { return first.point }
        for i in 0..<(stops.count - 1) {
            let a = stops[i], b = stops[i + 1]
            if t <= a.leave { return a.point }
            if t < b.arrive {
                let u = (t - a.leave) / (b.arrive - a.leave)
                let s = u * u * u * (10 - 15 * u + 6 * u * u)   // minimum-jerk profile
                let dx = b.point.x - a.point.x, dy = b.point.y - a.point.y
                let length = max(1, sqrt(dx * dx + dy * dy))
                let bulge = CGFloat(sin(Double.pi * u)) * length * (i % 2 == 0 ? 0.08 : -0.06)
                let nx = -dy / length, ny = dx / length
                let jitter = CGFloat(sin(Double.pi * u)) * CGFloat(0.45 * sin(t * 41.3) + 0.3 * sin(t * 67.9 + 1.7))
                return CGPoint(x: a.point.x + dx * CGFloat(s) + nx * (bulge + jitter),
                               y: a.point.y + dy * CGFloat(s) + ny * (bulge + jitter))
            }
        }
        return stops[stops.count - 1].point
    }

    static func events() -> RecordingEvents {
        let path = stops
        var events = RecordingEvents(captureWidth: Double(desktopSize.width), captureHeight: Double(desktopSize.height))
        let rate = 60.0
        for i in 0...Int(duration * rate) {
            let t = Double(i) / rate
            let p = cursorPoint(at: t, stops: path)
            events.cursor.append(CursorSample(t: t, x: Double(p.x / desktopSize.width), y: Double(p.y / desktopSize.height)))
        }
        for click in clickPlan {
            let p = path[click.stop].point
            events.clicks.append(ClickEvent(t: click.t, x: Double(p.x / desktopSize.width),
                                            y: Double(p.y / desktopSize.height), button: 0))
        }
        // Not where compat_frames.py compares pictures: letters never look the same on both systems.
        events.keys = [ShortcutEvent(t: 3.6, keys: ["⌘", "C"]), ShortcutEvent(t: 7.9, keys: ["⇧", "⌘", "V"])]
        return events
    }

    static func lastClick(on stop: Int, before t: Double) -> Double? {
        clickPlan.filter { $0.stop == stop && $0.t <= t }.map(\.t).max()
    }

    // MARK: Text

    /// What somebody would say here: the voice of the sample only hums. The sentences are where it is heard, and each
    /// word has as much of their time as it has letters.
    static func transcript() -> Transcript {
        let said: [(start: Double, end: Double, text: String)] = [
            (0.1, 2.45, "Merhaba, bu kayıtta haftalık raporu hazırlıyoruz."),
            (3.25, 5.65, "Iıı, önce kaydediyor, sonra dışa aktarıyoruz."),
            (6.45, 8.25, "Şimdi şey, renk paletine geçelim."),
            (9.65, 10.6, "Bu rengi seçtik."),
            (10.9, 11.8, "Görüşmek üzere!"),
        ]
        var sentences: [SpokenSentence] = []
        for line in said {
            let letter = (line.end - line.start) / Double(line.text.count)
            var words: [SpokenWord] = [], at = 0
            for word in line.text.split(separator: " ") {
                let start = line.start + letter * Double(at)
                let end = start + letter * Double(word.count)
                words.append(SpokenWord(text: String(word), start: milliseconds(start), end: milliseconds(end)))
                at += word.count + 1
            }
            sentences.append(SpokenSentence(words: words))
        }
        return Transcript(language: "tr", engine: "wiro", covered: [Passage(start: 0, end: duration)],
                          sentences: sentences)
    }

    private static func milliseconds(_ seconds: Double) -> Double { (seconds * 1000).rounded() / 1000 }

    // MARK: Audio

    /// "System audio": short blips at every click.
    static func systemAudioSample(at t: Double) -> Float {
        var value = 0.0
        for click in clickPlan {
            let dt = t - click.t
            if dt >= 0 && dt < 0.09 {
                value += 0.32 * exp(-dt * 38) * sin(2 * Double.pi * 1320 * dt) * min(1, dt / 0.002)
            }
        }
        return Float(value)
    }

    /// Speech-like envelope shared by the microphone audio and the mouth animation.
    static func speechEnvelope(_ t: Double) -> Double {
        let phrase = t.truncatingRemainder(dividingBy: 3.2)
        guard phrase < 2.5 else { return 0 }   // short pause after each phrase
        let syllables = max(0, sin(2 * Double.pi * 2.6 * t))
        let emphasis = 0.65 + 0.35 * sin(2 * Double.pi * 0.41 * t + 0.6)
        let fade = min(1, phrase / 0.08, (2.5 - phrase) / 0.08)
        return pow(syllables, 0.7) * emphasis * fade
    }

    static func microphoneSample(at t: Double) -> Float {
        let env = speechEnvelope(t)
        let f = 175.0 + 12 * sin(2 * Double.pi * 0.9 * t)
        let phase = 2 * Double.pi * f * t
        let voice = sin(phase) + 0.45 * sin(2 * phase) + 0.2 * sin(3 * phase) + 0.08 * sin(5 * phase)
        return Float(0.22 * env * voice)
    }

    // MARK: Drawing helpers (top-left user space)

    static func color(_ hex: UInt32, _ alpha: CGFloat = 1) -> CGColor {
        CGColor(srgbRed: CGFloat((hex >> 16) & 0xFF) / 255, green: CGFloat((hex >> 8) & 0xFF) / 255,
                blue: CGFloat(hex & 0xFF) / 255, alpha: alpha)
    }

    static func fill(_ ctx: CGContext, _ rect: CGRect, radius: CGFloat, _ color: CGColor) {
        ctx.addPath(CGPath(roundedRect: rect, cornerWidth: min(radius, rect.width / 2), cornerHeight: min(radius, rect.height / 2), transform: nil))
        ctx.setFillColor(color)
        ctx.fillPath()
    }

    static func stroke(_ ctx: CGContext, _ rect: CGRect, radius: CGFloat, _ color: CGColor, width: CGFloat) {
        ctx.addPath(CGPath(roundedRect: rect, cornerWidth: min(radius, rect.width / 2), cornerHeight: min(radius, rect.height / 2), transform: nil))
        ctx.setStrokeColor(color)
        ctx.setLineWidth(width)
        ctx.strokePath()
    }

    enum Align { case left, center, right }

    @discardableResult
    static func text(_ ctx: CGContext, _ string: String, x: CGFloat, baseline: CGFloat, size: CGFloat,
                     weight: NSFont.Weight = .regular, color: CGColor, align: Align = .left, monospacedDigits: Bool = false) -> CGFloat {
        let font = monospacedDigits ? NSFont.monospacedDigitSystemFont(ofSize: size, weight: weight)
                                    : NSFont.systemFont(ofSize: size, weight: weight)
        let attributes: [NSAttributedString.Key: Any] = [
            .font: font,
            NSAttributedString.Key(kCTForegroundColorAttributeName as String): color,
        ]
        let line = CTLineCreateWithAttributedString(NSAttributedString(string: string, attributes: attributes))
        let width = CGFloat(CTLineGetTypographicBounds(line, nil, nil, nil))
        let startX: CGFloat
        switch align {
        case .left: startX = x
        case .center: startX = x - width / 2
        case .right: startX = x - width
        }
        ctx.saveGState()
        ctx.textMatrix = CGAffineTransform(scaleX: 1, y: -1)
        ctx.textPosition = CGPoint(x: startX, y: baseline)
        CTLineDraw(line, ctx)
        ctx.restoreGState()
        return width
    }

    /// Bitmap context in desktop points with a top-left origin.
    static func flip(_ ctx: CGContext, height: CGFloat, scale: CGFloat) {
        ctx.translateBy(x: 0, y: height)
        ctx.scaleBy(x: scale, y: -scale)
    }

    // MARK: Desktop

    static func makeStaticDesktop() -> CGImage? {
        let w = Int(desktopSize.width * pixelScale), h = Int(desktopSize.height * pixelScale)
        guard let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: RenderContext.sRGB,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue) else {
            return nil
        }
        flip(ctx, height: CGFloat(h), scale: pixelScale)
        drawStaticDesktop(ctx)
        return ctx.makeImage()
    }

    static func drawStaticDesktop(_ ctx: CGContext) {
        let full = CGRect(origin: .zero, size: desktopSize)
        // Wallpaper
        if let gradient = CGGradient(colorsSpace: RenderContext.sRGB,
                                     colors: [color(0x1D3557), color(0x3D6B8F), color(0x83A6BF)] as CFArray,
                                     locations: [0, 0.6, 1]) {
            ctx.drawLinearGradient(gradient, start: CGPoint(x: 0, y: 0), end: CGPoint(x: 1440, y: 900), options: [])
        }
        for (i, c) in [(CGPoint(x: 260, y: 760), 0xFFFFFF), (CGPoint(x: 1260, y: 90), 0xA8DADC), (CGPoint(x: 1120, y: 760), 0xF1FAEE)].enumerated() {
            let r = CGFloat(140 + i * 50)
            ctx.setFillColor(color(UInt32(c.1), 0.06))
            ctx.fillEllipse(in: CGRect(x: c.0.x - r, y: c.0.y - r, width: r * 2, height: r * 2))
        }

        // Menu bar
        ctx.setFillColor(color(0xF5F5F7, 0.86))
        ctx.fill(CGRect(x: 0, y: 0, width: full.width, height: 25))
        var x: CGFloat = 18
        for (i, item) in ["Kadraj", "Dosya", "Düzen", "Görünüm", "Pencere", "Yardım"].enumerated() {
            x += text(ctx, item, x: x, baseline: 17, size: 13, weight: i == 0 ? .bold : .regular, color: color(0x1C1C1E)) + 22
        }

        // Window A: dashboard
        drawWindowChrome(ctx, windowA, title: "Proje Panosu — Kadraj Örnek")
        let sidebar = CGRect(x: windowA.minX, y: windowA.minY + 32, width: 190, height: windowA.height - 32)
        ctx.saveGState()
        ctx.addPath(CGPath(roundedRect: windowA, cornerWidth: 12, cornerHeight: 12, transform: nil))
        ctx.clip()
        ctx.setFillColor(color(0xF2F3F6))
        ctx.fill(sidebar)
        ctx.restoreGState()
        let items = ["Genel Bakış", "Projeler", "Takvim", "Mesajlar", "Raporlar", "Ayarlar"]
        let icons: [UInt32] = [0x4D96FF, 0xFFB347, 0x6BCB77, 0xF15BB5, 0x9D4EDD, 0x8D99AE]
        for (i, item) in items.enumerated() {
            let y = sidebar.minY + 18 + CGFloat(i) * 34
            if i == 0 { fill(ctx, CGRect(x: sidebar.minX + 10, y: y - 6, width: 170, height: 28), radius: 7, color(0xDCE6FA)) }
            fill(ctx, CGRect(x: sidebar.minX + 20, y: y + 1, width: 14, height: 14), radius: 4, color(icons[i]))
            text(ctx, item, x: sidebar.minX + 44, baseline: y + 13, size: 13, weight: i == 0 ? .semibold : .regular,
                 color: color(0x2C2C2E))
        }

        let left = sidebar.maxX + 30
        text(ctx, "Haftalık Rapor", x: left, baseline: 158, size: 26, weight: .bold, color: color(0x1C1C1E))
        text(ctx, "Kayıt testi · 12 saniyelik örnek · sola yaslı metin", x: left, baseline: 182, size: 14,
             color: color(0x8E8E93))
        for (i, w) in [520, 560, 480, 390].enumerated() {
            fill(ctx, CGRect(x: left, y: 200 + CGFloat(i) * 17, width: CGFloat(w), height: 9), radius: 4.5, color(0xE3E5EA))
        }
        let card = CGRect(x: left, y: 285, width: 570, height: 170)
        fill(ctx, card, radius: 10, color(0xF7F8FA))
        stroke(ctx, card, radius: 10, color(0xE3E5EA), width: 1)
        text(ctx, "Haftalık etkinlik", x: card.minX + 16, baseline: card.minY + 26, size: 13, weight: .semibold,
             color: color(0x3A3A3C))
        text(ctx, "Pzt   Sal   Çar   Per   Cum   Cmt   Paz", x: card.minX + 22, baseline: card.maxY - 12, size: 11,
             color: color(0x8E8E93))
        text(ctx, "Dışa aktarma ilerlemesi", x: left, baseline: 478, size: 12, color: color(0x6E6E73))
        fill(ctx, CGRect(x: left, y: 488, width: 570, height: 10), radius: 5, color(0xE5E7EB))

        drawButton(ctx, saveButton, title: "Kaydet", primary: true, pressed: false)
        drawButton(ctx, shareButton, title: "Paylaş", primary: false, pressed: false)
        drawButton(ctx, exportButton, title: "Dışa Aktar", primary: false, pressed: false)

        // Window B: palette
        drawWindowChrome(ctx, windowB, title: "Renk Paleti")
        for row in 0..<3 {
            for col in 0..<3 {
                let i = row * 3 + col
                fill(ctx, swatchRect(row: row, col: col), radius: 10, color(swatchColors[i]))
                text(ctx, swatchNames[i], x: swatchRect(row: row, col: col).minX + 8,
                     baseline: swatchRect(row: row, col: col).maxY - 8, size: 11, weight: .medium, color: color(0xFFFFFF, 0.92))
            }
        }
        text(ctx, "Seçili renk:", x: windowB.minX + 20, baseline: windowB.minY + 345, size: 13, color: color(0x6E6E73))

        // Dock
        fill(ctx, dock, radius: 18, color(0xFFFFFF, 0.28))
        stroke(ctx, dock, radius: 18, color(0xFFFFFF, 0.45), width: 1)
        let dockColors: [UInt32] = [0x4D96FF, 0x6BCB77, 0xFF6B6B, 0xFFB347, 0x9D4EDD, 0x2EC4B6, 0x1C1C1E]
        for i in 0..<dockColors.count where i != bouncingIcon {
            drawDockIcon(ctx, dockIconRect(i), color: dockColors[i], index: i)
        }
    }

    static func drawWindowChrome(_ ctx: CGContext, _ frame: CGRect, title: String) {
        ctx.saveGState()
        ctx.setShadow(offset: CGSize(width: 0, height: -10), blur: 30, color: color(0x000000, 0.35))
        fill(ctx, frame, radius: 12, color(0xFFFFFF))
        ctx.restoreGState()
        ctx.saveGState()
        ctx.addPath(CGPath(roundedRect: frame, cornerWidth: 12, cornerHeight: 12, transform: nil))
        ctx.clip()
        ctx.setFillColor(color(0xE9E9EC))
        ctx.fill(CGRect(x: frame.minX, y: frame.minY, width: frame.width, height: 32))
        ctx.setFillColor(color(0xD1D1D6))
        ctx.fill(CGRect(x: frame.minX, y: frame.minY + 32, width: frame.width, height: 1))
        ctx.restoreGState()
        for (i, c) in [0xFF5F57, 0xFEBC2E, 0x28C840].enumerated() {
            ctx.setFillColor(color(UInt32(c)))
            ctx.fillEllipse(in: CGRect(x: frame.minX + 14 + CGFloat(i) * 20, y: frame.minY + 10, width: 12, height: 12))
        }
        text(ctx, title, x: frame.midX, baseline: frame.minY + 21, size: 13, weight: .semibold, color: color(0x3A3A3C), align: .center)
    }

    static func drawButton(_ ctx: CGContext, _ rect: CGRect, title: String, primary: Bool, pressed: Bool) {
        let base: UInt32 = primary ? (pressed ? 0x1E5FCC : 0x2F7BF6) : (pressed ? 0xC9CCD3 : 0xEDEEF1)
        fill(ctx, rect, radius: 8, color(base))
        if !primary { stroke(ctx, rect, radius: 8, color(0xD1D5DB), width: 1) }
        text(ctx, title, x: rect.midX, baseline: rect.midY + 5, size: 14, weight: .semibold,
             color: primary ? color(0xFFFFFF) : color(0x1C1C1E), align: .center)
    }

    static func drawDockIcon(_ ctx: CGContext, _ rect: CGRect, color hex: UInt32, index: Int) {
        fill(ctx, rect, radius: 11, color(hex))
        fill(ctx, rect.insetBy(dx: 12, dy: 12), radius: 5, color(0xFFFFFF, 0.85))
        text(ctx, "\(index + 1)", x: rect.midX, baseline: rect.midY + 5, size: 13, weight: .bold, color: color(hex), align: .center)
    }

    static func drawDesktopFrame(_ ctx: CGContext, staticLayer: CGImage?, frame: Int, t: Double) {
        let w = CGFloat(ctx.width), h = CGFloat(ctx.height)
        if let staticLayer {
            ctx.draw(staticLayer, in: CGRect(x: 0, y: 0, width: w, height: h))
        }
        ctx.saveGState()
        flip(ctx, height: h, scale: pixelScale)
        if staticLayer == nil { drawStaticDesktop(ctx) }

        // Menu bar clock (changes every second)
        let seconds = 7 + Int(t)
        text(ctx, String(format: "Çar 11 Ara  10:42:%02d", seconds), x: 1420, baseline: 17, size: 13,
             color: color(0x1C1C1E), align: .right, monospacedDigits: true)

        // Animated chart bars
        let card = CGRect(x: windowA.minX + 220, y: 285, width: 570, height: 170)
        for i in 0..<7 {
            let height = 40 + 55 * (0.5 + 0.5 * sin(t * 1.7 + Double(i) * 0.9))
            let bar = CGRect(x: card.minX + 26 + CGFloat(i) * 37, y: card.maxY - 30 - CGFloat(height), width: 24, height: CGFloat(height))
            fill(ctx, bar, radius: 5, color(i == Int(t) % 7 ? 0x2F7BF6 : 0x9DBDF7))
        }
        text(ctx, String(format: "%d etkinlik", 120 + Int(t * 7)), x: card.maxX - 16, baseline: card.minY + 26, size: 13,
             weight: .medium, color: color(0x2F7BF6), align: .right, monospacedDigits: true)

        // Progress bar
        let progress = CGFloat(min(1, t / duration))
        if progress > 0 {
            fill(ctx, CGRect(x: card.minX, y: 488, width: max(10, 570 * progress), height: 10), radius: 5, color(0x34C759))
        }

        // Pressed buttons
        for (stop, rect, title, primary) in [(1, saveButton, "Kaydet", true), (2, shareButton, "Paylaş", false),
                                             (3, exportButton, "Dışa Aktar", false)] {
            if let c = lastClick(on: stop, before: t), t - c < 0.25 {
                drawButton(ctx, rect, title: title, primary: primary, pressed: true)
            }
        }
        // Toast after "Kaydet"
        if let c = lastClick(on: 1, before: t), t - c < 1.6 {
            let alpha = CGFloat(min(1, (t - c) / 0.15, (1.6 - (t - c)) / 0.25))
            let toast = CGRect(x: windowA.maxX - 230, y: windowA.minY + 48, width: 200, height: 34)
            fill(ctx, toast, radius: 9, color(0x1C1C1E, 0.88 * alpha))
            text(ctx, "Kaydedildi ✓", x: toast.midX, baseline: toast.midY + 5, size: 13, weight: .semibold,
                 color: color(0xFFFFFF, alpha), align: .center)
        }

        // Timecode
        text(ctx, String(format: "Kaynak zamanı %05.2f sn · Kare %03d", t, frame), x: card.minX, baseline: 618, size: 13,
             weight: .medium, color: color(0x3A3A3C), monospacedDigits: true)

        // Palette selection
        var selected: (row: Int, col: Int)?
        if let c = lastClick(on: 6, before: t), c <= t { selected = (1, 2) } else if lastClick(on: 5, before: t) != nil { selected = (0, 1) }
        if let sel = selected {
            let r = swatchRect(row: sel.row, col: sel.col).insetBy(dx: -4, dy: -4)
            stroke(ctx, r, radius: 13, color(0x1C1C1E), width: 3)
            text(ctx, swatchNames[sel.row * 3 + sel.col], x: windowB.minX + 100, baseline: windowB.minY + 345, size: 13,
                 weight: .semibold, color: color(swatchColors[sel.row * 3 + sel.col]))
        } else {
            text(ctx, "—", x: windowB.minX + 100, baseline: windowB.minY + 345, size: 13, color: color(0x8E8E93))
        }

        // Spinner in window B
        let center = CGPoint(x: windowB.midX, y: windowB.maxY - 45)
        for k in 0..<12 {
            let angle = Double(k) / 12 * 2 * Double.pi + t * 5
            let alpha = CGFloat(0.15 + 0.85 * Double((k + Int(t * 12)) % 12) / 11)
            ctx.setStrokeColor(color(0x2F7BF6, alpha))
            ctx.setLineWidth(3)
            ctx.setLineCap(.round)
            ctx.move(to: CGPoint(x: center.x + CGFloat(cos(angle)) * 9, y: center.y + CGFloat(sin(angle)) * 9))
            ctx.addLine(to: CGPoint(x: center.x + CGFloat(cos(angle)) * 16, y: center.y + CGFloat(sin(angle)) * 16))
            ctx.strokePath()
        }

        // Dock icon bounce after its click
        var icon = dockIconRect(bouncingIcon)
        if let c = lastClick(on: 8, before: t) {
            let dt = t - c
            if dt < 0.9 { icon = icon.offsetBy(dx: 0, dy: -CGFloat(abs(sin(dt / 0.9 * 2 * Double.pi))) * 18 * CGFloat(1 - dt / 0.9)) }
            ctx.setFillColor(color(0xFFFFFF, 0.9))
            ctx.fillEllipse(in: CGRect(x: dockIconRect(bouncingIcon).midX - 2, y: dock.maxY - 6, width: 4, height: 4))
        }
        drawDockIcon(ctx, icon, color: 0xFF6B6B, index: bouncingIcon)
        ctx.restoreGState()
    }

    // MARK: Camera

    static func drawCameraFrame(_ ctx: CGContext, t: Double) {
        let w = CGFloat(ctx.width), h = CGFloat(ctx.height)
        ctx.saveGState()
        flip(ctx, height: h, scale: 1)
        // Room
        if let gradient = CGGradient(colorsSpace: RenderContext.sRGB, colors: [color(0x5B6C7D), color(0x2E3A46)] as CFArray,
                                     locations: [0, 1]) {
            ctx.drawLinearGradient(gradient, start: .zero, end: CGPoint(x: 0, y: h), options: [])
        }
        fill(ctx, CGRect(x: 430, y: 40, width: 170, height: 210), radius: 6, color(0xF6E7C1, 0.35))   // window light
        ctx.setFillColor(color(0x2E7D32, 0.8))
        for k in 0..<5 {
            let a = Double(k) * 0.6 - 1.2
            ctx.fillEllipse(in: CGRect(x: 70 + CGFloat(sin(a)) * 40, y: 230 - CGFloat(cos(a)) * 50, width: 34, height: 70))
        }
        fill(ctx, CGRect(x: 62, y: 290, width: 70, height: 80), radius: 8, color(0x8D6E63))

        // Person
        let bob = CGFloat(sin(t * 1.3)) * 5
        let sway = CGFloat(sin(t * 0.7)) * 8
        let head = CGPoint(x: w / 2 + sway, y: 215 + bob)
        fill(ctx, CGRect(x: head.x - 160, y: head.y + 120, width: 320, height: 220), radius: 90, color(0x2F6FDB))  // shoulders
        ctx.setFillColor(color(0xE0A97E))
        ctx.fill(CGRect(x: head.x - 32, y: head.y + 80, width: 64, height: 60))   // neck
        ctx.setFillColor(color(0xEDB98F))
        ctx.fillEllipse(in: CGRect(x: head.x - 100, y: head.y - 118, width: 200, height: 236))   // face
        ctx.setFillColor(color(0x3B2A20))
        ctx.addPath(CGPath(ellipseIn: CGRect(x: head.x - 108, y: head.y - 132, width: 216, height: 140), transform: nil))
        ctx.fillPath()   // hair
        ctx.setFillColor(color(0xEDB98F))
        ctx.fillEllipse(in: CGRect(x: head.x - 86, y: head.y - 70, width: 172, height: 120))   // forehead over hair line

        // Eyes (blink every ~3.1 s)
        let blink = t.truncatingRemainder(dividingBy: 3.1) < 0.12
        for dx in [-38.0, 38.0] {
            let eye = CGPoint(x: head.x + CGFloat(dx), y: head.y - 8)
            if blink {
                ctx.setFillColor(color(0x3B2A20))
                ctx.fill(CGRect(x: eye.x - 14, y: eye.y - 1, width: 28, height: 3))
            } else {
                ctx.setFillColor(color(0xFFFFFF))
                ctx.fillEllipse(in: CGRect(x: eye.x - 15, y: eye.y - 10, width: 30, height: 20))
                ctx.setFillColor(color(0x3E2723))
                ctx.fillEllipse(in: CGRect(x: eye.x - 7 + CGFloat(sin(t * 0.8)) * 3, y: eye.y - 7, width: 14, height: 14))
            }
        }
        // Mouth follows the microphone envelope
        let open = CGFloat(4 + 20 * speechEnvelope(t))
        ctx.setFillColor(color(0x8E3B3B))
        ctx.fillEllipse(in: CGRect(x: head.x - 26, y: head.y + 52 - open / 2, width: 52, height: open))

        text(ctx, "KAMERA", x: 16, baseline: 30, size: 18, weight: .heavy, color: color(0xFFFFFF, 0.85))
        text(ctx, String(format: "%05.2f", t), x: w - 16, baseline: 30, size: 16, weight: .semibold,
             color: color(0xFFFFFF, 0.85), align: .right, monospacedDigits: true)
        ctx.restoreGState()
    }
}
#endif
