import SwiftUI

struct ItemDetailView: View {
    @Environment(AppModel.self) private var model
    @Environment(PlayerManager.self) private var player
    @Environment(DownloadManager.self) private var downloads
    @Environment(BookmarkStore.self) private var bookmarks
    @Environment(NetworkMonitor.self) private var network
    let itemId: String

    @State private var item: LibraryItem?
    @State private var error: String?
    @State private var showFullDescription = false
    @State private var renaming: Bookmark?
    @State private var editing = false
    @State private var zoomingCover = false

    var body: some View {
        Group {
            if let item {
                content(item)
            } else if let error {
                ContentUnavailableView {
                    Label("Couldn't load", systemImage: "exclamationmark.triangle")
                } description: {
                    Text(error)
                } actions: {
                    // Offline but downloaded: still playable.
                    if downloads.isDownloaded(itemId: itemId) {
                        Button("Play Download") { Task { await player.play(itemId: itemId) } }
                            .buttonStyle(.borderedProminent)
                    }
                }
            } else {
                ProgressView()
            }
        }
        .inlineTitle()
        .toolbar {
            // Offline, the page may be a saved copy, and saving it would undo newer changes.
            if let item, !item.isPodcast, model.canEditItems, network.isOnline {
                ToolbarItem(placement: .trailingBar) {
                    Button("Edit") { editing = true }
                }
            }
        }
        .sheet(isPresented: $editing) {
            if let item { EditItemView(item: item) }
        }
        #if os(iOS)
        .fullScreenCover(isPresented: $zoomingCover) { CoverZoomView(itemId: itemId) }
        #else
        .sheet(isPresented: $zoomingCover) { CoverZoomView(itemId: itemId) }
        #endif
        .task { await load() }
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisItemChanged)) { note in
            if note.object as? String == itemId { Task { await load() } }
        }
    }

    private func load() async {
        do {
            item = try await APIClient.shared.item(itemId)
        } catch {
            self.error = error.localizedDescription
        }
    }

    @ViewBuilder
    private func content(_ item: LibraryItem) -> some View {
        List {
            Section {
                header(item)
                    .listRowInsets(EdgeInsets())
                    .listRowBackground(Color.clear)
            }

            if let description = item.media.metadata.description, !description.isEmpty {
                Section("About") {
                    Text(description.strippingHTML)
                        .font(.callout)
                        .lineLimit(showFullDescription ? nil : 5)
                        .onTapGesture { withAnimation { showFullDescription.toggle() } }
                }
            }

            if !item.isPodcast, case let list = bookmarks.bookmarks(itemId: item.id), !list.isEmpty {
                Section("Bookmarks") {
                    ForEach(list) { bookmark in
                        BookmarkRow(bookmark: bookmark) {
                            Task { await player.play(itemId: item.id, startAt: bookmark.time) }
                        } rename: {
                            renaming = bookmark
                        }
                    }
                }
            }

            if item.isPodcast {
                episodes(item)
            } else if let chapters = item.media.chapters, !chapters.isEmpty {
                Section("Chapters") {
                    ForEach(chapters) { chapter in
                        Button {
                            Task { await player.play(itemId: item.id, startAt: chapter.start) }
                        } label: {
                            HStack {
                                if player.isCurrent(itemId: item.id), player.currentChapter?.id == chapter.id {
                                    Image(systemName: "speaker.wave.2.fill").foregroundStyle(.tint)
                                }
                                Text(chapter.title).lineLimit(2)
                                Spacer()
                                Text((chapter.end - chapter.start).clock)
                                    .font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                            }
                        }
                        .tint(.primary)
                    }
                }
            }
        }
        .groupedListStyle()
        .bookmarkRenameAlert($renaming)
    }

    private func header(_ item: LibraryItem) -> some View {
        let progress = model.progress(itemId: item.id)
        let meta = item.media.metadata
        return VStack(spacing: 14) {
            CoverView(itemId: item.id, cornerRadius: 12)
                .frame(maxWidth: 240)
                .shadow(color: .black.opacity(0.25), radius: 12, y: 6)
                .onTapGesture { zoomingCover = true }
                .accessibilityAddTraits(.isButton)
                .accessibilityHint("Shows the cover full screen")

            VStack(spacing: 4) {
                Text(item.title).font(.title2.bold()).multilineTextAlignment(.center)
                if let subtitle = meta.subtitle { Text(subtitle).font(.subheadline).foregroundStyle(.secondary) }
                AuthorLinks(item: item)
                if let narrator = meta.narratorName, !narrator.isEmpty {
                    Text("Narrated by \(narrator)").font(.caption).foregroundStyle(.secondary)
                }
                SeriesLinks(item: item)
                if let duration = item.media.duration, duration > 0 {
                    Text(duration.shortDuration).font(.caption).foregroundStyle(.secondary)
                }
            }

            if !item.isPodcast {
                VStack(spacing: 8) {
                    if item.media.hasAudio {
                        Button {
                            if player.isCurrent(itemId: item.id) {
                                player.togglePlayPause()
                            } else {
                                Task { await player.play(itemId: item.id) }
                            }
                        } label: {
                            Label(playLabel(item, progress), systemImage: player.isCurrent(itemId: item.id) && player.isPlaying ? "pause.fill" : "play.fill")
                                .font(.headline)
                                .frame(maxWidth: .infinity)
                                .padding(.vertical, 6)
                        }
                        .buttonStyle(.borderedProminent)

                        DownloadButton(itemId: item.id)

                        if let progress, progress.progress > 0, !progress.isFinished, let duration = item.media.duration {
                            ProgressView(value: progress.progress)
                            Text("\(max(0, duration - progress.currentTime).shortDuration) left")
                                .font(.caption).foregroundStyle(.secondary)
                        }
                    }

                    if let format = item.media.ebookKind, EbookStore.readableFormats.contains(format) {
                        ReadButton(item: item, format: format, prominent: !item.media.hasAudio)
                        if !item.media.hasAudio { EbookDownloadButton(itemId: item.id) }
                    }

                    Button(progress?.isFinished == true ? "Mark as Not Finished" : "Mark as Finished") {
                        Task { try? await model.setFinished(itemId: item.id, episodeId: nil, finished: !(progress?.isFinished ?? false)) }
                    }
                    // Borderless, so only the button itself responds: the header is one list row,
                    // and a row's plain buttons otherwise fire on a tap anywhere in it.
                    .buttonStyle(.borderless)
                    .font(.footnote)
                }
                .padding(.horizontal)
            }
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical)
    }

    private func playLabel(_ item: LibraryItem, _ progress: MediaProgress?) -> String {
        if player.isCurrent(itemId: item.id) { return player.isPlaying ? "Pause" : "Resume" }
        if let progress, progress.isFinished { return "Listen Again" }
        if let progress, progress.currentTime > 0 { return "Resume" }
        return "Play"
    }

    @ViewBuilder
    private func episodes(_ item: LibraryItem) -> some View {
        let list = (item.media.episodes?.elements ?? []).sorted { ($0.publishedAt ?? 0) > ($1.publishedAt ?? 0) }
        Section("Episodes") {
            ForEach(list) { episode in
                EpisodeRow(item: item, episode: episode)
            }
        }
    }
}

private struct EpisodeRow: View {
    @Environment(AppModel.self) private var model
    @Environment(PlayerManager.self) private var player
    let item: LibraryItem
    let episode: PodcastEpisode

    var body: some View {
        let progress = model.progress(itemId: item.id, episodeId: episode.id)
        let isCurrent = player.isCurrent(itemId: item.id, episodeId: episode.id)
        HStack(alignment: .top, spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                if let date = episode.publishedDate {
                    Text(date, format: .dateTime.month().day().year()).font(.caption).foregroundStyle(.secondary)
                }
                Text(episode.displayTitle).font(.subheadline.weight(.semibold)).lineLimit(3)
                HStack(spacing: 6) {
                    if progress?.isFinished == true {
                        Label("Played", systemImage: "checkmark").font(.caption).foregroundStyle(.green)
                    } else if let progress, progress.currentTime > 0, let d = episode.totalDuration {
                        ProgressView(value: progress.progress).frame(width: 50)
                        Text("\(max(0, d - progress.currentTime).shortDuration) left").font(.caption).foregroundStyle(.secondary)
                    } else if let d = episode.totalDuration {
                        Text(d.shortDuration).font(.caption).foregroundStyle(.secondary)
                    }
                }
            }
            Spacer()
            DownloadButton(itemId: item.id, episodeId: episode.id, compact: true)
            Button {
                if isCurrent { player.togglePlayPause() } else { Task { await player.play(itemId: item.id, episodeId: episode.id) } }
            } label: {
                Image(systemName: isCurrent && player.isPlaying ? "pause.circle.fill" : "play.circle.fill")
                    .font(.system(size: 32))
            }
            .buttonStyle(.plain)
            .foregroundStyle(.tint)
        }
        .padding(.vertical, 2)
        .contextMenu {
            ItemMenuItems(itemId: item.id, episodeId: episode.id, isPodcast: true)
        }
    }
}

/// Opens the book's EPUB or PDF, with how far you've read.
private struct ReadButton: View {
    @Environment(AppModel.self) private var model
    let item: LibraryItem
    let format: String
    let prominent: Bool

    var body: some View {
        let read = EbookStore.shared.progress(itemId: item.id) ?? 0
        let button = Button {
            model.readingItemId = item.id
        } label: {
            Label(read > 0 ? "Continue Reading" : "Read \(format.uppercased())", systemImage: "book")
                .font(prominent ? .headline : .subheadline.weight(.medium))
                .frame(maxWidth: .infinity)
                .padding(.vertical, prominent ? 6 : 4)
        }
        VStack(spacing: 6) {
            if prominent {
                button.buttonStyle(.borderedProminent)
            } else {
                button.buttonStyle(.bordered)
            }
            if read > 0 {
                Text("\(read.formatted(.percent.precision(.fractionLength(0)))) read")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
    }
}

/// "Series Name #3" lines that open the series page.
private struct SeriesLinks: View {
    @Environment(Router.self) private var router
    let item: LibraryItem

    var body: some View {
        let series = item.media.metadata.series?.items ?? []
        if let libraryId = item.libraryId, !series.isEmpty {
            ForEach(series) { s in
                Button { router.push(.series(id: s.id, libraryId: libraryId)) } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "books.vertical").imageScale(.small)
                        Text(s.sequence.map { "\(s.name) #\($0)" } ?? s.name)
                    }
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.tint)
                }
                .buttonStyle(.borderless)
            }
        } else if let name = item.media.metadata.seriesName, !name.isEmpty {
            Text(name).font(.caption).foregroundStyle(.secondary)
        }
    }
}

/// Author names that open the author's page. Falls back to plain text for items without author IDs.
private struct AuthorLinks: View {
    @Environment(Router.self) private var router
    let item: LibraryItem

    var body: some View {
        let authors = item.media.metadata.authors?.elements ?? []
        if authors.isEmpty {
            if let author = item.author { Text(author).font(.headline).foregroundStyle(.tint) }
        } else {
            HStack(spacing: 0) {
                ForEach(Array(authors.enumerated()), id: \.element.id) { offset, author in
                    Button { router.push(.author(author.id)) } label: {
                        Text(author.name).font(.headline).foregroundStyle(.tint)
                    }
                    .buttonStyle(.borderless)
                    if offset < authors.count - 1 {
                        Text(", ").font(.headline).foregroundStyle(.tint)
                    }
                }
            }
            .lineLimit(1)
            .minimumScaleFactor(0.8)
        }
    }
}

extension String {
    /// Audiobookshelf descriptions are often HTML.
    var strippingHTML: String {
        var s = replacingOccurrences(of: "<br\\s*/?>", with: "\n", options: .regularExpression)
        s = s.replacingOccurrences(of: "</p>", with: "\n\n")
        s = s.replacingOccurrences(of: "<[^>]+>", with: "", options: .regularExpression)
        for (entity, char) in ["&amp;": "&", "&quot;": "\"", "&#39;": "'", "&apos;": "'", "&lt;": "<", "&gt;": ">", "&nbsp;": " "] {
            s = s.replacingOccurrences(of: entity, with: char)
        }
        return s.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
