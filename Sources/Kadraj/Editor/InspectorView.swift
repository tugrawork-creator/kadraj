import SwiftUI

/// Right-hand settings panel. Sections/tabs: Arka Plan (background + padding/radius/shadow + aspect),
/// Kamera (camera bubble), İmleç (cursor), Zoom (selected zoom or zoom defaults), Klip (selected clip speed),
/// Ses (audio volumes). All edits go through viewModel.update(...).
/// OWNER: inspector-export agent.
struct InspectorView: View {
    @Bindable var viewModel: EditorViewModel

    var body: some View {
        Text("TODO")
    }
}
