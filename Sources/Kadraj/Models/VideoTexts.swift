import Foundation

/// Where a new topic begins in the video.
struct Chapter: Codable, Hashable {
    /// SOURCE seconds, so that it stays with what is said there when something before it is cut out.
    var start: Double
    var title: String
}

extension Chapter {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(start: try c.number(.start), title: try c.decode(String.self, forKey: .title))
    }
}

/// What YouTube asks for when a video is uploaded: suggestions made from the text of the recording.
struct VideoTexts: Codable, Hashable {
    /// Seconds and number. YouTube shows either all chapters or none.
    private static let shortestChapter = 10.0, fewestChapters = 3

    var titles: [String] = []
    var description = ""
    var chapters: [Chapter] = []
}

extension VideoTexts {
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(titles: c.elements(.titles), description: c.value(.description, or: ""), chapters: c.elements(.chapters))
    }

    /// The chapters at their times in the edited video (whole seconds), as YouTube takes them: the first one at the
    /// beginning, none too short, at least three. Nothing if there are not enough of them.
    func chapters(in map: TimeMap) -> [Chapter] {
        var all = chapters.map { Chapter(start: map.nearestOutputTime(atSource: $0.start).rounded(.down), title: $0.title) }
            .ordered { $0.start }
        let end = map.outputDuration.rounded(.down)
        func length(_ i: Int) -> Double { (i + 1 < all.count ? all[i + 1].start : end) - all[i].start }
        // What was cut out of the video altogether
        for i in all.indices.reversed() where length(i) <= 0 { all.remove(at: i) }
        if !all.isEmpty { all[0].start = 0 }
        var i = 0
        while i < all.count {
            if length(i) >= Self.shortestChapter {
                i += 1
            } else if i + 1 < all.count, length(i + 1) < Self.shortestChapter {
                // Short ones in a row become one.
                all.remove(at: i + 1)
            } else {
                // The time of a single one goes to the one before it, at the beginning to the next one.
                if i == 0, all.count > 1 { all[1].start = 0 }
                all.remove(at: i)
            }
        }
        return all.count >= Self.fewestChapters ? all : []
    }

    /// For the field "Description": the text, and the chapters below it.
    func fullDescription(in map: TimeMap) -> String {
        let list = chapters(in: map).map { "\(Self.clock(Int($0.start))) \($0.title)" }.joined(separator: "\n")
        return description + (description.isEmpty || list.isEmpty ? "" : "\n\n") + list
    }

    private static func clock(_ t: Int) -> String {
        t >= 3600 ? String(format: "%d:%02d:%02d", t / 3600, t / 60 % 60, t % 60)
            : String(format: "%02d:%02d", t / 60, t % 60)
    }
}
