import Foundation
import CoreGraphics
import CoreImage
import SwiftUI
import AppKit

// MARK: - Basic value types

/// sRGB color that survives JSON round-trips.
struct RGBAColor: Codable, Hashable {
    var r: Double
    var g: Double
    var b: Double
    var a: Double = 1

    init(r: Double, g: Double, b: Double, a: Double = 1) {
        self.r = r; self.g = g; self.b = b; self.a = a
    }

    init(hex: UInt32, alpha: Double = 1) {
        r = Double((hex >> 16) & 0xFF) / 255
        g = Double((hex >> 8) & 0xFF) / 255
        b = Double(hex & 0xFF) / 255
        a = alpha
    }

    init(_ color: Color) {
        let ns = NSColor(color).usingColorSpace(.sRGB) ?? .white
        r = Double(ns.redComponent); g = Double(ns.greenComponent)
        b = Double(ns.blueComponent); a = Double(ns.alphaComponent)
    }

    static let white = RGBAColor(r: 1, g: 1, b: 1)
    static let black = RGBAColor(r: 0, g: 0, b: 0)

    var cgColor: CGColor { CGColor(srgbRed: r, green: g, blue: b, alpha: a) }
    var ciColor: CIColor { CIColor(red: r, green: g, blue: b, alpha: a, colorSpace: CGColorSpace(name: CGColorSpace.sRGB)!)! }
    var color: Color { Color(.sRGB, red: r, green: g, blue: b, opacity: a) }
}

extension RGBAColor {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(r: try c.decode(Double.self, forKey: .r), g: try c.decode(Double.self, forKey: .g),
                  b: try c.decode(Double.self, forKey: .b), a: c.value(.a, or: 1))
    }
}

// MARK: - Timeline segments

/// A kept piece of the source recording. All times are SOURCE seconds
/// (0 = the moment recording started, shared by screen, camera and events).
struct ClipSegment: Codable, Identifiable, Hashable {
    var id = UUID()
    var sourceStart: Double
    var sourceEnd: Double
    /// Playback speed: 0.25 ... 4. Output duration = sourceDuration / speed.
    var speed: Double = 1

    var sourceDuration: Double { max(0, sourceEnd - sourceStart) }
    var outputDuration: Double { sourceDuration / max(speed, 0.01) }
}

extension ClipSegment {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let start = c.contains(.sourceStart) ? try c.seconds(.sourceStart) : 0
        // Without an end the clip is empty, and empty clips are left out everywhere.
        self.init(id: c.value(.id, or: UUID()), sourceStart: start,
                  sourceEnd: c.contains(.sourceEnd) ? try c.seconds(.sourceEnd) : start,
                  speed: c.value(.speed, or: 1))
    }
}

enum ZoomFocus: Codable, Hashable {
    /// Camera follows the (smoothed) cursor.
    case followCursor
    /// Fixed point, normalized screen coordinates (0...1, origin TOP-LEFT).
    case manual(x: Double, y: Double)
}

/// Zoom region. Times are SOURCE seconds, so cuts/speed changes don't move zooms.
struct ZoomSegment: Codable, Identifiable, Hashable {
    var id = UUID()
    var start: Double
    var end: Double
    /// 1 = no zoom, 2 = 2x ...  (allowed range 1.1 ... 5)
    var scale: Double = 2
    var focus: ZoomFocus = .followCursor
    /// Created by auto-zoom (regenerating auto zooms replaces only these).
    var isAuto: Bool = false
}

extension ZoomSegment {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(id: c.value(.id, or: UUID()), start: try c.decode(Double.self, forKey: .start),
                  end: try c.decode(Double.self, forKey: .end))
        scale = c.value(.scale, or: scale)
        focus = c.value(.focus, or: focus)
        isAuto = c.value(.isAuto, or: isAuto)
    }
}

// MARK: - Crop and masks

/// The part of the recording that is shown, in fractions of it (origin TOP-LEFT). Cursor, clicks, zoom centers and
/// masks keep their places in the WHOLE recording: only the renderer moves them, so a crop can be changed or
/// removed at any time.
struct CropArea: Codable, Hashable {
    var x: Double = 0
    var y: Double = 0
    var width: Double = 1
    var height: Double = 1

    static let everything = CGRect(x: 0, y: 0, width: 1, height: 1)
}

extension CropArea {
    init(_ rect: CGRect) {
        self.init(x: rect.minX, y: rect.minY, width: rect.width, height: rect.height)
    }
}

enum MaskKind: String, Codable, CaseIterable, Identifiable {
    case blur, pixelate
    /// One plain color: nothing at all is left of what is below.
    case cover
    var id: String { rawValue }
    var title: String {
        switch self {
        case .blur: return String(localized: "Bulanık")
        case .pixelate: return String(localized: "Mozaik")
        case .cover: return String(localized: "Düz")
        }
    }
}

/// Makes an area of the recording unreadable for some time. Place in fractions of the whole recording (origin
/// TOP-LEFT), times are SOURCE seconds.
struct MaskSegment: Codable, Identifiable, Hashable {
    var id = UUID()
    var start: Double
    var end: Double
    var x: Double
    var y: Double
    var width: Double
    var height: Double
    var kind: MaskKind = .blur
    /// 0 ... 1
    var strength: Double = 0.5

    var rect: CGRect {
        get { CGRect(x: x, y: y, width: width, height: height) }
        set { x = newValue.minX; y = newValue.minY; width = newValue.width; height = newValue.height }
    }
}

extension MaskSegment {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(id: c.value(.id, or: UUID()),
                  start: try c.decode(Double.self, forKey: .start), end: try c.decode(Double.self, forKey: .end),
                  x: try c.decode(Double.self, forKey: .x), y: try c.decode(Double.self, forKey: .y),
                  width: try c.decode(Double.self, forKey: .width), height: try c.decode(Double.self, forKey: .height))
        kind = c.value(.kind, or: kind)
        strength = c.value(.strength, or: strength)
    }
}

/// A part of the video in which screen and camera are laid out differently. Times are SOURCE seconds. Shape, border
/// and so on are those of the camera's style.
struct LayoutSegment: Codable, Identifiable, Hashable, CameraPlacement {
    var id = UUID()
    var start: Double
    var end: Double
    var layout: LayoutKind = .bubble
    var side: CameraSide = .right
    var share: Double = 0.3
    var size: Double = 0.24
    var corner: ScreenCorner = .bottomRight
    var place: BubblePlace?

    var kind: LayoutKind {
        get { layout }
        set { layout = newValue }
    }
}

extension LayoutSegment {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(id: c.value(.id, or: UUID()),
                  start: try c.decode(Double.self, forKey: .start), end: try c.decode(Double.self, forKey: .end))
        layout = c.value(.layout, or: layout)
        side = c.value(.side, or: side)
        share = c.value(.share, or: share)
        size = c.value(.size, or: size)
        corner = c.value(.corner, or: corner)
        place = (try? c.decodeIfPresent(BubblePlace.self, forKey: .place))?.near(corner)
    }
}

// MARK: - Style settings

enum AspectRatio: String, Codable, CaseIterable, Identifiable {
    case auto, landscape16x9, portrait9x16, square, standard4x3, portrait4x5
    var id: String { rawValue }
    var title: String {
        switch self {
        case .auto: return String(localized: "Otomatik")
        case .landscape16x9: return "16:9"
        case .portrait9x16: return "9:16"
        case .square: return "1:1"
        case .standard4x3: return "4:3"
        case .portrait4x5: return "4:5"
        }
    }
    /// width / height. nil = use the screen recording's own aspect ratio.
    var ratio: Double? {
        switch self {
        case .auto: return nil
        case .landscape16x9: return 16.0 / 9.0
        case .portrait9x16: return 9.0 / 16.0
        case .square: return 1
        case .standard4x3: return 4.0 / 3.0
        case .portrait4x5: return 4.0 / 5.0
        }
    }
}

enum BackgroundKind: String, Codable, CaseIterable, Identifiable {
    /// video: the recording itself, enlarged and blurred. Earlier versions show a gradient instead.
    case gradient, solid, image, video, none
    var id: String { rawValue }
    var title: String {
        switch self {
        case .gradient: return String(localized: "Gradyan")
        case .solid: return String(localized: "Renk")
        case .image: return String(localized: "Görsel")
        case .video: return String(localized: "Bulanık")
        case .none: return String(localized: "Yok")
        }
    }
}

struct BackgroundStyle: Codable, Hashable {
    var kind: BackgroundKind = .gradient
    /// Index into BackgroundLibrary.gradients
    var gradientIndex: Int = 0
    var solid: RGBAColor = RGBAColor(hex: 0x1E1E2E)
    /// Absolute path of a user-chosen image (kind == .image)
    var imagePath: String? = nil
    /// Blur radius applied to the background image, in reference pixels (0...60)
    var imageBlur: Double = 0
    /// Blur of the recording as a background (kind == .video), in reference pixels (10...60, nil = usual)
    var videoBlur: Double? = nil
    static let usualVideoBlur: Double = 40
    /// Film grain over the background, 0...1 (nil = none)
    var grain: Double? = nil
}

extension BackgroundStyle {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        kind = c.value(.kind, or: kind)
        gradientIndex = c.value(.gradientIndex, or: gradientIndex)
        solid = c.value(.solid, or: solid)
        imagePath = c.value(.imagePath, or: imagePath)
        imageBlur = c.value(.imageBlur, or: imageBlur)
        if c.contains(.videoBlur) { videoBlur = c.value(.videoBlur, or: Self.usualVideoBlur) }
        if c.contains(.grain) { grain = c.value(.grain, or: 0) }
    }
}

/// "Reference pixels" (ref px) = pixels on a canvas whose SHORT side is 1080.
/// Renderers multiply ref px by (canvasShortSide / 1080).
struct StyleSettings: Codable, Hashable {
    var background = BackgroundStyle()
    var aspect: AspectRatio = .auto
    /// Padding around the screen, fraction of the canvas short side (0 ... 0.3)
    var padding: Double = 0.08
    /// Corner radius of the screen frame, ref px (0 ... 60)
    var cornerRadius: Double = 16
    /// Drop shadow under the screen frame
    var shadowOpacity: Double = 0.5   // 0...1
    var shadowRadius: Double = 40     // ref px, 0...100
}

extension StyleSettings {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        background = c.value(.background, or: background)
        aspect = c.value(.aspect, or: aspect)
        padding = c.value(.padding, or: padding)
        cornerRadius = c.value(.cornerRadius, or: cornerRadius)
        shadowOpacity = c.value(.shadowOpacity, or: shadowOpacity)
        shadowRadius = c.value(.shadowRadius, or: shadowRadius)
    }
}

enum CameraShape: String, Codable, CaseIterable, Identifiable {
    case circle, roundedRect, square
    var id: String { rawValue }
    var title: String {
        switch self {
        case .circle: return String(localized: "Daire")
        case .roundedRect: return String(localized: "Yuvarlak Köşe")
        case .square: return String(localized: "Kare")
        }
    }
}

enum ScreenCorner: String, Codable, CaseIterable, Identifiable {
    case topLeft, topRight, bottomLeft, bottomRight
    var id: String { rawValue }
}

/// How screen and camera share the picture.
enum LayoutKind: String, Codable, CaseIterable, Identifiable {
    /// The camera lies over the screen
    case bubble
    /// Side by side, or one above the other
    case split
    /// Only one of them
    case camera, screen
    var id: String { rawValue }

    /// - side: where the camera lies beside the screen
    func title(side: CameraSide) -> String {
        switch self {
        case .bubble: return String(localized: "Balon")
        case .split: return side.isBeside ? String(localized: "Yan Yana") : String(localized: "Alt Alta")
        case .camera: return String(localized: "Yalnızca Kamera")
        case .screen: return String(localized: "Yalnızca Ekran")
        }
    }
}

/// Where the camera is when it lies beside the screen.
enum CameraSide: String, Codable, CaseIterable, Identifiable {
    case left, right, top, bottom
    var id: String { rawValue }
    var title: String {
        switch self {
        case .left: return String(localized: "Sol")
        case .right: return String(localized: "Sağ")
        case .top: return String(localized: "Üst")
        case .bottom: return String(localized: "Alt")
        }
    }

    /// Not above or below it
    var isBeside: Bool { self == .left || self == .right }
}

/// A place for the bubble that is none of the corners, in the room that the margin leaves: 0 = left or top,
/// 1 = right or bottom.
struct BubblePlace: Codable, Hashable {
    var x: Double = 0.5
    var y: Double = 0.5
}

extension BubblePlace {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        x = c.value(.x, or: x)
        y = c.value(.y, or: y)
    }

    /// For versions that know nothing else.
    var nearestCorner: ScreenCorner {
        y < 0.5 ? (x < 0.5 ? .topLeft : .topRight) : (x < 0.5 ? .bottomLeft : .bottomRight)
    }

    /// Kadraj 2.0 for Windows changes the corner and leaves the place alone, which it does not know. Then the corner is
    /// what was chosen last.
    func near(_ corner: ScreenCorner) -> BubblePlace? { nearestCorner == corner ? self : nil }
}

/// What the look of the camera and a part of the video with a layout of its own have in common.
protocol CameraPlacement {
    var kind: LayoutKind { get set }
    var side: CameraSide { get set }
    var share: Double { get set }
    var size: Double { get set }
    var corner: ScreenCorner { get set }
    var place: BubblePlace? { get set }
}

struct CameraStyle: Codable, Hashable, CameraPlacement {
    /// false: only the screen
    var visible: Bool = true
    var layout: LayoutKind = .bubble
    var shape: CameraShape = .circle
    /// Bubble size, fraction of the canvas short side (0.1 ... 0.6). Bubble is square (shape decides the mask).
    var size: Double = 0.24
    var corner: ScreenCorner = .bottomRight
    /// nil = in the corner. Otherwise `corner` is the nearest one, for versions that know nothing else.
    var place: BubblePlace?
    /// Distance from canvas edges, fraction of the canvas short side (0 ... 0.15)
    var margin: Double = 0.04
    /// Mirror horizontally (selfie view)
    var mirror: Bool = true
    /// Border width in ref px (0 ... 20)
    var borderWidth: Double = 0
    var borderColor: RGBAColor = .white
    var shadow: Bool = true
    /// Corner roundness for .roundedRect, fraction of bubble size (0 ... 0.5)
    var roundness: Double = 0.22
    var side: CameraSide = .right
    /// Beside the screen: the camera's part of the width or height (0.2 ... 0.6)
    var share: Double = 0.3
    /// How long one layout takes to become the next, seconds (0 ... 2)
    var transition: Double = 0.6

    var kind: LayoutKind {
        get { visible ? layout : .screen }
        set {
            visible = newValue != .screen
            if visible { layout = newValue }
        }
    }
}

extension CameraStyle {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        visible = c.value(.visible, or: visible)
        layout = c.value(.layout, or: layout)
        shape = c.value(.shape, or: shape)
        size = c.value(.size, or: size)
        corner = c.value(.corner, or: corner)
        place = (try? c.decodeIfPresent(BubblePlace.self, forKey: .place))?.near(corner)
        margin = c.value(.margin, or: margin)
        mirror = c.value(.mirror, or: mirror)
        borderWidth = c.value(.borderWidth, or: borderWidth)
        borderColor = c.value(.borderColor, or: borderColor)
        shadow = c.value(.shadow, or: shadow)
        roundness = c.value(.roundness, or: roundness)
        side = c.value(.side, or: side)
        share = c.value(.share, or: share)
        transition = c.value(.transition, or: transition)
    }
}

struct CursorStyle: Codable, Hashable {
    var visible: Bool = true
    /// Multiplier on the base cursor size (0.5 ... 4)
    var size: Double = 1.6
    /// 0 = raw movement, 1 = very smooth/slow
    var smoothing: Double = 0.6
    var showClicks: Bool = true
    var clickColor: RGBAColor = RGBAColor(r: 0.25, g: 0.55, b: 1, a: 0.55)
    var hideWhenIdle: Bool = false
    /// Seconds without movement before hiding (when hideWhenIdle)
    var idleDelay: Double = 2
}

extension CursorStyle {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        visible = c.value(.visible, or: visible)
        size = c.value(.size, or: size)
        smoothing = c.value(.smoothing, or: smoothing)
        showClicks = c.value(.showClicks, or: showClicks)
        clickColor = c.value(.clickColor, or: clickColor)
        hideWhenIdle = c.value(.hideWhenIdle, or: hideWhenIdle)
        idleDelay = c.value(.idleDelay, or: idleDelay)
    }
}

/// Pressed keyboard shortcuts, shown over the video.
struct KeyStyle: Codable, Hashable {
    var visible: Bool = true
    /// 0.5 ... 2
    var size: Double = 1
}

extension KeyStyle {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        visible = c.value(.visible, or: visible)
        size = c.value(.size, or: size)
    }
}

/// `box`: white on a dark plate. `outline`: letters with a dark edge, directly on the picture.
enum SubtitleLook: String, Codable, CaseIterable, Identifiable {
    case box, outline
    var id: String { rawValue }
}

/// How much is shown at once.
enum SubtitleLength: String, Codable, CaseIterable, Identifiable {
    case twoLines, oneLine, fewWords
    var id: String { rawValue }
}

enum SubtitlePosition: String, Codable, CaseIterable, Identifiable {
    case bottom, middle, top
    var id: String { rawValue }
}

/// What is said, written over the video. There is nothing to see without a transcript.
struct SubtitleStyle: Codable, Hashable {
    var visible: Bool = false
    var look: SubtitleLook = .box
    var length: SubtitleLength = .twoLines
    var position: SubtitlePosition = .bottom
    /// 0.5 ... 2
    var size: Double = 1
    var textColor: RGBAColor = .white
    /// The word that is being said has a color of its own.
    var highlightsWord: Bool = true
    var highlightColor: RGBAColor = RGBAColor(hex: 0xFFD60A)

    // Letters and movement, so far only drawn on Windows (SubtitleStyle in Project.cs). They are kept here, or a project
    // would lose them as soon as it is saved on a Mac. nil: as it is drawn here.
    var font: String?
    var weight: Int?
    var italic: Bool?
    var capitals: Bool?
    var edge: Double?
    var edgeColor: RGBAColor?
    var shadow: Double?
    var shadowColor: RGBAColor?
    var boxColor: RGBAColor?
    var spoken: String?
    var motion: String?
}

extension SubtitleStyle {
    /// Whether it has letters or a movement of its own.
    var hasOwnLetters: Bool {
        var plain = self
        plain.dropOwnLetters()
        return plain != self
    }

    mutating func dropOwnLetters() {
        font = nil
        weight = nil
        italic = nil
        capitals = nil
        edge = nil
        edgeColor = nil
        shadow = nil
        shadowColor = nil
        boxColor = nil
        spoken = nil
        motion = nil
    }

    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        visible = c.value(.visible, or: visible)
        look = c.value(.look, or: look)
        length = c.value(.length, or: length)
        position = c.value(.position, or: position)
        size = c.value(.size, or: size)
        textColor = c.value(.textColor, or: textColor)
        highlightsWord = c.value(.highlightsWord, or: highlightsWord)
        highlightColor = c.value(.highlightColor, or: highlightColor)
        font = try? c.decodeIfPresent(String.self, forKey: .font)
        weight = try? c.decodeIfPresent(Int.self, forKey: .weight)
        italic = try? c.decodeIfPresent(Bool.self, forKey: .italic)
        capitals = try? c.decodeIfPresent(Bool.self, forKey: .capitals)
        edge = try? c.decodeIfPresent(Double.self, forKey: .edge)
        edgeColor = try? c.decodeIfPresent(RGBAColor.self, forKey: .edgeColor)
        shadow = try? c.decodeIfPresent(Double.self, forKey: .shadow)
        shadowColor = try? c.decodeIfPresent(RGBAColor.self, forKey: .shadowColor)
        boxColor = try? c.decodeIfPresent(RGBAColor.self, forKey: .boxColor)
        spoken = try? c.decodeIfPresent(String.self, forKey: .spoken)
        motion = try? c.decodeIfPresent(String.self, forKey: .motion)
    }
}

struct ZoomSettings: Codable, Hashable {
    /// Duration of zoom-in / zoom-out animation, seconds (0.2 ... 2)
    var transitionDuration: Double = 0.8
    /// Scale used for new zooms (manual and auto)
    var defaultScale: Double = 2
}

extension ZoomSettings {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        transitionDuration = c.value(.transitionDuration, or: transitionDuration)
        defaultScale = c.value(.defaultScale, or: defaultScale)
    }
}

struct AudioSettings: Codable, Hashable {
    /// As loud as a sound can be made: 12 dB more. A game is often that much quieter than the voice of who plays it.
    static let loudest = 4.0

    var systemVolume: Double = 1   // 0 ... loudest; 1 = as recorded
    var micVolume: Double = 1      // 0 ... loudest
    var systemMuted: Bool = false
    var micMuted: Bool = false
}

extension AudioSettings {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        systemVolume = c.value(.systemVolume, or: systemVolume)
        micVolume = c.value(.micVolume, or: micVolume)
        systemMuted = c.value(.systemMuted, or: systemMuted)
        micMuted = c.value(.micMuted, or: micMuted)
    }
}

enum ExportFormat: String, Codable, CaseIterable, Identifiable {
    case mp4H264, mp4HEVC, gif
    var id: String { rawValue }
    var title: String {
        switch self {
        case .mp4H264: return "MP4 (H.264)"
        case .mp4HEVC: return "MP4 (HEVC)"
        case .gif: return "GIF"
        }
    }
    var fileExtension: String { self == .gif ? "gif" : "mp4" }
}

enum ExportQuality: String, Codable, CaseIterable, Identifiable {
    case hd720, fhd1080, qhd1440, uhd2160
    var id: String { rawValue }
    var title: String {
        switch self {
        case .hd720: return "720p"
        case .fhd1080: return "1080p"
        case .qhd1440: return "1440p"
        case .uhd2160: return "4K"
        }
    }
    /// Length of the canvas' LONG side in pixels.
    var longSide: Double {
        switch self {
        case .hd720: return 1280
        case .fhd1080: return 1920
        case .qhd1440: return 2560
        case .uhd2160: return 3840
        }
    }
}

struct ExportSettings: Codable, Hashable {
    var format: ExportFormat = .mp4H264
    var quality: ExportQuality = .fhd1080
    var fps: Int = 60          // 30 or 60 (GIF always uses 15)
    /// The subtitles also as a file of their own (.srt) beside the video
    var subtitleFile: Bool = false
}

extension ExportSettings {
    init(from decoder: Decoder) throws {
        self.init()
        let c = try decoder.container(keyedBy: CodingKeys.self)
        format = c.value(.format, or: format)
        quality = c.value(.quality, or: quality)
        fps = c.value(.fps, or: fps)
        subtitleFile = c.value(.subtitleFile, or: subtitleFile)
    }

    private static let lastKey = "export.last"

    /// Those of the last export; new recordings begin with them.
    static var last: ExportSettings {
        get {
            UserDefaults.standard.data(forKey: lastKey).flatMap { try? JSONDecoder().decode(Self.self, from: $0) } ?? Self()
        }
        set { UserDefaults.standard.set(try? JSONEncoder().encode(newValue), forKey: lastKey) }
    }
}

// MARK: - Sources

struct ScreenSource: Codable, Hashable {
    var file: String = "screen.mov"
    var pixelWidth: Int
    var pixelHeight: Int
    /// Backing scale factor of the captured display (2 on Retina)
    var scale: Double
    /// "display", "window", "camera" for a recording of the camera alone, or "film" for a video from elsewhere
    var kind: String
    var title: String
    var hasSystemAudio: Bool
    /// It was recorded as a game: the pointer and the keys were left alone, so there is nothing of them to show.
    var game: Bool = false

    static let cameraKind = "camera", filmKind = "film"

    var pixelSize: CGSize { CGSize(width: pixelWidth, height: pixelHeight) }
    /// The video is what a camera has seen: there is no pointer in it, no click and no key.
    var isCamera: Bool { kind == Self.cameraKind }
    /// A video that was not recorded with Kadraj. Nothing is known but picture and sound, which lie in one file.
    var isFilm: Bool { kind == Self.filmKind }
    /// A picture without a second one beside it, and with one sound.
    var isAlone: Bool { isCamera || isFilm }
    /// The recording knows where the mouse was.
    var hasPointer: Bool { !isAlone && !game }
}

extension ScreenSource {
    /// Sizes of 0 and tracks that do not exist are fine: the renderer goes by the video itself.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(file: try c.fileName(.file, or: "screen.mov"),
                  pixelWidth: c.value(.pixelWidth, or: 0), pixelHeight: c.value(.pixelHeight, or: 0),
                  scale: c.value(.scale, or: 2), kind: c.value(.kind, or: "display"),
                  title: c.value(.title, or: ""), hasSystemAudio: c.value(.hasSystemAudio, or: true),
                  game: c.value(.game, or: false))
    }
}

struct CameraSource: Codable, Hashable {
    var file: String = "camera.mov"
    var hasVideo: Bool
    var hasAudio: Bool          // microphone audio lives in this file
    var pixelWidth: Int
    var pixelHeight: Int

    var pixelSize: CGSize { CGSize(width: pixelWidth, height: pixelHeight) }
}

extension CameraSource {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(file: try c.fileName(.file, or: "camera.mov"),
                  hasVideo: c.value(.hasVideo, or: true), hasAudio: c.value(.hasAudio, or: true),
                  pixelWidth: c.value(.pixelWidth, or: 0), pixelHeight: c.value(.pixelHeight, or: 0))
    }
}

// MARK: - Project

struct Project: Codable, Identifiable, Hashable {
    /// Layout of project.json, for a later version that has to tell old files apart (Kadraj 1.0 wrote none).
    /// A new setting does not change it: every version skips the keys it does not know, see `init(from:)`.
    let formatVersion = 1
    var id: UUID
    var name: String
    var createdAt: Date
    /// Length of the source recording, seconds.
    var duration: Double
    var screen: ScreenSource
    var camera: CameraSource?
    var clips: [ClipSegment]
    var zooms: [ZoomSegment]
    var masks: [MaskSegment] = []
    /// Everywhere else the layout is that of `cameraStyle`.
    var layouts: [LayoutSegment] = []
    /// nil = the whole recording
    var crop: CropArea?
    /// Where the face is in a film that already has the camera in its picture, as streams do. It takes the place of a
    /// camera that has a film of its own. nil: there is none, or nobody has said where.
    var face: CropArea?
    var style = StyleSettings()
    var cameraStyle = CameraStyle()
    var cursorStyle = CursorStyle()
    var keyStyle = KeyStyle()
    var subtitles = SubtitleStyle()
    /// What was heard wrongly. The text itself is in transcript.json.
    var corrections: [Correction] = []
    /// Title, description and chapters. nil: nobody has asked for any.
    var videoTexts: VideoTexts?
    var zoomSettings = ZoomSettings()
    var audio = AudioSettings()
    var export = ExportSettings()

    static let fileName = "project.json"
    static let eventsFileName = "events.json"
    static let transcriptFileName = "transcript.json"
    static let thumbnailFileName = "thumbnail.jpg"
    /// Seconds. Nobody records for longer than a week: anything beyond is a damaged file.
    static let longestDuration = 7 * 86_400.0

    init(id: UUID = UUID(), name: String, createdAt: Date = Date(), duration: Double,
         screen: ScreenSource, camera: CameraSource?) {
        self.id = id
        self.name = name
        self.createdAt = createdAt
        self.duration = duration
        self.screen = screen
        self.camera = camera
        self.clips = [ClipSegment(sourceStart: 0, sourceEnd: duration)]
        self.zooms = []
    }

    /// The camera can be shown: it has a film of its own, or its place in the film of the screen is known.
    var hasCameraVideo: Bool { hasCameraFilm || face != nil }
    var hasCameraFilm: Bool { camera?.hasVideo == true }
    /// The camera is a part of the screen's film.
    var isFaceInFilm: Bool { face != nil && !hasCameraFilm }
    var hasMicAudio: Bool { camera?.hasAudio == true }
    var outputDuration: Double { clips.reduce(0) { $0 + $1.outputDuration } }
    var timeMap: TimeMap { TimeMap(clips: clips) }

    /// The shown part of the recording in fractions of it; all of it when the crop is missing, damaged or tiny.
    var shownArea: CGRect { Self.area(of: crop) }

    /// The part of its film that is the camera: all of it, or the face in a film that shows both.
    var faceArea: CGRect { isFaceInFilm ? Self.area(of: face) : CropArea.everything }

    static func area(of crop: CropArea?) -> CGRect {
        guard let crop, (crop.x + crop.y + crop.width + crop.height).isFinite, crop.width > 0, crop.height > 0 else {
            return CropArea.everything
        }
        let area = CGRect(x: crop.x, y: crop.y, width: crop.width, height: crop.height)
            .intersection(CropArea.everything)
        return area.width < 0.01 || area.height < 0.01 ? CropArea.everything : area
    }

    /// Width / height of what the camera shows
    var cameraAspect: Double {
        let size: CGSize
        if isFaceInFilm {
            size = CGSize(width: CGFloat(screen.pixelWidth) * faceArea.width,
                          height: CGFloat(screen.pixelHeight) * faceArea.height)
        } else {
            size = camera?.pixelSize ?? .zero
        }
        return size.width > 0 && size.height > 0 ? Double(size.width / size.height) : 16.0 / 9
    }

    /// Size of the shown part in pixels of the recording; zero when the size of the recording is not known.
    var shownPixelSize: CGSize {
        let area = shownArea
        return CGSize(width: CGFloat(max(screen.pixelWidth, 0)) * area.width,
                      height: CGFloat(max(screen.pixelHeight, 0)) * area.height)
    }

    /// Width / height of the shown part; nil when the size of the recording is not known.
    var shownAspect: Double? {
        let size = shownPixelSize
        guard size.width > 0, size.height > 0 else { return nil }
        return Double(size.width / size.height)
    }

    /// Width / height of the canvas, before it is made of whole pixels
    var canvasAspect: Double { style.aspect.ratio ?? shownAspect ?? 16.0 / 9.0 }
}

extension Project {
    /// Without an id, a length and a screen recording there is nothing to show; everything else has a default.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        // This starts with a single clip of the whole recording.
        self.init(id: try c.decode(UUID.self, forKey: .id),
                  name: c.value(.name, or: String(localized: "Adsız Kayıt")),
                  createdAt: c.value(.createdAt, or: Date(timeIntervalSinceReferenceDate: 0)),
                  duration: try c.seconds(.duration),
                  screen: try c.decode(ScreenSource.self, forKey: .screen),
                  camera: try c.decodeIfPresent(CameraSource.self, forKey: .camera))
        let saved = try c.decodeIfPresent([ClipSegment].self, forKey: .clips) ?? []
        if saved.contains(where: { $0.sourceDuration > 0 }) { clips = saved }
        zooms = c.elements(.zooms)
        masks = c.elements(.masks)
        layouts = c.elements(.layouts)
        crop = try? c.decodeIfPresent(CropArea.self, forKey: .crop)
        face = try? c.decodeIfPresent(CropArea.self, forKey: .face)
        style = c.value(.style, or: style)
        cameraStyle = c.value(.cameraStyle, or: cameraStyle)
        cursorStyle = c.value(.cursorStyle, or: cursorStyle)
        keyStyle = c.value(.keyStyle, or: keyStyle)
        subtitles = c.value(.subtitles, or: subtitles)
        corrections = c.elements(.corrections)
        videoTexts = try? c.decodeIfPresent(VideoTexts.self, forKey: .videoTexts)
        zoomSettings = c.value(.zoomSettings, or: zoomSettings)
        audio = c.value(.audio, or: audio)
        export = c.value(.export, or: export)
    }
}

// MARK: - Time mapping (output/composition time <-> source time)

/// OUTPUT time = time in the edited video (after cuts and speed changes).
/// SOURCE time = time in the original recording.
struct TimeMap: Hashable {
    struct Entry: Hashable {
        var clip: ClipSegment
        var outputStart: Double
        var outputEnd: Double { outputStart + clip.outputDuration }
    }

    let entries: [Entry]
    let outputDuration: Double

    init(clips: [ClipSegment]) {
        var t = 0.0
        var list: [Entry] = []
        for c in clips where c.sourceDuration > 0 {
            list.append(Entry(clip: c, outputStart: t))
            t += c.outputDuration
        }
        entries = list
        outputDuration = t
    }

    /// The player's cuts lie on multiples of 1/60000 s (see CompositionBuilder), ours wherever the sums end up: from
    /// half of that before a cut on, the player shows the next clip.
    private static let rounding = 0.5 / 60_000

    /// Index of the entry containing output time t (clamped to the ends).
    func entryIndex(atOutput t: Double) -> Int? {
        guard !entries.isEmpty else { return nil }
        if t <= 0 { return 0 }
        for (i, e) in entries.enumerated() where t < e.outputEnd - Self.rounding { return i }
        return entries.count - 1
    }

    /// Source time shown at output time t (clamped).
    func sourceTime(atOutput t: Double) -> Double {
        guard let i = entryIndex(atOutput: t) else { return 0 }
        let e = entries[i]
        let local = min(max(t - e.outputStart, 0), e.clip.outputDuration)
        return e.clip.sourceStart + local * e.clip.speed
    }

    /// Output time at which source time s is shown; nil if s was cut out.
    func outputTime(atSource s: Double) -> Double? {
        for e in entries where s >= e.clip.sourceStart && s <= e.clip.sourceEnd {
            return e.outputStart + (s - e.clip.sourceStart) / e.clip.speed
        }
        return nil
    }

    /// Output time for source time s, snapping cut-out times to the nearest kept boundary.
    func nearestOutputTime(atSource s: Double) -> Double {
        if let o = outputTime(atSource: s) { return o }
        var best = 0.0
        var bestDist = Double.infinity
        for e in entries {
            let d1 = abs(s - e.clip.sourceStart)
            if d1 < bestDist { bestDist = d1; best = e.outputStart }
            let d2 = abs(s - e.clip.sourceEnd)
            if d2 < bestDist { bestDist = d2; best = e.outputEnd }
        }
        return best
    }

    func speed(atOutput t: Double) -> Double {
        guard let i = entryIndex(atOutput: t) else { return 1 }
        return entries[i].clip.speed
    }
}
