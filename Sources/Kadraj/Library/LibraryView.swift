import SwiftUI
import AppKit
import ImageIO

/// Main window: header with big "Yeni Kayıt" button (opens recorder window), grid of recordings
/// (thumbnail, name, date, duration), double-click to open editor, context menu: Aç / Yeniden Adlandır /
/// Finder'da Göster / Sil. Empty state with explanation.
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
        VStack(spacing: 0) {
            header
            Divider()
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
        .background(Color(nsColor: .windowBackgroundColor))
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

    private var header: some View {
        HStack(spacing: 14) {
            Image(nsImage: NSApp.applicationIconImage)
                .resizable()
                .frame(width: 46, height: 46)
            VStack(alignment: .leading, spacing: 2) {
                Text("Kadraj")
                    .font(.title2.weight(.bold))
                Text(subtitle)
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 12)
            if !store.projects.isEmpty {
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass")
                        .foregroundStyle(.secondary)
                    TextField("Kayıtlarda ara", text: $searchText)
                        .textFieldStyle(.plain)
                    if !searchText.isEmpty {
                        Button {
                            searchText = ""
                        } label: {
                            Image(systemName: "xmark.circle.fill")
                                .foregroundStyle(.secondary)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 6)
                .frame(width: 220)
                .background(Color.primary.opacity(0.06), in: RoundedRectangle(cornerRadius: 8, style: .continuous))
            }
            Button {
                RecUIAppWiring.capture(openWindow)
                RecUIAppWiring.open("recorder")
            } label: {
                Label("Yeni Kayıt", systemImage: "record.circle.fill")
                    .fontWeight(.semibold)
                    .padding(.horizontal, 4)
            }
            .buttonStyle(.borderedProminent)
            .tint(.red)
            .controlSize(.large)
            .help("Yeni bir ekran kaydı başlat (⌘N)")
        }
        .padding(.horizontal, 24)
        .padding(.vertical, 16)
    }

    private var subtitle: String {
        let count = store.projects.count
        return count == 0 ? "Ekran, kamera ve ses kaydı — hepsi tek yerde" : "\(count) kayıt"
    }

    private var emptyState: some View {
        ContentUnavailableView {
            Label("Henüz kayıt yok", systemImage: "record.circle")
        } description: {
            Text("Ekranını, kameranı ve mikrofonunu aynı anda kaydet; ardından otomatik zoom, kesme ve arka planlarla düzenleyip MP4 ya da GIF olarak dışa aktar.\n\nİstediğin an ⌥⌘R ile kaydı başlatıp durdurabilirsin.")
        } actions: {
            Button {
                RecUIAppWiring.capture(openWindow)
                RecUIAppWiring.open("recorder")
            } label: {
                Label("İlk Kaydını Başlat", systemImage: "record.circle.fill")
                    .padding(.horizontal, 6)
            }
            .buttonStyle(.borderedProminent)
            .tint(.red)
            .controlSize(.large)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var grid: some View {
        ScrollView {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 230, maximum: 340), spacing: 14)], spacing: 14) {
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
            .padding(20)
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
        VStack(alignment: .leading, spacing: 8) {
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
            .padding(.horizontal, 2)
        }
        .padding(8)
        .background(
            RoundedRectangle(cornerRadius: 14, style: .continuous)
                .fill(isSelected ? Color.accentColor.opacity(0.16)
                                 : (isHovering ? Color.primary.opacity(0.06) : Color.clear))
        )
        .contentShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
        .onHover { isHovering = $0 }
        .animation(.easeOut(duration: 0.12), value: isHovering)
    }

    private var thumbnail: some View {
        Color.black
            .aspectRatio(16.0 / 10.0, contentMode: .fit)
            .overlay {
                LibraryThumbnail(url: thumbnailURL)
            }
            .overlay(alignment: .bottomTrailing) {
                Text(RecUIFormat.clock(project.outputDuration))
                    .font(.caption.weight(.semibold).monospacedDigit())
                    .foregroundStyle(.white)
                    .padding(.horizontal, 6)
                    .padding(.vertical, 3)
                    .background(.black.opacity(0.65), in: RoundedRectangle(cornerRadius: 5, style: .continuous))
                    .padding(7)
            }
            .overlay {
                if isHovering {
                    Button(action: onOpen) {
                        Image(systemName: "play.fill")
                            .font(.system(size: 20, weight: .semibold))
                            .foregroundStyle(.white)
                            .frame(width: 52, height: 52)
                            .background(.black.opacity(0.55), in: Circle())
                            .overlay(Circle().strokeBorder(.white.opacity(0.35), lineWidth: 1))
                    }
                    .buttonStyle(.plain)
                    .help("Düzenleyicide aç")
                    .transition(.opacity)
                }
            }
            .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .strokeBorder(isSelected ? Color.accentColor : Color.primary.opacity(0.1),
                                  lineWidth: isSelected ? 2.5 : 1)
            )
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
