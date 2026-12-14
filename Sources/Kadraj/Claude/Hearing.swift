import Foundation

/// A moment that is louder than the rest.
struct Peak {
    /// SOURCE seconds
    var time: Double
    /// How much louder than usual (dB)
    var above: Double
}

struct Loudness {
    /// Half of what can be heard is louder than this (dB, 0 = as loud as possible).
    var usual: Double
    /// The loudest moments, in order; none if it is about as loud everywhere.
    var peaks: [Peak] = []

    /// There is nothing at all to be heard.
    static let silence = Loudness(usual: -Double.infinity)
    var isSilent: Bool { usual == -Double.infinity }
}

/// The loudness of a film in steps of `WordTimes.step` (mean squares), as soon as somebody has listened to it.
final class Listening: @unchecked Sendable {
    private let lock = NSLock()
    private var state: (isDone: Bool, power: [Float]?, progress: Double) = (isDone: false, power: nil, progress: 0)

    var isDone: Bool { current.isDone }
    /// nil: it cannot be heard, or not yet.
    var power: [Float]? { current.power }
    /// 0 ... 1
    var progress: Double { current.progress }

    private var current: (isDone: Bool, power: [Float]?, progress: Double) {
        lock.lock()
        defer { lock.unlock() }
        return state
    }

    fileprivate func advance(to progress: Double) {
        lock.lock()
        defer { lock.unlock() }
        state.progress = progress
    }

    fileprivate func finish(_ power: [Float]?) {
        lock.lock()
        defer { lock.unlock() }
        state.power = power
        state.isDone = true
    }
}

/// What can be heard in a recording without understanding it: when somebody speaks, and where it gets loud. That takes
/// a while if it is hours long, longer than others like to wait. So it goes on by itself, and what was heard once is
/// remembered. The same rules as on Windows (Hearing.cs).
final class Hearing: @unchecked Sendable {
    /// Most programs give up after a minute (seconds).
    private static let patience = 40.0
    /// For the loudest moments: the length of one field, how far a field looks around itself, and how far two moments
    /// are apart (seconds).
    private static let field = 0.25, around = 0.5, apart = 6.0
    /// From here on something is louder than usual (dB).
    private static let louder = 6.0
    /// Below this nothing can be heard (dB).
    private static let silence = -80.0
    private static let most = 12

    private let lock = NSLock()
    private var known: [String: Listening] = [:]
    private var tasks: [Task<Void, Never>] = []
    private var isStopped = false

    init() {}

    func stop() {
        lock.lock()
        defer { lock.unlock() }
        isStopped = true
        for task in tasks { task.cancel() }
    }

    /// Begins to listen to a film, unless that was done before.
    func begin(_ file: URL, duration: Double) -> Listening {
        // A version of a recording has the same films under another name.
        let facts = try? FileManager.default.attributesOfItem(atPath: file.path(percentEncoded: false))
        let size = (facts?[.size] as? NSNumber)?.int64Value ?? 0
        let changed = (facts?[.modificationDate] as? Date)?.timeIntervalSinceReferenceDate ?? 0
        let key = "\(size) \(changed) \(Arguments.say(duration, 3))"
        lock.lock()
        defer { lock.unlock() }
        if let listening = known[key] { return listening }
        let listening = Listening()
        known[key] = listening
        // With less priority than the answers: reading a long film keeps its thread busy all the time.
        let task = Task.detached(priority: .utility) {
            // Without an answer it cannot be heard.
            let sound = try? await SpeechSound(file, duration: duration, parts: [Passage(start: 0, end: duration)])
            let power = try? sound?.listen { listening.advance(to: $0) }
            listening.finish(power)
        }
        tasks.append(task)
        if isStopped { task.cancel() }
        return listening
    }

    /// Waits until all of them are done, but not for long.
    static func wait(for all: [Listening], _ progress: ToolProgress) async throws {
        let end = ProcessInfo.processInfo.systemUptime + patience
        while ProcessInfo.processInfo.systemUptime < end, all.contains(where: { !$0.isDone }) {
            try Task.checkCancellation()
            progress(all.map { $0.isDone ? 1 : $0.progress }.min() ?? 1, "Listening to the recording")
            try await Task.sleep(for: .milliseconds(20))
        }
    }

    /// Compares the moments of a part with the whole recording.
    static func measure(_ power: [Float], from: Double, to: Double) -> Loudness {
        let count = Int((field / WordTimes.step).rounded()), reach = Int((around / field).rounded())
        let fields = power.count / count
        var level = [Double](repeating: 0, count: fields)
        for i in 0..<fields {
            var sum = 0.0
            let first = max(0, i - reach) * count, end = min(fields, i + reach + 1) * count
            for k in first..<end { sum += Double(power[k]) }
            level[i] = 10 * log10(sum / Double(end - first) + 1e-12)
        }
        let heard = level.filter { $0 > silence }.sorted()
        if heard.isEmpty { return .silence }
        let usual = heard[heard.count / 2]

        func middle(_ i: Int) -> Double { (Double(i) + 0.5) * field }
        let loud = level.indices.filter { level[$0] >= usual + louder && middle($0) >= from && middle($0) <= to }
        var peaks: [Peak] = []
        for i in loud.sorted(by: { level[$0] > level[$1] }) {
            if peaks.count == most { break }
            let time = middle(i)
            if !peaks.contains(where: { abs($0.time - time) < apart }) {
                peaks.append(Peak(time: time, above: level[i] - usual))
            }
        }
        return Loudness(usual: usual, peaks: peaks.sorted { $0.time < $1.time })
    }
}
