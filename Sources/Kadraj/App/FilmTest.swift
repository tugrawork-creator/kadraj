#if KADRAJ_TOOLS
import AppKit
import Foundation

/// `--selftest-films <folder> <video>...`: videos that were not recorded with Kadraj come into the library of
/// KADRAJ_LIBRARY. The first one has to have sound; the others may also be files that nobody can open. If the folder lies on
/// another disk than the library, copying is tested too.
@MainActor
final class FilmTest {
    private let folder: URL
    private let films: [URL]
    private let queue = FilmQueue.shared
    private let store = ProjectStore.shared
    private var failures = 0

    static func run(in folder: URL, films: [URL]) async -> Int32 {
        // Never the library of whoever runs this.
        guard !films.isEmpty, ProcessInfo.processInfo.environment["KADRAJ_LIBRARY"]?.isEmpty == false else {
            DevTools.log("Hata: KADRAJ_LIBRARY ve en az bir video gerekli.")
            return 2
        }
        let test = FilmTest(folder, films)
        do {
            try await test.everything()
        } catch {
            test.check(false, error.localizedDescription)
        }
        let count = test.failures
        DevTools.log(count == 0 ? "Hazır video sınaması: TÜMÜ GEÇTİ" : "Hazır video sınaması: \(count) HATA")
        return count == 0 ? 0 : 1
    }

    private init(_ folder: URL, _ films: [URL]) {
        self.folder = folder
        self.films = films
    }

    private func check(_ ok: Bool, _ what: String) {
        DevTools.log("  \(ok ? "✓" : "✗ HATA:") \(what)")
        if !ok { failures += 1 }
    }

    /// Until nothing is added any more.
    private func rest() async {
        for _ in 0..<1200 where queue.isBusy { try? await Task.sleep(for: .milliseconds(50)) }
    }

    /// Folders in the library that nobody has finished.
    private var leftOver: [String] {
        let names = (try? FileManager.default.contentsOfDirectory(atPath: store.rootURL.path)) ?? []
        return names.filter { !$0.hasSuffix(".kadraj") }
    }

    private func everything() async throws {
        let fm = FileManager.default
        try fm.createDirectory(at: folder, withIntermediateDirectories: true)
        let film = folder.appendingPathComponent("Tek video").appendingPathExtension(films[0].pathExtension)
        try? fm.removeItem(at: film)
        try fm.copyItem(at: films[0], to: film)
        let original = try Data(contentsOf: film)

        try await addOne(film, original)
        try await addSeveral()
        await drop(film)
        if Versions.canClone(film, into: store.rootURL) {
            DevTools.log("Aynı diskte kopyalanacak bir şey yok")
        } else {
            try await stop(original)
        }
        try? fm.removeItem(at: folder)
    }

    private func addOne(_ film: URL, _ original: Data) async throws {
        DevTools.log("Tek video")
        let before = store.projects.count
        queue.add([film])
        check(queue.current == film.lastPathComponent && queue.number == 1 && queue.count == 1, "alınırken adı söyleniyor")
        await rest()
        check(queue.news == nil && store.projects.count == before + 1, "bitti: \(queue.news?.detail ?? "söylenecek bir şey yok")")
        guard let id = queue.ready, let project = store.project(id: id) else {
            check(false, "düzenleyicide açılacak video yok")
            return
        }
        let screen = project.screen
        check(screen.isFilm && project.name == "Tek video" && project.hasMicAudio && !project.hasCameraVideo,
              "\(project.name): \(screen.pixelWidth)x\(screen.pixelHeight), \(String(format: "%.2f", project.duration)) sn")
        check(project.zooms.isEmpty && project.style.padding == 0 && !screen.hasSystemAudio, "görünüşü sade")
        let now = try Data(contentsOf: film)
        check(now == original, "açılan dosya olduğu gibi duruyor")

        let editor = EditorViewModel(project: project, store: store)
        await editor.load()
        check(editor.loadError == nil && !editor.isLoading, "düzenleyicide açıldı")
        editor.addZoom(atOutput: 1)
        check(editor.project.zooms.first?.focus == .manual(x: 0.5, y: 0.5), "yeni zoom ortaya bakıyor")
        editor.idle.look(in: editor.project)
        for _ in 0..<600 where editor.idle.parts == nil { try? await Task.sleep(for: .milliseconds(50)) }
        let quiet = editor.idle.parts?.map { String(format: "%.2f–%.2f", $0.start, $0.end) }
        check(quiet != nil, "sessiz bölümler sesinden aranıyor: \(quiet?.joined(separator: ", ") ?? "-")")
    }

    private func addSeveral() async throws {
        DevTools.log("Birkaç dosya birden")
        let letter = folder.appendingPathComponent("mektup.mp4"), missing = folder.appendingPathComponent("yok.mp4")
        try Data("Bu bir video değil.".utf8).write(to: letter)
        let all = films + [letter, missing], before = store.projects.count
        queue.add(all)
        check(queue.number == 1 && queue.count == all.count, "\(all.count) dosya sırada")
        await rest()
        let added = store.projects.count - before, news = queue.news
        check(added >= 1 && added <= films.count, "\(added) video eklendi")
        check(queue.ready == nil, "birden çok dosyada düzenleyici açılmıyor")
        check(news?.isBad == true && news?.detail.contains("“mektup.mp4”") == true && news?.detail.contains("“yok.mp4”") == true,
              "açılamayanlar söyleniyor: \(news?.title ?? "-")\n\(news?.detail ?? "-")")
        queue.forget()
        check(queue.news == nil && leftOver.isEmpty, "geride bir şey kalmadı \(leftOver)")
    }

    private func drop(_ film: URL) async {
        DevTools.log("Sürükleyip bırakmak")
        let file = await FilmPanel.file(of: NSItemProvider(object: film as NSURL))
        check(file?.lastPathComponent == film.lastPathComponent, "bırakılan dosya: \(file?.path ?? "-")")
        let directory = await FilmPanel.file(of: NSItemProvider(object: folder as NSURL))
        check(directory == nil, "klasör kabul edilmiyor")
        let text = await FilmPanel.file(of: NSItemProvider(object: "metin" as NSString))
        check(text == nil, "metin kabul edilmiyor")
    }

    private func stop(_ original: Data) async throws {
        DevTools.log("Vazgeçmek")
        // Behind the film comes a lot of nothing, which every reader skips.
        let large = folder.appendingPathComponent("büyük.mp4"), nothing = 900 << 20
        let head = [24, 16, 8, 0].map { UInt8(truncatingIfNeeded: nothing >> $0) }
        try (original + Data(head) + Data("free".utf8)).write(to: large)
        let handle = try FileHandle(forWritingTo: large)
        try handle.truncate(atOffset: UInt64(original.count + nothing))
        try handle.close()

        let before = store.projects.count
        func beginCopying() async {
            queue.add([large])
            for _ in 0..<6000 where queue.isBusy && queue.copied == nil { try? await Task.sleep(for: .milliseconds(5)) }
            check(queue.isBusy && queue.copied != nil, "kopyalanıyor")
        }
        await beginCopying()
        queue.cancel()
        check(!queue.isBusy && queue.news == nil && queue.ready == nil, "vazgeçildi")
        for _ in 0..<400 where !leftOver.isEmpty { try? await Task.sleep(for: .milliseconds(50)) }
        store.reload()
        check(leftOver.isEmpty && store.projects.count == before, "geride bir şey kalmadı \(leftOver)")

        await beginCopying()
        queue.leave()
        check(leftOver.isEmpty, "Kadraj kapanırken de kalmıyor \(leftOver)")
        await rest()
        queue.forget()
    }
}
#endif
