import Foundation
import Observation

/// How a video looks: everything of a project that does not depend on the recording. The same as on Windows
/// (SavedStyle.cs), file included.
struct SavedStyle: Codable, Identifiable, Hashable {
    var id = UUID()
    var name: String
    var style = StyleSettings()
    var cameraStyle = CameraStyle()
    var cursorStyle = CursorStyle()
    var keyStyle = KeyStyle()
    var zoomSettings = ZoomSettings()
    /// nil: there were none, and the ones of other videos stay as they are.
    var subtitles: SubtitleStyle?
    /// Whether the video that looked like this had a wide picture. nil: nobody has written it down.
    var isWide: Bool?
    /// The recording was cut so that nothing is left free beside it, which is a part of what it looked like.
    var isFilled = false
}

extension SavedStyle {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(id: c.value(.id, or: UUID()), name: try c.decode(String.self, forKey: .name))
        style = c.value(.style, or: style)
        cameraStyle = c.value(.cameraStyle, or: cameraStyle)
        cursorStyle = c.value(.cursorStyle, or: cursorStyle)
        keyStyle = c.value(.keyStyle, or: keyStyle)
        zoomSettings = c.value(.zoomSettings, or: zoomSettings)
        subtitles = try? c.decodeIfPresent(SubtitleStyle.self, forKey: .subtitles)
        isWide = try? c.decodeIfPresent(Bool.self, forKey: .isWide)
        isFilled = c.value(.isFilled, or: isFilled)
    }

    /// What a project looks like right now.
    init(of project: Project, name: String) {
        self.init(name: name, style: project.style, cameraStyle: project.cameraStyle, cursorStyle: project.cursorStyle,
                  keyStyle: project.keyStyle, zoomSettings: project.zoomSettings,
                  subtitles: project.subtitles.visible ? project.subtitles : nil, isWide: Arrangement.isWide(project),
                  isFilled: Arrangement.isFilled(project))
        // Off because there was no camera (see apply), which must not hide the camera of other recordings.
        if !project.hasCameraVideo { cameraStyle.visible = true }
    }

    func apply(to project: inout Project) {
        let before = project, wasWide = Arrangement.isWide(project)
        project.style = style
        // The parts of the video that have layouts of their own keep them.
        Arrangement.follow(&project, wasWide: wasWide)
        project.cameraStyle = camera(in: project)
        project.cursorStyle = cursorStyle
        project.keyStyle = keyStyle
        project.zoomSettings = zoomSettings
        if let subtitles { project.subtitles = subtitles }
        if !project.hasCameraVideo { project.cameraStyle.visible = false }
        guard isFilled else { return }
        // What filled its place before is not cut once more, but anew.
        Arrangement.keepFilled(&project, before: before)
        project.crop = Arrangement.cropToCanvas(project) ?? project.crop
    }

    /// For a project that has the rest of this style already. With the aspect ratio "Auto" its picture may have another
    /// shape than the one that looked like this: then the camera is where there is room for it.
    private func camera(in project: Project) -> CameraStyle {
        var camera = cameraStyle
        let isWideNow = Arrangement.isWide(project)
        if let isWide, isWide != isWideNow { camera.turn(isWide: isWideNow) }
        return camera
    }

    func matches(_ project: Project) -> Bool {
        let hasSameSubtitles = subtitles == nil || subtitles == project.subtitles
        return style == project.style && cursorStyle == project.cursorStyle && keyStyle == project.keyStyle
            && zoomSettings == project.zoomSettings && hasSameSubtitles
            && (!project.hasCameraVideo || camera(in: project) == project.cameraStyle)
    }

    /// Where "Yalın" is among them: nothing but the recording itself.
    static let plain = 1

    /// Those that come with Kadraj. They cannot be changed.
    static let builtIn: [SavedStyle] = {
        var all: [SavedStyle] = []
        func add(_ name: String, _ change: (inout SavedStyle) -> Void = { _ in }) {
            let number = UInt8(all.count + 1)
            var style = SavedStyle(id: UUID(uuid: (0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, number)), name: name)
            change(&style)
            all.append(style)
        }
        add(String(localized: "Varsayılan"))
        add(String(localized: "Yalın")) {
            $0.style.background.kind = .none
            $0.style.padding = 0
            $0.style.cornerRadius = 0
            $0.style.shadowOpacity = 0
            $0.cameraStyle.shape = .roundedRect
            $0.cameraStyle.size = 0.22
            $0.cameraStyle.margin = 0.03
        }
        add(String(localized: "Vitrin")) {
            $0.style.background.gradientIndex = 16
            $0.style.padding = 0.12
            $0.style.cornerRadius = 22
            $0.style.shadowOpacity = 0.6
            $0.style.shadowRadius = 60
            $0.cameraStyle.borderWidth = 5
        }
        add(String(localized: "Stüdyo")) {
            $0.style.background.kind = .solid
            $0.style.background.solid = RGBAColor(hex: 0x14141A)
            $0.style.padding = 0.06
            $0.style.cornerRadius = 14
            $0.cameraStyle.shape = .roundedRect
            $0.cameraStyle.corner = .bottomLeft
            $0.cameraStyle.size = 0.28
        }
        add(String(localized: "Dikey")) {
            $0.style.aspect = .portrait9x16
            $0.style.background.gradientIndex = 17
            $0.style.padding = 0.05
            $0.style.cornerRadius = 20
            $0.cameraStyle.size = 0.42
            $0.cameraStyle.margin = 0.06
            $0.cameraStyle.borderWidth = 5
        }
        add(String(localized: "Kare")) {
            $0.style.aspect = .square
            $0.style.background.gradientIndex = 10
            $0.style.padding = 0.07
            $0.style.cornerRadius = 20
            $0.style.shadowOpacity = 0.35
            $0.cameraStyle.size = 0.3
        }
        // New ones come last: their place is their number, which the choice for new recordings is saved with.
        add(String(localized: "Yan Yana")) {
            $0.style.aspect = .landscape16x9
            $0.style.background.gradientIndex = 6
            $0.style.padding = 0.05
            $0.style.cornerRadius = 22
            $0.cameraStyle.layout = .split
        }
        add(String(localized: "Alt Alta")) {
            $0.style.aspect = .portrait9x16
            $0.style.background.gradientIndex = 12
            $0.style.padding = 0.05
            $0.style.cornerRadius = 26
            $0.cameraStyle.layout = .split
            $0.cameraStyle.side = .bottom
        }
        return all
    }()
}

/// The looks that the user has saved, in ~/Library/Application Support/Kadraj/styles.json.
@MainActor
@Observable
final class SavedStyles {
    static let shared = SavedStyles(file: URL.applicationSupportDirectory.appending(path: "Kadraj/styles.json"))

    private struct Content: Codable {
        var formatVersion = 1
        var styles: [SavedStyle] = []
        /// The look of new recordings; nil = as always
        var standard: UUID?

        init() {}

        init(from decoder: Decoder) throws {
            let c = try decoder.container(keyedBy: CodingKeys.self)
            styles = c.elements(.styles)
            standard = try? c.decodeIfPresent(UUID.self, forKey: .standard)
        }
    }

    private var content = Content()
    @ObservationIgnored private let file: URL
    @ObservationIgnored private var isDamaged = false

    init(file: URL) {
        self.file = file
        guard let data = try? Data(contentsOf: file) else { return }
        do {
            content = try JSONDecoder().decode(Content.self, from: data)
        } catch {
            isDamaged = true
        }
    }

    var all: [SavedStyle] { content.styles }

    /// nil = nothing special
    var standard: SavedStyle? {
        guard let id = content.standard else { return nil }
        return content.styles.first { $0.id == id } ?? SavedStyle.builtIn.first { $0.id == id }
    }

    func isStandard(_ style: SavedStyle) -> Bool {
        style.id == (standard ?? SavedStyle.builtIn[0]).id
    }

    func setStandard(_ style: SavedStyle) throws {
        try change { $0.standard = style.id }
    }

    func add(_ style: SavedStyle) throws {
        try change { $0.styles.append(style) }
    }

    /// The look of this project under the old name.
    func replace(_ id: UUID, with project: Project) throws {
        try change { content in
            guard let i = content.styles.firstIndex(where: { $0.id == id }) else { return }
            var style = SavedStyle(of: project, name: content.styles[i].name)
            style.id = id
            // Nobody has seen a camera there, so its look stays as it was.
            if !project.hasCameraVideo {
                style.cameraStyle = content.styles[i].cameraStyle
                style.isWide = content.styles[i].isWide
            }
            content.styles[i] = style
        }
    }

    func rename(_ id: UUID, to name: String) throws {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        try change { content in
            guard let i = content.styles.firstIndex(where: { $0.id == id }) else { return }
            content.styles[i].name = name
        }
    }

    func delete(_ id: UUID) throws {
        try change { content in
            content.styles.removeAll { $0.id == id }
            if content.standard == id { content.standard = nil }
        }
    }

    /// Throws what the file system has to say if it cannot be saved; then nothing has changed.
    private func change(_ body: (inout Content) -> Void) throws {
        var next = content
        body(&next)
        let fm = FileManager.default
        try fm.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        if isDamaged {
            // Somebody may want to repair what we could not read.
            let copy = file.appendingPathExtension("bak")
            try? fm.removeItem(at: copy)
            try fm.copyItem(at: file, to: copy)
            isDamaged = false
        }
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(next).write(to: file, options: .atomic)
        content = next
    }
}
