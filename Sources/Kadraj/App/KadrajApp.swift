import SwiftUI

/// Scenes:
///  - Window("Kadraj", id: "library")          -> LibraryView
///  - Window("Yeni Kayıt", id: "recorder")      -> RecorderView
///  - WindowGroup(id: "editor", for: UUID.self) -> EditorView(projectID:)
///  - MenuBarExtra                               -> recording status / start / stop
/// Wires RecordingCoordinator.shared.onProjectCreated to open the editor window and registers the global hotkey.
/// OWNER: recording-ui agent.
@main
struct KadrajApp: App {
    init() {
        if DevTools.handleCommandLine() { exit(0) }
    }

    var body: some Scene {
        WindowGroup {
            Text("TODO")
        }
    }
}
