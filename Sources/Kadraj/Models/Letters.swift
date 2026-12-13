import Foundation

/// A text as Windows counts it. Both versions of Kadraj have to divide a text at the same places, also in the middle of
/// what Swift takes for one character.
typealias Units = [UInt16]

extension String {
    var units: Units { Array(utf16) }

    init(units: some Collection<UInt16>) { self.init(decoding: units, as: UTF16.self) }

    /// The parts between spaces
    var parts: [String] { utf16.split(separator: 0x20).map { String(units: $0) } }
}

/// What a character is, by rules of our own: Windows and macOS do not agree about every character, and a Turkish "I" is
/// another letter than an English one. Both versions of Kadraj have to find the same words in a text and divide it into
/// the same subtitles. The same as Letters.cs.
enum Letters {
    /// Marks of other scripts than ours, in the area where everything else counts as a letter: Greek, Armenian, Arabic
    /// and Indian ones.
    private static let marks: Set<UInt16> = [0x37E, 0x387, 0x55D, 0x589, 0x60C, 0x61B, 0x61F, 0x6D4, 0x964, 0x965]

    /// A letter or a digit: what a word is made of. Everything else only stands around words.
    static func isLetter(_ c: UInt16) -> Bool {
        if c < 0x80 { return isDigit(c) || (0x41...0x5A).contains(c) || (0x61...0x7A).contains(c) }
        if c < 0x370 { return (0xC0...0x24F).contains(c) && c != 0xD7 && c != 0xF7 }
        switch c {
        case 0x2000...0x206F, 0x3000...0x303F, 0xFF00...0xFF0F, 0xFF1A...0xFF20, 0xFF3B...0xFF40, 0xFF5B...0xFF65:
            return false
        default:
            return !marks.contains(c)
        }
    }

    static func isDigit(_ c: UInt16) -> Bool { (0x30...0x39).contains(c) }

    /// Latin, Greek and Cyrillic; other scripts have no capital letters.
    static func isCapital(_ c: UInt16) -> Bool {
        small(c) != c && c != 0xE2 && c != 0xEE && c != 0xFB
    }

    /// The small letter. A circumflex is left out: hardly anybody writes "kâğıt" with it.
    private static func small(_ c: UInt16) -> UInt16 {
        if c < 0xC0 { return (0x41...0x5A).contains(c) ? c + 32 : c }
        switch c {
        case 0xC2, 0xE2: return 0x61            // Â â
        case 0xCE, 0xEE, 0x130: return 0x69     // Î î İ
        case 0xDB, 0xFB: return 0x75            // Û û
        case 0x178: return 0xFF                 // Ÿ
        case 0x386: return 0x3AC                // Greek capitals with an accent
        case 0x38C: return 0x3CC
        case 0x38E: return 0x3CD
        case 0x38F: return 0x3CE
        default: break
        }
        if c <= 0xDE { return c == 0xD7 ? c : c + 32 }
        if c < 0x100 || c > 0x42F { return c }
        if c <= 0x137 || (0x14A...0x177).contains(c) { return c % 2 == 0 ? c + 1 : c }
        if (0x139...0x148).contains(c) || (0x179...0x17E).contains(c) { return c % 2 == 1 ? c + 1 : c }
        if (0x388...0x38A).contains(c) { return c + 37 }
        if (0x391...0x3AB).contains(c) { return c + 32 }
        return c >= 0x410 ? c + 32 : c >= 0x400 ? c + 80 : c
    }

    /// The capital letter; the character itself if it has none, like ß.
    private static func large(_ c: UInt16, isTurkish: Bool) -> UInt16 {
        if c < 0xE0 { return c == 0x69 && isTurkish ? 0x130 : (0x61...0x7A).contains(c) ? c - 32 : c }
        switch c {
        case 0x131: return 0x49                 // ı
        case 0xFF: return 0x178
        case 0x3AC: return 0x386
        case 0x3CC: return 0x38C
        case 0x3CD: return 0x38E
        case 0x3CE: return 0x38F
        default: break
        }
        if c < 0x100 { return c == 0xF7 ? c : c - 32 }
        if c > 0x45F { return c }
        if c <= 0x137 || (0x14A...0x177).contains(c) { return c % 2 == 1 ? c - 1 : c }
        if (0x139...0x148).contains(c) || (0x179...0x17E).contains(c) { return c % 2 == 0 ? c - 1 : c }
        if (0x3AD...0x3AF).contains(c) { return c - 37 }
        if (0x3B1...0x3CB).contains(c) { return c == 0x3C2 ? c : c - 32 }
        return c >= 0x450 ? c - 80 : c >= 0x430 ? c - 32 : c
    }

    /// "I" is the capital letter of "ı".
    private static func hasTwoI(_ language: String) -> Bool { language == "tr" || language == "az" }

    /// The word as it is written at the beginning of a sentence. Names like "iPhone" stay as they are.
    static func capitalized(_ word: String, _ language: String) -> String {
        var units = word.units
        guard !units.contains(where: isCapital), let first = units.firstIndex(where: isLetter) else { return word }
        units[first] = large(units[first], isTurkish: hasTwoI(language))
        return String(units: units)
    }

    /// The text without what stands around it: quotation marks, commas ...
    static func core(_ text: Units) -> Units {
        guard let start = text.firstIndex(where: isLetter), let end = text.lastIndex(where: isLetter) else { return [] }
        return Array(text[start...end])
    }

    /// For comparing words: only the core, in small letters. What has no letters at all stays as it is.
    static func plain(_ word: Units, _ language: String) -> Units {
        let core = Self.core(word)
        guard !core.isEmpty else { return word }
        let isTurkish = hasTwoI(language)
        // ’ is written as ' too.
        return core.map { $0 == 0x49 && isTurkish ? 0x131 : $0 == 0x2019 ? 0x27 : small($0) }
    }

    static func startsWithCapital(_ text: Units) -> Bool {
        text.first(where: isLetter).map(isCapital) ?? false
    }

    // MARK: Writing without spaces

    /// Whether the language is written from the right to the left.
    static func isFromRight(_ language: String) -> Bool { ["ar", "he", "ur", "fa"].contains(language) }

    /// Chinese, Japanese and Korean characters need twice the room of ours.
    private static func isWide(_ c: UInt16) -> Bool {
        switch c {
        case 0x1100...0x115F, 0x2E80...0xA4CF, 0xAC00...0xD7A3, 0xF900...0xFAFF, 0xFE30...0xFE6F, 0xFF00...0xFF60,
             0xFFE0...0xFFE6:
            return true
        default:
            return false
        }
    }

    /// How much room a text needs, in characters.
    static func width(_ text: Units) -> Int { text.reduce(0) { $0 + (isWide($1) ? 2 : 1) } }

    /// Chinese, Japanese, Thai and Lao have no spaces between words.
    private static func isDense(_ c: UInt16) -> Bool {
        switch c {
        case 0x0E00...0x0EFF, 0x3000...0x30FF, 0x3400...0x9FFF, 0xF900...0xFAFF, 0xFF00...0xFFEF: return true
        default: return false
        }
    }

    static func hasSpace(between left: String, and right: String) -> Bool {
        guard let last = left.utf16.last, let first = right.utf16.first else { return true }
        return !(isDense(last) && isDense(first))
    }
}
