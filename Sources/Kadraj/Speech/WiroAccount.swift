import Foundation
import Observation

/// The account at wiro.ai that the user's key belongs to, the same for all windows. Nothing is sent there before the
/// user connects it or has something done there.
@MainActor
@Observable
final class WiroAccount {
    static let shared = WiroAccount()

    nonisolated static let newProject = URL(string: "https://wiro.ai/panel/project/new")!
    nonisolated static let projects = URL(string: "https://wiro.ai/panel/project")!
    nonisolated static let deposit = URL(string: "https://wiro.ai/panel/wallet/deposit/credit-card")!
    /// US dollars. With less in the account no run begins.
    nonisolated static let least = 0.5

    private(set) var isConnected: Bool
    /// US dollars; nil: not known since Kadraj was started
    private(set) var balance: Double?
    /// The key may not delete what was sent, so it stays at Wiro for a month.
    private(set) var keepsFiles: Bool
    /// For the user: what has become of something that was given up; nil: there is nothing to say about it.
    var notice: String?

    private let keychain: WiroKeychain
    /// The key that is connected, from the first time that it was needed
    private(set) var known: WiroKey?
    /// The keychain is being asked: whoever needs the key now waits for the same answer.
    @ObservationIgnored private var reading: Task<WiroKeychain.Entry?, Error>?

    /// Only looks whether there is a key. macOS would ask the user before it gives it away.
    init(keychain: WiroKeychain = WiroKeychain()) {
        self.keychain = keychain
        isConnected = keychain.hasKey
        keepsFiles = SpeechSettings.wiroKeepsFiles
    }

    /// Asks Wiro whether the key is good, which costs nothing, then keeps it. Throws SpeechFailure (also for something
    /// that is no key at all, for a key that may only read, and if the keychain refuses); then nothing has changed.
    func connect(key: String, secret: String) async throws {
        let hasSecret = secret.contains(where: { !$0.isWhitespace })
        guard let cleanKey = WiroKey.clean(key), let cleanSecret = hasSecret ? WiroKey.clean(secret) : "" else {
            throw SpeechFailure(cause: .key, message: String(localized: """
                Bu bir API anahtarına benzemiyor. Anahtarı wiro.ai'daki projenden kopyalayıp olduğu gibi yapıştır.
                """))
        }
        let tried = WiroKey(key: cleanKey, secret: cleanSecret), wiro = WiroClient(key: tried)
        let money = try await wiro.balance()
        let access = try await wiro.access()
        if access == .read {
            throw SpeechFailure(cause: .key, message: String(localized: """
                Bu anahtar yalnızca bilgi okuyabiliyor. wiro.ai'daki projede “Key Access” ayarını “Full Access” yap, \
                sonra yeniden bağla.
                """))
        }
        try Task.checkCancellation()
        // The keychain may be locked, then macOS asks for its password.
        let keychain = self.keychain
        try await Task.detached(priority: .userInitiated) { try keychain.save(tried) }.value
        known = tried
        reading = nil
        isConnected = true
        balance = money
        keep(access == .run)
    }

    func disconnect() {
        keychain.delete()
        known = nil
        reading = nil
        isConnected = false
        balance = nil
        notice = nil
        keep(false)
    }

    /// The key, from the keychain. macOS may ask the user first. Throws SpeechFailure(cause: .key).
    func key() async throws -> WiroKey {
        if let known { return known }
        guard isConnected else { throw WiroKeychain.unreadable }
        let task = reading ?? read()
        reading = task
        let answer = await task.result
        // Connected again or not any more while macOS was asking
        if let known { return known }
        guard isConnected, reading == task else { throw WiroKeychain.unreadable }
        reading = nil
        guard case .success(let found) = answer else { throw WiroKeychain.unreadable }
        guard let entry = found else {
            // Somebody else has deleted it.
            isConnected = false
            throw WiroKeychain.unreadable
        }
        known = entry.key
        // From now on this version of Kadraj may read it without a question.
        if entry.isOld { try? keychain.save(entry.key) }
        return entry.key
    }

    private func read() -> Task<WiroKeychain.Entry?, Error> {
        let keychain = self.keychain
        return Task.detached(priority: .userInitiated) { try keychain.load() }
    }

    /// Sound was sent there. Asks for the balance in the background.
    /// - sender: another key may be connected by now.
    /// - mayDelete: whether this one was allowed to delete it; nil = nobody knows
    func hasSent(_ sender: WiroKey, mayDelete: Bool?) {
        if sender == known, let mayDelete { keep(!mayDelete) }
        wasUsed()
    }

    /// Somebody has changed their mind, or nothing was heard of a run any more. Now it is over.
    /// - cost: what it has cost nevertheless, US dollars
    /// - mayDelete: whether the key may delete what was sent; nil = nobody knows
    func hasGivenUp(cost: Double, hasLeftSound: Bool, mayDelete: Bool?) {
        var news = ""
        if cost > 0 {
            news = String(localized: "Vazgeçilen bir iş durdurulamadan Wiro'da bitti.") + SpeechFormat.spent(cost)
            wasUsed()
        }
        news += SpeechFormat.leftovers(hasLeftSound, mayDelete: mayDelete)
        if !news.isEmpty { notice = news.trimmingCharacters(in: .whitespaces) }
    }

    /// Something was done there: asks in the background how much is left.
    func wasUsed() {
        guard let asked = known else { return }
        Task {
            // It is only good to know; whatever is wrong will be said when it matters.
            guard let money = try? await WiroClient(key: asked).balance(), known == asked else { return }
            balance = money
        }
    }

    private func keep(_ files: Bool) {
        keepsFiles = files
        SpeechSettings.wiroKeepsFiles = files
    }
}
