import SwiftUI

// Series, Authors and Playlists: the other ways to browse a library, next to Books.

private let gridColumns = [GridItem(.adaptive(minimum: 150), spacing: 16)]

/// Loads a list for the selected library, with the offline and error states every browse screen needs.
private struct BrowseState<Element> {
    var items: [Element] = []
    var isLoading = false
    var error: String?
    var loaded = false
}

/// The last list loaded for each library, so switching between Series, Authors and Playlists
/// shows it straight away while a fresh copy loads in the background. Memory only.
@MainActor
private enum BrowseCache {
    static var series: [String: [SeriesSummary]] = [:]
    static var authors: [String: [AuthorSummary]] = [:]
    static var playlists: [String: [Playlist]] = [:]
}

private func matches(_ name: String, _ query: String) -> Bool {
    let q = query.trimmingCharacters(in: .whitespaces)
    return q.isEmpty || name.localizedCaseInsensitiveContains(q)
}

/// Shared empty, offline, loading and error states under a browse grid.
private struct BrowseStatus: View {
    @Environment(NetworkMonitor.self) private var network
    let isEmpty: Bool
    let isLoading: Bool
    let loaded: Bool
    let error: String?
    let query: String
    let emptyTitle: String
    let emptyIcon: String
    let emptyMessage: String

    var body: some View {
        if isEmpty {
            if !network.isOnline {
                OfflineBanner()
            } else if isLoading {
                ProgressView().padding(.top, 60)
            } else if let error {
                ContentUnavailableView("Couldn't load", systemImage: "wifi.exclamationmark", description: Text(error))
            } else if !query.trimmingCharacters(in: .whitespaces).isEmpty {
                ContentUnavailableView.search(text: query)
            } else if loaded {
                ContentUnavailableView(emptyTitle, systemImage: emptyIcon, description: Text(emptyMessage))
                    .padding(.top, 40)
            }
        }
    }
}

// MARK: - Series

struct SeriesGridView: View {
    @Environment(AppModel.self) private var model
    let query: String
    @State private var state = BrowseState<SeriesSummary>()

    var body: some View {
        let shown = state.items.filter { matches($0.name, query) }
        ScrollView {
            LazyVGrid(columns: gridColumns, alignment: .leading, spacing: 20) {
                ForEach(shown) { series in
                    NavigationLink(value: Route.series(id: series.id, libraryId: model.selectedLibrary?.id ?? "")) {
                        SeriesCard(series: series)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding()
            BrowseStatus(isEmpty: shown.isEmpty, isLoading: state.isLoading, loaded: state.loaded, error: state.error,
                         query: query, emptyTitle: "No Series", emptyIcon: "square.stack",
                         emptyMessage: "Books with series information in Audiobookshelf show up here.")
        }
        .refreshable { await load() }
        .task(id: model.selectedLibrary?.id) { await load() }
    }

    private func load() async {
        guard let library = model.selectedLibrary else { return }
        if state.items.isEmpty, let cached = BrowseCache.series[library.id] {
            state.items = cached
            state.loaded = true
        }
        state.isLoading = state.items.isEmpty
        defer { state.isLoading = false; state.loaded = true }
        do {
            state.items = try await APIClient.shared.allSeries(libraryId: library.id)
            BrowseCache.series[library.id] = state.items
            state.error = nil
        } catch {
            if state.items.isEmpty { state.error = error.localizedDescription }
        }
    }
}

/// The first few covers of a series, fanned out, with its name and progress.
private struct SeriesCard: View {
    @Environment(AppModel.self) private var model
    let series: SeriesSummary

    var body: some View {
        let books = series.bookList
        let finished = books.filter { model.progress(itemId: $0.id)?.isFinished == true }.count
        VStack(alignment: .leading, spacing: 6) {
            CoverStack(itemIds: books.prefix(3).map(\.id))
            Text(series.name).font(.subheadline.weight(.semibold)).lineLimit(2)
            Group {
                if finished > 0 && finished == books.count {
                    Text("Finished")
                } else if finished > 0 {
                    Text("\(finished) of \(books.count) finished")
                } else {
                    Text(books.count == 1 ? "1 book" : "\(books.count) books")
                }
            }
            .font(.caption).foregroundStyle(.secondary)
        }
        .contentShape(Rectangle())
    }
}

/// Up to three covers stacked like books on a table: the first in front, the rest peeking out behind.
struct CoverStack: View {
    let itemIds: [String]

    var body: some View {
        GeometryReader { geo in
            let step = geo.size.width * 0.07
            let side = geo.size.width - step * CGFloat(max(itemIds.count - 1, 0))
            ZStack(alignment: .bottomLeading) {
                if itemIds.isEmpty {
                    RoundedRectangle(cornerRadius: 8).fill(.quaternary)
                        .overlay { Image(systemName: "square.stack").font(.title).foregroundStyle(.secondary) }
                }
                ForEach(Array(itemIds.enumerated()).reversed(), id: \.element) { index, id in
                    CoverView(itemId: id)
                        .frame(width: side, height: side)
                        .brightness(-0.12 * Double(index))
                        .shadow(color: .black.opacity(0.2), radius: 3, y: 1)
                        .offset(x: step * CGFloat(index), y: -step * CGFloat(index))
                }
            }
            .frame(width: geo.size.width, height: geo.size.width, alignment: .bottomLeading)
        }
        .aspectRatio(1, contentMode: .fit)
    }
}

// MARK: - Authors

struct AuthorsGridView: View {
    @Environment(AppModel.self) private var model
    let query: String
    @State private var state = BrowseState<AuthorSummary>()

    private let columns = [GridItem(.adaptive(minimum: 120), spacing: 16)]

    var body: some View {
        let shown = state.items.filter { matches($0.name, query) }
        ScrollView {
            LazyVGrid(columns: columns, spacing: 22) {
                ForEach(shown) { author in
                    NavigationLink(value: Route.author(author.id)) {
                        VStack(spacing: 8) {
                            AuthorPhoto(authorId: author.id, name: author.name, hasImage: author.imagePath != nil)
                                .aspectRatio(1, contentMode: .fit)
                                .shadow(color: .black.opacity(0.15), radius: 4, y: 2)
                            Text(author.name).font(.subheadline.weight(.semibold))
                                .multilineTextAlignment(.center).lineLimit(2)
                            if let n = author.numBooks {
                                Text(n == 1 ? "1 book" : "\(n) books").font(.caption).foregroundStyle(.secondary)
                            }
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding()
            BrowseStatus(isEmpty: shown.isEmpty, isLoading: state.isLoading, loaded: state.loaded, error: state.error,
                         query: query, emptyTitle: "No Authors", emptyIcon: "person.2",
                         emptyMessage: "Authors appear here once the library has books.")
        }
        .refreshable { await load() }
        .task(id: model.selectedLibrary?.id) { await load() }
    }

    private func load() async {
        guard let library = model.selectedLibrary else { return }
        if state.items.isEmpty, let cached = BrowseCache.authors[library.id] {
            state.items = cached
            state.loaded = true
        }
        state.isLoading = state.items.isEmpty
        defer { state.isLoading = false; state.loaded = true }
        do {
            state.items = try await APIClient.shared.allAuthors(libraryId: library.id)
            BrowseCache.authors[library.id] = state.items
            state.error = nil
        } catch {
            if state.items.isEmpty { state.error = error.localizedDescription }
        }
    }
}

// MARK: - Playlists

struct PlaylistsGridView: View {
    @Environment(AppModel.self) private var model
    let query: String
    @State private var state = BrowseState<Playlist>()

    var body: some View {
        let shown = state.items.filter { matches($0.name, query) }
        ScrollView {
            LazyVGrid(columns: gridColumns, alignment: .leading, spacing: 20) {
                ForEach(shown) { playlist in
                    NavigationLink(value: Route.playlist(playlist.id)) {
                        VStack(alignment: .leading, spacing: 6) {
                            PlaylistArtwork(itemIds: playlist.entries.map(\.libraryItemId))
                                .shadow(color: .black.opacity(0.15), radius: 4, y: 2)
                            Text(playlist.name).font(.subheadline.weight(.semibold)).lineLimit(2)
                            Text(playlist.entries.count == 1 ? "1 item" : "\(playlist.entries.count) items")
                                .font(.caption).foregroundStyle(.secondary)
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding()
            BrowseStatus(isEmpty: shown.isEmpty, isLoading: state.isLoading, loaded: state.loaded, error: state.error,
                         query: query, emptyTitle: "No Playlists", emptyIcon: "music.note.list",
                         emptyMessage: "Playlists you make in the Audiobookshelf web app show up here.")
        }
        .refreshable { await load() }
        .task(id: model.selectedLibrary?.id) { await load() }
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisProgressChanged)) { _ in Task { await load() } }
    }

    private func load() async {
        guard let library = model.selectedLibrary else { return }
        if state.items.isEmpty, let cached = BrowseCache.playlists[library.id] {
            state.items = cached
            state.loaded = true
        }
        state.isLoading = state.items.isEmpty
        defer { state.isLoading = false; state.loaded = true }
        do {
            state.items = try await APIClient.shared.playlists(libraryId: library.id)
            BrowseCache.playlists[library.id] = state.items
            state.error = nil
        } catch {
            if state.items.isEmpty { state.error = error.localizedDescription }
        }
    }
}

/// A 2×2 grid of the first four covers, or a single cover for shorter playlists.
struct PlaylistArtwork: View {
    let itemIds: [String]
    var cornerRadius: CGFloat = 8

    var body: some View {
        let unique = itemIds.reduce(into: [String]()) { if !$0.contains($1) { $0.append($1) } }
        Group {
            if unique.count >= 4 {
                Grid(horizontalSpacing: 1, verticalSpacing: 1) {
                    GridRow { CoverView(itemId: unique[0], cornerRadius: 0); CoverView(itemId: unique[1], cornerRadius: 0) }
                    GridRow { CoverView(itemId: unique[2], cornerRadius: 0); CoverView(itemId: unique[3], cornerRadius: 0) }
                }
            } else if let first = unique.first {
                CoverView(itemId: first, cornerRadius: 0)
            } else {
                Rectangle().fill(.quaternary)
                    .overlay { Image(systemName: "music.note.list").font(.title).foregroundStyle(.secondary) }
            }
        }
        .aspectRatio(1, contentMode: .fit)
        .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
    }
}

/// One playlist: its artwork, a Play button for the next unfinished item, and the items in order.
struct PlaylistView: View {
    let playlistId: String
    @Environment(AppModel.self) private var model
    @Environment(PlayerManager.self) private var player
    @State private var playlist: Playlist?
    @State private var error: String?

    var body: some View {
        Group {
            if let playlist {
                content(playlist)
            } else if let error {
                ContentUnavailableView("Couldn't load playlist", systemImage: "music.note.list", description: Text(error))
            } else {
                ProgressView()
            }
        }
        .navigationTitle(playlist?.name ?? "")
        .inlineTitle()
        .task { await load() }
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisProgressChanged)) { _ in Task { await load() } }
    }

    private func load() async {
        do { playlist = try await APIClient.shared.playlist(playlistId) }
        catch { if playlist == nil { self.error = error.localizedDescription } }
    }

    /// The first item that isn't finished, so Play picks up where you are in the list.
    private func nextUp(_ playlist: Playlist) -> Playlist.Entry? {
        playlist.entries.first { model.progress(itemId: $0.libraryItemId, episodeId: $0.episodeId)?.isFinished != true }
    }

    private func content(_ playlist: Playlist) -> some View {
        List {
            Section {
                VStack(spacing: 12) {
                    PlaylistArtwork(itemIds: playlist.entries.map(\.libraryItemId), cornerRadius: 12)
                        .frame(width: 180, height: 180)
                        .shadow(color: .black.opacity(0.2), radius: 10, y: 4)
                    Text(playlist.name).font(.title2.bold()).multilineTextAlignment(.center)
                    Text([playlist.entries.count == 1 ? "1 item" : "\(playlist.entries.count) items",
                          playlist.totalDuration.shortDuration].filter { !$0.isEmpty }.joined(separator: " · "))
                        .font(.subheadline).foregroundStyle(.secondary)
                    if let description = playlist.description, !description.isEmpty {
                        Text(description).font(.callout).multilineTextAlignment(.center)
                    }
                    if let next = nextUp(playlist) {
                        let started = (model.progress(itemId: next.libraryItemId, episodeId: next.episodeId)?.currentTime ?? 0) > 0
                        Button {
                            Task { await player.play(itemId: next.libraryItemId, episodeId: next.episodeId) }
                        } label: {
                            Label(started ? "Resume" : "Play", systemImage: "play.fill")
                                .frame(minWidth: 140)
                        }
                        .buttonStyle(.borderedProminent)
                        .controlSize(.large)
                        .help("Plays \(next.title)")
                    }
                }
                .frame(maxWidth: .infinity)
                .padding(.vertical, 8)
                .listRowBackground(Color.clear)
                .listRowSeparator(.hidden)
            }

            Section {
                ForEach(Array(playlist.entries.enumerated()), id: \.element.id) { index, entry in
                    PlaylistEntryRow(entry: entry, number: index + 1)
                }
            }
        }
        .groupedListStyle()
    }
}

private struct PlaylistEntryRow: View {
    @Environment(AppModel.self) private var model
    @Environment(PlayerManager.self) private var player
    @Environment(DownloadManager.self) private var downloads
    @Environment(Router.self) private var router
    let entry: Playlist.Entry
    let number: Int

    var body: some View {
        let progress = model.progress(itemId: entry.libraryItemId, episodeId: entry.episodeId)
        let isCurrent = player.isCurrent(itemId: entry.libraryItemId, episodeId: entry.episodeId)

        Button {
            // Books open their page; episodes play, as they do everywhere else.
            if entry.episodeId != nil {
                Task { await player.play(itemId: entry.libraryItemId, episodeId: entry.episodeId) }
            } else {
                router.push(.item(entry.libraryItemId))
            }
        } label: {
            HStack(spacing: 12) {
                Text("\(number)").font(.caption.monospacedDigit()).foregroundStyle(.secondary).frame(width: 22)
                CoverView(itemId: entry.libraryItemId, cornerRadius: 6).frame(width: 52, height: 52)
                VStack(alignment: .leading, spacing: 3) {
                    Text(entry.title).font(.subheadline.weight(.semibold)).lineLimit(2)
                        .foregroundStyle(isCurrent ? Color.accentColor : .primary)
                    HStack(spacing: 6) {
                        if let sub = entry.subtitle { Text(sub).lineLimit(1) }
                        if progress?.isFinished == true {
                            Text("Finished").foregroundStyle(.green)
                        } else if let progress, progress.currentTime > 0, let d = entry.duration {
                            Text("\(max(0, d - progress.currentTime).shortDuration) left")
                        } else if let d = entry.duration {
                            Text(d.shortDuration)
                        }
                        if downloads.isDownloaded(itemId: entry.libraryItemId, episodeId: entry.episodeId) {
                            Image(systemName: "checkmark.circle.fill").foregroundStyle(.tint)
                                .accessibilityLabel("Downloaded")
                        }
                    }
                    .font(.caption).foregroundStyle(.secondary)
                }
                Spacer(minLength: 0)
                if isCurrent && player.isPlaying {
                    Image(systemName: "speaker.wave.2.fill").foregroundStyle(.tint)
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .contextMenu {
            ItemMenuItems(itemId: entry.libraryItemId, episodeId: entry.episodeId, isPodcast: entry.episodeId != nil,
                          inSeries: !(entry.libraryItem?.media.metadata.series?.items.isEmpty ?? true)
                              || !(entry.libraryItem?.media.metadata.seriesName ?? "").isEmpty)
        }
    }
}
