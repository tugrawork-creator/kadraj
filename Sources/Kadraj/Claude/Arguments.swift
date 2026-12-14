import Foundation

/// Why a tool cannot do what it was asked for. Claude reads the message, which tells what can be done about it.
struct ToolProblem: Error {
    let message: String

    init(_ message: String) {
        self.message = message
    }
}

/// How far a tool is (0...1), and with what.
typealias ToolProgress = @Sendable (_ done: Double, _ what: String) -> Void

/// The fields that a tool is called with. Whatever is wrong with them is collected, so that all of it can be said at
/// once: whoever has made a mistake should not have to come back for each one.
final class Arguments {
    /// Shared by an object and everything in it.
    private final class Problems {
        var all: [String] = []
    }

    /// Times are often a little rounded (seconds).
    private static let behind = 1.0

    private let values: [String: Any]
    /// Where these fields are: "", "camera." or "keep[2]."
    private let place: String
    private let problems: Problems
    private var asked: Set<String> = []
    private var inner: [Arguments] = []

    convenience init(_ values: [String: Any]) {
        self.init(values, place: "", problems: Problems())
    }

    private init(_ values: [String: Any], place: String, problems: Problems) {
        self.values = values
        self.place = place
        self.problems = problems
    }

    func complain(_ name: String, _ problem: String) {
        var field = place + name
        while field.hasSuffix(".") { field.removeLast() }
        problems.all.append(field + ": " + problem)
    }

    /// Throws if anything was wrong, also a field that nobody knows.
    func check() throws {
        addUnknown()
        let all = problems.all
        guard !all.isEmpty else { return }
        var text = "This is not right, so nothing was done:"
        for problem in all.prefix(20) { text += "\n- " + problem }
        if all.count > 20 { text += "\n- and \(all.count - 20) more" }
        throw ToolProblem(text)
    }

    private func addUnknown() {
        for name in values.keys.sorted() where !asked.contains(name) { complain(name, "there is no such field") }
        for fields in inner { fields.addUnknown() }
    }

    // MARK: - One field

    private func find(_ name: String) -> Any? {
        asked.insert(name)
        guard let value = values[name], !(value is NSNull) else { return nil }
        return value
    }

    /// Lists, objects and numbers sometimes come as a text that contains them.
    private func find<T>(_ name: String, _ expected: String) -> T? {
        guard let value = find(name) else { return nil }
        if let wanted = value as? T { return wanted }
        if let text = value as? String, let json = try? JSONSerialization.jsonObject(with: Data(text.utf8)),
           let wanted = json as? T { return wanted }
        complain(name, "has to be " + expected)
        return nil
    }

    /// JSONSerialization makes the same class of numbers, true and false.
    private static func isFlag(_ number: NSNumber) -> Bool { CFGetTypeID(number) == CFBooleanGetTypeID() }

    private static func number(in value: Any) -> Double? {
        guard let number = value as? NSNumber, !isFlag(number) else { return nil }
        return number.doubleValue
    }

    func has(_ name: String) -> Bool {
        find(name) != nil
    }

    func text(_ name: String, isNeeded: Bool = false) -> String? {
        let value = find(name)
        let text = (value as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if value != nil, !(value is String) {
            complain(name, "has to be a text")
        } else if isNeeded, text.isEmpty {
            complain(name, "is missing")
        }
        return text.isEmpty ? nil : text
    }

    /// Nil if it is missing or not right.
    func number(_ name: String, _ least: Double, _ most: Double, isNeeded: Bool = false) -> Double? {
        guard let value = find(name) else {
            if isNeeded { complain(name, "is missing") }
            return nil
        }
        let written = (value as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let number = Self.number(in: value) ?? written.flatMap({ Double($0) }), number.isFinite else {
            complain(name, "has to be a number")
            return nil
        }
        guard number >= least - 1e-9, number <= most + 1e-9 else {
            let limits = "\(Self.say(least)) and \(Self.say(most))"
            complain(name, "is \(Self.say(number)), but has to be between \(limits)")
            return nil
        }
        return min(max(number, least), most)
    }

    /// A moment of the recording. One a little behind its end is the end.
    func time(_ name: String, _ duration: Double, isNeeded: Bool = false) -> Double? {
        guard let time = number(name, -Double.infinity, Double.infinity, isNeeded: isNeeded),
              isTime(name, time, duration) else { return nil }
        return min(time, duration)
    }

    private func isTime(_ name: String, _ time: Double, _ duration: Double) -> Bool {
        if time >= 0, time <= duration + Self.behind { return true }
        complain(name, Self.say(time) + " is not in the recording, which goes from 0 to " + Self.say(duration))
        return false
    }

    func whole(_ name: String, _ least: Int, _ most: Int) -> Int? {
        guard let value = number(name, Double(least), Double(most)) else { return nil }
        if value == value.rounded(.down) { return Int(value) }
        complain(name, "has to be a whole number")
        return nil
    }

    func flag(_ name: String) -> Bool? {
        guard let value = find(name) else { return nil }
        if let number = value as? NSNumber, Self.isFlag(number) { return number.boolValue }
        let written = (value as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if written == "true" { return true }
        if written == "false" { return false }
        complain(name, "has to be true or false")
        return nil
    }

    /// The number of the option that was chosen; nil if none was.
    func choice(_ name: String, _ options: [String]) -> Int? {
        guard let value = find(name) else { return nil }
        let given = Self.written(value)
        let plain = given.trimmingCharacters(in: .whitespacesAndNewlines)
            .replacingOccurrences(of: "_", with: " ").replacingOccurrences(of: "-", with: " ")
        if let number = options.firstIndex(where: { $0.caseInsensitiveCompare(plain) == .orderedSame }) { return number }
        complain(name, "is \"" + given + "\", but has to be one of: " + options.joined(separator: ", "))
        return nil
    }

    private static func written(_ value: Any) -> String {
        if let text = value as? String { return text }
        guard let number = value as? NSNumber else { return String(describing: value) }
        return isFlag(number) ? (number.boolValue ? "True" : "False") : number.stringValue
    }

    // MARK: - Several fields

    /// Nil if it is missing.
    func object(_ name: String) -> Arguments? {
        guard let fields: [String: Any] = find(name, "an object with fields") else { return nil }
        return add(fields, name)
    }

    private func add(_ fields: [String: Any], _ name: String) -> Arguments {
        let arguments = Arguments(fields, place: place + name + ".", problems: problems)
        inner.append(arguments)
        return arguments
    }

    /// Nil if it is missing.
    func objects(_ name: String) -> [Arguments]? {
        guard let items: [Any] = find(name, "a list") else { return nil }
        var list: [Arguments] = []
        for (i, item) in items.enumerated() {
            if let fields = item as? [String: Any] {
                list.append(add(fields, "\(name)[\(i)]"))
            } else {
                complain("\(name)[\(i)]", "has to be an object with fields")
            }
        }
        return list
    }

    /// Moments of the recording. Nil if it is missing.
    func times(_ name: String, _ duration: Double, _ longest: Int) -> [Double]? {
        // One alone is as good as a list of one.
        let items: [Any]
        if let one = find(name), Self.number(in: one) != nil {
            items = [one]
        } else if let list: [Any] = find(name, "a list of numbers") {
            items = list
        } else {
            return nil
        }
        var times: [Double] = []
        for item in items {
            if let time = Self.number(in: item) {
                if isTime(name, time, duration) { times.append(min(time, duration)) }
            } else {
                complain(name, "has to be a list of numbers")
            }
        }
        if items.count > longest {
            complain(name, "has \(items.count) entries, but may have \(longest) at most")
        }
        return times
    }

    /// A part of the recording: "from" and "to", seconds. Nil if it is not right.
    func part(_ duration: Double, _ shortest: Double) -> Passage? {
        let from = time("from", duration, isNeeded: true), to = time("to", duration, isNeeded: true)
        guard let start = from, let end = to else { return nil }
        if end - start >= min(shortest, duration) - 1e-9 { return Passage(start: start, end: end) }
        if end <= start {
            complain("to", "has to be later than from")
        } else {
            complain("to", "is only \(Self.say(end - start)) s behind from, at least \(Self.say(shortest)) s are needed")
        }
        return nil
    }

    /// An area in fractions: "left", "top", "right", "bottom". Nil if it is not right.
    func rectangle(_ smallest: Double) -> CropArea? {
        // All four, so that whatever is wrong with them is known at once.
        let edges = ["left", "top", "right", "bottom"].compactMap { number($0, 0, 1, isNeeded: true) }
        guard edges.count == 4 else { return nil }
        let left = edges[0], top = edges[1], right = edges[2], bottom = edges[3]
        if right - left >= smallest - 1e-9, bottom - top >= smallest - 1e-9 {
            return CropArea(x: left, y: top, width: right - left, height: bottom - top)
        }
        complain("", "right has to be larger than left and bottom larger than top, by " + Self.say(smallest) + " at least")
        return nil
    }

    /// As short as a number can be said: 12.35, 12.4, 12
    static func say(_ number: Double, _ digits: Int = 2) -> String {
        let scale = pow(10.0, Double(digits))
        let rounded = abs(number) < 1e15 ? (number * scale).rounded() / scale : number
        var text = String(format: "%.\(digits)f", rounded)
        if text.contains(".") {
            while text.hasSuffix("0") { text.removeLast() }
            if text.hasSuffix(".") { text.removeLast() }
        }
        return text == "-0" ? "0" : text
    }
}
