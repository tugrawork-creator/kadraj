import Foundation

/// Who writes down what is said.
enum SpeechEngine: String, CaseIterable, Sendable {
    /// The recognition that is built into macOS: free, and the sound stays on this Mac.
    case mac
    /// NVIDIA's model at wiro.ai, with the user's own key.
    case wiro
}

/// What is being done at the moment.
enum SpeechStage: Int, Sendable { case preparing, installing, sending, waiting, recognizing }

/// What has to be written down.
struct SpeechOrder: Sendable {
    /// The film of the camera: the microphone is in it.
    var file: URL
    var duration: Double
    /// What may be heard. In order, not overlapping.
    var parts: [Passage]
    var engine: SpeechEngine
    /// "tr" ..., or "auto" (only for Wiro)
    var language: String
    /// Names and words that are hard to guess, separated by commas
    var terms: String
    /// Only what a text does not have yet is asked for: that nobody speaks there is an answer, too.
    var isRest = false
}

struct SpeechResult: Sendable {
    var transcript: Transcript
    /// US dollars; 0 for the recognition of this Mac
    var cost = 0.0
    /// The sound could not be deleted, so it stays at Wiro for a month.
    var leftFiles = false
    /// Whether the key may delete it; nil = that was not seen this time.
    var mayDelete: Bool?
    /// Why a part of a long recording is missing; nil = none is. Its message is empty if there is no reason to tell, or
    /// if it was stopped.
    var trouble: SpeechFailure?
}

/// Why something has led to nothing. The message is for the user.
struct SpeechFailure: LocalizedError, Sendable {
    /// What the user can do about it
    enum Cause: Sendable {
        /// Nothing in particular; trying again later may help.
        case other
        /// Another key is needed, or other rights for this one.
        case key
        /// The account needs more money.
        case balance
        /// Other runs of this account have to end first.
        case busy
    }

    var cause = Cause.other
    var message: String
    /// The key is right but not enough: its project wants requests that are signed with a secret.
    var needsSecret = false
    /// What was paid all the same, US dollars
    var cost = 0.0

    var errorDescription: String? { message }
}

/// What the user has chosen for the recognition; kept in UserDefaults.
enum SpeechSettings {
    private enum Key {
        static let engine = "speech.engine"
        static let terms = "speech.terms"
        static let wiroKeepsFiles = "wiro.keepsFiles"
        static func language(_ engine: SpeechEngine) -> String { "speech.language.\(engine.rawValue)" }
    }

    private static var defaults: UserDefaults { .standard }

    /// The recognition of this Mac until something else is chosen: it costs nothing.
    static var engine: SpeechEngine {
        get { defaults.string(forKey: Key.engine).flatMap { SpeechEngine(rawValue: $0) } ?? .mac }
        set { defaults.set(newValue.rawValue, forKey: Key.engine) }
    }

    /// "" = never chosen
    static func language(for engine: SpeechEngine) -> String {
        defaults.string(forKey: Key.language(engine)) ?? ""
    }

    static func setLanguage(_ language: String, for engine: SpeechEngine) {
        defaults.set(language, forKey: Key.language(engine))
    }

    static var terms: String {
        get { defaults.string(forKey: Key.terms) ?? "" }
        set { defaults.set(newValue, forKey: Key.terms) }
    }

    static var wiroKeepsFiles: Bool {
        get { defaults.bool(forKey: Key.wiroKeepsFiles) }
        set { defaults.set(newValue, forKey: Key.wiroKeepsFiles) }
    }
}

/// Money and times as people read them. The same as on Windows (Format.cs).
enum SpeechFormat {
    /// US dollars: "0,15 $" in Turkish, "$0.15" in English; what is less than a cent is said to be that.
    static func dollars(_ value: Double) -> String {
        if value > 0, value < 0.00995 { return String(localized: "1 sentten az") }
        return String(localized: "\(number(max(0, value), digits: 2)) $")
    }

    /// What something at Wiro has cost, as a sentence that follows another one; "" if it was nothing
    static func spent(_ cost: Double) -> String {
        cost > 0 ? " " + String(localized: "Wiro hesabından giden: \(dollars(cost)).") : ""
    }

    /// What stays at Wiro, as a sentence that follows another one; "" if the sound was deleted there
    /// - mayDelete: whether the key may do that; nil = nobody knows
    static func leftovers(_ hasLeftFiles: Bool, mayDelete: Bool?) -> String {
        if mayDelete == false {
            return " " + String(localized: """
                Bu anahtarın silme izni olmadığı için gönderilen ses Wiro'da bir ay kalacak.
                """)
        }
        guard hasLeftFiles else { return "" }
        return " " + String(localized: "Gönderilen ses Wiro'dan silinemedi, bir ay orada kalacak.")
    }

    /// How long something is, about: "birkaç saniye", "35 sn", "2 dk 10 sn", "1 sa 5 dk"
    static func roughly(_ seconds: Double) -> String {
        guard seconds >= 5 else { return String(localized: "birkaç saniye") }
        let total = whole(seconds.rounded(.toNearestOrEven))
        let h = total / 3600, m = total % 3600 / 60, s = total % 60
        if total < 60 { return String(localized: "\(total) sn") }
        if h > 0 { return String(localized: "\(h) sa \(m) dk") }
        return s == 0 ? String(localized: "\(m) dk") : String(localized: "\(m) dk \(s) sn")
    }

    /// A length: "4,2 sn", "1:05,3"
    static func length(_ seconds: Double) -> String {
        guard seconds >= 59.95 else { return String(localized: "\(number(max(0, seconds), digits: 1)) sn") }
        // Whole tenths, rounded down like a clock
        let tenths = Int(min(seconds * 10 + 1e-6, 3_599_999)), total = tenths / 10
        if total >= 3600 { return clock(Double(total)) }
        let comma = AppLanguage.locale.decimalSeparator ?? "."
        return String(format: "%d:%02d", total / 60, total % 60) + "\(comma)\(tenths % 10)"
    }

    /// "03:07" or "1:02:45"
    static func clock(_ seconds: Double) -> String {
        let total = whole(seconds), h = total / 3600, m = total % 3600 / 60, s = total % 60
        return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%02d:%02d", m, s)
    }

    private static func whole(_ seconds: Double) -> Int {
        seconds >= 0 ? Int(min(seconds, 359_999)) : 0
    }

    private static func number(_ value: Double, digits: Int) -> String {
        let scale = pow(10.0, Double(digits))
        // Half a cent counts as a whole one, also where a Double is a tiny bit less than it.
        let rounded = (value * scale + 1e-9).rounded() / scale
        return rounded.formatted(.number.precision(.fractionLength(digits)).grouping(.never).locale(AppLanguage.locale))
    }
}
