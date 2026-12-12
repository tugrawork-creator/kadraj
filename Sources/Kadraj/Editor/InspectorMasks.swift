import SwiftUI

/// Maske: areas of the recording that nobody shall be able to read.
struct InsMaskTab: View {
    let viewModel: EditorViewModel

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            if let mask = viewModel.selectedMask {
                InsSelectedMaskSection(viewModel: viewModel, mask: mask)
            } else {
                InsNote(systemImage: "eye.slash",
                        text: "Parola, e-posta ya da bildirim gibi görünmesini istemediğin yerleri maskeyle kapat. Maskeyi önizlemede sürükleyerek yerleştirebilir, zaman çizelgesinde süresini ayarlayabilirsin.")
            }

            InsSection("Maskeler", systemImage: "square.stack.3d.up") {
                InsInfoRow("Toplam", String(localized: "\(viewModel.project.masks.count) maske"))
                Button {
                    viewModel.addMask(atOutput: viewModel.currentTime)
                } label: {
                    Label("Maske Ekle", systemImage: "plus")
                }
                .buttonStyle(InsActionButtonStyle())
                .disabled(viewModel.outputDuration <= 0 || viewModel.isCropping)
                InsFootnote("Maske, altındaki görüntüyü dışa aktarılan videodan tamamen çıkarır. Projedeki asıl kayıt değişmez.")
            }
        }
    }
}

private struct InsSelectedMaskSection: View {
    let viewModel: EditorViewModel
    let mask: MaskSegment

    var body: some View {
        let map = viewModel.timeMap
        let start = map.nearestOutputTime(atSource: mask.start)
        let end = max(start, map.nearestOutputTime(atSource: mask.end))

        InsSection("Seçili Maske", systemImage: "eye.slash") {
            VStack(alignment: .leading, spacing: 6) {
                InsCaption("Görünüm")
                InsSegmentedPicker("Görünüm", selection: binding(\.kind, coalesce: false),
                                   options: MaskKind.allCases.map { (value: $0, label: $0.title) })
            }
            if mask.kind != .cover {
                InsSliderRow("Yoğunluk", value: binding(\.strength),
                             range: 0...1, step: 0.01, format: InsFormat.percent)
                InsFootnote("Parola gibi gizli bilgiler için “Düz” en güvenlisidir: altındakinden iz kalmaz.")
            }

            Divider()

            VStack(spacing: 6) {
                InsInfoRow("Başlangıç", InsFormat.preciseSeconds(start))
                InsInfoRow("Bitiş", InsFormat.preciseSeconds(end))
                InsInfoRow("Süre", InsFormat.preciseSeconds(end - start))
            }

            Button {
                let duration = viewModel.project.duration
                viewModel.updateMask(id: mask.id, coalesce: false) {
                    $0.start = 0
                    $0.end = duration
                }
            } label: {
                Label("Tüm videoya uygula", systemImage: "film")
            }
            .buttonStyle(InsActionButtonStyle())
            .disabled(mask.start <= 0.001 && mask.end >= viewModel.project.duration - 0.001)

            Button(role: .destructive) {
                viewModel.deleteMask(id: mask.id)
            } label: {
                Label("Maskeyi Sil", systemImage: "trash")
            }
            .buttonStyle(InsActionButtonStyle())
        }
    }

    /// Looked up by id on every access, as this view may be older than the project.
    private func binding<Value: Equatable>(_ keyPath: WritableKeyPath<MaskSegment, Value>,
                                           coalesce: Bool = true) -> Binding<Value> {
        let viewModel = self.viewModel, mask = self.mask
        return Binding(
            get: { (viewModel.project.masks.first { $0.id == mask.id } ?? mask)[keyPath: keyPath] },
            set: { newValue in
                guard let current = viewModel.project.masks.first(where: { $0.id == mask.id }),
                      current[keyPath: keyPath] != newValue else { return }
                viewModel.updateMask(id: mask.id, coalesce: coalesce) { $0[keyPath: keyPath] = newValue }
            }
        )
    }
}
