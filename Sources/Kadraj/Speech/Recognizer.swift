import Foundation
import os

/// Writes down what is said in a recording, and finds out from the sound where its words really begin and end. With the
/// recognition at wiro.ai the same steps as on Windows (Recognizer.cs).
enum Recognizer {
    private static let model = "nvidia/nemotron-3-5-transcribe-30b-a4b"
    /// Steps. Wiro cuts off what is behind an hour. The tests have no recording like that.
    nonisolated(unsafe) static var longestTape = 700_000
    /// Steps. The recognition of macOS makes fewer mistakes in short pieces, but each of them takes it a second.
    private static let longestPiece = 4000, shortestPiece = 1200
    /// How loud speech should be, and how much louder it is made at most (dB).
    private static let loudness = -20.0, mostGain = 24.0
    /// Something is at Wiro right now.
    private static let isTaken = OSAllocatedUnfairLock(initialState: false)

    /// The languages that Wiro's model knows, as their two letters. Thai is missing: no times for its words.
    static let languages = [
        "ar", "bg", "bn", "cs", "da", "de", "el", "en", "es", "et", "fi", "fr", "he", "hi", "hr", "hu", "id", "it",
        "ja", "ko", "lt", "lv", "mr", "mt", "nl", "pl", "pt", "ro", "ru", "sk", "sl", "sv", "ta", "te", "tl", "tr",
        "uk", "vi", "zh",
    ]

    /// Can be called from anywhere, works in the background. Cancelled through its Task: then it throws
    /// CancellationError after it has told Wiro to stop; but what was ready and paid for by then comes back all the
    /// same. Everything else it throws is a SpeechFailure, or an error of the system.
    static func run(_ order: SpeechOrder,
                    progress: @escaping @Sendable (SpeechStage, Double) -> Void) async throws -> SpeechResult {
        switch order.engine {
        case .mac:
            return try await inFolder { try await listen(order, $0, progress) }
        case .wiro:
            let key = try await WiroAccount.shared.key()
            return try await run(order, key: key, progress: progress)
        }
    }

    /// Has it done by Wiro, with this key.
    static func run(_ order: SpeechOrder, key: WiroKey,
                    progress: @escaping @Sendable (SpeechStage, Double) -> Void) async throws -> SpeechResult {
        try await inFolder { try await send(order, WiroClient(key: key), $0, progress) }
    }

    /// The work gets a folder for its files, which disappears together with everything in it, and the Mac stays awake.
    private static func inFolder(_ work: @escaping @Sendable (URL) async throws -> SpeechResult) async throws
        -> SpeechResult {
        try await SpeechWork.shared.run { () async throws -> SpeechResult in
            cleanUp()
            let activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled],
                                                                 reason: "Yazıya dökülüyor…")
            defer { ProcessInfo.processInfo.endActivity(activity) }
            let folder = FileManager.default.temporaryDirectory.appendingPathComponent("Kadraj-" + UUID().uuidString)
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            defer { try? FileManager.default.removeItem(at: folder) }
            do {
                return try await work(folder)
            } catch is CancellationError {
                try Task.checkCancellation()
                // Nobody has cancelled it: the recognition of macOS sometimes gives up like this.
                throw SpeechFailure(message: String(localized: "Konuşma yazıya dökülemedi."))
            }
        }
    }

    /// What an earlier Kadraj has left behind because the power failed. Others may be at work right now.
    private static func cleanUp() {
        let files = FileManager.default, yesterday = Date(timeIntervalSinceNow: -86_400)
        let all = try? files.contentsOfDirectory(at: files.temporaryDirectory,
                                                 includingPropertiesForKeys: [.contentModificationDateKey])
        for folder in all ?? [] where folder.lastPathComponent.hasPrefix("Kadraj-") {
            guard UUID(uuidString: String(folder.lastPathComponent.dropFirst(7))) != nil,
                  let values = try? folder.resourceValues(forKeys: [.contentModificationDateKey]),
                  let changed = values.contentModificationDate, changed < yesterday else { continue }
            try? files.removeItem(at: folder)
        }
    }

    // MARK: The sound

    /// The sound as a recognition gets it
    private struct Sound {
        var times: WordTimes
        var tapes: [Tape]
        /// One for each tape
        var files: [URL]
    }

    /// The recording is needed only here: its folder may be moved while somebody listens to it. Nothing comes back if
    /// nobody speaks in the rest of a text: that is an answer, too.
    /// - type: of the files, "m4a" or "wav"
    /// - divide: makes the tapes out of a single one with everything, the power of the recording and its times
    private static func prepare(_ order: SpeechOrder, _ folder: URL, type: String, _ progress: (Double) -> Void,
                                divide: (Tape, [Float], WordTimes) -> [Tape]) async throws -> Sound {
        let recording = try await SpeechSound(order.file, duration: order.duration, parts: order.parts)
        let power = try recording.listen { progress($0 / 2) }
        let times = WordTimes(power: power, duration: order.duration)
        if times.isSilent {
            if order.isRest { return Sound(times: times, tapes: [], files: []) }
            throw SpeechFailure(message: String(localized: "Mikrofon kaydında ses yok."))
        }
        let gain = pow(10, min(max(loudness - times.speech, 0), mostGain) / 20)
        let tapes = divide(Tape(order.parts, steps: recording.steps), power, times)
        var files: [URL] = []
        for (i, tape) in tapes.enumerated() {
            let file = folder.appendingPathComponent("\(i).\(type)")
            try recording.write(tape, to: file, gain: gain) {
                progress(0.5 + (Double(i) + $0) / Double(tapes.count) / 2)
            }
            files.append(file)
        }
        return Sound(times: times, tapes: tapes, files: files)
    }

    // MARK: Wiro

    private static func send(_ order: SpeechOrder, _ wiro: WiroClient, _ folder: URL,
                             _ progress: @escaping @Sendable (SpeechStage, Double) -> Void) async throws
        -> SpeechResult {
        let sound = try await prepare(order, folder, type: "m4a", { progress(.preparing, $0) },
                                      divide: { all, power, _ in all.split(power, longest: longestTape) })
        let count = Double(sound.tapes.count)
        var result = SpeechResult(transcript: Transcript()), maker = TranscriptMaker(), covered = order.parts
        var language = order.language == "auto" ? "" : order.language
        for (i, tape) in sound.tapes.enumerated() {
            try await takeTurn { progress(.waiting, 0) }
            defer { isTaken.withLock { $0 = false } }
            do {
                let heard = try await transcribe(sound.files[i], order, wiro, &result) { stage, done in
                    progress(stage, (Double(i) + done) / count)
                }
                if language.isEmpty, heard.language.utf16.count >= 2 { language = heard.language.prefix(2).lowercased() }
                maker.add(heard.segments, from: tape)
            } catch let told as SpeechFailure {
                guard i > 0 else {
                    var failure = told
                    failure.cost = result.cost
                    throw failure
                }
                // What was written down before has been paid for. The rest stays missing and can be asked for alone.
                result.trouble = told
                let done = sound.tapes[..<i].flatMap { $0.parts }
                covered = Passage.without(order.parts, Passage.without(order.parts, done))
                break
            }
        }
        result.transcript = maker.transcript(language: language, engine: SpeechEngine.wiro.rawValue, times: sound.times,
                                             parts: covered)
        return result
    }

    /// Small accounts may have one run at a time. Whoever waits here does not send the whole sound only to be refused.
    private static func takeTurn(_ waiting: () -> Void) async throws {
        while !isFree() {
            waiting()
            try await Task.sleep(for: .milliseconds(200))
        }
    }

    /// Then it belongs to the one who has asked.
    private static func isFree() -> Bool {
        isTaken.withLock { (isTaken: inout Bool) -> Bool in
            defer { isTaken = true }
            return !isTaken
        }
    }

    /// Has one file written down. What it costs, and whether something stays there, is added to the result.
    private static func transcribe(_ file: URL, _ order: SpeechOrder, _ wiro: WiroClient, _ result: inout SpeechResult,
                                   _ progress: @escaping @Sendable (SpeechStage, Double) -> Void) async throws
        -> HeardText {
        progress(.sending, 0)
        // "verbatim": also "uh", so that it can be cut out.
        let body = try WiroBody.form([
            (name: "language", value: order.language), (name: "wording", value: "verbatim"),
            (name: "speakerLabels", value: "false"), (name: "contextTerms", value: shortened(order.terms)),
        ], file: file, as: "inputAudio")
        let started = try await wiro.run(model, body) { progress(.sending, $0) }
        try? FileManager.default.removeItem(at: file)
        progress(.waiting, 0)
        let task = try await wiro.finish(started) { progress($0.isWaiting ? .waiting : .recognizing, 0) }
        result.cost += task.cost
        var answer: Data?
        do {
            for made in task.files where task.hasSucceeded && made.name.lowercased().hasSuffix(".json") {
                answer = try await wiro.fetch(made.address)
            }
        } catch {
            // What is ready but cannot be fetched stays there: it is paid for, and at wiro.ai it can still be read.
            if !(error is SpeechFailure) { await wiro.giveUp(started) }
            throw error
        }
        let files = await wiro.delete(started, attempts: 3)
        if files != .deleted { result.leftFiles = true }
        if files != .left { result.mayDelete = files == .deleted }
        guard task.hasSucceeded else {
            let sentence = String(localized: "Wiro sesi yazıya dökemedi. Bunun için ücret alınmaz.")
            throw SpeechFailure(message: wiro.withReason(sentence, task.error))
        }
        guard let heard = answer.flatMap({ HeardText(json: $0) }) else { throw WiroClient.misunderstood }
        return heard
    }

    /// Wiro takes a thousand characters.
    private static func shortened(_ terms: String) -> String {
        let units = Transcript.clean(terms).units
        if units.count <= 1000 { return String(units: units) }
        let comma = units[..<1000].lastIndex(of: 0x2C) ?? 0
        return String(units: units[..<(comma > 0 ? comma : 1000)])
    }

    // MARK: This Mac

    private static func listen(_ order: SpeechOrder, _ folder: URL,
                               _ progress: @escaping @Sendable (SpeechStage, Double) -> Void) async throws
        -> SpeechResult {
        guard let locale = await AppleSpeech.locale(for: order.language) else {
            throw SpeechFailure(message: String(localized: "Bu Mac bu dili yazıya dökemiyor."))
        }
        let sound = try await prepare(order, folder, type: "wav", { progress(.preparing, $0) },
                                      divide: { all, power, times in
            all.split(power, longest: longestPiece, earliest: shortestPiece).filter { times.canHear($0) }
        })
        // Nobody has to wait for a language of which nothing can be heard.
        if !sound.tapes.isEmpty { try await AppleSpeech.install(locale) { progress(.installing, $0) } }
        let names = AppleSpeech.names(in: order.terms)
        let length = Double(sound.tapes.reduce(0) { $0 + $1.length })
        var maker = TranscriptMaker(), done = 0.0
        for (tape, file) in zip(sound.tapes, sound.files) {
            progress(.recognizing, done / length)
            let heard = try await recognize(file, locale, names)
            // Whoever is cancelled may have got only a part of what was said.
            try Task.checkCancellation()
            try? FileManager.default.removeItem(at: file)
            maker.add(heard, from: tape)
            done += Double(tape.length)
        }
        return SpeechResult(transcript: maker.transcript(language: order.language, engine: SpeechEngine.mac.rawValue,
                                                         times: sound.times, parts: order.parts))
    }

    /// What fails once without a reason mostly works the next time.
    private static func recognize(_ file: URL, _ locale: Locale, _ names: [String]) async throws -> [HeardSentence] {
        do {
            return try await AppleSpeech.recognize(file, locale, names: names)
        } catch {
            try Task.checkCancellation()
            return try await AppleSpeech.recognize(file, locale, names: names)
        }
    }
}
