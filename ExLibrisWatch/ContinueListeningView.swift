import SwiftUI

/// Everything in progress, as the iPhone's CarPlay Continue tab lists it (downloads only, when the
/// phone is offline). Tap one to play it on the iPhone.
struct ContinueListeningView: View {
    @Environment(PhoneLink.self) private var link
    @Environment(\.dismiss) private var dismiss
    @State private var startingId: String?
    @State private var isLoading = false

    var body: some View {
        Group {
            if let shelf = link.shelf {
                if shelf.isEmpty {
                    MessageView(symbol: "books.vertical", title: "Nothing in Progress",
                                message: "Books and episodes you've started on your iPhone will show up here.")
                } else {
                    List(shelf) { item in
                        Button { start(item) } label: { row(item) }
                            .disabled(startingId != nil)
                    }
                }
            } else if isLoading {
                ProgressView()
            } else {
                MessageView(symbol: "iphone.slash", title: "Couldn't Load",
                            message: "Your iPhone didn't send the list.",
                            retry: { Task { await load() } })
            }
        }
        .navigationTitle("Continue")
        .task { await load() }
        .refreshable { await link.loadShelf() }
    }

    private func load() async {
        isLoading = true
        await link.loadShelf()
        isLoading = false
    }

    private func row(_ item: WatchShelfItem) -> some View {
        HStack(spacing: 8) {
            CoverView(itemId: item.itemId, side: 80, cornerRadius: 4)
                .frame(width: 34, height: 34)
                .overlay {
                    if startingId == item.id {
                        ProgressView().background(.black.opacity(0.4))
                    }
                }
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title)
                    .font(.footnote.weight(.semibold))
                    .lineLimit(2)
                if let subtitle = item.subtitle {
                    Text(subtitle)
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
                if let progress = item.progress, progress > 0 {
                    ProgressView(value: progress)
                        .tint(.accentColor)
                }
            }
            Spacer(minLength: 0)
            if link.player?.itemId == item.itemId && link.player?.episodeId == item.episodeId {
                Image(systemName: "speaker.wave.2.fill")
                    .font(.caption)
                    .foregroundStyle(.tint)
                    .accessibilityLabel("Now Playing")
            } else if item.isDownloaded {
                Image(systemName: "checkmark.circle.fill")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .accessibilityLabel("Downloaded")
            }
        }
        .padding(.vertical, 2)
    }

    private func start(_ item: WatchShelfItem) {
        startingId = item.id
        Task {
            await link.play(item)
            startingId = nil
            // Opened from Now Playing: go back to it. As the first screen (nothing was playing),
            // Now Playing takes its place by itself.
            dismiss()
        }
    }
}
