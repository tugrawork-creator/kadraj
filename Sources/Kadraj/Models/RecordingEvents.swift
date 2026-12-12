import Foundation
import CoreGraphics

/// Cursor position sample. t = SOURCE seconds.
/// x, y are normalized to the captured area: (0,0) = TOP-LEFT, (1,1) = bottom-right.
/// Values can be outside 0...1 when the cursor leaves the captured area.
struct CursorSample: Codable, Hashable {
    var t: Double
    var x: Double
    var y: Double
}

/// Mouse button press. button: 0 = left, 1 = right, 2 = other.
struct ClickEvent: Codable, Hashable {
    var t: Double
    var x: Double
    var y: Double
    var button: Int = 0
}

extension ClickEvent {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(t: try c.decode(Double.self, forKey: .t), x: try c.decode(Double.self, forKey: .x),
                  y: try c.decode(Double.self, forKey: .y), button: c.value(.button, or: 0))
    }
}

/// A pressed keyboard shortcut, never typed text. t = SOURCE seconds.
struct ShortcutEvent: Codable, Hashable {
    var t: Double
    /// What is written on the key caps, in the order in which they are shown.
    var keys: [String]
}

/// Everything recorded besides the media files. Saved as events.json.
struct RecordingEvents: Codable, Hashable {
    /// Size of the captured area in points (for aspect/scale reference).
    var captureWidth: Double
    var captureHeight: Double
    /// Sampled at ~60 Hz while recording, sorted by t.
    var cursor: [CursorSample] = []
    /// Sorted by t.
    var clicks: [ClickEvent] = []
    /// Sorted by t. Empty unless the user wanted shortcuts to be shown.
    var keys: [ShortcutEvent] = []

    static let empty = RecordingEvents(captureWidth: 1, captureHeight: 1)

    static func load(from url: URL) -> RecordingEvents {
        guard let data = try? Data(contentsOf: url),
              let ev = try? JSONDecoder().decode(RecordingEvents.self, from: data) else { return .empty }
        return ev
    }

    func save(to url: URL) throws {
        let data = try JSONEncoder().encode(self)
        try data.write(to: url, options: .atomic)
    }
}

extension RecordingEvents {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        // 0 = unknown: the renderer then goes by the size of the video.
        self.init(captureWidth: c.value(.captureWidth, or: 0), captureHeight: c.value(.captureHeight, or: 0),
                  cursor: c.elements(.cursor), clicks: c.elements(.clicks), keys: c.elements(.keys))
    }
}
