import SwiftUI

// Series, Authors and Lists (collections and playlists): the other ways to browse a library, next to Books.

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

/// Collections (shared, made by an admin) and the user's own playlists.
struct ListsGridView: View {
    @Environment(AppModel.self) private var model
    @Environment(CollectionsModel.self) private var collections
    @Environment(PlaylistsModel.self) private var playlists
    let query: String

    var body: some View {
        let shownCollections = collections.collections.filter { matches($0.name, query) }
        let shownPlaylists = playlists.playlists.filter { matches($0.name, query) }
        let both = !collections.collections.isEmpty && !playlists.playlists.isEmpty
        let loaded = playlists.loaded && collections.loaded
        ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                if !shownCollections.isEmpty {
                    section(both ? "Collections" : nil) {
                        ForEach(shownCollections) { collection in
                            card(route: .collection(collection.id), itemIds: collection.bookList.map(\.id),
                                 name: collection.name, count: collection.bookList.count, noun: "book")
                        }
                    }
                }
                if !shownPlaylists.isEmpty {
                    section(both ? "Playlists" : nil) {
                        ForEach(shownPlaylists) { playlist in
                            card(route: .playlist(playlist.id), itemIds: playlist.entries.map(\.libraryItemId),
                                 name: playlist.name, count: playlist.entries.count, noun: "item")
                        }
                    }
                }
            }
            .padding()
            BrowseStatus(isEmpty: shownCollections.isEmpty && shownPlaylists.isEmpty,
                         isLoading: !loaded, loaded: loaded, error: playlists.error,
                         query: query, emptyTitle: "No Lists", emptyIcon: "list.bullet.rectangle",
                         emptyMessage: emptyMessage)
        }
        .refreshable { await load() }
        .task(id: model.selectedLibrary?.id) { await load() }
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisProgressChanged)) { _ in Task { await load() } }
    }

    @ViewBuilder
    private func section<Content: View>(_ title: String?, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            if let title { Text(title).font(.title3.bold()) }
            LazyVGrid(columns: gridColumns, alignment: .leading, spacing: 20) { content() }
        }
    }

    private func card(route: Route, itemIds: [String], name: String, count: Int, noun: String) -> some View {
        NavigationLink(value: route) {
            VStack(alignment: .leading, spacing: 6) {
                PlaylistArtwork(itemIds: itemIds)
                    .shadow(color: .black.opacity(0.15), radius: 4, y: 2)
                Text(name).font(.subheadline.weight(.semibold)).lineLimit(2)
                Text(count == 1 ? "1 \(noun)" : "\(count) \(noun)s")
                    .font(.caption).foregroundStyle(.secondary)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    private var emptyMessage: String {
        if model.selectedLibrary?.isPodcastLibrary == true {
            return "Start a playlist from any episode's menu with Add to Playlist."
        }
        return collections.canEdit
            ? "Start a playlist or a collection from any book's menu with Add to Playlist or Add to Collection."
            : "Start a playlist from any book's menu with Add to Playlist. Collections shared with you show up here too."
    }

    private func load() async {
        async let collectionsLoad: Void = collections.load()
        await playlists.load()
        await collectionsLoad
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
/// Rename or delete it from the toolbar; swipe or use the menu to take items out; drag to reorder
/// (on the iPhone, after tapping Edit).
struct PlaylistView: View {
    let playlistId: String
    @Environment(AppModel.self) private var model
    @Environment(PlayerManager.self) private var player
    @Environment(PlaylistsModel.self) private var playlists
    @Environment(Router.self) private var router
    @State private var playlist: Playlist?
    /// The items as shown: moved at once when you drag, before the server confirms.
    @State private var entries: [Playlist.Entry] = []
    @State private var error: String?
    @State private var renaming = false
    @State private var newName = ""
    @State private var confirmDelete = false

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
        .toolbar {
            if playlist != nil {
                #if os(iOS)
                if entries.count > 1 {
                    ToolbarItem(placement: .trailingBar) { EditButton() }
                }
                #endif
                ToolbarItem(placement: .trailingBar) {
                    Menu {
                        Button {
                            newName = playlist?.name ?? ""
                            renaming = true
                        } label: { Label("Rename…", systemImage: "pencil") }
                        Button(role: .destructive) { confirmDelete = true } label: {
                            Label("Delete Playlist…", systemImage: "trash")
                        }
                    } label: {
                        Image(systemName: "ellipsis.circle")
                    }
                }
            }
        }
        .alert("Rename Playlist", isPresented: $renaming) {
            TextField("Name", text: $newName)
            Button("Cancel", role: .cancel) {}
            Button("Rename") {
                let name = newName
                Task {
                    await playlists.rename(playlistId, to: name)
                    await load()
                }
            }
        }
        .confirmationDialog("Delete \(playlist?.name ?? "this playlist")?", isPresented: $confirmDelete, titleVisibility: .visible) {
            Button("Delete Playlist", role: .destructive) {
                Task {
                    await playlists.delete(playlistId)
                    router.pop()
                }
            }
        } message: {
            Text("The books and episodes stay in your library, with their progress.")
        }
        .task { await load() }
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisProgressChanged)) { _ in Task { await load() } }
        .onChange(of: playlists.playlists) { Task { await load() } }
    }

    private func load() async {
        do {
            let loaded = try await APIClient.shared.playlist(playlistId)
            playlist = loaded
            entries = loaded.entries
        } catch {
            if playlist == nil { self.error = error.localizedDescription }
        }
    }

    private func remove(_ entry: Playlist.Entry) {
        let wasLast = entries.count == 1
        entries.removeAll { $0.id == entry.id }
        Task {
            await playlists.remove(entry.ref, from: playlistId)
            // The server deletes a playlist when its last item goes.
            if wasLast { router.pop() } else { await load() }
        }
    }

    private func move(from source: IndexSet, to destination: Int) {
        entries.move(fromOffsets: source, toOffset: destination)
        let order = entries.map(\.ref)
        Task {
            await playlists.reorder(playlistId, items: order)
            await load()
        }
    }

    /// The first item that isn't finished, so Play picks up where you are in the list.
    private func nextUp(_ playlist: Playlist) -> Playlist.Entry? {
        entries.first { model.progress(itemId: $0.libraryItemId, episodeId: $0.episodeId)?.isFinished != true }
    }

    private func content(_ playlist: Playlist) -> some View {
        List {
            Section {
                VStack(spacing: 12) {
                    PlaylistArtwork(itemIds: entries.map(\.libraryItemId), cornerRadius: 12)
                        .frame(width: 180, height: 180)
                        .shadow(color: .black.opacity(0.2), radius: 10, y: 4)
                    Text(playlist.name).font(.title2.bold()).multilineTextAlignment(.center)
                    Text([entries.count == 1 ? "1 item" : "\(entries.count) items",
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
                ForEach(Array(entries.enumerated()), id: \.element.id) { index, entry in
                    PlaylistEntryRow(entry: entry, number: index + 1, removeLabel: "Remove from Playlist") {
                        remove(entry)
                    }
                }
                .onMove(perform: move)
            }
        }
        .groupedListStyle()
    }
}

/// A collection's books in order, with Play for the first one you haven't finished. With the
/// "update" permission: edit its name and description, drag to reorder (on the iPhone, after tapping
/// Edit) and take books out; with "delete", delete it.
struct CollectionView: View {
    let collectionId: String
    @Environment(AppModel.self) private var model
    @Environment(PlayerManager.self) private var player
    @Environment(CollectionsModel.self) private var collections
    @Environment(Router.self) private var router
    @State private var collection: BookCollection?
    /// The books as shown: moved at once when you drag, before the server confirms.
    @State private var books: [LibraryItem] = []
    @State private var error: String?
    @State private var editingDetails = false
    @State private var confirmDelete = false

    var body: some View {
        Group {
            if let collection {
                content(collection)
            } else if let error {
                ContentUnavailableView("Couldn't load collection", systemImage: "list.bullet.rectangle", description: Text(error))
            } else {
                ProgressView()
            }
        }
        .navigationTitle(collection?.name ?? "")
        .inlineTitle()
        .toolbar {
            if collection != nil, collections.canEdit || collections.canDelete {
                #if os(iOS)
                if collections.canEdit, books.count > 1 {
                    ToolbarItem(placement: .trailingBar) { EditButton() }
                }
                #endif
                ToolbarItem(placement: .trailingBar) {
                    Menu {
                        if collections.canEdit {
                            Button { editingDetails = true } label: {
                                Label("Edit Details…", systemImage: "pencil")
                            }
                        }
                        if collections.canDelete {
                            Button(role: .destructive) { confirmDelete = true } label: {
                                Label("Delete Collection…", systemImage: "trash")
                            }
                        }
                    } label: {
                        Image(systemName: "ellipsis.circle")
                    }
                }
            }
        }
        .sheet(isPresented: $editingDetails) {
            if let collection {
                CollectionDetailsSheet(name: collection.name, description: collection.description ?? "") { name, description in
                    Task {
                        await collections.update(collectionId, name: name, description: description)
                        await load()
                    }
                }
            }
        }
        .confirmationDialog("Delete \(collection?.name ?? "this collection")?", isPresented: $confirmDelete, titleVisibility: .visible) {
            Button("Delete Collection", role: .destructive) {
                Task {
                    await collections.delete(collectionId)
                    router.pop()
                }
            }
        } message: {
            Text("The books stay in your library. This removes the collection for everyone.")
        }
        .task { await load() }
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisProgressChanged)) { _ in Task { await load() } }
        .onChange(of: collections.collections) { Task { await load() } }
    }

    private func load() async {
        do {
            let loaded = try await APIClient.shared.collection(collectionId)
            collection = loaded
            books = loaded.bookList
        } catch {
            if collection == nil { self.error = error.localizedDescription }
        }
    }

    private func remove(_ book: LibraryItem) {
        books.removeAll { $0.id == book.id }
        Task {
            await collections.remove(bookId: book.id, from: collectionId)
            await load()
        }
    }

    private func move(from source: IndexSet, to destination: Int) {
        books.move(fromOffsets: source, toOffset: destination)
        let order = books.map(\.id)
        Task {
            await collections.reorder(collectionId, bookIds: order)
            await load()
        }
    }

    private func content(_ collection: BookCollection) -> some View {
        let next = books.first { model.progress(itemId: $0.id, episodeId: nil)?.isFinished != true }
        let duration = books.compactMap(\.media.duration).reduce(0, +)
        return List {
            Section {
                VStack(spacing: 12) {
                    PlaylistArtwork(itemIds: books.map(\.id), cornerRadius: 12)
                        .frame(width: 180, height: 180)
                        .shadow(color: .black.opacity(0.2), radius: 10, y: 4)
                    Text(collection.name).font(.title2.bold()).multilineTextAlignment(.center)
                    Text([books.count == 1 ? "1 book" : "\(books.count) books", duration.shortDuration]
                        .filter { !$0.isEmpty }.joined(separator: " · "))
                        .font(.subheadline).foregroundStyle(.secondary)
                    if let description = collection.description, !description.isEmpty {
                        Text(description).font(.callout).multilineTextAlignment(.center)
                    }
                    if let next {
                        let started = (model.progress(itemId: next.id, episodeId: nil)?.currentTime ?? 0) > 0
                        Button {
                            Task { await player.play(itemId: next.id) }
                        } label: {
                            Label(started ? "Resume" : "Play", systemImage: "play.fill").frame(minWidth: 140)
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
                ForEach(Array(books.enumerated()), id: \.element.id) { index, book in
                    let entry = Playlist.Entry(libraryItemId: book.id, episodeId: nil, libraryItem: book, episode: nil)
                    PlaylistEntryRow(entry: entry, number: index + 1,
                                     onRemove: collections.canEdit ? { remove(book) } : nil)
                }
                .onMove(perform: collections.canEdit ? move : nil)
            }
        }
        .groupedListStyle()
    }
}

/// A collection's name and description.
private struct CollectionDetailsSheet: View {
    @Environment(\.dismiss) private var dismiss
    @State var name: String
    @State var description: String
    let onSave: (String, String) -> Void

    var body: some View {
        NavigationStack {
            Form {
                TextField("Name", text: $name)
                Section("Description") {
                    TextField("Description", text: $description, axis: .vertical)
                        .lineLimit(3...10)
                        .labelsHidden()
                }
            }
            #if os(macOS)
            .formStyle(.grouped)
            #endif
            .navigationTitle("Edit Collection")
            .inlineTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Save") {
                        onSave(name, description)
                        dismiss()
                    }
                    .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }
            }
        }
        #if os(macOS)
        .frame(minWidth: 420, minHeight: 300)
        #endif
    }
}

private struct PlaylistEntryRow: View {
    @Environment(AppModel.self) private var model
    @Environment(PlayerManager.self) private var player
    @Environment(DownloadManager.self) private var downloads
    @Environment(Router.self) private var router
    let entry: Playlist.Entry
    let number: Int
    /// What the menu calls `onRemove`.
    var removeLabel = "Remove from Collection"
    /// Offered in the menu and as a swipe when set.
    var onRemove: (() -> Void)? = nil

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
            if let onRemove {
                Button(role: .destructive, action: onRemove) {
                    Label(removeLabel, systemImage: "minus.circle")
                }
            }
        }
        .swipeActions {
            if let onRemove {
                Button(role: .destructive, action: onRemove) {
                    Label("Remove", systemImage: "minus.circle")
                }
            }
        }
    }
}
