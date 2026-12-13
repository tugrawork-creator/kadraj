import Foundation

/// Project files outlive the version that wrote them: another Kadraj may know fewer or more settings, and files
/// get damaged. What is read through these helpers costs at most that one value, never the recording.
extension KeyedDecodingContainer {
    /// `fallback` when the value is missing or means nothing to this version (an unknown enum case, for example).
    func value<T: Decodable>(_ key: Key, or fallback: T) -> T {
        (try? decodeIfPresent(T.self, forKey: key)) ?? fallback
    }

    /// Numbers must also be sane: the editor turns them into whole pixels and percents, and `Int(_:)` crashes
    /// on absurd ones.
    func value(_ key: Key, or fallback: Double) -> Double {
        guard let number = try? decodeIfPresent(Double.self, forKey: key),
              (-1_000_000...1_000_000).contains(number) else { return fallback }
        return number
    }

    func value(_ key: Key, or fallback: Int) -> Int {
        guard let number = try? decodeIfPresent(Int.self, forKey: key),
              (-1_000_000...1_000_000).contains(number) else { return fallback }
        return number
    }

    /// The readable elements of an array; empty when there is no array at all.
    func elements<T: Decodable>(_ key: Key) -> [T] {
        if let all = try? decode([T].self, forKey: key) { return all }
        guard var list = try? nestedUnkeyedContainer(forKey: key) else { return [] }
        var readable: [T] = []
        while !list.isAtEnd {
            if let element = try? list.decode(T.self) {
                readable.append(element)
            } else if (try? list.decode(UnreadableElement.self)) == nil {
                break
            }
        }
        return readable
    }

    /// A time in a recording, seconds. Throws when no recording can have it: then the file is damaged.
    func seconds(_ key: Key) throws -> Double {
        let time = try decode(Double.self, forKey: key)
        guard (0...Project.longestDuration).contains(time) else {
            throw DecodingError.dataCorruptedError(forKey: key, in: self, debugDescription: "\(time) s")
        }
        return time < 1e-9 ? 0 : time   // the renderer divides by it
    }

    /// A number without which the rest means nothing. Throws when there is none that could be meant.
    func number(_ key: Key) throws -> Double {
        let number = try decode(Double.self, forKey: key)
        guard (-1_000_000...1_000_000).contains(number) else {
            throw DecodingError.dataCorruptedError(forKey: key, in: self, debugDescription: "\(number)")
        }
        return number
    }

    /// The name of a file in the project folder. Throws when it is a path, which could lead anywhere else.
    func fileName(_ key: Key, or fallback: String) throws -> String {
        let name = value(key, or: fallback)
        guard !name.contains("/") else {
            throw DecodingError.dataCorruptedError(forKey: key, in: self, debugDescription: name)
        }
        return name
    }
}

/// Takes any value, so that an array can be read on past an element that cannot be decoded.
private struct UnreadableElement: Decodable {
    init(from decoder: Decoder) {}
}
