import Foundation
import Observation

/// The text of a recording in its editor: has it written down in the background, takes care of its file, and knows
/// which of its words the video has right now.
@MainActor
@Observable
final class Transcription {
    /// Where somebody is in the text. The view that shows it comes and goes with its tab.
    struct Place {
        /// How far it is scrolled, points
        var offset: CGFloat = 0
        /// The item at the playhead
        var item: Int?
    }

    /// Seconds. Shorter parts that nobody has listened to are not worth a word.
    private static let shortest = 1.0

    private(set) var isRunning = false
    private(set) var stage = SpeechStage.preparing
    /// How much of this stage is done, 0 ... 1
    private(set) var progress = 0.0
    /// Who was asked last; nil: nobody yet
    private(set) var engine: SpeechEngine?
    /// What the user can do about the problem
    private(set) var cause = SpeechFailure.Cause.other
    /// They have gone to wiro.ai to pay in because of it.
    var isPaying = false
    /// For the user: what the last text is like, and what it has cost. nil: none has been made yet, or this was put away.
    var news: String?
    /// The words that are written anew right now; nil: none
    var correction: SpokenCorrection?
    private(set) var cleaning = SpokenCleaning()
    @ObservationIgnored var place = Place()

    /// Why the last attempt has led to nothing
    private var trouble: String?
    /// The key that it was made with
    private var used: WiroKey?

    @ObservationIgnored private weak var model: EditorViewModel?
    @ObservationIgnored private var task: Task<Void, Never>?
    /// The newest one, also after it was cancelled
    @ObservationIgnored private var last: Task<Void, Never>?
    /// How many have been started: news of an older one must not be taken for news of the newest.
    @ObservationIgnored private var orders = 0
    /// The text is not in the folder of the recording yet.
    @ObservationIgnored private var isUnsaved = false

    @ObservationIgnored private var seenText: SpokenText?
    @ObservationIgnored private var seenClips: [ClipSegment] = []
    @ObservationIgnored private var seenCorrections: [Correction] = []
    @ObservationIgnored private var knownKept: [Bool] = []
    @ObservationIgnored private var knownTexts: [String] = []
    @ObservationIgnored private var knownMissing: [Passage] = []

    init(_ model: EditorViewModel) {
        self.model = model
    }

    // MARK: - The text

    /// nil: nobody had it written down yet.
    var spoken: SpokenText? { model?.events.spoken }

    /// It was written down, but its file could not be opened. Another text would take its place: nobody shall pay for
    /// that.
    var isBusy: Bool { model?.events.isTextBusy == true }

    /// Something is being done that costs money: whoever closes the window or quits has to know that.
    var isPaidFor: Bool { isRunning && engine == .wiro && model?.isDeleted != true }

    /// For whoever stops it nevertheless
    static var risk: String { String(localized: "Wiro başlamış bir iş için yine de ücret alabilir.") }

    /// Whoever had the file may have finished.
    func reload() {
        guard isBusy, let model else { return }
        model.loadText()
        if spoken != nil { news = nil }
    }

    /// For each item of the text whether it is in the video
    var kept: [Bool] {
        look()
        return knownKept
    }

    /// What is shown for each word, with the corrections
    var texts: [String] {
        look()
        return knownTexts
    }

    /// Parts of the video that nobody has listened to: they had been cut out when the text was made.
    var missing: [Passage] {
        look()
        return knownMissing
    }

    /// All of this is read many times a second, but it only changes with the text, the clips and the corrections.
    private func look() {
        guard let model else { return }
        let text = model.events.spoken, clips = model.project.clips, corrections = model.project.corrections
        let isOther = text !== seenText
        if isOther || clips != seenClips {
            knownKept = text?.kept(clips) ?? []
            knownMissing = text.map { Self.missing(in: clips, $0) } ?? []
        }
        if isOther || corrections != seenCorrections { knownTexts = text?.texts(corrections) ?? [] }
        seenText = text
        seenClips = clips
        seenCorrections = corrections
    }

    private static func missing(in clips: [ClipSegment], _ text: SpokenText) -> [Passage] {
        Passage.without(Passage.of(clips), text.transcript.covered).filter { $0.length >= shortest }
    }

    // MARK: - Writing it down

    /// For the user: why the last attempt has led to nothing; nil if there is nothing to say. Another key may fare
    /// better.
    var problem: String? {
        engine == .wiro && used != WiroAccount.shared.known ? nil : trouble
    }

    /// Nothing happens if it is being done already, or if there is nothing to listen to.
    /// - language: "tr" ..., or "auto" (only for Wiro)
    /// - terms: names and words that are hard to guess, separated by commas
    /// - parts: what to listen to
    func start(engine: SpeechEngine, language: String, terms: String, parts: [Passage]) {
        guard let model, !isRunning, !isBusy, !model.isDeleted, model.project.hasMicAudio,
              let camera = model.project.camera else { return }
        let order = SpeechOrder(file: model.folder.appendingPathComponent(camera.file),
                                duration: model.project.duration, parts: parts, engine: engine,
                                language: language, terms: terms, isRest: spoken != nil && parts == missing)
        orders += 1
        let number = orders
        isRunning = true
        stage = .preparing
        progress = 0
        self.engine = engine
        used = nil
        trouble = nil
        cause = .other
        isPaying = false
        if engine == .wiro { WiroAccount.shared.notice = nil }
        let tell = { @Sendable (stage: SpeechStage, done: Double) in
            // The main queue keeps the order in which they come.
            DispatchQueue.main.async {
                MainActor.assumeIsolated { self.hear(stage, done, from: number) }
            }
        }
        // It keeps the editor: what has been paid for must not be lost because a window was closed.
        task = Task {
            do {
                let result: SpeechResult
                if engine == .wiro {
                    // The one that is connected now: another one may be when the text is there.
                    let key = try await WiroAccount.shared.key()
                    if number == orders { used = key }
                    result = try await Recognizer.run(order, key: key, progress: tell)
                    WiroAccount.shared.hasSent(key, mayDelete: result.mayDelete)
                } else {
                    result = try await Recognizer.run(order, progress: tell)
                }
                finish(result, of: order, from: number, for: model)
            } catch {
                fail(error, of: order, from: number)
            }
        }
        last = task
    }

    /// Waits a moment for what comes of the newest attempt, also if it was cancelled.
    func settle() async {
        guard let last else { return }
        _ = await RecWait.limited(to: 2) { await last.value }
    }

    /// Wiro is told to stop too, as soon as it can be reached.
    func cancel() {
        guard isRunning else { return }
        isRunning = false
        task?.cancel()
        task = nil
    }

    private func hear(_ stage: SpeechStage, _ done: Double, from number: Int) {
        guard isRunning, number == orders else { return }
        let part = done.isFinite ? min(max(done, 0), 1) : 0
        // Nobody sees less than a percent, and there may be hundreds of steps in a second.
        guard stage != self.stage || Int(part * 100) != Int(progress * 100) else { return }
        self.stage = stage
        progress = part
    }

    /// False if it was cancelled before, or another one has been started since then.
    private func end(_ number: Int) -> Bool {
        guard isRunning, number == orders else { return false }
        isRunning = false
        task = nil
        return true
    }

    private func finish(_ result: SpeechResult, of order: SpeechOrder, from number: Int, for model: EditorViewModel) {
        guard end(number) else {
            takeLate(result, of: order, for: model)
            return
        }
        if let failure = result.trouble {
            cause = failure.cause
            trouble = failure.message.isEmpty ? nil : failure.message
        }
        guard !result.transcript.words.isEmpty || order.isRest else {
            let nothing = model.project.screen.isFilm ? String(localized: "Bu videoda konuşma duyulmadı.")
                : String(localized: "Bu kayıtta konuşma duyulmadı. Doğru mikrofonla kaydettiğinden emin ol.")
            trouble = (trouble ?? nothing) + SpeechFormat.spent(result.cost)
                + SpeechFormat.leftovers(result.leftFiles, mayDelete: result.mayDelete)
            return
        }
        keep(result, by: order.engine)
    }

    /// It was too late to cancel it: nobody shall pay twice for the same text. But it does not take the place of one
    /// that is there. Whoever has changed their mind keeps that, and no undo could bring it back.
    private func takeLate(_ result: SpeechResult, of order: SpeechOrder, for model: EditorViewModel) {
        guard order.engine == .wiro else { return }
        // Two editors must not write into the same folder: it goes to the one that somebody looks at.
        let editor = model.openEditor
        if order.isRest || editor.speech.spoken == nil && !result.transcript.words.isEmpty {
            editor.speech.keep(result, by: .wiro)
        } else {
            WiroAccount.shared.hasGivenUp(cost: result.cost, hasLeftSound: result.leftFiles,
                                          mayDelete: result.mayDelete)
        }
    }

    private func keep(_ result: SpeechResult, by engine: SpeechEngine) {
        news = Self.sentence(about: result, by: engine)
        cleaning = SpokenCleaning()
        place = Place()
        isUnsaved = true
        model?.take(result.transcript)
    }

    private func fail(_ error: Error, of order: SpeechOrder, from number: Int) {
        let isWanted = end(number)
        if order.engine == .wiro { WiroAccount.shared.wasUsed() }
        guard isWanted, !(error is CancellationError) else { return }
        guard let failure = error as? SpeechFailure else {
            trouble = String(localized: "Konuşma yazıya dökülemedi.") + " " + error.localizedDescription
            return
        }
        cause = failure.cause
        trouble = failure.message + SpeechFormat.spent(failure.cost)
    }

    // MARK: What it was like

    private static func sentence(about result: SpeechResult, by engine: SpeechEngine) -> String {
        let hasWords = !result.transcript.words.isEmpty
        let news: String
        if let failure = result.trouble {
            // At Wiro everything behind the trouble is missing, this Mac goes on.
            let what = engine == .mac ? String(localized: "Kaydın bir bölümü yazıya dökülemedi.")
                : String(localized: "Kaydın sonu yazıya dökülemedi.")
            news = failure.message.isEmpty ? what : what + " " + failure.message
        } else if engine == .mac, hasWords {
            news = String(localized: "Konuşma yazıya döküldü. Yanlış duyulan bir söze çift tıklayıp düzeltebilirsin.")
        } else if hasWords {
            news = String(localized: "Konuşma yazıya döküldü.")
        } else {
            news = String(localized: "Eksik bölümlerde konuşma duyulmadı.")
        }
        return news + SpeechFormat.spent(result.cost)
            + SpeechFormat.leftovers(result.leftFiles, mayDelete: result.mayDelete)
    }

    // MARK: - Its file

    /// Writes the text into the folder of the recording, if it is new. It is never changed afterwards: what was heard
    /// wrongly is in the project.
    func save() throws {
        guard isUnsaved, let model, let spoken else { return }
        try spoken.transcript.save(to: model.folder.appendingPathComponent(Project.transcriptFileName))
        isUnsaved = false
    }
}
