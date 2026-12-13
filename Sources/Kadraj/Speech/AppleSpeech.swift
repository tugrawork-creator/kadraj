import AVFoundation
import CoreMedia
import Foundation
import os
import Speech

/// The recognition that is built into macOS: its dictation, because the newer `SpeechTranscriber` knows no Turkish.
enum AppleSpeech {
    /// A piece of the recognized text that has a time of its own: mostly a word with the space behind it.
    struct Piece {
        var text: String
        /// Seconds from the beginning of the sound
        var start: Double?
        var end: Double?
    }

    // MARK: Languages

    /// The languages that this Mac can write down, as their two letters, sorted; empty = it has no recognition.
    static func languages() async -> [String] {
        let codes = await DictationTranscriber.supportedLocales.map { code(of: $0) }
        return Set(codes.filter { $0.utf16.count == 2 }).sorted()
    }

    /// "tr"; Cantonese is a language of its own here: "yue".
    private static func code(of locale: Locale) -> String {
        String(locale.identifier(.bcp47).prefix(while: { $0 != "-" })).lowercased()
    }

    /// The same language is spoken in several regions: the user's own one comes first, then the one where most people
    /// speak it. nil: this Mac does not know the language.
    static func locale(for language: String) async -> Locale? {
        let all = await DictationTranscriber.supportedLocales.filter { code(of: $0) == language }
            .sorted { $0.identifier(.bcp47) < $1.identifier(.bcp47) }
        // "en" -> "en-Latn-US"
        let likely = Locale.Language(identifier: language).maximalIdentifier
            .split(whereSeparator: { $0 == "-" || $0 == "_" }).last
        for region in [Locale.current.region?.identifier, likely.map { String($0) }] {
            if let region, let found = all.first(where: { $0.region?.identifier == region }) { return found }
        }
        return all.first
    }

    private static func module(for locale: Locale) -> DictationTranscriber {
        DictationTranscriber(locale: locale, contentHints: [], transcriptionOptions: [.punctuation],
                             reportingOptions: [], attributeOptions: [.audioTimeRange])
    }

    // MARK: The files of a language

    /// macOS fetches what it needs for a language once, for all programs.
    /// - progress: 0 ... 1; only called if something has to be fetched
    static func install(_ locale: Locale, _ progress: (Double) -> Void) async throws {
        let name = locale.identifier(.bcp47)
        let isThere = await DictationTranscriber.installedLocales.contains(where: { $0.identifier(.bcp47) == name })
        if !isThere { progress(0) }
        let modules: [any SpeechModule] = [module(for: locale)]
        do {
            await makeRoom(for: name)
            // There can be a request although nothing is missing: it tells macOS that Kadraj needs this language.
            if let request = try await AssetInventory.assetInstallationRequest(supporting: modules) {
                try await download(request) { if !isThere { progress($0) } }
            }
        } catch {
            try Task.checkCancellation()
            if !isThere { throw notInstalled(error) }
        }
        // The first attempt has failed, macOS will try it again some time.
        if !isThere, await AssetInventory.status(forModules: modules) == .downloading { throw notInstalled() }
    }

    /// - reason: macOS may know better: perhaps the disk is full.
    private static func notInstalled(_ reason: Error? = nil) -> SpeechFailure {
        let sentence = String(localized: """
            Dil dosyaları indirilemedi. İnternet bağlantını kontrol edip yeniden dene.
            """)
        guard let reason else { return SpeechFailure(message: sentence) }
        return SpeechFailure(message: sentence + " " + reason.localizedDescription)
    }

    /// A program may reserve only a few languages; asking for one more fails.
    private static func makeRoom(for name: String) async {
        let reserved = await AssetInventory.reservedLocales
        guard reserved.count >= AssetInventory.maximumReservedLocales, let first = reserved.first,
              !reserved.contains(where: { $0.identifier(.bcp47) == name }) else { return }
        await AssetInventory.release(reservedLocale: first)
    }

    /// Nobody waits for a download that was cancelled.
    private static func download(_ request: AssetInstallationRequest, _ progress: (Double) -> Void) async throws {
        let isOver = OSAllocatedUnfairLock(initialState: false)
        let work = Task { () async throws -> Void in
            defer { isOver.withLock { $0 = true } }
            try await request.downloadAndInstall()
        }
        do {
            while !isOver.withLock({ $0 }) {
                progress(min(max(request.progress.fractionCompleted, 0), 1))
                try await Task.sleep(for: .milliseconds(200))
            }
        } catch {
            request.progress.cancel()
            work.cancel()
            throw error
        }
        try await work.value
    }

    // MARK: Recognizing

    /// Names that are hard to guess: "Kadraj, Ayşe Yılmaz". Long ones and long lists only do harm.
    static func names(in terms: String) -> [String] {
        let names = terms.components(separatedBy: ",").map { Transcript.clean($0) }
        return Array(names.filter { (1...5).contains($0.parts.count) }.prefix(100))
    }

    /// Writes down a short sound file.
    static func recognize(_ file: URL, _ locale: Locale, names: [String]) async throws -> [HeardSentence] {
        let sound = try AVAudioFile(forReading: file)
        // With an empty file it would never come to an end.
        guard sound.length > 0 else { return [] }
        let transcriber = module(for: locale)
        let analyzer = SpeechAnalyzer(modules: [transcriber])
        if !names.isEmpty {
            let context = AnalysisContext()
            context.contextualStrings[.general] = names
            // They are only a help.
            try? await analyzer.setContext(context)
        }
        let reader = Task { () async throws -> [[Piece]] in
            var all: [[Piece]] = []
            for try await result in transcriber.results { all.append(pieces(of: result.text)) }
            return all
        }
        do {
            try await withTaskCancellationHandler {
                let end = try await analyzer.analyzeSequence(from: sound)
                if let end {
                    try await analyzer.finalizeAndFinish(through: end)
                } else {
                    await analyzer.cancelAndFinishNow()
                }
            } onCancel: {
                // Without this it would go on for a long time.
                Task { await analyzer.cancelAndFinishNow() }
            }
            let all = try await reader.value
            return sentences(of: all, language: code(of: locale))
        } catch {
            reader.cancel()
            await analyzer.cancelAndFinishNow()
            throw error
        }
    }

    private static func pieces(of text: AttributedString) -> [Piece] {
        var pieces: [Piece] = []
        for run in text.runs {
            let range = run.audioTimeRange
            pieces.append(Piece(text: String(text[run.range].characters), start: seconds(range?.start),
                                end: seconds(range?.end)))
        }
        return pieces
    }

    private static func seconds(_ time: CMTime?) -> Double? {
        guard let seconds = time?.seconds, seconds.isFinite else { return nil }
        return seconds
    }

    // MARK: Words and sentences

    /// These belong to the word before them, also if they come on their own and without a time.
    private static let marks: Set<Character> = [
        ".", ",", ";", ":", "!", "?", "…", "。", "、", "，", "．", "！", "？", "；", "：",
    ]
    private static let sentenceEnds: Set<Character> = [".", "?", "!", "…", "。", "．", "？", "！"]
    /// They may stand behind the end of a sentence.
    private static let closing: Set<Character> = ["\"", "'", "”", "’", "»", ")", "]", "」", "』", "）"]
    /// Seconds. In most languages there is no punctuation, so a pause divides the text, too.
    private static let pause = 0.6

    /// - results: the pieces of each result, one behind the other
    static func sentences(of results: [[Piece]], language: String) -> [HeardSentence] {
        var sentences: [HeardSentence] = []
        for word in words(of: results, language: language) {
            let before = sentences.last?.words.last
            if let before, !isEnd(before, next: word) {
                sentences[sentences.count - 1].words.append(word)
            } else {
                sentences.append(HeardSentence(start: before?.end, words: [word]))
            }
        }
        return sentences
    }

    private static func isEnd(_ word: HeardWord, next: HeardWord) -> Bool {
        if let end = word.end, let start = next.start, start - end >= pause { return true }
        let text = word.text
        guard let last = text.lastIndex(where: { !closing.contains($0) }), sentenceEnds.contains(text[last])
        else { return false }
        // "3. bölüm" goes on.
        return text[last] != "." || text[..<last].last?.isNumber != true
    }

    /// A word may have been divided ("kadraj", "lı "): pieces without a space between them are one.
    private static func words(of results: [[Piece]], language: String) -> [HeardWord] {
        let hasSpaces = !["ja", "zh", "yue", "th"].contains(language)
        var all: [HeardWord] = []
        for pieces in results {
            var isOpen = false
            for piece in pieces {
                let goesOn = isOpen && piece.text.first?.isWhitespace == false
                isOpen = hasSpaces && piece.text.last?.isWhitespace == false
                for (i, word) in divided(piece).enumerated() {
                    let isMark = word.text.allSatisfy { marks.contains($0) }
                    if isMark || goesOn && i == 0, let last = all.last {
                        // Nobody says a mark: it does not make its word longer.
                        all[all.count - 1] = HeardWord(text: last.text + word.text, start: last.start ?? word.start,
                                                       end: isMark ? last.end : word.end ?? last.end)
                    } else if !isMark {
                        all.append(word)
                    }
                }
            }
        }
        return all
    }

    /// If there are several words in a piece, the longer ones get more of its time.
    private static func divided(_ piece: Piece) -> [HeardWord] {
        let parts = piece.text.split(whereSeparator: { $0.isWhitespace })
        let all = Double(parts.reduce(0) { $0 + $1.utf16.count })
        var words: [HeardWord] = [], at = 0.0
        for part in parts {
            var word = HeardWord(text: String(part))
            let next = at + Double(part.utf16.count)
            if let start = piece.start, let end = piece.end {
                word.start = start + (end - start) * at / all
                word.end = start + (end - start) * next / all
            }
            words.append(word)
            at = next
        }
        return words
    }
}

extension WordTimes {
    /// Whether there can be a word on this tape. Out of silence the recognition makes words that nobody has said.
    func canHear(_ tape: Tape) -> Bool {
        tape.pieces.contains(where: { piece in
            let start = Double(piece.start) * Self.step, end = start + Double(piece.count) * Self.step
            let middle = (start + end) / 2
            // `arrange` looks for the sound of a word up to 0.3 s beside it.
            let word = SpokenWord(text: "-", start: min(start + 0.3, middle), end: max(end - 0.3, middle))
            return !arrange([word]).isEmpty
        })
    }
}
