import SwiftUI
import AppKit
import UniformTypeIdentifiers

/// Sheet: format, quality, fps, subtitle file, estimated size, Save-as panel, progress bar, Cancel,
/// "Show in Finder" / "Copy to clipboard" on completion.
struct ExportSheet: View {
    @Bindable var viewModel: EditorViewModel
    @Environment(\.dismiss) private var dismiss

    @State private var exporter = Exporter()
    @State private var exportTask: Task<Void, Never>?
    @State private var destination: URL?
    @State private var startedAt: Date?
    @State private var isChoosingDestination = false
    @State private var didCopy = false

    init(viewModel: EditorViewModel) {
        _viewModel = Bindable(wrappedValue: viewModel)
    }

    var body: some View {
        VStack(spacing: 0) {
            header
            Divider()
            content
                .padding(.horizontal, 20)
                .padding(.vertical, 18)
                .frame(maxWidth: .infinity, alignment: .leading)
            Divider()
            footer
                .padding(.horizontal, 20)
                .padding(.vertical, 14)
        }
        .frame(width: 460)
        .interactiveDismissDisabled(exporter.isExporting)
        .animation(.snappy(duration: 0.25), value: phase)
        .onChange(of: exporter.state) { _, newState in
            switch newState {
            case .finished, .failed:
                // Long exports: let the user know when Kadraj is in the background.
                if !NSApp.isActive { NSApp.requestUserAttention(.informationalRequest) }
            default:
                break
            }
        }
        .onDisappear {
            // The sheet cannot be dismissed while exporting, but the editor window can still close.
            if exporter.isExporting { exporter.cancel() }
            exportTask?.cancel()
        }
    }

    // MARK: - Layout

    private var header: some View {
        HStack(spacing: 12) {
            ZStack {
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .fill(LinearGradient(colors: [Color.accentColor, Color.accentColor.opacity(0.72)],
                                         startPoint: .top, endPoint: .bottom))
                Image(systemName: "square.and.arrow.up")
                    .font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(.white)
                    .offset(y: -1)
            }
            .frame(width: 36, height: 36)

            VStack(alignment: .leading, spacing: 2) {
                Text("Dışa Aktar")
                    .font(.title3.weight(.semibold))
                Text(viewModel.project.name.isEmpty ? String(localized: "Adsız Kayıt") : viewModel.project.name)
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .truncationMode(.middle)
            }
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 20)
        .padding(.vertical, 16)
    }

    @ViewBuilder
    private var content: some View {
        switch exporter.state {
        case .idle, .cancelled:
            settingsContent
        case .exporting(let progress):
            exportingContent(progress: progress)
        case .finished(let url):
            finishedContent(url: url)
        case .failed(let message):
            failedContent(message: message)
        }
    }

    @ViewBuilder
    private var footer: some View {
        switch exporter.state {
        case .idle, .cancelled:
            HStack(spacing: 10) {
                Button("Vazgeç") { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Spacer()
                Button {
                    chooseDestinationAndExport()
                } label: {
                    Text("Dışa Aktar…").frame(minWidth: 96)
                }
                .buttonStyle(.borderedProminent)
                .keyboardShortcut(.defaultAction)
                .disabled(!canExport || isChoosingDestination)
            }
        case .exporting:
            HStack {
                Spacer()
                Button("İptal") { exporter.cancel() }
                    .keyboardShortcut(.cancelAction)
            }
        case .finished:
            HStack(spacing: 10) {
                Button("Yeniden Dışa Aktar") { resetToSettings() }
                Spacer()
                Button {
                    dismiss()
                } label: {
                    Text("Kapat").frame(minWidth: 70)
                }
                .buttonStyle(.borderedProminent)
                .keyboardShortcut(.defaultAction)
            }
        case .failed:
            HStack(spacing: 10) {
                Button("Kapat") { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Spacer()
                Button("Ayarlara Dön") { resetToSettings() }
                Button {
                    retry()
                } label: {
                    Text("Tekrar Dene").frame(minWidth: 80)
                }
                .buttonStyle(.borderedProminent)
                .keyboardShortcut(.defaultAction)
            }
        }
    }

    // MARK: - Settings

    private var settingsContent: some View {
        let project = viewModel.project
        let settings = project.export
        let isGIF = settings.format == .gif
        let longSide = Exporter.outputLongSide(for: project)
        let cappedBySource = !isGIF && longSide + 0.5 < settings.quality.longSide
        let cappedNote: LocalizedStringResource =
            "Kayıt çözünürlüğü daha düşük olduğu için çıktı \(ExpFormat.integer(longSide)) px ile sınırlanır."
        let enlarged = Exporter.enlargement(for: project)
        let enlargedNote: LocalizedStringResource =
            "Kaydın gösterilen bölümü \(ExpFormat.integer(enlarged?.from ?? 0)) px genişliğinde; videoda \(ExpFormat.integer(enlarged?.to ?? 0)) px'e büyütülür, bu onu keskinleştirmez."

        return VStack(alignment: .leading, spacing: 16) {
            if case .cancelled = exporter.state {
                ExpBanner(systemImage: "xmark.circle.fill",
                          text: "Dışa aktarma iptal edildi. Ayarları değiştirip yeniden deneyebilirsin.",
                          tint: .orange)
            }

            ExpField("Biçim",
                     note: isGIF ? "GIF'ler 15 fps ile ve sonsuz döngüde oluşturulur; ses içermez." : nil) {
                ExpSegmentedPicker("Biçim",
                                   selection: settingBinding(\.format),
                                   options: ExportFormat.allCases.map { (value: $0, label: $0.title) })
            }

            ExpField("Kalite",
                     note: isGIF ? "GIF en fazla 960px"
                         : (enlarged != nil ? enlargedNote : (cappedBySource ? cappedNote : nil))) {
                ExpSegmentedPicker("Kalite",
                                   selection: settingBinding(\.quality),
                                   options: ExportQuality.allCases.map { (value: $0, label: $0.title) })
                    .disabled(isGIF)
            }

            if !isGIF {
                ExpField("Kare hızı") {
                    ExpSegmentedPicker("Kare hızı",
                                       selection: settingBinding(\.fps),
                                       options: [(value: 30, label: "30 fps"), (value: 60, label: "60 fps")])
                }
                if viewModel.events.spoken != nil {
                    InsToggleRow("Altyazı dosyası",
                                 subtitle: "Videonun yanına .srt olarak konur; YouTube'a ayrıca yükleyebilirsin.",
                                 isOn: settingBinding(\.subtitleFile))
                }
            }

            summaryCard(project: project)

            if !canExport {
                ExpBanner(systemImage: "exclamationmark.triangle.fill",
                          text: "Dışa aktarılacak içerik yok. Zaman çizelgesinde en az bir klip bulunmalı.",
                          tint: .orange)
            }
        }
    }

    private func summaryCard(project: Project) -> some View {
        let size = Exporter.renderSize(for: project)
        let bytes = ExpEstimate.bytes(project: project, renderSize: size)
        return VStack(spacing: 9) {
            ExpInfoRow(systemImage: "aspectratio", title: "Çözünürlük",
                       value: "\(ExpFormat.integer(size.width)) × \(ExpFormat.integer(size.height)) px")
            ExpInfoRow(systemImage: "clock", title: "Süre", value: ExpFormat.duration(project.outputDuration))
            ExpInfoRow(systemImage: "speedometer", title: "Kare hızı", value: "\(Exporter.outputFPS(for: project)) fps")
            ExpInfoRow(systemImage: "internaldrive", title: "Tahmini boyut", value: "≈ " + ExpFormat.bytes(bytes))
        }
        .padding(12)
        .background(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(Color.primary.opacity(0.045))
        )
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(Color.primary.opacity(0.08), lineWidth: 1)
        )
    }

    // MARK: - Exporting / finished / failed

    private func exportingContent(progress: Double) -> some View {
        let clamped = min(max(progress, 0), 1)
        let percent = Int((clamped * 100).rounded(.down))
        return VStack(alignment: .leading, spacing: 12) {
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                Text(clamped < 0.001 ? "Hazırlanıyor…" : "Dışa aktarılıyor…")
                    .font(.headline)
                Spacer()
                Text(verbatim: AppLanguage.percent(percent))
                    .font(.system(.title2, design: .rounded).weight(.semibold))
                    .monospacedDigit()
                    .contentTransition(.numericText())
            }
            ProgressView(value: clamped)
                .progressViewStyle(.linear)
            HStack(spacing: 8) {
                if let destination {
                    Label(destination.lastPathComponent, systemImage: "doc")
                        .lineLimit(1)
                        .truncationMode(.middle)
                }
                Spacer(minLength: 8)
                Text(remainingText(progress: clamped))
                    .monospacedDigit()
            }
            .font(.caption)
            .foregroundStyle(.secondary)
            Text("Dışa aktarma sürerken bu pencere kapatılamaz. Durdurmak için İptal'e basın.")
                .font(.caption)
                .foregroundStyle(.tertiary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private func finishedContent(url: URL) -> some View {
        VStack(spacing: 14) {
            Image(systemName: "checkmark.circle.fill")
                .font(.system(size: 46))
                .foregroundStyle(.white, .green)
            VStack(spacing: 4) {
                Text("Dışa aktarma tamamlandı")
                    .font(.headline)
                Text(url.lastPathComponent)
                    .font(.callout.weight(.medium))
                    .lineLimit(1)
                    .truncationMode(.middle)
                Text(finishedDetails(url: url))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .truncationMode(.middle)
                if let subtitleNote {
                    Text(subtitleNote)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.center)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            HStack(spacing: 10) {
                Button {
                    NSWorkspace.shared.activateFileViewerSelecting([url])
                } label: {
                    Label("Finder'da Göster", systemImage: "folder")
                }
                Button {
                    copyToPasteboard(url)
                } label: {
                    Label(didCopy ? "Kopyalandı" : "Kopyala", systemImage: didCopy ? "checkmark" : "doc.on.doc")
                }
                .help("Dosyayı panoya kopyalar; Finder'a ya da bir sohbete yapıştırabilirsin.")
            }
            .controlSize(.large)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 6)
    }

    private func failedContent(message: String) -> some View {
        VStack(spacing: 12) {
            Image(systemName: "exclamationmark.triangle.fill")
                .font(.system(size: 40))
                .foregroundStyle(.orange)
            Text("Dışa aktarma başarısız oldu")
                .font(.headline)
            Text(message)
                .font(.callout)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 6)
    }

    // MARK: - Actions

    private var canExport: Bool { viewModel.outputDuration > 0.01 }

    /// Animation key: changes only when the phase changes (not on every progress tick).
    private var phase: Int {
        switch exporter.state {
        case .idle: return 0
        case .exporting: return 1
        case .finished: return 2
        case .failed: return 3
        case .cancelled: return 4
        }
    }

    private func settingBinding<Value: Equatable>(_ keyPath: WritableKeyPath<ExportSettings, Value>) -> Binding<Value> {
        let viewModel = self.viewModel
        return Binding(
            get: { viewModel.project.export[keyPath: keyPath] },
            set: { newValue in
                guard viewModel.project.export[keyPath: keyPath] != newValue else { return }
                viewModel.update("Dışa aktarma ayarı") { $0.export[keyPath: keyPath] = newValue }
            }
        )
    }

    private func chooseDestinationAndExport() {
        guard canExport, !isChoosingDestination, !exporter.isExporting else { return }
        viewModel.pause()
        isChoosingDestination = true
        let project = viewModel.project
        Task { @MainActor in
            let url = await ExpSavePanel.chooseDestination(for: project)
            isChoosingDestination = false
            guard let url else { return }
            startExport(to: url)
        }
    }

    private func startExport(to url: URL) {
        guard !exporter.isExporting else { return }
        viewModel.pause()
        destination = url
        startedAt = Date()
        didCopy = false
        let exporter = self.exporter
        let project = viewModel.project
        ExportSettings.last = project.export
        let events = viewModel.events
        let folder = viewModel.folder
        exportTask = Task { @MainActor in
            await exporter.export(project: project, events: events, folder: folder, to: url)
        }
    }

    private func retry() {
        if let destination {
            startExport(to: destination)
        } else {
            resetToSettings()
            chooseDestinationAndExport()
        }
    }

    private func resetToSettings() {
        guard !exporter.isExporting else { return }
        exporter.state = .idle
        didCopy = false
    }

    private func copyToPasteboard(_ url: URL) {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.writeObjects([url as NSURL])
        didCopy = true
        Task { @MainActor in
            try? await Task.sleep(nanoseconds: 1_800_000_000)
            didCopy = false
        }
    }

    private func remainingText(progress: Double) -> String {
        guard let startedAt, progress >= 0.02 else { return String(localized: "Kalan süre hesaplanıyor…") }
        let elapsed = Date().timeIntervalSince(startedAt)
        let remaining = elapsed * (1 - progress) / progress
        return String(localized: "Kalan süre: \(ExpFormat.remaining(remaining))")
    }

    private func finishedDetails(url: URL) -> String {
        var parts: [String] = []
        if let size = (try? FileManager.default.attributesOfItem(atPath: url.path(percentEncoded: false))[.size]) as? NSNumber {
            parts.append(ExpFormat.bytes(size.doubleValue))
        }
        if let startedAt {
            let elapsed = Date().timeIntervalSince(startedAt)
            if elapsed.isFinite, elapsed > 0 { parts.append(String(localized: "\(ExpFormat.remaining(elapsed)) sürdü")) }
        }
        parts.append(url.deletingLastPathComponent().lastPathComponent)
        return parts.joined(separator: " · ")
    }

    /// Where the subtitles are, or why there are none although the video is finished.
    private var subtitleNote: String? {
        if let file = exporter.subtitleFile {
            return String(localized: "Altyazı dosyası yanında: \(file.lastPathComponent)")
        }
        guard let problem = exporter.subtitleProblem else { return nil }
        return String(localized: "Altyazı dosyası kaydedilemedi: \(problem)")
    }
}

// MARK: - Components

/// Native segmented control that fills the sheet's content width (SwiftUI's segmented `Picker`
/// on macOS keeps its intrinsic width).
private struct ExpSegmentedPicker<Value: Hashable>: NSViewRepresentable {
    private let title: LocalizedStringResource
    private let values: [Value]
    private let labels: [String]
    @Binding private var selection: Value

    init(_ title: LocalizedStringResource, selection: Binding<Value>, options: [(value: Value, label: String)]) {
        self.title = title
        self.values = options.map(\.value)
        self.labels = options.map(\.label)
        self._selection = selection
    }

    func makeCoordinator() -> ExpSegmentTarget {
        ExpSegmentTarget()
    }

    func makeNSView(context: Context) -> NSSegmentedControl {
        let control = NSSegmentedControl()
        control.trackingMode = .selectOne
        control.segmentDistribution = .fillEqually
        control.target = context.coordinator
        control.action = #selector(ExpSegmentTarget.segmentChanged(_:))
        control.setContentHuggingPriority(.defaultLow, for: .horizontal)
        control.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        return control
    }

    func updateNSView(_ control: NSSegmentedControl, context: Context) {
        if control.segmentCount != labels.count {
            control.segmentCount = labels.count
        }
        for (index, label) in labels.enumerated() where control.label(forSegment: index) != label {
            control.setLabel(label, forSegment: index)
        }
        let selectedIndex = values.firstIndex(of: selection) ?? -1
        if control.selectedSegment != selectedIndex {
            control.selectedSegment = selectedIndex
        }
        control.isEnabled = context.environment.isEnabled
        control.setAccessibilityLabel(String(localized: title))

        let values = self.values
        let binding = $selection
        context.coordinator.onChange = { index in
            guard values.indices.contains(index), binding.wrappedValue != values[index] else { return }
            binding.wrappedValue = values[index]
        }
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView: NSSegmentedControl, context: Context) -> CGSize? {
        let intrinsic = nsView.intrinsicContentSize
        guard let width = proposal.width, width.isFinite else { return intrinsic }
        return CGSize(width: max(width, 0), height: intrinsic.height)
    }
}

/// Target-action receiver for `ExpSegmentedPicker`; AppKit calls it on the main thread.
private final class ExpSegmentTarget: NSObject {
    var onChange: ((Int) -> Void)?

    @objc func segmentChanged(_ sender: NSSegmentedControl) {
        onChange?(sender.selectedSegment)
    }
}

private struct ExpField<Content: View>: View {
    let title: LocalizedStringResource
    let note: LocalizedStringResource?
    let content: Content

    init(_ title: LocalizedStringResource, note: LocalizedStringResource? = nil, @ViewBuilder content: () -> Content) {
        self.title = title
        self.note = note
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title)
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(.secondary)
            content
            if let note {
                Label(String(localized: note), systemImage: "info.circle")
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }
}

private struct ExpInfoRow: View {
    let systemImage: String
    let title: LocalizedStringResource
    let value: String

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: systemImage)
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(.secondary)
                .frame(width: 16)
            Text(title)
                .foregroundStyle(.secondary)
            Spacer(minLength: 8)
            Text(value)
                .fontWeight(.medium)
                .monospacedDigit()
        }
        .font(.system(size: 12))
    }
}

private struct ExpBanner: View {
    let systemImage: String
    let text: LocalizedStringResource
    let tint: Color

    var body: some View {
        HStack(alignment: .top, spacing: 8) {
            Image(systemName: systemImage)
                .foregroundStyle(tint)
            Text(text)
                .foregroundStyle(.primary.opacity(0.85))
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
        }
        .font(.system(size: 12))
        .padding(10)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(tint.opacity(0.12))
        )
    }
}

// MARK: - Save panel

/// Asks where a file shall go. It starts with the folder of the last one.
@MainActor
enum ExpSavePanel {
    private static let lastDirectoryKey = "Kadraj.export.lastDirectory"

    /// For the video. Returns nil when cancelled.
    static func chooseDestination(for project: Project) async -> URL? {
        let format = project.export.format
        let panel = NSSavePanel()
        panel.title = String(localized: "Dışa Aktar")
        panel.prompt = String(localized: "Dışa Aktar")
        panel.message = format == .gif
            ? String(localized: "GIF dosyasının kaydedileceği yeri seçin.")
            : String(localized: "Videonun kaydedileceği yeri seçin.")
        panel.nameFieldStringValue = "\(fileBaseName(for: project.name)).\(format.fileExtension)"
        panel.allowedContentTypes = [format == .gif ? UTType.gif : UTType.mpeg4Movie]
        return await ask(panel)
    }

    /// For the subtitles as a file of their own. Returns nil when cancelled.
    static func chooseSubtitleDestination(for project: Project, text: SpokenText) async -> URL? {
        let panel = NSSavePanel()
        panel.title = String(localized: "Altyazıyı Kaydet")
        panel.nameFieldStringValue = SubtitleFile.name(for: fileBaseName(for: project.name), text: text)
        panel.allowedContentTypes = [UTType(filenameExtension: SubtitleFile.fileExtension)].compactMap { $0 }
        return await ask(panel)
    }

    /// Shows the panel, as a sheet when possible.
    private static func ask(_ panel: NSSavePanel) async -> URL? {
        panel.nameFieldLabel = String(localized: "Dosya adı:")
        panel.canCreateDirectories = true
        panel.isExtensionHidden = false
        panel.directoryURL = defaultDirectory()

        let response: NSApplication.ModalResponse
        if let window = NSApp.keyWindow ?? NSApp.mainWindow {
            response = await withCheckedContinuation { (continuation: CheckedContinuation<NSApplication.ModalResponse, Never>) in
                panel.beginSheetModal(for: window) { result in
                    continuation.resume(returning: result)
                }
            }
        } else {
            response = panel.runModal()
        }
        guard response == .OK, let url = panel.url else { return nil }
        UserDefaults.standard.set(url.deletingLastPathComponent().path(percentEncoded: false), forKey: lastDirectoryKey)
        return url
    }

    /// Last export folder if it still exists, else ~/Movies, else the Desktop.
    private static func defaultDirectory() -> URL {
        let fm = FileManager.default
        if let saved = UserDefaults.standard.string(forKey: lastDirectoryKey) {
            var isDirectory: ObjCBool = false
            if fm.fileExists(atPath: saved, isDirectory: &isDirectory), isDirectory.boolValue {
                return URL(fileURLWithPath: saved, isDirectory: true)
            }
        }
        if let movies = fm.urls(for: .moviesDirectory, in: .userDomainMask).first,
           fm.fileExists(atPath: movies.path(percentEncoded: false)) {
            return movies
        }
        if let desktop = fm.urls(for: .desktopDirectory, in: .userDomainMask).first {
            return desktop
        }
        return fm.homeDirectoryForCurrentUser
    }

    /// Project name made safe for a file name.
    static func fileBaseName(for name: String) -> String {
        var cleaned = name
            .replacingOccurrences(of: "/", with: "-")
            .replacingOccurrences(of: ":", with: "-")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        while cleaned.hasPrefix(".") { cleaned.removeFirst() }
        return cleaned.isEmpty ? String(localized: "Kadraj Kaydı") : cleaned
    }
}

// MARK: - Estimates & formatting

private enum ExpEstimate {
    /// Rough output size from a bitrate heuristic (screen content compresses well; real files vary).
    static func bytes(project: Project, renderSize: CGSize) -> Double {
        let duration = max(0, project.outputDuration)
        let width = renderSize.width.isFinite ? max(1, Double(renderSize.width)) : 1
        let height = renderSize.height.isFinite ? max(1, Double(renderSize.height)) : 1
        let pixels = width * height
        switch project.export.format {
        case .gif:
            // Full 256-colour frames, ~0.22 bytes per pixel after LZW.
            return pixels * 0.22 * duration * Double(Exporter.gifFPS)
        case .mp4H264, .mp4HEVC:
            let fps = Double(Exporter.outputFPS(for: project))
            let bitsPerPixel = project.export.format == .mp4HEVC ? 0.06 : 0.1
            // Doubling the frame rate costs far less than double the bits (frames are similar).
            let videoBitsPerSecond = pixels * 30 * bitsPerPixel * pow(max(fps, 1) / 30, 0.7)
            let hasAudio = (project.screen.hasSystemAudio && !project.audio.systemMuted)
                || (project.hasMicAudio && !project.audio.micMuted)
            let audioBitsPerSecond = hasAudio ? 192_000.0 : 0
            return (videoBitsPerSecond + audioBitsPerSecond) / 8 * duration
        }
    }
}

private enum ExpFormat {
    static func integer(_ value: Double) -> String {
        guard value.isFinite else { return "–" }
        return String(whole(value))
    }

    /// Limited before the conversion: a damaged project can hold any number.
    private static func whole(_ value: Double) -> Int {
        Int(min(max(value.rounded(), -1e15), 1e15))
    }

    static func integer(_ value: CGFloat) -> String {
        integer(Double(value))
    }

    /// "0:42", "12:05", "1:02:03"
    static func duration(_ seconds: Double) -> String {
        guard seconds.isFinite else { return "–" }
        let total = whole(max(0, seconds))
        let h = total / 3600, m = (total % 3600) / 60, s = total % 60
        if h > 0 { return String(format: "%d:%02d:%02d", h, m, s) }
        return String(format: "%d:%02d", m, s)
    }

    /// "birkaç saniye", "35 sn", "2 dk 10 sn", "1 sa 5 dk"
    static func remaining(_ seconds: Double) -> String {
        guard seconds.isFinite, seconds >= 0 else { return "–" }
        if seconds < 5 { return String(localized: "birkaç saniye") }
        let total = whole(seconds)
        if total < 60 { return String(localized: "\(total) sn") }
        let h = total / 3600, m = (total % 3600) / 60, s = total % 60
        if h > 0 { return String(localized: "\(h) sa \(m) dk") }
        return s == 0 ? String(localized: "\(m) dk") : String(localized: "\(m) dk \(s) sn")
    }

    /// Decimal units like Finder: "850 KB", "46,6 MB", "1,25 GB"
    static func bytes(_ value: Double) -> String {
        guard value.isFinite, value > 0 else { return "0 KB" }
        let kb = value / 1_000
        let mb = value / 1_000_000
        let gb = value / 1_000_000_000
        if gb >= 1 {
            return gb.formatted(.number.precision(.fractionLength(2)).locale(AppLanguage.locale)) + " GB"
        }
        if mb >= 100 {
            return mb.formatted(.number.precision(.fractionLength(0)).locale(AppLanguage.locale)) + " MB"
        }
        if mb >= 1 {
            return mb.formatted(.number.precision(.fractionLength(1)).locale(AppLanguage.locale)) + " MB"
        }
        return max(1, kb).formatted(.number.precision(.fractionLength(0)).locale(AppLanguage.locale)) + " KB"
    }
}
