import SwiftUI
import AVFoundation
import AppKit

/// Timeline in OUTPUT time: ruler, playhead (drag to scrub), clip track (select, trim edges,
/// speed badge), zoom track (click empty space to add, drag to move, drag edges to resize, select),
/// toolbar row (split, delete, add zoom, auto-zoom, timeline zoom slider).
/// OWNER: editor-core agent.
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

    var body: some View {
        VStack(spacing: 0) {
            TimelineToolbar(viewModel: viewModel, ppsRange: ppsRange)
            Divider()
            HStack(spacing: 0) {
                TimelineTrackHeaders()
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
            let contentHeight = max(geo.size.height, TL.contentHeight)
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
    static let bottomPadding: CGFloat = 10
    static let handleWidth: CGFloat = 9
    static let minZoomOutput = 0.3
    static let newZoomDuration = 2.0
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

    static var contentHeight: CGFloat {
        rulerHeight + gap + clipTrackHeight + gap + zoomTrackHeight + bottomPadding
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

    /// Output range at which a zoom is visible; nil when it lies entirely inside cut-out material.
    static func outputRange(of zoom: ZoomSegment, in map: TimeMap) -> ClosedRange<Double>? {
        let start = map.nearestOutputTime(atSource: zoom.start)
        let end = map.nearestOutputTime(atSource: zoom.end)
        guard end - start > 0.001 else { return nil }
        return start...end
    }
}

private enum TLColor {
    static let clipTop = Color(red: 0.26, green: 0.38, blue: 0.60)
    static let clipBottom = Color(red: 0.17, green: 0.26, blue: 0.44)
    static let zoomTop = Color(red: 0.63, green: 0.41, blue: 0.98)
    static let zoomBottom = Color(red: 0.50, green: 0.30, blue: 0.88)
    static let autoZoomTop = Color(red: 0.48, green: 0.45, blue: 0.97)
    static let autoZoomBottom = Color(red: 0.36, green: 0.33, blue: 0.85)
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
            .disabled(!viewModel.canDeleteSelection)
            .help("Seçili klibi ya da zoomu sil (⌫)")

            Divider().frame(height: 18)

            Button { viewModel.addZoom(atOutput: viewModel.currentTime) } label: {
                Label("Zoom Ekle", systemImage: "plus.magnifyingglass")
            }
            .disabled(viewModel.outputDuration <= 0)
            .help("Oynatma başlığına 2 saniyelik zoom ekle (Z)")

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
            .help("Otomatik zoom: tıklamalardan yeniden oluştur veya tüm zoomları kaldır")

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
        .disabled(!viewModel.canSplitAtPlayhead)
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
    var body: some View {
        VStack(spacing: 0) {
            Color.clear.frame(height: TL.rulerHeight + TL.gap)
            header("film", help: "Klipler")
                .frame(height: TL.clipTrackHeight)
            Color.clear.frame(height: TL.gap)
            header("plus.magnifyingglass", help: "Zoomlar")
                .frame(height: TL.zoomTrackHeight)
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
                didTrim = true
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

// MARK: - Zoom track

private struct TimelineZoomPlacement: Identifiable {
    let zoom: ZoomSegment
    let start: Double
    let end: Double
    var id: UUID { zoom.id }

    func width(pps: Double) -> CGFloat { max(CGFloat((end - start) * pps), TL.minBlockWidth) }

    /// Whether output time t is under the block, which can be drawn wider than the zoom is long.
    func covers(_ t: Double, pps: Double) -> Bool { t >= start && t <= start + Double(width(pps: pps)) / pps }
}

private struct TimelineZoomTrack: View {
    let viewModel: EditorViewModel
    let width: CGFloat
    let pps: Double
    let built: ClosedRange<CGFloat>

    @State private var hoverX: CGFloat?

    var body: some View {
        let map = viewModel.timeMap
        let total = map.outputDuration
        let placements: [TimelineZoomPlacement] = viewModel.project.zooms.compactMap { zoom in
            TL.outputRange(of: zoom, in: map).map { TimelineZoomPlacement(zoom: zoom, start: $0.lowerBound, end: $0.upperBound) }
        }
        let selectedID: UUID? = {
            if case .zoom(let id)? = viewModel.selection { return id }
            return nil
        }()
        let laneWidth = max(CGFloat(total * pps), 0)
        let blockY = (TL.zoomTrackHeight - TL.zoomBlockHeight) / 2

        ZStack(alignment: .topLeading) {
            // Lane + click-to-add area (gesture coordinates are relative to the lane: x = 0 is output time 0).
            RoundedRectangle(cornerRadius: 7, style: .continuous)
                .fill(TLColor.lane)
                .frame(width: laneWidth, height: TL.zoomTrackHeight)
                .contentShape(Rectangle())
                .gesture(
                    SpatialTapGesture()
                        .onEnded { value in
                            let t = Double(value.location.x) / pps
                            guard pps > 0, t >= 0, t <= total else { return }
                            if placements.contains(where: { $0.covers(t, pps: pps) }) { return }
                            viewModel.addZoom(atOutput: t, duration: TL.newZoomDuration)
                        }
                )
                .onContinuousHover { phase in
                    switch phase {
                    case .active(let location): hoverX = location.x
                    case .ended: hoverX = nil
                    }
                }
                .help("Zoom eklemek için boş alana tıkla")
                .padding(.leading, TL.leading)

            if placements.isEmpty && laneWidth > 180 {
                Text("Zoom eklemek için buraya tıkla")
                    .font(.system(size: 11))
                    .foregroundStyle(.tertiary)
                    .frame(height: TL.zoomTrackHeight)
                    .offset(x: TL.leading + 12)
                    .allowsHitTesting(false)
            }

            if let ghost = ghostRange(placements: placements, total: total) {
                RoundedRectangle(cornerRadius: 6, style: .continuous)
                    .strokeBorder(Color.purple.opacity(0.6), style: StrokeStyle(lineWidth: 1.2, dash: [4, 3]))
                    .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(Color.purple.opacity(0.12)))
                    .overlay(Image(systemName: "plus").font(.system(size: 11, weight: .bold)).foregroundStyle(Color.purple))
                    .frame(width: max(CGFloat((ghost.upperBound - ghost.lowerBound) * pps), TL.minBlockWidth),
                           height: TL.zoomBlockHeight)
                    .offset(x: TL.x(forOutput: ghost.lowerBound, pps: pps), y: blockY)
                    .allowsHitTesting(false)
            }

            // The selected one stays, as it may be in the middle of a drag.
            ForEach(placements.filter {
                $0.id == selectedID || TL.isIn(built, outputStart: $0.start, outputEnd: $0.end, pps: pps)
            }) { placement in
                TimelineZoomBlock(viewModel: viewModel, zoom: placement.zoom, outStart: placement.start,
                                  outEnd: placement.end, pps: pps, isSelected: placement.id == selectedID)
                    .frame(width: placement.width(pps: pps), height: TL.zoomBlockHeight)
                    .offset(x: TL.x(forOutput: placement.start, pps: pps), y: blockY)
            }
        }
        .frame(width: width, height: TL.zoomTrackHeight, alignment: .topLeading)
    }

    /// Preview of the zoom a click would add at the hovered position.
    private func ghostRange(placements: [TimelineZoomPlacement], total: Double) -> ClosedRange<Double>? {
        guard let hoverX, pps > 0, total > 0 else { return nil }
        let t = Double(hoverX) / pps
        guard t >= 0, t <= total else { return nil }
        if placements.contains(where: { $0.covers(t, pps: pps) }) { return nil }
        let length = min(TL.newZoomDuration, total)
        let start = min(t, max(0, total - length))
        var end = min(start + length, total)
        if let next = placements.filter({ $0.start > start }).map(\.start).min(), next < end,
           next - start >= TL.minZoomOutput {
            end = next
        }
        return end > start ? start...end : nil
    }
}

private struct TimelineZoomDragOrigin {
    let zoom: ZoomSegment
    let outStart: Double
    let outEnd: Double
    let map: TimeMap
}

private struct TimelineZoomBlock: View {
    let viewModel: EditorViewModel
    let zoom: ZoomSegment
    let outStart: Double
    let outEnd: Double
    let pps: Double
    let isSelected: Bool

    @State private var origin: TimelineZoomDragOrigin?
    @State private var didMove = false
    @State private var isHovering = false

    var body: some View {
        let width = CGFloat((outEnd - outStart) * pps)
        let shape = RoundedRectangle(cornerRadius: 6, style: .continuous)
        let colors = zoom.isAuto ? [TLColor.autoZoomTop, TLColor.autoZoomBottom] : [TLColor.zoomTop, TLColor.zoomBottom]
        ZStack(alignment: .leading) {
            shape.fill(LinearGradient(colors: colors, startPoint: .top, endPoint: .bottom))
            if width > 34 {
                HStack(spacing: 4) {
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
            z.focus = .manual(x: 0.5, y: 0.5)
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

    /// Mouse down on the block or a handle: remember where the zoom was and select it. Playback pauses only
    /// once the zoom is really being edited, so a plain click just selects.
    private func beginDragIfNeeded(pausing: Bool) {
        if origin == nil {
            origin = TimelineZoomDragOrigin(zoom: currentZoom, outStart: outStart, outEnd: outEnd, map: viewModel.timeMap)
            viewModel.selection = .zoom(zoom.id)
        }
        if pausing && viewModel.isPlaying { viewModel.pause() }
    }

    /// True once the mouse has moved far enough to mean it.
    private func isDragging(_ value: DragGesture.Value) -> Bool {
        beginDragIfNeeded(pausing: false)
        if didMove { return true }
        guard abs(value.translation.width) >= TL.dragThreshold else { return false }
        didMove = true
        beginDragIfNeeded(pausing: true)
        return true
    }

    private var moveGesture: some Gesture {
        DragGesture(minimumDistance: 0, coordinateSpace: .global)
            .onChanged { value in
                guard isDragging(value), let origin, pps > 0 else { return }
                let length = origin.outEnd - origin.outStart
                let total = origin.map.outputDuration
                let start = min(max(origin.outStart + Double(value.translation.width) / pps, 0), max(total - length, 0))
                var z = currentZoom
                z.start = origin.map.sourceTime(atOutput: start)
                z.end = origin.map.zoomSourceEnd(atOutput: start + length)
                viewModel.updateZoom(z)
            }
            .onEnded { _ in
                origin = nil
                didMove = false
            }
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
                guard isDragging(value), let origin, pps > 0 else { return }
                let delta = Double(value.translation.width) / pps
                let total = origin.map.outputDuration
                var z = currentZoom
                switch edge {
                case .leading:
                    let start = min(max(origin.outStart + delta, 0), origin.outEnd - TL.minZoomOutput)
                    z.start = origin.map.sourceTime(atOutput: start)
                    z.end = origin.zoom.end
                case .trailing:
                    let end = max(min(origin.outEnd + delta, total), origin.outStart + TL.minZoomOutput)
                    z.start = origin.zoom.start
                    z.end = origin.map.zoomSourceEnd(atOutput: end)
                }
                viewModel.updateZoom(z)
            }
            .onEnded { _ in
                origin = nil
                didMove = false
            }
    }
}

private extension TimeMap {
    /// Source time for the END of a range at output time t: at an exact clip boundary this is the end of the
    /// earlier clip rather than the start of the next one.
    func zoomSourceEnd(atOutput t: Double) -> Double {
        for e in entries where t <= e.outputEnd + 1e-9 {
            let local = min(max(t - e.outputStart, 0), e.clip.outputDuration)
            return e.clip.sourceStart + local * e.clip.speed
        }
        return entries.last?.clip.sourceEnd ?? 0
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
