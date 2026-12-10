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

/// Everything recorded besides the media files. Saved as events.json.
struct RecordingEvents: Codable, Hashable {
    /// Size of the captured area in points (for aspect/scale reference).
    var captureWidth: Double
    var captureHeight: Double
    /// Sampled at ~60 Hz while recording, sorted by t.
    var cursor: [CursorSample] = []
    /// Sorted by t.
    var clicks: [ClickEvent] = []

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
