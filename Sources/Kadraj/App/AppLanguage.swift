import Foundation

/// The language of the interface: the first of the user's macOS languages that Kadraj speaks, English if it speaks
/// none of them. System Settings › General › Language & Region › Applications can set another one for Kadraj alone.
///
/// The texts in the source code are Turkish, and at the same time the keys of Resources/en.lproj.
enum AppLanguage {
    static let isTurkish = Bundle.main.preferredLocalizations.first?.hasPrefix("tr") == true

    /// For numbers, dates and file sizes.
    static let locale = isTurkish ? Locale(identifier: "tr_TR") : Locale.current

    /// "%50" in Turkish, "50%" in English
    static func percent(_ value: Int) -> String {
        isTurkish ? "%\(value)" : "\(value)%"
    }
}
