import SwiftUI

/// Editor window root: toolbar (name, undo/redo, aspect ratio, Export), preview, inspector (right), timeline (bottom).
/// Keyboard: Space play/pause, S split, Delete removes selection, ←/→ step frame, Z add zoom, ⌘Z/⇧⌘Z undo/redo.
/// OWNER: editor-core agent.
struct EditorView: View {
    let projectID: UUID

    var body: some View {
        Text("TODO")
    }
}
