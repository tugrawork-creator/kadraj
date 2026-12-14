import AppKit
import ImageIO
import UniformTypeIdentifiers

/// Claude only knows Kadraj once the user has introduced it: to the Claude app with an extension, a small file that says
/// how Kadraj is started, and to Claude Code with a command. Kadraj changes nothing in the settings of other programs.
@MainActor
enum Introduction {
    /// From the menu, on the run loop (RecUIAppWiring.performOnRunLoop).
    static func begin() {
        guard isInPlace else {
            _ = ask(String(localized: "Önce Kadraj'ı Uygulamalar klasörüne taşı"),
                    String(localized: "Claude, Kadraj'ı her seferinde aynı yerde arar. Kadraj'dan çık, onu Finder'da Uygulamalar klasörüne sürükle ve oradan aç. Sonra bu menüden yeniden bağla."),
                    [String(localized: "Tamam")])
            return
        }
        let answer = ask(String(localized: "Kaydını Claude kurgulasın"),
                         String(localized: "Claude'a “son kaydımı bir dakikaya indir” yazman yeter. Görüntülere bakar, yazıya döktüysen konuşmanı okur ve kurgusunu kütüphanene yeni bir kayıt olarak ekler. Senin kaydın olduğu gibi kalır.\n\nKendi Claude hesabın gerekir. Videodan resimler, konuşmanın metni ve nereye tıkladığın gibi bilgiler Claude'a gider; video dosyaların bilgisayarında kalır.\n\nHangisini kullanıyorsun?"),
                         [String(localized: "Claude Uygulaması"), "Claude Code", String(localized: "Vazgeç")])
        if answer == .alertFirstButtonReturn {
            giveExtension()
        } else if answer == .alertSecondButtonReturn {
            giveCommand()
        }
    }

    /// Claude looks for Kadraj in the same place every time, also after an update. An app that macOS does not trust yet
    /// runs from a hidden place that is another one at every start, so it is not in there, either.
    private static var isInPlace: Bool {
        let home = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Applications").path
        let app = Bundle.main.bundlePath
        return app.hasSuffix(".app") && ["/Applications", home].contains { app.hasPrefix($0 + "/") }
    }

    /// The last of several buttons is the one for the Escape key.
    private static func ask(_ title: String, _ text: String, _ buttons: [String]) -> NSApplication.ModalResponse {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = text
        for button in buttons { alert.addButton(withTitle: button) }
        if buttons.count > 1 { alert.buttons.last?.keyEquivalent = "\u{1b}" }
        NSApp.activate(ignoringOtherApps: true)
        return alert.runModal()
    }

    // MARK: - The Claude app

    private static func giveExtension() {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("Kadraj")
        let file = folder.appendingPathComponent("Kadraj.mcpb")
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try writeExtension(to: file)
        } catch {
            _ = ask(String(localized: "Uzantı hazırlanamadı"), error.localizedDescription, [String(localized: "Tamam")])
            return
        }
        guard let claude = claudeApp(for: file) else {
            offerFolder(of: file)
            return
        }
        NSWorkspace.shared.open([file], withApplicationAt: claude, configuration: .init()) { _, error in
            guard error != nil else { return }
            Task { @MainActor in RecUIAppWiring.performOnRunLoop { Introduction.offerFolder(of: file) } }
        }
    }

    /// The Claude app, if it says that it opens such files. Other programs may say so too, some of them of every file.
    private static func claudeApp(for file: URL) -> URL? {
        NSWorkspace.shared.urlsForApplications(toOpen: file).first {
            Bundle(url: $0)?.bundleIdentifier == "com.anthropic.claudefordesktop"
        }
    }

    private static func offerFolder(of file: URL) {
        let answer = ask(String(localized: "Uzantıyı Claude'a bırak"),
                         String(localized: "Açılacak klasörde Kadraj.mcpb dosyası seçili olacak. Onu Claude penceresinin üstüne sürükle ve kurulumu onayla. Claude dosyayı almazsa önce onun ayarlarında Uzantılar sayfasını aç, sonra oraya sürükle. Kurulunca yeni bir sohbette ne istediğini yaz."),
                         [String(localized: "Klasörü Aç"), String(localized: "Vazgeç")])
        if answer == .alertFirstButtonReturn { NSWorkspace.shared.activateFileViewerSelecting([file]) }
    }

    /// A ZIP archive with a description of Kadraj: https://github.com/modelcontextprotocol/mcpb
    nonisolated static func writeExtension(to file: URL) throws {
        let files = FileManager.default
        let folder = files.temporaryDirectory.appendingPathComponent("Kadraj-" + UUID().uuidString)
        try files.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? files.removeItem(at: folder) }

        let icon = "icon.png", note = "kadraj.txt"
        let about = try manifest(icon: icon, note: note)
        let description = try JSONSerialization.data(withJSONObject: about,
                                                     options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes])
        try description.write(to: folder.appendingPathComponent("manifest.json"))
        try writeIcon(to: folder.appendingPathComponent(icon))
        // The description has to name a program in the archive. There is none: the installed one shall always be used.
        let words = "Kadraj is not in this archive. Claude starts the one that is installed:\n" + ownFile + "\n"
        try Data(words.utf8).write(to: folder.appendingPathComponent(note))

        let packing = Process()
        packing.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        packing.arguments = ["-c", "-k", "--norsrc", "--noextattr", folder.path, file.path]
        try packing.run()
        packing.waitUntilExit()
        guard packing.terminationStatus == 0 else { throw CocoaError(.fileWriteUnknown) }
    }

    nonisolated private static var ownFile: String { Bundle.main.executablePath ?? CommandLine.arguments[0] }

    nonisolated private static func writeIcon(to file: URL) throws {
        guard let icons = Bundle.main.url(forResource: "AppIcon", withExtension: "icns"),
              let source = CGImageSourceCreateWithURL(icons as CFURL, nil) else { throw CocoaError(.fileReadNoSuchFile) }
        for number in 0..<CGImageSourceGetCount(source) {
            guard let image = CGImageSourceCreateImageAtIndex(source, number, nil), image.width == 256,
                  let destination = CGImageDestinationCreateWithURL(file as CFURL, UTType.png.identifier as CFString, 1,
                                                                    nil) else { continue }
            CGImageDestinationAddImage(destination, image, nil)
            if CGImageDestinationFinalize(destination) { return }
        }
        throw CocoaError(.fileWriteUnknown)
    }

    nonisolated private static func manifest(icon: String, note: String) throws -> [String: Any] {
        let all = try JSONSerialization.jsonObject(with: McpServer.resource("tools.json")) as? [[String: Any]] ?? []
        let tools: [[String: Any]] = all.map { tool in
            ["name": tool["name"] as? String ?? "", "description": tool["title"] as? String ?? ""]
        }
        let command: [String: Any] = ["command": ownFile, "args": [McpServer.command]]
        let server: [String: Any] = ["type": "binary", "entry_point": note, "mcp_config": command]
        let author: [String: Any] = ["name": "Tuğra Avcı", "url": "https://kadraj.space"]
        let compatibility: [String: Any] = ["platforms": ["darwin"]]
        return [
            "manifest_version": "0.3",
            "name": "kadraj",
            "display_name": "Kadraj",
            "version": McpServer.version,
            "description": String(localized: "Kadraj'la çektiğin kayıtları Claude kurgular."),
            "author": author,
            "homepage": "https://kadraj.space",
            "license": "MIT",
            "icon": icon,
            "server": server,
            "tools": tools,
            "compatibility": compatibility,
        ]
    }

    // MARK: - Claude Code

    /// For every folder the user works in.
    nonisolated static var commandLine: String {
        "claude mcp add --scope user kadraj \"" + ownFile + "\" " + McpServer.command
    }

    private static func giveCommand() {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(commandLine, forType: .string)
        _ = ask(String(localized: "Komut kopyalandı"),
                String(localized: "Terminale yapıştırıp çalıştır, sonra Claude Code'da yeni bir oturum aç ve ne istediğini yaz. Terminalin claude komutunu tanımıyorsa Claude Uygulaması'nı seç.")
                    + "\n\n" + commandLine,
                [String(localized: "Tamam")])
    }
}
