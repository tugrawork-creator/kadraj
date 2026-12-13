import Foundation

/// One word (or a few that belong together) that people say without meaning anything, and where they said it.
struct Filler: Hashable {
    /// The shortest way in which it was said
    var name: String
    /// The same for "ıı" and "ıııı"
    fileprivate var kind: Units
    /// A sound that is no word: nobody misses it. The others may have a meaning where they stand.
    var isSound: Bool
    /// The numbers of the first words
    var places: [Int]
    /// How many words it has
    var length: Int
}

/// Finds "uh" and "you know" in a text. The same lists and rules as on Windows (Fillers.cs). In languages that are not
/// listed only "hmm" is found: what sounds like nothing in one language is a word in another ("er" in German).
enum Fillers {
    private struct Rules {
        let sounds: NSRegularExpression?
        let names: [String]
        /// The words count only where commas set them apart.
        let areApart: Bool

        init(_ sounds: String, _ names: String, apart: Bool = false) {
            self.sounds = try? NSRegularExpression(pattern: "^(?:\(sounds)|h+m+|m{2,})$")
            self.names = names.split(separator: ",").map(String.init)
            areApart = apart
        }

        func isSound(_ word: Units) -> Bool {
            let text = String(units: word)
            return sounds?.firstMatch(in: text, range: NSRange(location: 0, length: word.count)) != nil
        }
    }

    private static let all: [String: Rules] = [
        "tr": Rules("ı+[hm]*|e{2,}[hm]*|e+m{2,}|h+ı+m+|ö{2,}", "şey,yani,işte,hani,falan,filan"),
        "en": Rules("u+h+m*|u+m+|e+r+m+",
                    "like,you know,i mean,so,well,right,actually,basically,literally", apart: true),
        "de": Rules("ä{2,}h*m*|ä+[hm]+|ö+h+m*|e+h+m+", "halt,quasi,sozusagen,irgendwie"),
        "fr": Rules("e+u+h+|h+e+u+|h+u+m+", "du coup,genre,en fait,voilà,bah,ben"),
        "es": Rules("e{2,}[hm]*|e+h+m*|e+m+", "este,o sea,pues,bueno,digamos"),
        "it": Rules("e{2,}h*m*|e+h+m+|u+h+m*", "cioè,tipo,praticamente,diciamo,insomma"),
        "pt": Rules("e+h+m+|ã+h*|h+ã+|h+u+m+", "tipo,né,então,assim"),
        "nl": Rules("e+h+m*|u+h+m*", "zeg maar,eigenlijk,gewoon"),
        "pl": Rules("y{2,}m*|y+m+|e{2,}|e+h+m+", "jakby,wiesz,w sensie"),
        "ru": Rules("э{2,}м*|э+м+|м{2,}|х+м+", "ну,типа,короче,вот,как бы"),
        "sv": Rules("e+h+m*|ö+h+m*", "liksom,typ,asså"),
        "da": Rules("ø+h+m*|e+h+m*", "ligesom,altså"),
        "nb": Rules("ø+h+m*|e+h+m*", "liksom,altså"),
        "fi": Rules("ö{2,}h*|ö+h+", "niinku,tota,tuota"),
    ]
    private static let others = Rules("h+m+", "")

    /// Somebody who says "bir şey" or "o şey" means something.
    private static let beforeThing = Set(["bir", "her", "hiçbir", "birçok", "çok", "bu", "şu", "o", "aynı", "başka", "tek",
                                          "öyle", "böyle", "şöyle", "ne", "hangi", "bazı", "iki"].map(\.units))
    private static let thing = "şey", huh = "huh".units, mm = "mm".units, hmm = "hmm".units,
                       millimetres = "мм".units

    /// The sounds first, each kind by how often it was said.
    /// - words: as they are shown
    /// - counts: which of them may be found, e.g. those that are in the video
    static func find(in words: [String], language: String, counts: [Bool]) -> [Filler] {
        let rules = all[language == "no" ? "nb" : language] ?? others
        let texts = words.map(\.units), plain = texts.map { Letters.plain($0, language) }
        var found: [Filler] = []

        func add(_ kind: Units, _ name: String, isSound: Bool, length: Int, at place: Int) {
            guard let i = found.firstIndex(where: { $0.kind == kind && $0.isSound == isSound }) else {
                found.append(Filler(name: name, kind: kind, isSound: isSound, places: [place], length: length))
                return
            }
            if name.utf16.count < found[i].name.utf16.count { found[i].name = name }
            found[i].places.append(place)
        }

        /// "I agree", "World War II" and "5 mm" mean something, whatever it sounds like.
        func isWord(_ i: Int) -> Bool {
            if Letters.core(texts[i]).allSatisfy(Letters.isCapital) { return true }
            guard plain[i] == mm || plain[i] == Self.millimetres, i > 0, let last = plain[i - 1].last else { return false }
            return Letters.isDigit(last)
        }

        for i in words.indices where counts[i] && rules.isSound(plain[i]) && !isWord(i) {
            // "uh huh" and "mm hmm" are answers.
            let next = i + 1 < words.count ? plain[i + 1] : [], before = i > 0 ? plain[i - 1] : []
            if next == huh || plain[i] == mm && next == hmm || before == mm && plain[i] == hmm { continue }
            add(kind(of: plain[i]), String(units: plain[i]), isSound: true, length: 1, at: i)
        }
        for name in rules.names {
            let parts = name.parts.map(\.units)
            guard parts.count <= words.count else { continue }
            for i in 0...(words.count - parts.count) {
                guard parts.indices.allSatisfy({ counts[i + $0] && plain[i + $0] == parts[$0] }) else { continue }
                if rules.areApart {
                    guard isMarked(texts[i + parts.count - 1]), i == 0 || isMarked(texts[i - 1]) else { continue }
                }
                if name == thing, i > 0, !isMarked(texts[i - 1]), beforeThing.contains(plain[i - 1]) { continue }
                add(name.units, name, isSound: false, length: parts.count, at: i)
            }
        }
        return found.filter(\.isSound).ordered { -Double($0.places.count) }
            + found.filter { !$0.isSound }.ordered { -Double($0.places.count) }
    }

    /// Every character once, however long it was said.
    private static func kind(of sound: Units) -> Units {
        sound.reduce(into: []) { if $0.last != $1 { $0.append($1) } }
    }

    private static let marks = Set(",;:.…?!–—-".utf16)

    /// It ends with a comma or something else that is no letter.
    private static func isMarked(_ word: Units) -> Bool { word.last.map(marks.contains) ?? false }
}
