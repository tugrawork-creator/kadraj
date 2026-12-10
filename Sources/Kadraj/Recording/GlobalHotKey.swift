import Foundation
import Carbon

/// System-wide hotkey via Carbon RegisterEventHotKey (no Accessibility permission needed).
/// OWNER: recording-ui agent.
final class GlobalHotKey {
    static let shared = GlobalHotKey()

    /// Registers ⌥⌘R (Option-Command-R) to call `handler` on the main thread. Safe to call more than once.
    func registerRecordToggle(handler: @escaping () -> Void) {
        fatalError("TODO")
    }
}
