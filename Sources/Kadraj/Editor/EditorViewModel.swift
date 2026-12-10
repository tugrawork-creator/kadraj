import Foundation
import AVFoundation
import Observation
import SwiftUI

enum EditorSelection: Hashable {
    case clip(UUID)
    case zoom(UUID)
}

/// State + actions of one editor window. Every project mutation goes through `update(_:_:)`,
/// which registers undo, saves project.json (debounced) and refreshes the preview
/// (full composition rebuild only when clips or audio changed; otherwise only the video composition).
/// OWNER: editor-core agent.
@MainActor
@Observable
final class EditorViewModel {
    private(set) var project: Project
    let events: RecordingEvents
    let folder: URL
    let player = AVPlayer()

    /// Playhead, OUTPUT seconds
    var currentTime: Double = 0
    var isPlaying: Bool = false
    var selection: EditorSelection?
    var isLoading: Bool = true
    var loadError: String?
    /// Horizontal timeline zoom, pixels per OUTPUT second
    var pixelsPerSecond: Double = 80

    init(project: Project, store: ProjectStore? = nil) {
        let store = store ?? ProjectStore.shared
        self.project = project
        self.folder = store.folder(for: project)
        self.events = store.events(for: project)
    }

    var timeMap: TimeMap { project.timeMap }
    var outputDuration: Double { project.outputDuration }
    var selectedClip: ClipSegment? { fatalError("TODO") }
    var selectedZoom: ZoomSegment? { fatalError("TODO") }
    var canUndo: Bool { fatalError("TODO") }
    var canRedo: Bool { fatalError("TODO") }
    /// Canvas size used for preview rendering (long side ~1600px, same aspect as export)
    var previewRenderSize: CGSize { fatalError("TODO") }

    /// Builds the composition and attaches it to the player. Call once from the view's .task.
    func load() async { fatalError("TODO") }

    /// The only way to mutate the project. actionName is shown in Edit > Undo.
    func update(_ actionName: String, _ change: (inout Project) -> Void) { fatalError("TODO") }
    func undo() { fatalError("TODO") }
    func redo() { fatalError("TODO") }
    func rename(_ name: String) { fatalError("TODO") }

    // Playback
    func togglePlay() { fatalError("TODO") }
    func play() { fatalError("TODO") }
    func pause() { fatalError("TODO") }
    /// OUTPUT seconds, clamped. Frame-accurate.
    func seek(toOutput t: Double) { fatalError("TODO") }
    func stepFrame(forward: Bool) { fatalError("TODO") }

    // Clips (cut / trim / speed)
    func splitAtPlayhead() { fatalError("TODO") }
    func deleteClip(id: UUID) { fatalError("TODO") }
    func setSpeed(_ speed: Double, clipID: UUID) { fatalError("TODO") }
    /// New source bounds for a clip (validated: min length 0.1s, no overlap with neighbours, within 0...duration)
    func trimClip(id: UUID, sourceStart: Double, sourceEnd: Double) { fatalError("TODO") }

    // Zooms
    /// Adds a zoom of `duration` OUTPUT seconds starting at output time t (default scale from settings), selects it.
    func addZoom(atOutput t: Double, duration: Double = 2) { fatalError("TODO") }
    func updateZoom(_ zoom: ZoomSegment) { fatalError("TODO") }
    func deleteZoom(id: UUID) { fatalError("TODO") }
    /// Replaces auto zooms (isAuto == true) with freshly generated ones; keeps manual zooms.
    func regenerateAutoZooms() { fatalError("TODO") }
    func removeAllZooms() { fatalError("TODO") }

    /// Deletes the selected clip or zoom.
    func deleteSelection() { fatalError("TODO") }

    /// Saves immediately (called on window close too).
    func saveNow() { fatalError("TODO") }
}
