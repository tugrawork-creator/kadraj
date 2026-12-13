import Foundation
import Security
#if KADRAJ_TOOLS
import os
#endif

/// The user's own key for wiro.ai. It lies in the keychain of this Mac and nowhere else: in no settings file, no
/// project, no log, and no message shows it.
struct WiroKey: Sendable, Equatable {
    let key: String
    /// Only for projects that want signed requests; else empty
    let secret: String

    /// What was pasted without what often comes along: spaces, line breaks, quotes. nil if it cannot be a key.
    static func clean(_ pasted: String) -> String? {
        let text = pasted.trimmingCharacters(in: .whitespacesAndNewlines)
            .trimmingCharacters(in: CharacterSet(charactersIn: "\"'“”`"))
            .trimmingCharacters(in: .whitespacesAndNewlines)
        guard (8...300).contains(text.utf16.count), text.utf8.allSatisfy({ $0 > 0x20 && $0 < 0x7F }) else { return nil }
        return text
    }
}

/// The place of the key in the keychain.
///
/// Kadraj is signed without a certificate, so every new version is another program to macOS, and the user is asked
/// before it may read what an older one has written. Looking whether there is a key, deleting it and writing it never
/// lead to a question.
struct WiroKeychain: Sendable {
    /// The tests have a place of their own.
    var service = "app.kadraj.studio.wiro"

    struct Entry: Sendable {
        var key: WiroKey
        /// Another version of Kadraj has written it.
        var isOld: Bool
    }

    private var item: [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
         kSecAttrAccount as String: "wiro.ai"]
    }

    private static var version: String {
        Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? ""
    }

    var hasKey: Bool {
        #if KADRAJ_TOOLS
        if let trial { return trial.withLock { $0 != nil } }
        #endif
        return attributes != nil
    }

    /// Everything but the key itself; nil: there is none.
    private var attributes: [String: Any]? {
        var query = item
        query[kSecReturnAttributes as String] = true
        query[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &result) == errSecSuccess else { return nil }
        return result as? [String: Any] ?? [:]
    }

    /// nil: there is none. Not for the main thread: macOS may ask the user, and waits for the answer. Throws a
    /// SpeechFailure if the user says no or the keychain cannot be read.
    func load() throws -> Entry? {
        #if KADRAJ_TOOLS
        if let trial { return trial.withLock { $0.map { Entry(key: $0, isOld: false) } } }
        #endif
        guard let attributes else { return nil }
        var query = item
        query[kSecReturnData as String] = true
        query[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &result)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = result as? Data, !data.isEmpty else { throw Self.unreadable }
        let parts = String(decoding: data, as: UTF8.self).components(separatedBy: "\n")
        let key = WiroKey(key: parts[0], secret: parts.count > 1 ? parts[1] : "")
        return Entry(key: key, isOld: attributes[kSecAttrComment as String] as? String != Self.version)
    }

    /// In place of the one that is there. Throws a SpeechFailure if the keychain does not take it.
    func save(_ key: WiroKey) throws {
        #if KADRAJ_TOOLS
        if let trial { return trial.withLock { $0 = key } }
        #endif
        var entry = item
        entry[kSecValueData as String] = Data((key.secret.isEmpty ? key.key : key.key + "\n" + key.secret).utf8)
        entry[kSecAttrLabel as String] = "Kadraj (wiro.ai)"
        entry[kSecAttrComment as String] = Self.version
        // Changing the old one would leave it with the program that has written it.
        SecItemDelete(item as CFDictionary)
        guard SecItemAdd(entry as CFDictionary, nil) == errSecSuccess else {
            throw SpeechFailure(cause: .key, message: String(localized: "Anahtar, Anahtar Zinciri'ne yazılamadı."))
        }
    }

    func delete() {
        #if KADRAJ_TOOLS
        if let trial { return trial.withLock { $0 = nil } }
        #endif
        SecItemDelete(item as CFDictionary)
    }

    static var unreadable: SpeechFailure {
        SpeechFailure(cause: .key, message: String(localized: """
            Anahtar, Anahtar Zinciri'nden okunamadı. Wiro bağlantısını kaldırıp anahtarını yeniden yapıştır.
            """))
    }

    #if KADRAJ_TOOLS
    private static let memory = OSAllocatedUnfairLock<WiroKey?>(initialState: nil)

    /// Whoever runs Kadraj with a Wiro of their own gets a store that ends with the program.
    private var trial: OSAllocatedUnfairLock<WiroKey?>? {
        service == WiroKeychain().service && WiroClient.testAddress != nil ? Self.memory : nil
    }
    #endif
}
