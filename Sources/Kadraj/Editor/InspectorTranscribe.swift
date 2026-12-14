import SwiftUI

/// A language that can be written down, under its own name: whoever speaks it can read that.
struct InsLanguage: Identifiable, Hashable {
    /// Two letters, or "auto"
    let code: String
    let name: String

    var id: String { code }

    /// Wiro's model can also find out by itself which one it hears.
    static let atWiro: [InsLanguage] =
        [InsLanguage(code: "auto", name: String(localized: "Otomatik algıla"))] + InsLanguage.list(Recognizer.languages)

    /// The language of the app, or for those whom Kadraj speaks English to, the first one of their Mac
    static var likely: String {
        if AppLanguage.isTurkish { return "tr" }
        let first = Locale.preferredLanguages.first ?? "en"
        return Locale(identifier: first).language.languageCode?.identifier ?? "en"
    }

    /// The likely ones first: nobody wants to look for their own language among forty.
    static func list(_ codes: [String]) -> [InsLanguage] {
        var all: [InsLanguage] = []
        for code in codes {
            if let name = ownName(of: code) { all.append(InsLanguage(code: code, name: name)) }
        }
        all.sort { $0.name.localizedCompare($1.name) == .orderedAscending }
        for code in ["en", "tr"] {
            guard let place = all.firstIndex(where: { $0.code == code }) else { continue }
            let language = all.remove(at: place)
            all.insert(language, at: 0)
        }
        return all
    }

    /// "tr" -> "Türkçe"
    private static func ownName(of code: String) -> String? {
        let identifier = code == "tl" ? "fil" : code
        let locale = Locale(identifier: identifier)
        guard let name = locale.localizedString(forLanguageCode: identifier), !name.isEmpty else { return nil }
        return String(name.prefix(1)).uppercased(with: locale) + String(name.dropFirst())
    }
}

/// What comes before there is a text: who writes it down, in which language, what it costs and what leaves this Mac;
/// then how far it is.
struct InsTranscribePage: View {
    let viewModel: EditorViewModel
    let state: InsTextState
    @State private var chosen = SpeechSettings.engine
    @State private var terms = SpeechSettings.terms
    @FocusState private var isNaming: Bool

    private static let longestTerms = 1000

    var body: some View {
        VStack(spacing: 0) {
            InsScrollingPage {
                VStack(alignment: .leading, spacing: 18) { content }
            }
            // The price and the button can always be seen, however small the window is.
            if canBegin, engine == .mac || WiroAccount.shared.isConnected {
                Divider()
                order
            }
        }
    }

    private var speech: Transcription { viewModel.speech }
    private var hasText: Bool { speech.spoken != nil }
    private var canBegin: Bool { viewModel.project.hasMicAudio && !speech.isRunning && !speech.isBusy }
    private var isCompleting: Bool { state.completes(speech) }

    @ViewBuilder
    private var content: some View {
        if hasText {
            Button { state.leave(speech) } label: {
                Label("Metne Dön", systemImage: "chevron.left")
            }
            .buttonStyle(InsActionButtonStyle())
        }
        if !viewModel.project.hasMicAudio {
            InsNote(systemImage: "mic.slash", text: viewModel.project.screen.isFilm
                ? "Bu videoda Kadraj'ın açabildiği bir ses yok; yazıya dökülecek konuşma da yok."
                : "Bu kayıtta mikrofon sesi yok. Kadraj yalnızca mikrofona söylenenleri yazıya döker. Kaydederken bir mikrofon seçersen burada metnini görürsün.")
        } else if speech.isRunning {
            InsTranscribingSection(speech: speech)
        } else if speech.isBusy {
            busy
        } else {
            // The trouble with one of them is no reason against the other.
            if let problem = speech.problem, (speech.engine ?? engine) == engine {
                InsTrouble(message: problem, cause: speech.cause, isPaying: Bindable(speech).isPaying)
            }
            InsWiroNotice()
            if !hasText { intro }
            form
        }
    }

    private var intro: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text("Konuşman metne dönüşsün")
                .font(.system(size: 15, weight: .semibold))
            Text("Metinden bir cümleyi sildiğinde video da kesilir. Altyazı, .srt dosyası ve YouTube için başlık da bu metinden çıkar.")
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
        }
        .fixedSize(horizontal: false, vertical: true)
        .padding(.horizontal, 4)
    }

    /// Another text would take its place.
    private var busy: some View {
        VStack(alignment: .leading, spacing: 8) {
            InsNote(systemImage: "exclamationmark.triangle.fill",
                    text: "Bu kaydın metni var ama şu an açılamıyor. Yedekleme gibi başka bir program dosyayı kullanıyor olabilir.",
                    tint: .orange)
            Button { speech.reload() } label: {
                Label("Yeniden Dene", systemImage: "arrow.clockwise")
            }
            .buttonStyle(InsActionButtonStyle())
        }
    }

    // MARK: - What is wanted

    @ViewBuilder
    private var form: some View {
        InsSection("Konuşma", systemImage: "mic") {
            if !isCompleting {
                if state.macLanguages?.isEmpty != true { engineRow }
                languageRow
            }
            termsRow
        }
        if engine == .wiro { InsWiroSection() }
    }

    /// For what is missing in a text, whoever has written the rest. Without a recognition of its own this Mac leaves
    /// nothing to choose.
    private var engine: SpeechEngine {
        if isCompleting, let made = speech.spoken?.transcript.engine, let same = SpeechEngine(rawValue: made) {
            return same
        }
        return state.macLanguages?.isEmpty == true ? .wiro : chosen
    }

    private var engineRow: some View {
        VStack(alignment: .leading, spacing: 8) {
            InsSegmentedPicker("Konuşma", selection: engineChoice,
                               options: [(value: SpeechEngine.mac, label: String(localized: "Bu Mac")),
                                         (value: SpeechEngine.wiro, label: "Wiro")])
            InsFootnote(engine == .mac
                ? "Ücretsiz, ses bu Mac'ten çıkmaz. Wiro'dan daha çok kelimeyi yanlış duyar, “ııı” gibi sesleri yazmaz, Türkçede noktalama koymaz."
                : "Daha az yanlış duyar, “ııı” gibi sesleri de yazar, noktalama koyar. Ücretini kendi Wiro hesabından ödersin.")
        }
    }

    private var engineChoice: Binding<SpeechEngine> {
        Binding(
            get: { chosen },
            set: { newValue in
                chosen = newValue
                SpeechSettings.engine = newValue
            }
        )
    }

    // MARK: Language

    private var languageRow: some View {
        HStack(spacing: 8) {
            Text("Dil")
                .font(.system(size: 12))
            Spacer(minLength: 8)
            Picker("Dil", selection: languageChoice) {
                ForEach(known) { each in
                    Text(verbatim: each.name).tag(each.code)
                }
            }
            .pickerStyle(.menu)
            .labelsHidden()
            .fixedSize()
        }
    }

    /// Until this Mac has said what it knows there is only the wanted one, and nothing moves when the others come.
    private var known: [InsLanguage] {
        switch engine {
        case .mac: return state.macLanguages ?? InsLanguage.list([wanted])
        case .wiro: return InsLanguage.atWiro
        }
    }

    /// What was chosen for this text, whoever writes it down; then the language of the text that is there, whatever was
    /// chosen for another recording since. Only Wiro finds out by itself which one it hears.
    private var wanted: String {
        if let here = state.language, here != "auto" || engine == .wiro { return here }
        if let made = speech.spoken?.transcript.language, !made.isEmpty { return made }
        let saved = SpeechSettings.language(for: engine)
        return saved.isEmpty ? InsLanguage.likely : saved
    }

    /// The wanted one if it is known, or the best that there is instead of it.
    private var language: String {
        let codes = known.map(\.code)
        if codes.contains(wanted) { return wanted }
        if engine == .wiro { return "auto" }
        return codes.contains("en") ? "en" : codes.first ?? wanted
    }

    private var languageChoice: Binding<String> {
        Binding(
            get: { language },
            set: { newValue in
                state.language = newValue
                SpeechSettings.setLanguage(newValue, for: engine)
            }
        )
    }

    // MARK: Names

    private var termsRow: some View {
        VStack(alignment: .leading, spacing: 6) {
            InsCaption("Özel adlar")
            TextField("Özel adlar", text: $terms, prompt: Text("Örneğin: Kadraj, Ayşe, GitHub"))
                .textFieldStyle(.roundedBorder)
                .labelsHidden()
                .focused($isNaming)
                .onSubmit { isNaming = false }
                .onExitCommand { isNaming = false }
                .onChange(of: terms) {
                    if terms.count > Self.longestTerms { terms = String(terms.prefix(Self.longestTerms)) }
                    SpeechSettings.terms = names
                }
            InsFootnote("Kişi, ürün ve şirket adlarını virgülle ayırarak yaz; doğru yazılmalarına yardım eder.")
        }
    }

    private var names: String { terms.trimmingCharacters(in: .whitespacesAndNewlines) }

    // MARK: - The order

    private var parts: [Passage] { isCompleting ? speech.missing : Passage.of(viewModel.project.clips) }

    /// What it costs, what leaves this Mac, and the button.
    private var order: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(verbatim: price)
                .font(.system(size: 12))
                .fixedSize(horizontal: false, vertical: true)
            if engine == .mac {
                InsFootnote("Bu dilin dosyaları bu Mac'te yoksa bir kez Apple'dan indirilir.")
            } else {
                InsFootnote(verbatim: whatIsSent)
            }
            if hasText, !isCompleting {
                InsFootnote("Yeni metin şimdikinin yerine geçer. Kestiğin yerler kesik kalır. Düzeltmelerin de aynı söz yeniden duyulursa korunur.")
            }
            Button { begin() } label: {
                Label(isCompleting ? "Eksikleri Yazıya Dök" : "Yazıya Dök", systemImage: "captions.bubble")
            }
            .buttonStyle(InsActionButtonStyle(isMain: true))
            .disabled(engine == .mac && state.macLanguages == nil)
        }
        .padding(12)
    }

    private var price: String {
        let seconds: Double = parts.reduce(0) { $0 + $1.length }
        let length = SpeechFormat.roughly(seconds)
        // This Mac does it for nothing.
        guard engine == .wiro else {
            return isCompleting ? String(localized: "Eksik bölümler: \(length).")
                : String(localized: "Videodaki konuşma: \(length).")
        }
        let cost = SpeechFormat.dollars(TranscriptMaker.cost(of: parts))
        return isCompleting
            ? String(localized: "Eksik bölümler: \(length). Yaklaşık tutarı: \(cost), kendi Wiro hesabından.")
            : String(localized: "Videodaki konuşma: \(length). Yaklaşık tutarı: \(cost), kendi Wiro hesabından.")
    }

    private var whatIsSent: String {
        let sent = viewModel.project.screen.isFilm
            ? String(localized: "Wiro'ya yalnızca videoda kalan bölümlerin sesi ve yukarıdaki özel adlar gider; görüntü gitmez.")
            : String(localized: "Wiro'ya yalnızca videoda kalan bölümlerin mikrofon sesi ve yukarıdaki özel adlar gider; görüntü gitmez.")
        let afterwards = WiroAccount.shared.keepsFiles
            ? String(localized: "Anahtarının silme izni olmadığı için ses orada bir ay kalır.")
            : String(localized: "Metin gelince ses oradan silinir.")
        let all = sent + " " + afterwards
        return names.isEmpty ? all : all + " " + String(localized: "Yazdığın adlar Wiro'daki iş kaydında kalır.")
    }

    private func begin() {
        isNaming = false
        let spoken = isCompleting ? speech.spoken?.transcript.language ?? "" : language
        // It may have been chosen while the other one was to do it.
        if !isCompleting, state.language != nil { SpeechSettings.setLanguage(language, for: engine) }
        state.begin(viewModel, engine, language: spoken, terms: terms, parts: parts)
    }
}

// MARK: - While it is written down

private struct InsTranscribingSection: View {
    let speech: Transcription

    var body: some View {
        InsSection("Konuşma", systemImage: "mic") {
            InsWorkRow(title: title, done: done)
            InsFootnote("Bu sırada düzenlemeye devam edebilirsin. Uzun kayıtlar birkaç dakika sürer.")
            Button { speech.cancel() } label: {
                Label("Vazgeç", systemImage: "xmark")
            }
            .buttonStyle(InsActionButtonStyle())
        }
    }

    private var title: LocalizedStringResource {
        switch speech.stage {
        case .preparing: return "Ses hazırlanıyor…"
        case .installing: return "Dil dosyaları indiriliyor…"
        case .sending: return "Wiro'ya gönderiliyor…"
        case .waiting: return "Wiro'da sıra bekleniyor…"
        case .recognizing: return "Yazıya dökülüyor…"
        }
    }

    /// Wiro does not say how far it is.
    private var done: String {
        let isKnown: Bool
        switch speech.stage {
        case .preparing, .installing, .sending: isKnown = true
        case .waiting: isKnown = false
        case .recognizing: isKnown = speech.engine == .mac
        }
        guard isKnown, speech.progress.isFinite else { return "" }
        return AppLanguage.percent(Int((min(max(speech.progress, 0), 1) * 100).rounded(.down)))
    }
}
