import SwiftUI

/// Sheet: format, quality, fps, estimated size, Save-as panel, progress bar, Cancel,
/// "Show in Finder" / "Copy to clipboard" on completion.
/// OWNER: inspector-export agent.
struct ExportSheet: View {
    @Bindable var viewModel: EditorViewModel
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        Text("TODO")
    }
}
