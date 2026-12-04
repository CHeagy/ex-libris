import SwiftUI

/// Everything saved on the phone. Works with no connection.
struct DownloadsView: View {
    @Environment(DownloadManager.self) private var downloads
    @Environment(PlayerManager.self) private var player
    @Environment(AppModel.self) private var model
    @Environment(NetworkMonitor.self) private var network

    var body: some View {
        let ebooks = EbookStore.shared.savedList
        List {
            if !network.isOnline {
                Section {
                    Label("You're offline. Everything here plays without a connection, and your progress syncs when you're back online.",
                          systemImage: "wifi.slash")
                        .font(.footnote).foregroundStyle(.secondary)
                }
            }

            if !downloads.active.isEmpty {
                Section("In Progress") {
                    ForEach(downloads.active) { record in
                        DownloadRow(record: record)
                    }
                    .onDelete { offsets in remove(downloads.active, offsets) }
                }
            }

            if !downloads.completed.isEmpty {
                Section {
                    ForEach(downloads.completed) { record in
                        DownloadRow(record: record)
                    }
                    .onDelete { offsets in remove(downloads.completed, offsets) }
                } header: {
                    Text("On This \(Device.kind)")
                } footer: {
                    Text("\(ByteCountFormatter.string(fromByteCount: downloads.totalBytes, countStyle: .file)) used. \(Self.removeHint)")
                }
            }

            if !ebooks.isEmpty {
                Section {
                    ForEach(ebooks) { book in
                        EbookRow(book: book)
                    }
                    .onDelete { offsets in
                        for book in offsets.map({ ebooks[$0] }) { EbookStore.shared.remove(itemId: book.itemId) }
                    }
                } header: {
                    Text("E-books")
                } footer: {
                    Text("\(ByteCountFormatter.string(fromByteCount: EbookStore.shared.totalBytes, countStyle: .file)) used. Books you open are saved here too, so they read offline.")
                }
            }
        }
        .overlay {
            if downloads.records.isEmpty && ebooks.isEmpty {
                ContentUnavailableView(
                    "No Downloads",
                    systemImage: "arrow.down.circle",
                    description: Text("Download books and episodes to listen without a connection, like in the car, and e-books to read offline. \(Device.menuGesture) any title, or use the Download button on its page.")
                )
            }
        }
        #if os(macOS)
        // Shown in a popover on the Mac, which has no navigation title.
        .safeAreaInset(edge: .top, spacing: 0) {
            Text("Downloaded Titles").font(.headline)
                .frame(maxWidth: .infinity).padding(.vertical, 10)
                .background(.bar)
        }
        #endif
        .navigationTitle("Downloaded Titles")
        .inlineTitle()
    }

    #if os(iOS)
    private static let removeHint = "Swipe left to remove."
    #else
    private static let removeHint = "Right-click a title to remove it."
    #endif

    private func remove(_ list: [DownloadRecord], _ offsets: IndexSet) {
        for record in offsets.map({ list[$0] }) {
            Task { await downloads.cancelOrRemove(itemId: record.itemId, episodeId: record.episodeId) }
        }
    }
}

private struct DownloadRow: View {
    @Environment(DownloadManager.self) private var downloads
    @Environment(PlayerManager.self) private var player
    @Environment(AppModel.self) private var model
    let record: DownloadRecord

    var body: some View {
        let isCurrent = player.isCurrent(itemId: record.itemId, episodeId: record.episodeId)
        let progress = model.progress(itemId: record.itemId, episodeId: record.episodeId)
            ?? LocalProgressStore.shared.entry(itemId: record.itemId, episodeId: record.episodeId).map {
                MediaProgress(libraryItemId: $0.itemId, episodeId: $0.episodeId, duration: $0.duration,
                              progress: $0.duration > 0 ? $0.currentTime / $0.duration : 0,
                              currentTime: $0.currentTime, isFinished: false, lastUpdate: $0.updatedAt)
            }

        Button {
            guard record.isComplete else { return }
            if isCurrent { player.togglePlayPause() } else { Task { await player.play(itemId: record.itemId, episodeId: record.episodeId) } }
        } label: {
            HStack(spacing: 12) {
                CoverView(itemId: record.itemId, cornerRadius: 6).frame(width: 56, height: 56)
                VStack(alignment: .leading, spacing: 3) {
                    Text(record.title).font(.subheadline.weight(.semibold)).lineLimit(2)
                    if let sub = record.podcastTitle ?? record.author {
                        Text(sub).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    }
                    status(progress)
                }
                Spacer(minLength: 0)
                if record.isComplete {
                    Image(systemName: isCurrent && player.isPlaying ? "pause.circle.fill" : "play.circle.fill")
                        .font(.system(size: 30)).foregroundStyle(.tint)
                } else {
                    DownloadButton(itemId: record.itemId, episodeId: record.episodeId, compact: true)
                }
            }
        }
        .buttonStyle(.plain)
        .contextMenu {
            ItemMenuItems(itemId: record.itemId, episodeId: record.episodeId, isPodcast: record.episodeId != nil,
                          inSeries: !(record.series?.isEmpty ?? true))
        }
    }

    @ViewBuilder
    private func status(_ progress: MediaProgress?) -> some View {
        switch record.state {
        case .downloading:
            let p = downloads.progress[record.key] ?? 0
            Text("Downloading \(Int(p * 100))%").font(.caption).foregroundStyle(.tint).monospacedDigit()
        case .failed:
            Text(record.errorMessage ?? "Download failed").font(.caption).foregroundStyle(.red).lineLimit(1)
        case .completed:
            if progress?.isFinished == true {
                Text("Finished").font(.caption).foregroundStyle(.green)
            } else if let progress, progress.currentTime > 0 {
                Text("\(max(0, record.duration - progress.currentTime).shortDuration) left")
                    .font(.caption).foregroundStyle(.secondary)
            } else {
                Text(record.duration.shortDuration).font(.caption).foregroundStyle(.secondary)
            }
        }
    }
}

/// A saved EPUB or PDF: tap to read it, with how far you've read.
private struct EbookRow: View {
    @Environment(AppModel.self) private var model
    let book: EbookStore.SavedEbook

    var body: some View {
        let read = EbookStore.shared.progress(itemId: book.itemId) ?? 0
        Button {
            model.readingItemId = book.itemId
        } label: {
            HStack(spacing: 12) {
                CoverView(itemId: book.itemId, cornerRadius: 6).frame(width: 56, height: 56)
                VStack(alignment: .leading, spacing: 3) {
                    Text(book.title.isEmpty ? "E-book" : book.title).font(.subheadline.weight(.semibold)).lineLimit(2)
                    if let author = book.author {
                        Text(author).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    }
                    Text([book.format.uppercased(),
                          ByteCountFormatter.string(fromByteCount: book.bytes, countStyle: .file),
                          read > 0 ? "\(read.formatted(.percent.precision(.fractionLength(0)))) read" : nil]
                        .compactMap { $0 }.joined(separator: " · "))
                        .font(.caption).foregroundStyle(.secondary)
                }
                Spacer(minLength: 0)
                Image(systemName: "book.circle.fill").font(.system(size: 30)).foregroundStyle(.tint)
            }
        }
        .buttonStyle(.plain)
        .contextMenu {
            ItemMenuItems(itemId: book.itemId, isPodcast: false, ebookFormat: book.format, hasAudio: book.hasAudio ?? false)
        }
    }
}
