import SwiftUI
import AppKit
import ImageIO

/// Main window. The recordings are the content: a grid of cards on the ambient stage. Everything you act
/// with (search, "Yeni Kayıt") lives in the toolbar and floats above as Liquid Glass.
/// Double-click opens the editor; context menu: Aç / Yeniden Adlandır / Finder'da Göster / Sil.
/// OWNER: recording-ui agent.
struct LibraryView: View {
    @Environment(\.openWindow) private var openWindow

    @State private var selection: UUID?
    @State private var searchText = ""
    @State private var renameTarget: Project?
    @State private var renameText = ""
    @State private var deleteTarget: Project?

    private var store: ProjectStore { ProjectStore.shared }

    private var visibleProjects: [Project] {
        let query = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !query.isEmpty else { return store.projects }
        return store.projects.filter { $0.name.localizedCaseInsensitiveContains(query) }
    }

    var body: some View {
        Group {
            if store.projects.isEmpty {
                emptyState
            } else if visibleProjects.isEmpty {
                ContentUnavailableView.search(text: searchText)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                grid
            }
        }
        .frame(minWidth: 720, minHeight: 480)
        .background {
            AmbientBackdrop(palette: KDS.brandPalette, strength: 0.44)
        }
        .navigationTitle("Kadraj")
        .navigationSubtitle(subtitle)
        .searchable(text: $searchText, placement: .toolbar, prompt: "Kayıtlarda ara")
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Button(action: newRecording) {
                    Label("Yeni Kayıt", systemImage: "record.circle.fill")
                        .labelStyle(.titleAndIcon)
                        .fontWeight(.semibold)
                }
                .buttonStyle(.glassProminent)
                .tint(KDS.record)
                .help("Yeni bir ekran kaydı başlat (⌘N)")
            }
        }
        .toolbarBackgroundVisibility(.hidden, for: .windowToolbar)
        .onAppear {
            RecUIAppWiring.capture(openWindow)
            store.reload()
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            store.reload()
        }
        .alert("Kaydı Yeniden Adlandır", isPresented: renameBinding) {
            TextField("Ad", text: $renameText)
            Button("Kaydet") { commitRename() }
            Button("Vazgeç", role: .cancel) { renameTarget = nil }
        }
        .confirmationDialog(deleteTitle, isPresented: deleteBinding, titleVisibility: .visible) {
            Button("Çöp Sepetine Taşı", role: .destructive) {
                if let project = deleteTarget {
                    if selection == project.id { selection = nil }
                    store.delete(project)
                }
                deleteTarget = nil
            }
            Button("Vazgeç", role: .cancel) { deleteTarget = nil }
        } message: {
            Text("Kayıt dosyaları Çöp Sepeti'ne taşınır; oradan geri alabilirsin.")
        }
    }

    // MARK: - Sections

    private var subtitle: String {
        let count = store.projects.count
        return count == 0 ? "Ekran, kamera ve ses kaydı — hepsi tek yerde" : "\(count) kayıt"
    }

    private var emptyState: some View {
        VStack(spacing: 20) {
            Image(nsImage: NSApp.applicationIconImage)
                .resizable()
                .interpolation(.high)
                .frame(width: 108, height: 108)
            VStack(spacing: 8) {
                Text("Henüz kayıt yok")
                    .font(.title.weight(.bold))
                Text("Ekranını, kameranı ve mikrofonunu aynı anda kaydet; ardından otomatik zoom, kesme ve arka planlarla düzenleyip MP4 ya da GIF olarak dışa aktar.")
                    .font(.body)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Button(action: newRecording) {
                Label("İlk Kaydını Başlat", systemImage: "record.circle.fill")
                    .fontWeight(.semibold)
                    .padding(.horizontal, 8)
            }
            .buttonStyle(.borderedProminent)
            .buttonBorderShape(.capsule)
            .tint(KDS.record)
            .controlSize(.extraLarge)
            HStack(spacing: 5) {
                LibraryKeycap(symbol: "⌥")
                LibraryKeycap(symbol: "⌘")
                LibraryKeycap(symbol: "R")
                Text("ile istediğin an başlat ve durdur")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .padding(.leading, 3)
            }
        }
        .padding(.horizontal, 44)
        .padding(.vertical, 38)
        .frame(maxWidth: 540)
        .glassCard(cornerRadius: 34)
        .padding(24)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var grid: some View {
        ScrollView {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 240, maximum: 360), spacing: 10)], spacing: 10) {
                ForEach(visibleProjects) { project in
                    LibraryCard(project: project,
                                thumbnailURL: store.fileURL(Project.thumbnailFileName, in: project),
                                isSelected: selection == project.id,
                                onOpen: { open(project) })
                        .onTapGesture(count: 2) { open(project) }
                        .onTapGesture { selection = project.id }
                        .contextMenu {
                            Button("Aç") { open(project) }
                            Button("Yeniden Adlandır…") { beginRename(project) }
                            Button("Finder'da Göster") { store.revealInFinder(project) }
                            Divider()
                            Button("Sil…", role: .destructive) { deleteTarget = project }
                        }
                }
            }
            .padding(.horizontal, 16)
            .padding(.top, 8)
            .padding(.bottom, 24)
        }
        .contentShape(Rectangle())
        .onTapGesture { selection = nil }
        .onDeleteCommand {
            if let id = selection, let project = store.projects.first(where: { $0.id == id }) {
                deleteTarget = project
            }
        }
    }

    // MARK: - Actions

    private func newRecording() {
        RecUIAppWiring.capture(openWindow)
        RecUIAppWiring.open("recorder")
    }

    private func open(_ project: Project) {
        selection = project.id
        RecUIAppWiring.capture(openWindow)
        openWindow(id: "editor", value: project.id)
    }

    private func beginRename(_ project: Project) {
        renameText = project.name
        renameTarget = project
    }

    private func commitRename() {
        defer { renameTarget = nil }
        let name = renameText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let target = renameTarget, !name.isEmpty else { return }
        // Use the latest saved state of the project (an open editor may have changed it meanwhile).
        guard var project = store.project(id: target.id) else { return }
        guard project.name != name else { return }
        project.name = name
        store.save(project)
    }

    private var renameBinding: Binding<Bool> {
        Binding(get: { renameTarget != nil }, set: { if !$0 { renameTarget = nil } })
    }

    private var deleteBinding: Binding<Bool> {
        Binding(get: { deleteTarget != nil }, set: { if !$0 { deleteTarget = nil } })
    }

    private var deleteTitle: String {
        "“\(deleteTarget?.name ?? "")” silinsin mi?"
    }
}

private struct LibraryKeycap: View {
    let symbol: String

    var body: some View {
        Text(symbol)
            .font(.system(size: 12, weight: .semibold, design: .rounded))
            .frame(minWidth: 22, minHeight: 22)
            .background(Color.primary.opacity(0.10), in: RoundedRectangle(cornerRadius: 6, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 6, style: .continuous)
                    .strokeBorder(Color.primary.opacity(0.16), lineWidth: 0.5)
            )
    }
}

// MARK: - Card

private struct LibraryCard: View {
    let project: Project
    let thumbnailURL: URL
    let isSelected: Bool
    let onOpen: () -> Void

    @State private var isHovering = false

    private static let dateStyle = Date.FormatStyle(date: .abbreviated, time: .shortened)
        .locale(Locale(identifier: "tr_TR"))

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 22, style: .continuous)
        VStack(alignment: .leading, spacing: 10) {
            thumbnail
            VStack(alignment: .leading, spacing: 3) {
                Text(project.name)
                    .font(.headline)
                    .lineLimit(1)
                    .truncationMode(.middle)
                HStack(spacing: 6) {
                    Text(project.createdAt.formatted(Self.dateStyle))
                    if project.hasCameraVideo {
                        Image(systemName: "web.camera.fill").help("Kamera kaydı var")
                    }
                    if project.hasMicAudio {
                        Image(systemName: "mic.fill").help("Mikrofon kaydı var")
                    }
                    if project.screen.hasSystemAudio {
                        Image(systemName: "speaker.wave.2.fill").help("Sistem sesi var")
                    }
                }
                .font(.caption)
                .foregroundStyle(.secondary)
                .lineLimit(1)
            }
            .padding(.horizontal, 6)
            .padding(.bottom, 4)
        }
        .padding(8)
        .background {
            shape.fill(isSelected ? AnyShapeStyle(Color.accentColor.opacity(0.24))
                                  : AnyShapeStyle(Color.white.opacity(isHovering ? 0.08 : 0)))
        }
        .overlay {
            shape.strokeBorder(isSelected ? Color.accentColor.opacity(0.75)
                                          : Color.white.opacity(isHovering ? 0.14 : 0), lineWidth: 1)
        }
        .contentShape(shape)
        .onHover { isHovering = $0 }
        .animation(.easeOut(duration: 0.14), value: isHovering)
        .animation(.easeOut(duration: 0.14), value: isSelected)
    }

    private var thumbnail: some View {
        let shape = RoundedRectangle(cornerRadius: 15, style: .continuous)
        return Color.black
            .aspectRatio(16.0 / 10.0, contentMode: .fit)
            .overlay {
                LibraryThumbnail(url: thumbnailURL)
            }
            .clipShape(shape)
            .overlay(shape.strokeBorder(Color.white.opacity(0.14), lineWidth: 0.5))
            .shadow(color: .black.opacity(0.32), radius: 10, y: 6)
            .overlay(alignment: .bottomTrailing) {
                Text(RecUIFormat.clock(project.outputDuration))
                    .font(.caption.weight(.semibold).monospacedDigit())
                    .foregroundStyle(.white)
                    .padding(.horizontal, 8)
                    .padding(.vertical, 4)
                    .glassCapsule()
                    .padding(8)
            }
            .overlay {
                if isHovering {
                    Button(action: onOpen) {
                        Image(systemName: "play.fill")
                            .font(.system(size: 20, weight: .semibold))
                            .foregroundStyle(.white)
                            .frame(width: 54, height: 54)
                            .contentShape(Circle())
                    }
                    .buttonStyle(.plain)
                    .glassEffect(.regular.interactive(), in: Circle())
                    .help("Düzenleyicide aç")
                    .transition(.opacity.combined(with: .scale(scale: 0.9)))
                }
            }
    }
}

private struct LibraryThumbnail: View {
    let url: URL

    @State private var image: NSImage?
    @State private var didLoad = false

    var body: some View {
        ZStack {
            if let image {
                Image(nsImage: image)
                    .resizable()
                    .scaledToFill()
            } else if didLoad {
                Image(systemName: "film")
                    .font(.system(size: 30))
                    .foregroundStyle(.white.opacity(0.35))
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .clipped()
        .task(id: url) {
            let cgImage = await Task.detached(priority: .utility) { () -> CGImage? in
                guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
                return CGImageSourceCreateImageAtIndex(source, 0, nil)
            }.value
            if let cgImage {
                image = NSImage(cgImage: cgImage, size: NSSize(width: cgImage.width, height: cgImage.height))
            } else {
                image = nil
            }
            didLoad = true
        }
    }
}
