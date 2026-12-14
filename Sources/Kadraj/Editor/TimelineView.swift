import SwiftUI
import AVFoundation
import AppKit

/// Timeline in OUTPUT time: ruler, playhead (drag to scrub), clip track (select, trim edges,
/// speed badge), zoom track (click empty space to add, drag to move, drag edges to resize, select),
/// layout track and mask track (the same, only there while there is something on them),
/// toolbar row (split, delete, add zoom, auto-zoom, add layout, add mask, timeline zoom slider).
struct TimelineView: View {
    @Bindable var viewModel: EditorViewModel

    @State private var thumbnails = TimelineThumbnailStore()
    @State private var metrics = TimelineScrollMetrics()
    @State private var didInitialFit = false
    /// pixelsPerSecond last chosen by fit-to-width; while the user hasn't zoomed, resizes keep the whole fitted.
    @State private var autoFitPPS: Double?
    @State private var magnifyBase: Double?
    @State private var viewport: CGFloat = 0
    /// Where the timeline is scrolled to, in steps of a whole viewport.
    @State private var page: CGFloat = 0

    private var ppsRange: ClosedRange<Double> {
        TL.ppsRange(duration: viewModel.outputDuration, viewport: viewport)
    }

    /// The height at which all tracks can be seen.
    static func height(for project: Project) -> CGFloat {
        TL.toolbarHeight + TL.contentHeight(for: project) + 32
    }

    var body: some View {
        VStack(spacing: 0) {
            TimelineToolbar(viewModel: viewModel, ppsRange: ppsRange)
            Divider()
            HStack(spacing: 0) {
                TimelineTrackHeaders(hasLayouts: viewModel.project.hasLayoutTrack, hasMasks: viewModel.project.hasMaskTrack)
                Divider()
                trackArea
            }
        }
        .task(id: viewModel.folder) {
            thumbnails.load(url: viewModel.folder.appendingPathComponent(viewModel.project.screen.file),
                            duration: viewModel.project.duration)
        }
    }

    private var trackArea: some View {
        GeometryReader { geo in
            let pps = viewModel.pixelsPerSecond
            let contentWidth = max(geo.size.width, TL.leading + CGFloat(viewModel.outputDuration * pps) + TL.trailing)
            let contentHeight = max(geo.size.height, TL.contentHeight(for: viewModel.project))
            ScrollViewReader { proxy in
                ScrollView(.horizontal) {
                    TimelineContent(viewModel: viewModel, width: contentWidth, height: contentHeight, pps: pps,
                                    built: TL.builtRange(page: page, viewport: geo.size.width),
                                    thumbnails: thumbnails, metrics: metrics, proxy: proxy)
                }
                .onScrollGeometryChange(for: CGRect.self) { $0.visibleRect } action: { _, visible in
                    metrics.offset = visible.minX
                    page = TL.page(at: visible.minX, viewport: visible.width)
                }
                .onChange(of: viewModel.pixelsPerSecond) {
                    // Keep the playhead in view while zooming the timeline.
                    page = TL.page(at: TL.x(forOutput: viewModel.currentTime, pps: pps) - geo.size.width / 2,
                                   viewport: geo.size.width)
                    DispatchQueue.main.async { proxy.scrollTo(TL.playheadAnchor, anchor: .center) }
                }
                .simultaneousGesture(magnifyGesture)
            }
            .onAppear {
                metrics.viewport = geo.size.width
                viewport = geo.size.width
                fitToWidth(geo.size.width)
            }
            .onChange(of: geo.size.width) { _, width in
                metrics.viewport = width
                viewport = width
                fitToWidth(width)
            }
            .onChange(of: viewModel.project.clips.count) {
                fitToWidth(geo.size.width)      // a deleted clip can leave little of the recording
            }
        }
    }

    /// Trackpad pinch zooms the timeline.
    private var magnifyGesture: some Gesture {
        MagnifyGesture()
            .onChanged { value in
                let base = magnifyBase ?? viewModel.pixelsPerSecond
                if magnifyBase == nil { magnifyBase = base }
                viewModel.pixelsPerSecond = TL.clamp(base * Double(value.magnification), to: ppsRange)
            }
            .onEnded { _ in magnifyBase = nil }
    }

    /// Shows the whole recording when the timeline first gets a real width, and keeps it fitted on window
    /// resizes until the user picks a zoom level (slider, buttons or pinch).
    private func fitToWidth(_ width: CGFloat) {
        guard width > 200, viewModel.outputDuration > 0 else { return }
        if didInitialFit {
            guard let fitted = autoFitPPS, viewModel.pixelsPerSecond == fitted else {
                autoFitPPS = nil
                return
            }
        }
        didInitialFit = true
        let pps = TL.clamp(TL.fittingPPS(duration: viewModel.outputDuration, viewport: width),
                           to: TL.ppsRange(duration: viewModel.outputDuration, viewport: width))
        autoFitPPS = pps
        if viewModel.pixelsPerSecond != pps { viewModel.pixelsPerSecond = pps }
    }
}

/// These tracks are only there while there is something on them.
private extension Project {
    var hasLayoutTrack: Bool { hasCameraVideo && !layouts.isEmpty }
    var hasMaskTrack: Bool { !masks.isEmpty }
}

// MARK: - Layout constants

private enum TL {
    static let leading: CGFloat = 16
    static let trailing: CGFloat = 48
    static let headerWidth: CGFloat = 34
    static let toolbarHeight: CGFloat = 40
    static let rulerHeight: CGFloat = 26
    static let gap: CGFloat = 8
    static let clipTrackHeight: CGFloat = 70
    static let zoomTrackHeight: CGFloat = 42
    static let zoomBlockHeight: CGFloat = 32
    /// Those of the layouts and of the masks
    static let thinTrackHeight: CGFloat = 32
    static let thinBlockHeight: CGFloat = 24
    static let bottomPadding: CGFloat = 10
    static let handleWidth: CGFloat = 9
    /// From this close an edge sticks to the playhead or to a cut.
    static let snapping: CGFloat = 7
    /// Drawn (and clickable) width of clips and zooms that would be narrower.
    static let minBlockWidth: CGFloat = 6
    /// Narrower blocks have no handles at their edges, so that there is something left to click.
    static let minBlockWidthForHandles: CGFloat = 12
    /// Only a drag this long edits. Zoomed out, a click that slips by a single point would change seconds.
    static let dragThreshold: CGFloat = 3
    static let speedPresets: [Double] = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4]
    static let scalePresets: [Double] = [1.25, 1.5, 2, 2.5, 3, 4]

    static let contentSpace = "kadraj.timeline.content"
    static let playheadAnchor = "kadraj.timeline.playhead"

    static func contentHeight(for project: Project) -> CGFloat {
        let thin: CGFloat = (project.hasLayoutTrack ? 1 : 0) + (project.hasMaskTrack ? 1 : 0)
        return rulerHeight + gap + clipTrackHeight + gap + zoomTrackHeight + thin * (gap + thinTrackHeight) + bottomPadding
    }

    /// Pixels per second at which the whole recording is visible.
    static func fittingPPS(duration: Double, viewport: CGFloat) -> Double {
        max(Double(viewport - leading - trailing), 1) / duration
    }

    /// Zoom levels of the timeline: from the whole recording to single frames.
    static func ppsRange(duration: Double, viewport: CGFloat) -> ClosedRange<Double> {
        guard duration > 0, viewport > 0 else { return 20...400 }
        return min(20, fittingPPS(duration: duration, viewport: viewport))...400
    }

    static func clamp(_ pps: Double, to range: ClosedRange<Double>) -> Double {
        guard pps.isFinite else { return range.lowerBound }
        return min(max(pps, range.lowerBound), range.upperBound)
    }

    static func x(forOutput t: Double, pps: Double) -> CGFloat {
        leading + CGFloat(t * pps)
    }

    static func page(at offset: CGFloat, viewport: CGFloat) -> CGFloat {
        viewport > 0 ? (offset / viewport).rounded() * viewport : 0
    }

    /// The part of the timeline that is built: what is visible and at least a viewport on either side. A recording
    /// of two hours can have hundreds of clips and zooms and be millions of points wide. (A LazyHStack only guesses
    /// where its tiles belong, and shows the wrong ones after a change of the zoom level.)
    static func builtRange(page: CGFloat, viewport: CGFloat) -> ClosedRange<CGFloat> {
        page - 1.5 * viewport...page + 2.5 * viewport
    }

    static func isIn(_ range: ClosedRange<CGFloat>, outputStart: Double, outputEnd: Double, pps: Double) -> Bool {
        x(forOutput: outputEnd, pps: pps) >= range.lowerBound && x(forOutput: outputStart, pps: pps) <= range.upperBound
    }

    /// Those of a row of tiles that lie in this range.
    static func tiles(_ count: Int, width: CGFloat, in range: ClosedRange<CGFloat>) -> Range<Int> {
        let first = min(max(Int((range.lowerBound / width).rounded(.down)), 0), count)
        let end = min(max(Int((range.upperBound / width).rounded(.up)), first), count)
        return first..<end
    }

    static func outputTime(forX x: CGFloat, pps: Double) -> Double {
        guard pps > 0 else { return 0 }
        return Double(x - leading) / pps
    }
}

private enum TLColor {
    static let clipTop = Color(red: 0.26, green: 0.38, blue: 0.60)
    static let clipBottom = Color(red: 0.17, green: 0.26, blue: 0.44)
    static let zoomTop = Color(red: 0.63, green: 0.41, blue: 0.98)
    static let zoomBottom = Color(red: 0.50, green: 0.30, blue: 0.88)
    static let autoZoomTop = Color(red: 0.48, green: 0.45, blue: 0.97)
    static let autoZoomBottom = Color(red: 0.36, green: 0.33, blue: 0.85)
    static let layoutTop = Color(red: 0.86, green: 0.37, blue: 0.59)
    static let layoutBottom = Color(red: 0.69, green: 0.25, blue: 0.47)
    static let layoutGhost = Color(red: 0.94, green: 0.55, blue: 0.73)
    static let maskTop = Color(red: 0.18, green: 0.65, blue: 0.63)
    static let maskBottom = Color(red: 0.12, green: 0.50, blue: 0.50)
    static let maskGhost = Color(red: 0.33, green: 0.81, blue: 0.78)
    static let playhead = Color(red: 1.0, green: 0.31, blue: 0.36)
    static let lane = Color.primary.opacity(0.05)
}

// MARK: - Scroll bookkeeping

/// Plain reference box: scrolling updates it without invalidating any view.
private final class TimelineScrollMetrics {
    var offset: CGFloat = 0
    var viewport: CGFloat = 0
}

// MARK: - Toolbar

private struct TimelineToolbar: View {
    let viewModel: EditorViewModel
    let ppsRange: ClosedRange<Double>

    var body: some View {
        // Narrow windows fall back to icon-only buttons (titles stay available as tooltips).
        ViewThatFits(in: .horizontal) {
            TimelineToolbarRow(viewModel: viewModel, ppsRange: ppsRange, compact: false)
                .labelStyle(.titleAndIcon)
            TimelineToolbarRow(viewModel: viewModel, ppsRange: ppsRange, compact: true)
                .labelStyle(.iconOnly)
        }
        .controlSize(.small)
        .padding(.horizontal, 12)
        .frame(height: TL.toolbarHeight)
    }
}

private struct TimelineToolbarRow: View {
    let viewModel: EditorViewModel
    let ppsRange: ClosedRange<Double>
    let compact: Bool

    var body: some View {
        HStack(spacing: 8) {
            TimelineSplitButton(viewModel: viewModel)

            Button { viewModel.deleteSelection() } label: {
                Label("Sil", systemImage: "trash")
            }
            .disabled(!viewModel.canDeleteSelection || viewModel.isCropping)
            .help("Seçili klibi, zoomu, görünümü ya da maskeyi sil (⌫)")

            Divider().frame(height: 18)

            Button { viewModel.addZoom(atOutput: viewModel.currentTime) } label: {
                Label("Zoom Ekle", systemImage: "plus.magnifyingglass")
            }
            .disabled(viewModel.outputDuration <= 0 || viewModel.isCropping)
            .help("Oynatma başlığına 2 saniyelik zoom ekle (Z)")

            // Where a camera is all there is, nobody has clicked anywhere.
            if viewModel.project.screen.hasPointer {
                Menu {
                    Button { viewModel.regenerateAutoZooms() } label: {
                        Label("Yeniden Oluştur", systemImage: "arrow.clockwise")
                    }
                    Divider()
                    Button(role: .destructive) { viewModel.removeAllZooms() } label: {
                        Label("Tümünü Kaldır", systemImage: "trash")
                    }
                    .disabled(viewModel.project.zooms.isEmpty)
                } label: {
                    Label("Otomatik Zoom", systemImage: "wand.and.stars")
                }
                .fixedSize()
                .disabled(viewModel.isCropping)
                .help("Otomatik zoom: tıklamalardan yeniden oluştur veya tüm zoomları kaldır")
            }

            if viewModel.project.hasCameraVideo {
                Button { viewModel.addLayout(atOutput: viewModel.currentTime) } label: {
                    Label("Görünüm Ekle", systemImage: "rectangle.inset.bottomright.filled")
                }
                .disabled(viewModel.outputDuration <= 0 || viewModel.isCropping)
                .help("Bu bölümde ekranı ve kamerayı başka türlü yerleştir (L)")
            }

            Button { viewModel.addMask(atOutput: viewModel.currentTime) } label: {
                Label("Maske Ekle", systemImage: "eye.slash")
            }
            .disabled(viewModel.outputDuration <= 0 || viewModel.isCropping)
            .help("Görüntünün bir bölümünü bulanıklaştır (M)")

            Spacer(minLength: 12)

            TimelineZoomSlider(viewModel: viewModel, range: ppsRange, sliderWidth: compact ? 72 : 120)

            Divider().frame(height: 18)

            TimelineTimeReadout(viewModel: viewModel)
        }
    }
}

/// Separate view: its enabled state depends on the playhead (30 Hz while playing).
private struct TimelineSplitButton: View {
    let viewModel: EditorViewModel

    var body: some View {
        Button { viewModel.splitAtPlayhead() } label: {
            Label("Böl", systemImage: "scissors")
        }
        .disabled(!viewModel.canSplitAtPlayhead || viewModel.isCropping)
        .help("Klibi oynatma başlığından ikiye böl (S)")
    }
}

private struct TimelineZoomSlider: View {
    let viewModel: EditorViewModel
    let range: ClosedRange<Double>
    let sliderWidth: CGFloat

    var body: some View {
        // Logarithmic: equal slider steps feel like equal zoom steps.
        let ratio = range.upperBound / range.lowerBound
        let binding = Binding<Double>(
            get: { log(TL.clamp(viewModel.pixelsPerSecond, to: range) / range.lowerBound) / log(ratio) },
            set: { setPPS(range.lowerBound * pow(ratio, min(max($0, 0), 1))) }
        )
        HStack(spacing: 6) {
            Button { setPPS(viewModel.pixelsPerSecond / 1.5) } label: {
                Image(systemName: "minus.magnifyingglass")
            }
            .buttonStyle(.borderless)
            .help("Uzaklaştır")
            Slider(value: binding, in: 0...1)
                .controlSize(.mini)
                .frame(width: sliderWidth)
            Button { setPPS(viewModel.pixelsPerSecond * 1.5) } label: {
                Image(systemName: "plus.magnifyingglass")
            }
            .buttonStyle(.borderless)
            .help("Yakınlaştır")
        }
        .foregroundStyle(.secondary)
        .help("Zaman çizelgesini yakınlaştır / uzaklaştır")
    }

    private func setPPS(_ pps: Double) {
        viewModel.pixelsPerSecond = TL.clamp(pps, to: range)
    }
}

private struct TimelineTimeReadout: View {
    let viewModel: EditorViewModel

    var body: some View {
        HStack(spacing: 3) {
            Text(EditorCoreTimeFormat.timecode(viewModel.currentTime))
                .foregroundStyle(.primary)
            Text(verbatim: "/")
                .foregroundStyle(.tertiary)
            Text(EditorCoreTimeFormat.timecode(viewModel.outputDuration))
                .foregroundStyle(.secondary)
        }
        .font(.system(size: 12, weight: .medium).monospacedDigit())
        .frame(minWidth: 118, alignment: .trailing)
    }
}

// MARK: - Track headers

private struct TimelineTrackHeaders: View {
    let hasLayouts: Bool
    let hasMasks: Bool

    var body: some View {
        VStack(spacing: 0) {
            Color.clear.frame(height: TL.rulerHeight + TL.gap)
            header("film", help: "Klipler")
                .frame(height: TL.clipTrackHeight)
            Color.clear.frame(height: TL.gap)
            header("plus.magnifyingglass", help: "Zoomlar")
                .frame(height: TL.zoomTrackHeight)
            if hasLayouts {
                Color.clear.frame(height: TL.gap)
                header("rectangle.inset.bottomright.filled", help: "Görünümler")
                    .frame(height: TL.thinTrackHeight)
            }
            if hasMasks {
                Color.clear.frame(height: TL.gap)
                header("eye.slash", help: "Maskeler")
                    .frame(height: TL.thinTrackHeight)
            }
            Spacer(minLength: 0)
        }
        .frame(width: TL.headerWidth)
    }

    private func header(_ symbol: String, help: LocalizedStringResource) -> some View {
        Image(systemName: symbol)
            .font(.system(size: 12, weight: .medium))
            .foregroundStyle(.secondary)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .help(Text(help))
    }
}

// MARK: - Scroll content

private struct TimelineContent: View {
    let viewModel: EditorViewModel
    let width: CGFloat
    let height: CGFloat
    let pps: Double
    let built: ClosedRange<CGFloat>
    let thumbnails: TimelineThumbnailStore
    let metrics: TimelineScrollMetrics
    let proxy: ScrollViewProxy

    var body: some View {
        ZStack(alignment: .topLeading) {
            // Clicking empty space clears the selection.
            Color.clear
                .contentShape(Rectangle())
                .onTapGesture { viewModel.selection = nil }

            VStack(alignment: .leading, spacing: 0) {
                TimelineRuler(viewModel: viewModel, width: width, pps: pps, built: built)
                Color.clear.frame(height: TL.gap)
                TimelineClipTrack(viewModel: viewModel, pps: pps, built: built, thumbnails: thumbnails)
                Color.clear.frame(height: TL.gap)
                TimelineZoomTrack(viewModel: viewModel, width: width, pps: pps, built: built)
                if viewModel.project.hasLayoutTrack {
                    Color.clear.frame(height: TL.gap)
                    TimelineLayoutTrack(viewModel: viewModel, width: width, pps: pps, built: built)
                }
                if viewModel.project.hasMaskTrack {
                    Color.clear.frame(height: TL.gap)
                    TimelineMaskTrack(viewModel: viewModel, width: width, pps: pps, built: built)
                }
            }

            TimelineAutoScroller(viewModel: viewModel, pps: pps, metrics: metrics, proxy: proxy)
        }
        .frame(width: width, height: height, alignment: .topLeading)
        .overlay(alignment: .topLeading) {
            TimelinePlayhead(viewModel: viewModel, pps: pps, height: height)
        }
        .coordinateSpace(.named(TL.contentSpace))
    }
}

/// Invisible 1-pt anchor that follows the playhead; pages the scroll view while playing.
private struct TimelineAutoScroller: View {
    let viewModel: EditorViewModel
    let pps: Double
    let metrics: TimelineScrollMetrics
    let proxy: ScrollViewProxy

    var body: some View {
        // In a stack, not with .position: scrollTo() would go to the middle of the whole timeline.
        HStack(spacing: 0) {
            Color.clear.frame(width: TL.x(forOutput: viewModel.currentTime, pps: pps), height: 1)
            Color.clear.frame(width: 1, height: 1).id(TL.playheadAnchor)
        }
        .allowsHitTesting(false)
        .onChange(of: viewModel.currentTime) { _, time in
            guard viewModel.isPlaying, metrics.viewport > 0 else { return }
            let x = TL.x(forOutput: time, pps: pps)
            if x > metrics.offset + metrics.viewport - 24 || x < metrics.offset {
                proxy.scrollTo(TL.playheadAnchor, anchor: UnitPoint(x: 0.08, y: 0.5))
            }
        }
    }
}

// MARK: - Ruler

private struct TimelineRuler: View {
    let viewModel: EditorViewModel
    let width: CGFloat
    let pps: Double
    let built: ClosedRange<CGFloat>

    @State private var resumeAfterScrub: Bool?

    var body: some View {
        let duration = viewModel.outputDuration
        let spacing = TimelineRulerSpacing(pps: pps)
        // Tiles keep every Canvas small.
        let tileWidth: CGFloat = 512
        let tiles = TL.tiles(max(1, Int((width / tileWidth).rounded(.up))), width: tileWidth, in: built)
        HStack(spacing: 0) {
            Color.clear.frame(width: CGFloat(tiles.lowerBound) * tileWidth)
            ForEach(tiles, id: \.self) { index in
                let tileStart = CGFloat(index) * tileWidth
                TimelineRulerTile(origin: tileStart, pps: pps, duration: duration, spacing: spacing)
                    .frame(width: max(min(tileWidth, width - tileStart), 1), height: TL.rulerHeight)
            }
        }
        .frame(width: width, height: TL.rulerHeight, alignment: .leading)
        .background(Color.primary.opacity(0.03))
        .overlay(alignment: .bottom) {
            Rectangle().fill(Color.primary.opacity(0.1)).frame(height: 1)
        }
        // The moments that were marked while recording: small flags.
        .overlay(alignment: .bottomLeading) {
            ForEach(viewModel.marks, id: \.self) { time in
                Image(systemName: "flag.fill")
                    .font(.system(size: 9))
                    .foregroundStyle(.orange)
                    .offset(x: TL.x(forOutput: time, pps: pps), y: -2)
                    .allowsHitTesting(false)
            }
        }
        .contentShape(Rectangle())
        .gesture(scrubGesture)
        .help("Oynatma konumunu değiştirmek için tıkla veya sürükle")
    }

    private var scrubGesture: some Gesture {
        DragGesture(minimumDistance: 0, coordinateSpace: .named(TL.contentSpace))
            .onChanged { value in
                if resumeAfterScrub == nil {
                    resumeAfterScrub = viewModel.isPlaying
                    if viewModel.isPlaying { viewModel.pause() }
                }
                viewModel.seek(toOutput: TL.outputTime(forX: value.location.x, pps: pps))
            }
            .onEnded { _ in
                if resumeAfterScrub == true { viewModel.play() }
                resumeAfterScrub = nil
            }
    }
}

/// Adaptive tick spacing: labelled major ticks at least ~64 pt apart.
private struct TimelineRulerSpacing: Equatable {
    let major: Double
    let minorPerMajor: Int

    init(pps: Double) {
        let table: [(Double, Int)] = [
            (0.2, 4), (0.5, 5), (1, 5), (2, 4), (5, 5), (10, 5), (15, 3), (30, 6),
            (60, 6), (120, 4), (300, 5), (600, 5), (900, 3), (1800, 6), (3600, 6),
            (7200, 4), (21_600, 6), (86_400, 4)
        ]
        let pick = table.first { $0.0 * pps >= 64 } ?? table[table.count - 1]
        major = pick.0
        minorPerMajor = pick.1
    }

    var minor: Double { major / Double(minorPerMajor) }
}

private struct TimelineRulerTile: View {
    let origin: CGFloat
    let pps: Double
    let duration: Double
    let spacing: TimelineRulerSpacing

    var body: some View {
        Canvas { context, size in
            guard pps > 0 else { return }
            let minor = spacing.minor
            // Start a little to the left so labels that begin in the previous tile are completed here.
            let firstTime = max(0, Double(origin - TL.leading - 64) / pps)
            let lastTime = min(duration, Double(origin + size.width - TL.leading) / pps)
            guard lastTime >= firstTime else { return }
            var index = Int((firstTime / minor).rounded(.down))
            let lastIndex = Int((lastTime / minor).rounded(.up))
            let tickColor = Color.secondary.opacity(0.55)
            while index <= lastIndex {
                let t = Double(index) * minor
                if t > duration + 1e-6 { break }
                let x = TL.leading + CGFloat(t * pps) - origin
                let isMajor = index % spacing.minorPerMajor == 0
                let tickHeight: CGFloat = isMajor ? 9 : 4
                let tick = CGRect(x: x - 0.5, y: size.height - tickHeight, width: 1, height: tickHeight)
                context.fill(Path(tick), with: .color(isMajor ? Color.secondary : tickColor))
                if isMajor {
                    let label = EditorCoreTimeFormat.rulerLabel(t, fractional: spacing.major < 1)
                    context.draw(
                        Text(label)
                            .font(.system(size: 9.5, weight: .medium).monospacedDigit())
                            .foregroundColor(.secondary),
                        at: CGPoint(x: x + 3, y: 3), anchor: .topLeading)
                }
                index += 1
            }
        }
        .allowsHitTesting(false)
    }
}

// MARK: - Clip track

private struct TimelineClipTrack: View {
    let viewModel: EditorViewModel
    let pps: Double
    let built: ClosedRange<CGFloat>
    let thumbnails: TimelineThumbnailStore

    var body: some View {
        let entries = viewModel.timeMap.entries.filter {
            TL.isIn(built, outputStart: $0.outputStart, outputEnd: $0.outputEnd, pps: pps)
        }
        let selectedID: UUID? = {
            if case .clip(let id)? = viewModel.selection { return id }
            return nil
        }()
        let canDelete = viewModel.project.clips.count > 1
        let screen = viewModel.project.screen
        let aspect = screen.pixelWidth > 0 && screen.pixelHeight > 0
            ? CGFloat(screen.pixelWidth) / CGFloat(screen.pixelHeight) : 16.0 / 10.0
        HStack(spacing: 0) {
            Color.clear.frame(width: TL.x(forOutput: entries.first?.outputStart ?? 0, pps: pps), height: 1)
            ForEach(entries, id: \.clip.id) { entry in
                let width = CGFloat(entry.clip.outputDuration * pps)
                let x = TL.x(forOutput: entry.outputStart, pps: pps)
                TimelineClipBlock(viewModel: viewModel, clip: entry.clip, pps: pps,
                                  built: built.lowerBound - x...built.upperBound - x,
                                  isSelected: entry.clip.id == selectedID, canDelete: canDelete,
                                  thumbnails: thumbnails, screenAspect: aspect)
                    .frame(width: max(width, TL.minBlockWidth), height: TL.clipTrackHeight)
                    // A very short clip overlaps its neighbours a little, but does not move them.
                    .frame(width: max(width, 0))
                    .zIndex(width < TL.minBlockWidth ? 1 : 0)
            }
        }
        .frame(height: TL.clipTrackHeight, alignment: .leading)
    }
}

private struct TimelineClipBlock: View {
    let viewModel: EditorViewModel
    let clip: ClipSegment
    let pps: Double
    /// In the block's own coordinates.
    let built: ClosedRange<CGFloat>
    let isSelected: Bool
    let canDelete: Bool
    let thumbnails: TimelineThumbnailStore
    let screenAspect: CGFloat

    @State private var isHovering = false
    @State private var trimOrigin: ClipSegment?
    @State private var didTrim = false

    private let inset: CGFloat = 1

    var body: some View {
        let width = CGFloat(clip.outputDuration * pps)
        let shape = RoundedRectangle(cornerRadius: 8, style: .continuous)
        ZStack(alignment: .bottomLeading) {
            shape.fill(LinearGradient(colors: [TLColor.clipTop, TLColor.clipBottom],
                                      startPoint: .top, endPoint: .bottom))
            TimelineClipThumbnails(clip: clip, pps: pps, width: max(width - inset * 2, 1),
                                   height: TL.clipTrackHeight - 4, aspect: screenAspect, built: built,
                                   store: thumbnails)
                .opacity(0.88)
            LinearGradient(colors: [.clear, .black.opacity(0.6)], startPoint: .center, endPoint: .bottom)
                .allowsHitTesting(false)
            if width > 46 {
                label
            }
        }
        .clipShape(shape)
        .overlay {
            shape.strokeBorder(borderColor, lineWidth: isSelected ? 2.5 : 1)
                .allowsHitTesting(false)
        }
        .overlay(alignment: .leading) { trimHandle(.leading, blockWidth: width) }
        .overlay(alignment: .trailing) { trimHandle(.trailing, blockWidth: width) }
        .padding(.horizontal, inset)
        .padding(.vertical, 2)
        .contentShape(Rectangle())
        .onTapGesture { viewModel.selection = .clip(clip.id) }
        .onHover { isHovering = $0 }
        .contextMenu { contextMenu }
        .help(String(localized: "Klip · \(EditorCoreTimeFormat.duration(clip.outputDuration))")
              + (abs(clip.speed - 1) > 0.001 ? " · \(EditorCoreTimeFormat.speed(clip.speed))" : ""))
    }

    private var borderColor: Color {
        if isSelected { return Color.accentColor }
        return Color.white.opacity(isHovering ? 0.38 : 0.14)
    }

    private var label: some View {
        HStack(spacing: 5) {
            Text(EditorCoreTimeFormat.duration(clip.outputDuration))
                .font(.system(size: 11, weight: .semibold).monospacedDigit())
                .foregroundStyle(.white)
                .shadow(color: .black.opacity(0.5), radius: 1)
            if abs(clip.speed - 1) > 0.001 {
                HStack(spacing: 2) {
                    Image(systemName: clip.speed > 1 ? "hare.fill" : "tortoise.fill")
                    Text(EditorCoreTimeFormat.speed(clip.speed))
                }
                .font(.system(size: 9.5, weight: .bold))
                .padding(.horizontal, 5)
                .padding(.vertical, 1.5)
                .background(Capsule().fill(Color.orange))
                .foregroundStyle(Color.black.opacity(0.8))
            }
        }
        .lineLimit(1)
        .padding(.leading, 11)
        .padding(.bottom, 6)
        .allowsHitTesting(false)
    }

    @ViewBuilder
    private var contextMenu: some View {
        Menu {
            ForEach(TL.speedPresets, id: \.self) { speed in
                Button { viewModel.setSpeed(speed, clipID: clip.id) } label: {
                    if abs(clip.speed - speed) < 0.001 {
                        Label(EditorCoreTimeFormat.speed(speed), systemImage: "checkmark")
                    } else {
                        Text(EditorCoreTimeFormat.speed(speed))
                    }
                }
            }
        } label: {
            Label("Hız", systemImage: "speedometer")
        }
        Divider()
        Button(role: .destructive) { viewModel.deleteClip(id: clip.id) } label: {
            Label("Klibi Sil", systemImage: "trash")
        }
        .disabled(!canDelete)
    }

    private func trimHandle(_ edge: HorizontalEdge, blockWidth: CGFloat) -> some View {
        let handleWidth = min(TL.handleWidth, max(blockWidth / 4, 3))
        let visible = isSelected || isHovering || trimOrigin != nil
        return ZStack {
            Color.clear
            if visible && blockWidth > 14 {
                RoundedRectangle(cornerRadius: 1.5)
                    .fill(isSelected ? Color.accentColor : Color.white.opacity(0.85))
                    .frame(width: 3.5, height: 22)
                    .shadow(color: .black.opacity(0.4), radius: 1)
            }
        }
        .frame(width: handleWidth)
        .frame(maxHeight: .infinity)
        .contentShape(Rectangle())
        .gesture(trimGesture(edge))
        .editorCoreCursor(.resizeLeftRight)
        .help(edge == .leading ? "Başlangıcı kırpmak için sürükle" : "Sonu kırpmak için sürükle")
        .allowsHitTesting(blockWidth >= TL.minBlockWidthForHandles || trimOrigin != nil)
    }

    private func trimGesture(_ edge: HorizontalEdge) -> some Gesture {
        DragGesture(minimumDistance: 0, coordinateSpace: .global)
            .onChanged { value in
                if trimOrigin == nil {
                    trimOrigin = clip
                    viewModel.selection = .clip(clip.id)
                    if viewModel.isPlaying { viewModel.pause() }
                }
                guard didTrim || abs(value.translation.width) >= TL.dragThreshold else { return }
                if !didTrim {
                    didTrim = true
                    viewModel.beginDrag()
                }
                guard let origin = trimOrigin, pps > 0 else { return }
                // Pixels -> output seconds -> source seconds of this clip.
                let delta = Double(value.translation.width) / pps * origin.speed
                switch edge {
                case .leading:
                    viewModel.trimClip(id: origin.id, sourceStart: origin.sourceStart + delta, sourceEnd: origin.sourceEnd)
                case .trailing:
                    viewModel.trimClip(id: origin.id, sourceStart: origin.sourceStart, sourceEnd: origin.sourceEnd + delta)
                }
            }
            .onEnded { _ in
                if didTrim { viewModel.endDrag() }
                trimOrigin = nil
                didTrim = false
            }
    }
}

/// Sparse thumbnail strip: one cached frame per tile.
private struct TimelineClipThumbnails: View {
    let clip: ClipSegment
    let pps: Double
    let width: CGFloat
    let height: CGFloat
    let aspect: CGFloat
    let built: ClosedRange<CGFloat>
    let store: TimelineThumbnailStore

    var body: some View {
        if store.hasThumbnails, pps > 0, width > 4 {
            let tileWidth = max(28, (height * aspect).rounded())
            let tiles = TL.tiles(max(1, Int((width / tileWidth).rounded(.up))), width: tileWidth, in: built)
            HStack(spacing: 0) {
                Color.clear.frame(width: CGFloat(tiles.lowerBound) * tileWidth)
                ForEach(tiles, id: \.self) { index in
                    tile(index: index, tileWidth: tileWidth)
                }
            }
            .frame(width: width, height: height, alignment: .leading)
            .clipped()
            .allowsHitTesting(false)
        }
    }

    @ViewBuilder
    private func tile(index: Int, tileWidth: CGFloat) -> some View {
        let outputOffset = (Double(index) + 0.5) * Double(tileWidth) / pps
        let source = min(clip.sourceStart + outputOffset * clip.speed, clip.sourceEnd)
        if let image = store.image(atSource: source) {
            Image(decorative: image, scale: 1)
                .resizable()
                .aspectRatio(contentMode: .fill)
                .frame(width: tileWidth, height: height)
                .clipped()
                .overlay(alignment: .trailing) {
                    Rectangle().fill(Color.black.opacity(0.28)).frame(width: 1)
                }
        } else {
            Color.clear.frame(width: tileWidth, height: height)
        }
    }
}

/// Generates a small set of evenly spaced frames from screen.mov once, in the background.
@MainActor
@Observable
private final class TimelineThumbnailStore {
    private(set) var images: [Int: CGImage] = [:]
    private(set) var count = 0
    private(set) var step: Double = 1

    @ObservationIgnored private var task: Task<Void, Never>?
    @ObservationIgnored private var loadedURL: URL?

    var hasThumbnails: Bool { !images.isEmpty }

    func load(url: URL, duration: Double) {
        guard loadedURL != url else { return }
        loadedURL = url
        task?.cancel()
        images = [:]
        guard duration.isFinite, duration > 0, FileManager.default.fileExists(atPath: url.path) else {
            count = 0
            return
        }
        let total = min(120, max(8, Int((duration / 1.5).rounded(.up))))
        let step = duration / Double(total)
        self.count = total
        self.step = step
        let times = (0..<total).map { CMTime(seconds: (Double($0) + 0.5) * step, preferredTimescale: 600) }

        task = Task { [weak self] in
            let generator = AVAssetImageGenerator(asset: AVURLAsset(url: url))
            generator.appliesPreferredTrackTransform = true
            generator.maximumSize = CGSize(width: 220, height: 220)
            let tolerance = CMTime(seconds: step / 2, preferredTimescale: 600)
            generator.requestedTimeToleranceBefore = tolerance
            generator.requestedTimeToleranceAfter = tolerance

            var batch: [Int: CGImage] = [:]
            for await result in generator.images(for: times) {
                if Task.isCancelled { return }
                guard case .success(let requested, let image, _) = result else { continue }
                let index = Int((requested.seconds / step - 0.5).rounded())
                batch[index] = image
                if batch.count >= 8 {
                    self?.merge(batch)
                    batch.removeAll()
                }
            }
            if !Task.isCancelled { self?.merge(batch) }
        }
    }

    func image(atSource seconds: Double) -> CGImage? {
        guard count > 0, step > 0, seconds.isFinite else { return nil }
        let index = min(max(Int(seconds / step), 0), count - 1)
        if let exact = images[index] { return exact }
        // Not generated (yet): borrow the closest neighbour.
        for distance in 1...3 {
            if let image = images[index - distance] ?? images[index + distance] { return image }
        }
        return nil
    }

    private func merge(_ batch: [Int: CGImage]) {
        guard !batch.isEmpty else { return }
        images.merge(batch) { _, new in new }
    }
}

// MARK: - Blocks on a lane

/// Where a zoom, a layout or a mask lies in the timeline, OUTPUT seconds.
private struct TimelinePlacement<Segment: Identifiable>: Identifiable {
    let segment: Segment
    let start: Double
    let end: Double
    var id: Segment.ID { segment.id }

    /// nil when it lies entirely inside cut-out material.
    init?(_ segment: Segment, sourceStart: Double, sourceEnd: Double, in map: TimeMap) {
        self.segment = segment
        start = map.nearestOutputTime(atSource: sourceStart)
        end = map.nearestOutputTime(atSource: sourceEnd)
        if !(end - start > 0.001) { return nil }
    }

    func width(pps: Double) -> CGFloat { max(CGFloat((end - start) * pps), TL.minBlockWidth) }

    /// Whether output time t is under the block, which can be drawn wider than the segment is long.
    func covers(_ t: Double, pps: Double) -> Bool { t >= start && t <= start + Double(width(pps: pps)) / pps }
}

/// The track of the zooms, of the layouts or of the masks: a click on an empty place of the lane adds one there.
private struct TimelineLane<Segment: Identifiable, Block: View>: View where Segment.ID == UUID {
    let placements: [TimelinePlacement<Segment>]
    let selectedID: UUID?
    let width: CGFloat
    let height: CGFloat
    let blockHeight: CGFloat
    let pps: Double
    /// Length of the whole timeline, OUTPUT seconds.
    let total: Double
    let built: ClosedRange<CGFloat>
    let tint: Color
    let help: LocalizedStringResource
    /// Shown while there is nothing on the lane.
    var hint: LocalizedStringResource?
    /// What a click at this time would add.
    let ghost: (Double) -> ClosedRange<Double>
    let add: (Double) -> Void
    @ViewBuilder let block: (TimelinePlacement<Segment>) -> Block

    @State private var hoverX: CGFloat?

    var body: some View {
        let laneWidth = max(CGFloat(total * pps), 0)
        let blockY = (height - blockHeight) / 2

        ZStack(alignment: .topLeading) {
            // Lane + click-to-add area (gesture coordinates are relative to the lane: x = 0 is output time 0).
            RoundedRectangle(cornerRadius: 7, style: .continuous)
                .fill(TLColor.lane)
                .frame(width: laneWidth, height: height)
                .contentShape(Rectangle())
                .gesture(
                    SpatialTapGesture()
                        .onEnded { value in
                            if let t = emptyTime(atX: value.location.x) { add(t) }
                        }
                )
                .onContinuousHover { phase in
                    switch phase {
                    case .active(let location): hoverX = location.x
                    case .ended: hoverX = nil
                    }
                }
                .help(Text(help))
                .padding(.leading, TL.leading)

            if let hint, placements.isEmpty && laneWidth > 180 {
                Text(hint)
                    .font(.system(size: 11))
                    .foregroundStyle(.tertiary)
                    .frame(height: height)
                    .offset(x: TL.leading + 12)
                    .allowsHitTesting(false)
            }

            if let hoverX, let t = emptyTime(atX: hoverX) {
                let range = ghost(t)
                RoundedRectangle(cornerRadius: 6, style: .continuous)
                    .strokeBorder(tint.opacity(0.6), style: StrokeStyle(lineWidth: 1.2, dash: [4, 3]))
                    .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(tint.opacity(0.12)))
                    .overlay(Image(systemName: "plus").font(.system(size: 11, weight: .bold)).foregroundStyle(tint))
                    .frame(width: max(CGFloat((range.upperBound - range.lowerBound) * pps), TL.minBlockWidth),
                           height: blockHeight)
                    .offset(x: TL.x(forOutput: range.lowerBound, pps: pps), y: blockY)
                    .allowsHitTesting(false)
            }

            // The selected one stays, as it may be in the middle of a drag.
            ForEach(placements.filter {
                $0.id == selectedID || TL.isIn(built, outputStart: $0.start, outputEnd: $0.end, pps: pps)
            }) { placement in
                block(placement)
                    .frame(width: placement.width(pps: pps), height: blockHeight)
                    .offset(x: TL.x(forOutput: placement.start, pps: pps), y: blockY)
                    .zIndex(placement.id == selectedID ? 1 : 0)
            }
        }
        .frame(width: width, height: height, alignment: .topLeading)
    }

    /// The output time at this place of the lane, if there is nothing yet.
    private func emptyTime(atX x: CGFloat) -> Double? {
        guard pps > 0, total > 0 else { return nil }
        let t = Double(x) / pps
        guard t >= 0, t <= total, !placements.contains(where: { $0.covers(t, pps: pps) }) else { return nil }
        return t
    }
}

/// A zoom, a layout or a mask on its lane: can be moved, and resized at its edges. The mouse down selects it; playback
/// pauses only once it is really being edited, so a plain click just selects.
private struct TimelineBlock<Caption: View>: View {
    let viewModel: EditorViewModel
    let item: EditorSelection
    /// OUTPUT seconds
    let start: Double
    let end: Double
    /// SOURCE seconds
    let sourceStart: Double
    let sourceEnd: Double
    let pps: Double
    let isSelected: Bool
    let colors: [Color]
    /// It cannot be made shorter than this, OUTPUT seconds.
    let shortest: Double
    /// SOURCE seconds that its edges stick to, like to the playhead and to the cuts.
    var stops: () -> [Double] = { [] }
    /// Gets SOURCE seconds.
    let change: (_ start: Double, _ end: Double) -> Void
    @ViewBuilder let label: (_ width: CGFloat) -> Caption

    /// What it was when the mouse went down.
    private struct Origin {
        let start: Double
        let end: Double
        let sourceStart: Double
        let sourceEnd: Double
        let map: TimeMap
        /// OUTPUT seconds that its edges stick to
        let stops: [Double]
    }

    @State private var origin: Origin?
    @State private var didMove = false
    @State private var isHovering = false

    var body: some View {
        let width = CGFloat((end - start) * pps)
        let shape = RoundedRectangle(cornerRadius: 6, style: .continuous)
        ZStack(alignment: .leading) {
            shape.fill(LinearGradient(colors: colors, startPoint: .top, endPoint: .bottom))
            if width > 34 {
                HStack(spacing: 4) { label(width) }
                    .foregroundStyle(.white)
                    .lineLimit(1)
                    .padding(.leading, 9)
                    .allowsHitTesting(false)
            }
        }
        .clipShape(shape)
        .overlay {
            shape.strokeBorder(isSelected ? Color.accentColor : Color.white.opacity(isHovering ? 0.45 : 0.2),
                               lineWidth: isSelected ? 2.5 : 1)
                .allowsHitTesting(false)
        }
        .shadow(color: .black.opacity(isSelected ? 0.3 : 0.15), radius: isSelected ? 3 : 1, y: 1)
        .contentShape(shape)
        .gesture(moveGesture)
        .overlay(alignment: .leading) { resizeHandle(.leading, blockWidth: width) }
        .overlay(alignment: .trailing) { resizeHandle(.trailing, blockWidth: width) }
        .onHover { isHovering = $0 }
    }

    /// - isEdge: the playhead stays where it is, because the edge may be meant to go there.
    private func beginDragIfNeeded(isEdge: Bool) {
        guard origin == nil else { return }
        let map = viewModel.timeMap
        viewModel.select(item, showing: !isEdge)
        var places = [viewModel.currentTime]
        places += map.entries.map(\.outputEnd)
        places += stops().map { map.nearestOutputTime(atSource: $0) }
        origin = Origin(start: start, end: end, sourceStart: sourceStart, sourceEnd: sourceEnd, map: map, stops: places)
    }

    /// True once the mouse has moved far enough to mean it.
    private func isDragging(_ value: DragGesture.Value, isEdge: Bool = false) -> Bool {
        beginDragIfNeeded(isEdge: isEdge)
        if didMove { return true }
        guard abs(value.translation.width) >= TL.dragThreshold else { return false }
        didMove = true
        if viewModel.isPlaying { viewModel.pause() }
        viewModel.beginDrag()
        return true
    }

    private func dragEnded() {
        if didMove { viewModel.endDrag() } else { viewModel.select(item, showing: true) }
        origin = nil
        didMove = false
    }

    /// How far this time is from a stop, if it is close enough to stick to it; not while the option key is held.
    private func pull(_ time: Double, _ origin: Origin) -> Double {
        guard !NSEvent.modifierFlags.contains(.option) else { return 0 }
        let distance = origin.stops.map { $0 - time }.min { abs($0) < abs($1) } ?? 0
        return abs(distance) * pps < Double(TL.snapping) ? distance : 0
    }

    private var moveGesture: some Gesture {
        DragGesture(minimumDistance: 0, coordinateSpace: .global)
            .onChanged { value in
                guard isDragging(value), let origin, pps > 0 else { return }
                let length = origin.end - origin.start
                let total = origin.map.outputDuration
                var start = origin.start + Double(value.translation.width) / pps
                let atStart = pull(start, origin), atEnd = pull(start + length, origin)
                start += atStart != 0 && (atEnd == 0 || abs(atStart) <= abs(atEnd)) ? atStart : atEnd
                start = min(max(start, 0), max(total - length, 0))
                change(origin.map.sourceTime(atOutput: start), origin.map.sourceEndTime(atOutput: start + length))
            }
            .onEnded { _ in dragEnded() }
    }

    private func resizeHandle(_ edge: HorizontalEdge, blockWidth: CGFloat) -> some View {
        let handleWidth = min(TL.handleWidth, max(blockWidth / 4, 3))
        return ZStack {
            Color.clear
            if (isSelected || isHovering) && blockWidth > 18 {
                Capsule()
                    .fill(Color.white.opacity(0.9))
                    .frame(width: 3, height: 14)
            }
        }
        .frame(width: handleWidth)
        .frame(maxHeight: .infinity)
        .contentShape(Rectangle())
        .gesture(resizeGesture(edge))
        .editorCoreCursor(.resizeLeftRight)
        .allowsHitTesting(blockWidth >= TL.minBlockWidthForHandles || origin != nil)
    }

    private func resizeGesture(_ edge: HorizontalEdge) -> some Gesture {
        DragGesture(minimumDistance: 0, coordinateSpace: .global)
            .onChanged { value in
                guard isDragging(value, isEdge: true), let origin, pps > 0 else { return }
                var time = (edge == .leading ? origin.start : origin.end) + Double(value.translation.width) / pps
                time += pull(time, origin)
                switch edge {
                case .leading:
                    let start = min(max(time, 0), origin.end - shortest)
                    change(origin.map.sourceTime(atOutput: start), origin.sourceEnd)
                case .trailing:
                    let end = max(min(time, origin.map.outputDuration), origin.start + shortest)
                    change(origin.sourceStart, origin.map.sourceEndTime(atOutput: end))
                }
            }
            .onEnded { _ in dragEnded() }
    }
}

// MARK: - Zoom track

private struct TimelineZoomTrack: View {
    let viewModel: EditorViewModel
    let width: CGFloat
    let pps: Double
    let built: ClosedRange<CGFloat>

    var body: some View {
        let map = viewModel.timeMap
        let placements = viewModel.project.zooms.compactMap {
            TimelinePlacement($0, sourceStart: $0.start, sourceEnd: $0.end, in: map)
        }
        let selectedID = viewModel.selectedZoom?.id
        TimelineLane(placements: placements, selectedID: selectedID, width: width,
                     height: TL.zoomTrackHeight, blockHeight: TL.zoomBlockHeight, pps: pps, total: map.outputDuration,
                     built: built, tint: .purple, help: "Zoom eklemek için boş alana tıkla", hint: "Zoom eklemek için buraya tıkla",
                     ghost: { t in viewModel.newZoomRange(atOutput: t) },
                     add: { t in viewModel.addZoom(atOutput: t) }) { placement in
            TimelineZoomBlock(viewModel: viewModel, zoom: placement.segment, outStart: placement.start,
                              outEnd: placement.end, pps: pps, isSelected: placement.id == selectedID)
        }
    }
}

private struct TimelineZoomBlock: View {
    let viewModel: EditorViewModel
    let zoom: ZoomSegment
    let outStart: Double
    let outEnd: Double
    let pps: Double
    let isSelected: Bool

    var body: some View {
        TimelineBlock(viewModel: viewModel, item: .zoom(zoom.id), start: outStart, end: outEnd,
                      sourceStart: zoom.start, sourceEnd: zoom.end, pps: pps, isSelected: isSelected,
                      colors: zoom.isAuto ? [TLColor.autoZoomTop, TLColor.autoZoomBottom] : [TLColor.zoomTop, TLColor.zoomBottom],
                      shortest: EditorViewModel.minimumZoomLength,
                      change: { start, end in
                          var z = currentZoom
                          z.start = start
                          z.end = end
                          viewModel.updateZoom(z)
                      }) { width in
            Image(systemName: "magnifyingglass")
                .font(.system(size: 10, weight: .bold))
            Text(String(format: "%.1fx", zoom.scale))
                .font(.system(size: 11, weight: .semibold).monospacedDigit())
            if width > 92, case .manual = zoom.focus {
                Image(systemName: "scope")
                    .font(.system(size: 9.5, weight: .bold))
                    .opacity(0.85)
            }
            if width > 110, zoom.isAuto {
                Text("Oto")
                    .font(.system(size: 9, weight: .bold))
                    .opacity(0.75)
            }
        }
        .contextMenu { contextMenu }
        .help(zoom.isAuto ? "Otomatik zoom · \(String(format: "%.1fx", zoom.scale))"
                          : "Zoom · \(String(format: "%.1fx", zoom.scale))")
    }

    @ViewBuilder
    private var contextMenu: some View {
        Menu {
            ForEach(TL.scalePresets, id: \.self) { scale in
                Button { setScale(scale) } label: {
                    if abs(zoom.scale - scale) < 0.001 {
                        Label(String(format: "%.2gx", scale), systemImage: "checkmark")
                    } else {
                        Text(String(format: "%.2gx", scale))
                    }
                }
            }
        } label: {
            Label("Ölçek", systemImage: "plus.magnifyingglass")
        }
        // Only where there is a pointer to follow.
        if viewModel.project.screen.hasPointer {
            Button {
                var z = currentZoom
                z.focus = .followCursor
                viewModel.updateZoom(z)
            } label: {
                if case .followCursor = zoom.focus {
                    Label("İmleci Takip Et", systemImage: "checkmark")
                } else {
                    Text("İmleci Takip Et")
                }
            }
            Button {
                var z = currentZoom
                if case .manual = z.focus { return }
                z.focus = viewModel.newManualFocus
                viewModel.updateZoom(z)
                viewModel.selection = .zoom(z.id)
            } label: {
                if case .manual = zoom.focus {
                    Label("Sabit Odak", systemImage: "checkmark")
                } else {
                    Text("Sabit Odak")
                }
            }
            Divider()
        }
        Button(role: .destructive) { viewModel.deleteZoom(id: zoom.id) } label: {
            Label("Zoomu Sil", systemImage: "trash")
        }
    }

    /// The zoom as currently stored (non-time fields may have changed since this view was built).
    private var currentZoom: ZoomSegment {
        viewModel.project.zooms.first { $0.id == zoom.id } ?? zoom
    }

    private func setScale(_ scale: Double) {
        var z = currentZoom
        z.scale = scale
        viewModel.updateZoom(z)
    }
}

// MARK: - Layout track

/// Only there while parts of the video have layouts of their own. Where they overlap, the one that begins last is seen.
private struct TimelineLayoutTrack: View {
    let viewModel: EditorViewModel
    let width: CGFloat
    let pps: Double
    let built: ClosedRange<CGFloat>

    var body: some View {
        let map = viewModel.timeMap
        let placements = viewModel.project.layouts.compactMap {
            TimelinePlacement($0, sourceStart: $0.start, sourceEnd: $0.end, in: map)
        }
        let selectedID = viewModel.selectedLayout?.id
        TimelineLane(placements: placements, selectedID: selectedID, width: width,
                     height: TL.thinTrackHeight, blockHeight: TL.thinBlockHeight, pps: pps, total: map.outputDuration,
                     built: built, tint: TLColor.layoutGhost, help: "Görünüm eklemek için boş alana tıkla",
                     ghost: { t in viewModel.newLayoutRange(atOutput: t) },
                     add: { t in viewModel.addLayout(atOutput: t) }) { placement in
            block(placement, isSelected: placement.id == selectedID)
        }
    }

    private func block(_ placement: TimelinePlacement<LayoutSegment>, isSelected: Bool) -> some View {
        let part = placement.segment
        return TimelineBlock(viewModel: viewModel, item: .layout(part.id), start: placement.start, end: placement.end,
                             sourceStart: part.start, sourceEnd: part.end, pps: pps, isSelected: isSelected,
                             colors: [TLColor.layoutTop, TLColor.layoutBottom],
                             shortest: EditorViewModel.minimumLayoutLength,
                             stops: {
                                 viewModel.project.layouts.filter { $0.id != part.id }.flatMap { [$0.start, $0.end] }
                             },
                             change: { start, end in
                                 viewModel.updateLayout(id: part.id) {
                                     $0.start = start
                                     $0.end = end
                                 }
                             }) { width in
            InsLayoutSign(placement: part)
            if width > 74 {
                Text(part.title)
                    .font(.system(size: 10.5, weight: .semibold))
            }
        }
        .contextMenu { contextMenu(for: part) }
        .help("Görünüm · \(part.title)")
    }

    @ViewBuilder
    private func contextMenu(for part: LayoutSegment) -> some View {
        let isWide = Arrangement.isWide(viewModel.project)
        ForEach(LayoutKind.allCases) { kind in
            let title = part.like(kind, isWide: isWide).title
            Button { viewModel.updateLayout(id: part.id, coalesce: false) { $0.become(kind, isWide: isWide) } } label: {
                if part.kind == kind {
                    Label(title, systemImage: "checkmark")
                } else {
                    Text(title)
                }
            }
        }
        Divider()
        Button(role: .destructive) { viewModel.deleteLayout(id: part.id) } label: {
            Label("Görünümü Sil", systemImage: "trash")
        }
    }
}

// MARK: - Mask track

/// Only there while the project has masks. They may overlap.
private struct TimelineMaskTrack: View {
    let viewModel: EditorViewModel
    let width: CGFloat
    let pps: Double
    let built: ClosedRange<CGFloat>

    var body: some View {
        let map = viewModel.timeMap
        let placements = viewModel.project.masks.compactMap {
            TimelinePlacement($0, sourceStart: $0.start, sourceEnd: $0.end, in: map)
        }
        let selectedID = viewModel.selectedMask?.id
        TimelineLane(placements: placements, selectedID: selectedID, width: width,
                     height: TL.thinTrackHeight, blockHeight: TL.thinBlockHeight, pps: pps, total: map.outputDuration,
                     built: built, tint: TLColor.maskGhost, help: "Maske eklemek için boş alana tıkla",
                     ghost: { t in viewModel.newMaskRange(atOutput: t) },
                     add: { t in viewModel.addMask(atOutput: t) }) { placement in
            block(placement, isSelected: placement.id == selectedID)
        }
    }

    private func block(_ placement: TimelinePlacement<MaskSegment>, isSelected: Bool) -> some View {
        let mask = placement.segment
        return TimelineBlock(viewModel: viewModel, item: .mask(mask.id), start: placement.start, end: placement.end,
                             sourceStart: mask.start, sourceEnd: mask.end, pps: pps, isSelected: isSelected,
                             colors: [TLColor.maskTop, TLColor.maskBottom], shortest: EditorViewModel.minimumMaskLength,
                             change: { start, end in
                                 viewModel.updateMask(id: mask.id) {
                                     $0.start = start
                                     $0.end = end
                                 }
                             }) { width in
            Image(systemName: "eye.slash")
                .font(.system(size: 9.5, weight: .bold))
            if width > 74 {
                Text(mask.kind.title)
                    .font(.system(size: 10.5, weight: .semibold))
            }
        }
        .contextMenu {
            ForEach(MaskKind.allCases) { kind in
                Button { viewModel.updateMask(id: mask.id, coalesce: false) { $0.kind = kind } } label: {
                    if mask.kind == kind {
                        Label(kind.title, systemImage: "checkmark")
                    } else {
                        Text(kind.title)
                    }
                }
            }
            Divider()
            Button(role: .destructive) { viewModel.deleteMask(id: mask.id) } label: {
                Label("Maskeyi Sil", systemImage: "trash")
            }
        }
        .help("Maske · \(mask.kind.title)")
    }
}

// MARK: - Playhead

private struct TimelinePlayhead: View {
    let viewModel: EditorViewModel
    let pps: Double
    let height: CGFloat

    @State private var resumeAfterScrub: Bool?

    private let handleWidth: CGFloat = 13
    private let handleHeight: CGFloat = 16

    var body: some View {
        let x = TL.x(forOutput: viewModel.currentTime, pps: pps)
        let top = TL.rulerHeight - handleHeight
        VStack(spacing: 0) {
            TimelinePlayheadHandle()
                .fill(TLColor.playhead)
                .frame(width: handleWidth, height: handleHeight)
                .shadow(color: .black.opacity(0.35), radius: 1.5, y: 1)
                .contentShape(Rectangle().inset(by: -5))
                .gesture(scrubGesture)
                .editorCoreCursor(.resizeLeftRight)
                .help("Oynatma başlığı — sürükleyerek konumu değiştirin")
            Rectangle()
                .fill(TLColor.playhead)
                .frame(width: 1.5)
                .frame(maxHeight: .infinity)
                .allowsHitTesting(false)
        }
        .frame(width: handleWidth, height: max(height - top, handleHeight))
        .offset(x: x - handleWidth / 2, y: top)
    }

    private var scrubGesture: some Gesture {
        DragGesture(minimumDistance: 0, coordinateSpace: .named(TL.contentSpace))
            .onChanged { value in
                if resumeAfterScrub == nil {
                    resumeAfterScrub = viewModel.isPlaying
                    if viewModel.isPlaying { viewModel.pause() }
                }
                viewModel.seek(toOutput: TL.outputTime(forX: value.location.x, pps: pps))
            }
            .onEnded { _ in
                if resumeAfterScrub == true { viewModel.play() }
                resumeAfterScrub = nil
            }
    }
}

private struct TimelinePlayheadHandle: Shape {
    func path(in r: CGRect) -> Path {
        let corner: CGFloat = 3
        let shoulder = r.maxY - r.width * 0.45
        var p = Path()
        p.move(to: CGPoint(x: r.minX + corner, y: r.minY))
        p.addLine(to: CGPoint(x: r.maxX - corner, y: r.minY))
        p.addQuadCurve(to: CGPoint(x: r.maxX, y: r.minY + corner), control: CGPoint(x: r.maxX, y: r.minY))
        p.addLine(to: CGPoint(x: r.maxX, y: shoulder))
        p.addLine(to: CGPoint(x: r.midX, y: r.maxY))
        p.addLine(to: CGPoint(x: r.minX, y: shoulder))
        p.addLine(to: CGPoint(x: r.minX, y: r.minY + corner))
        p.addQuadCurve(to: CGPoint(x: r.minX + corner, y: r.minY), control: CGPoint(x: r.minX, y: r.minY))
        p.closeSubpath()
        return p
    }
}
