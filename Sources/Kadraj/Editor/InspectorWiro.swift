import SwiftUI
import AppKit

/// The account of the user at wiro.ai: how to get a key and where it goes; once it is there, that it is. Kadraj has no
/// account of its own there. Nothing is sent because this is shown, only when a button is pressed.
struct InsWiroSection: View {
    @State private var key = ""
    @State private var secret = ""
    /// The key is right, but its project also wants a secret.
    @State private var needsSecret = false
    @State private var refusal: String? = nil
    @State private var trial: Task<Void, Never>? = nil

    var body: some View {
        InsSection("Wiro hesabın", systemImage: "globe") {
            if WiroAccount.shared.isConnected {
                connected
            } else {
                steps
            }
        }
        .onDisappear { trial?.cancel() }
    }

    @ViewBuilder
    private var connected: some View {
        HStack(spacing: 6) {
            Image(systemName: "checkmark.circle.fill")
                .foregroundStyle(.green)
            Text("Bağlı")
            Spacer(minLength: 8)
            if let balance = WiroAccount.shared.balance {
                Text("Bakiye: \(SpeechFormat.dollars(balance))")
                    .monospacedDigit()
                    .foregroundStyle(.secondary)
            }
        }
        .font(.system(size: 12))
        Button { insDisconnect() } label: {
            Label("Bağlantıyı Kaldır", systemImage: "rectangle.portrait.and.arrow.right")
        }
        .buttonStyle(InsActionButtonStyle())
        .help("Anahtarı bu Mac'ten siler. Wiro hesabın ve projen olduğu gibi kalır.")
    }

    // MARK: How to get a key

    @ViewBuilder
    private var steps: some View {
        Text("Bu işi wiro.ai yapar ve ücretini senin Wiro hesabından alır. Kadraj ücretsizdir, araya girip para almaz.")
            .font(.system(size: 12))
            .foregroundStyle(.secondary)
            .fixedSize(horizontal: false, vertical: true)
        step("1. Proje Aç",
             note: "Proje açarken “API Key Only (Simple)” ve “Full Access” seçeneklerini işaretle.",
             page: WiroAccount.newProject)
        step("2. Bakiye Ekle",
             note: "Wiro'ya şu an en az 20 $ yüklenebiliyor. Bir saatlik konuşma yaklaşık 0,15 $ tutar.",
             page: WiroAccount.deposit)
        VStack(alignment: .leading, spacing: 6) {
            InsCaption("3. Projenin API anahtarını buraya yapıştır")
            fields
            Button { connect() } label: {
                Text(trial == nil ? "Bağla" : "Deneniyor…")
            }
            .buttonStyle(InsActionButtonStyle(isMain: true))
            .disabled(trial != nil)
            if let refusal {
                InsNote(systemImage: "exclamationmark.triangle.fill", verbatim: refusal, tint: .orange)
            }
            InsFootnote("Anahtar bu Mac'te, Anahtar Zinciri'nde durur ve yalnızca Wiro'ya gönderilir.")
        }
    }

    private func step(_ title: LocalizedStringResource, note: LocalizedStringResource, page: URL) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Button { insBrowse(page) } label: {
                Label(String(localized: title), systemImage: "globe")
            }
            .buttonStyle(InsActionButtonStyle())
            InsFootnote(note)
        }
    }

    private var fields: some View {
        Group {
            SecureField("API anahtarı", text: $key, prompt: Text("API anahtarını yapıştır"))
            if needsSecret {
                SecureField(text: $secret, prompt: Text(verbatim: "API Secret")) { Text(verbatim: "API Secret") }
            }
        }
        .textFieldStyle(.roundedBorder)
        .labelsHidden()
        .onSubmit { connect() }
    }

    /// Asks Wiro whether the key is good, which costs nothing.
    private func connect() {
        guard trial == nil else { return }
        refusal = nil
        trial = Task {
            do {
                try await WiroAccount.shared.connect(key: key, secret: needsSecret ? secret : "")
                key = ""
                secret = ""
                needsSecret = false
            } catch is CancellationError {
                // The page was left.
            } catch let failure as SpeechFailure {
                refusal = failure.message
                if failure.needsSecret { needsSecret = true }
            } catch {
                refusal = String(localized: "Wiro'ya bağlanılamadı.") + " " + error.localizedDescription
            }
            trial = nil
        }
    }
}

// MARK: - For every page that has something done

/// Why the last attempt has led to nothing, and what can be done if it was about money.
struct InsTrouble: View {
    let message: String
    let cause: SpeechFailure.Cause
    /// The user has gone to wiro.ai from here. It is kept together with the problem: this view goes whenever something
    /// else is shown.
    @Binding var isPaying: Bool

    var body: some View {
        if !isSettled {
            VStack(spacing: 8) {
                InsNote(systemImage: "exclamationmark.triangle.fill", verbatim: message, tint: .orange)
                if cause == .balance {
                    Button {
                        isPaying = true
                        insBrowse(WiroAccount.deposit)
                    } label: {
                        Label("Bakiye Ekle", systemImage: "globe")
                    }
                    .buttonStyle(InsActionButtonStyle())
                }
            }
            // Whoever comes back from paying in wants to see it.
            .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
                if isPaying { WiroAccount.shared.wasUsed() }
            }
        }
    }

    private var isSettled: Bool {
        isPaying && cause == .balance && (WiroAccount.shared.balance ?? 0) >= WiroAccount.least
    }
}

/// What has become of something that was given up, if it has cost money or left a voice at Wiro.
struct InsWiroNotice: View {
    var body: some View {
        if let notice = WiroAccount.shared.notice {
            InsNote(systemImage: "exclamationmark.triangle.fill", verbatim: notice, tint: .orange)
        }
    }
}

/// Something that takes its time.
struct InsWorkRow: View {
    let title: LocalizedStringResource
    /// How much of it is done, if somebody knows that
    var done = ""

    var body: some View {
        HStack(spacing: 8) {
            ProgressView()
                .controlSize(.small)
            Text(title)
                .font(.system(size: 12, weight: .semibold))
            Spacer(minLength: 8)
            Text(verbatim: done)
                .font(.system(size: 12))
                .monospacedDigit()
                .foregroundStyle(.secondary)
        }
    }
}

/// Takes the key away from this Mac. Not without a question: the button comes to lie where "Vazgeç" was a moment ago.
@MainActor
func insDisconnect() {
    let alert = NSAlert()
    alert.messageText = String(localized: "Wiro Bağlantısını Kaldır")
    alert.informativeText = String(localized: "Anahtarı bu Mac'ten siler. Wiro hesabın ve projen olduğu gibi kalır.")
    let remove = alert.addButton(withTitle: String(localized: "Bağlantıyı Kaldır"))
    remove.hasDestructiveAction = true
    remove.keyEquivalent = ""                   // not with the Return key
    alert.addButton(withTitle: String(localized: "Vazgeç")).keyEquivalent = "\u{1B}"
    let answer = { (choice: NSApplication.ModalResponse) in
        if choice == .alertFirstButtonReturn { WiroAccount.shared.disconnect() }
    }
    if let window = NSApp.keyWindow ?? NSApp.mainWindow {
        alert.beginSheetModal(for: window, completionHandler: answer)
    } else {
        answer(alert.runModal())
    }
}

/// Opens a page of wiro.ai, which is where everything about money happens.
@MainActor
func insBrowse(_ page: URL) {
    if !NSWorkspace.shared.open(page) {
        insTell(String(localized: "Tarayıcı açılamadı"), page.absoluteString)
    }
}
