import SwiftUI

/// Timeline in OUTPUT time: ruler, playhead (drag to scrub), clip track (select, trim edges,
/// speed badge), zoom track (click empty space to add, drag to move, drag edges to resize, select),
/// toolbar row (split, delete, add zoom, auto-zoom, timeline zoom slider).
/// OWNER: editor-core agent.
struct TimelineView: View {
    @Bindable var viewModel: EditorViewModel

    var body: some View {
        Text("TODO")
    }
}
