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

    #if KADRAJ_TOOLS
    /// The tests have a recognition on this Mac that fails whenever they want it to.
    nonisolated(unsafe) static var testRecognition: (@Sendable (URL) async throws -> [HeardSentence])?
    #endif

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
            throw SpeechFailure(message: String(localized: "Bu kayıtta hiç ses duyulmuyor."))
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
            do {
                try await takeTurn { progress(.waiting, 0) }
                defer { isTaken.withLock { $0 = false } }
                let heard = try await transcribe(sound.files[i], order, wiro, &result) { stage, done in
                    progress(stage, (Double(i) + done) / count)
                }
                if language.isEmpty, heard.language.utf16.count >= 2 { language = heard.language.prefix(2).lowercased() }
                maker.add(heard.segments, from: tape)
            } catch {
                guard i > 0 else {
                    guard var failure = error as? SpeechFailure else { throw error }
                    failure.cost = result.cost
                    throw failure
                }
                // What was written down before has been paid for, also if somebody stops the rest. That stays missing
                // and can be asked for alone.
                result.trouble = reason(error)
                let done = sound.tapes[..<i].flatMap { $0.parts }
                covered = Passage.without(order.parts, Passage.without(order.parts, done))
                break
            }
        }
        result.transcript = maker.transcript(language: language, engine: SpeechEngine.wiro.rawValue, times: sound.times,
                                             parts: covered)
        return result
    }

    /// Why a part is missing
    private static func reason(_ error: Error) -> SpeechFailure {
        if let failure = error as? SpeechFailure { return failure }
        return SpeechFailure(message: error is CancellationError ? "" : error.localizedDescription)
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
        let heard: HeardText?
        do {
            heard = try await task.hasSucceeded ? fetch(task, wiro) : nil
        } catch {
            // What cannot be fetched or read stays there: it is paid for, and at wiro.ai it can still be read. But not if
            // nobody wants it any more.
            guard Task.isCancelled else { throw error }
            await wiro.giveUp(started)
            throw CancellationError()
        }
        let files = await wiro.delete(started, attempts: 5)
        if files != .deleted { result.leftFiles = true }
        if files != .left { result.mayDelete = files == .deleted }
        guard let heard else {
            let sentence = String(localized: "Wiro sesi yazıya dökemedi. Bunun için ücret alınmaz.")
            throw SpeechFailure(message: wiro.withReason(sentence, task.error))
        }
        return heard
    }

    /// The text that a run has made. It is paid for: whoever does not want to wait any more gets it nevertheless.
    private static func fetch(_ task: WiroTask, _ wiro: WiroClient) async throws -> HeardText {
        let work = SpeechWork.shared.finish { () async -> Result<HeardText, Error> in
            do {
                for made in task.files where made.name.lowercased().hasSuffix(".json") {
                    if let heard = HeardText(json: try await wiro.fetch(made.address)) { return .success(heard) }
                }
                return .failure(WiroClient.unreadable)
            } catch {
                return .failure(error)
            }
        }
        return try await work.value.get()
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
        // What macOS could not cope with, and why. It stays missing and can be asked for alone.
        var failed: [Passage] = [], trouble: Error?, inARow = 0
        for (tape, file) in zip(sound.tapes, sound.files) {
            progress(.recognizing, done / length)
            do {
                // After three in a row there is no hope for the others.
                if let trouble, inARow == 3 { throw trouble }
                let heard = try await recognize(file, locale, names)
                // Whoever is cancelled may have got only a part of what was said.
                try Task.checkCancellation()
                maker.add(heard, from: tape)
                inARow = 0
            } catch {
                try Task.checkCancellation()
                failed += tape.parts
                trouble = error
                inARow = min(inARow + 1, 3)
            }
            try? FileManager.default.removeItem(at: file)
            done += Double(tape.length)
        }
        if let trouble, maker.isEmpty { throw trouble }
        let transcript = maker.transcript(language: order.language, engine: SpeechEngine.mac.rawValue,
                                          times: sound.times, parts: Passage.without(order.parts, failed))
        return SpeechResult(transcript: transcript, trouble: trouble.map { reason($0) })
    }

    /// What fails without a reason mostly works a little later.
    private static func recognize(_ file: URL, _ locale: Locale, _ names: [String]) async throws -> [HeardSentence] {
        for pause in [0.5, 2, 8] {
            do {
                return try await recognizeOnce(file, locale, names)
            } catch {
                try Task.checkCancellation()
                try await Task.sleep(for: .seconds(pause * WiroClient.pace))
            }
        }
        return try await recognizeOnce(file, locale, names)
    }

    private static func recognizeOnce(_ file: URL, _ locale: Locale, _ names: [String]) async throws
        -> [HeardSentence] {
        #if KADRAJ_TOOLS
        if let testRecognition { return try await testRecognition(file) }
        #endif
        return try await AppleSpeech.recognize(file, locale, names: names)
    }
}
