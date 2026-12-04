import SwiftUI

/// The Library tab: Books, Series, Authors or Lists (collections and playlists) for the selected library.
/// The iPhone switches between them at the top of the screen; the Mac uses the sidebar.
struct LibraryView: View {
    @Environment(AppModel.self) private var model
    @Environment(Router.self) private var router
    @AppStorage("librarySort") private var sort: BooksGrid.Sort = .title
    @State private var query = ""
    @State private var filter = BookFilter()
    /// Every book in the library, for filtering and the genre and narrator lists.
    @State private var allItems: [LibraryItem] = []

    private var isPodcastLibrary: Bool { model.selectedLibrary?.isPodcastLibrary == true }
    private var kinds: [LibraryKind] { LibraryKind.available(podcasts: isPodcastLibrary) }
    private var kind: LibraryKind { kinds.contains(router.libraryKind) ? router.libraryKind : .books }

    private func label(_ kind: LibraryKind) -> String {
        kind == .books && isPodcastLibrary ? "Podcasts" : kind.title
    }

    var body: some View {
        content
            .navigationTitle(kind == .books ? (model.selectedLibrary?.name ?? "Library") : kind.title)
            // A large title doesn't show above the switcher, so Library uses the small one.
            .inlineTitle()
            .routeDestinations()
            .searchable(text: $query, prompt: searchPrompt)
            .onChange(of: kind) { query = "" }
            .task(id: model.selectedLibrary?.id) {
                filter = BookFilter()
                allItems = []
                guard let library = model.selectedLibrary, !library.isPodcastLibrary else { return }
                allItems = (try? await APIClient.shared.allItems(libraryId: library.id, sort: BooksGrid.Sort.title.key, desc: false)) ?? []
            }
            .toolbar {
                if kind == .books && !isPodcastLibrary {
                    ToolbarItem(placement: .trailingBar) {
                        FilterMenu(filter: $filter, items: allItems)
                    }
                }
                if kind == .books {
                    ToolbarItem(placement: .trailingBar) {
                        Menu {
                            Picker("Sort", selection: $sort) {
                                ForEach(BooksGrid.Sort.allCases) { Text($0.label).tag($0) }
                            }
                        } label: {
                            Image(systemName: "arrow.up.arrow.down")
                        }
                    }
                }
                ToolbarItem(placement: .leadingBar) { LibraryPicker() }
            }
            #if os(iOS)
            .safeAreaInset(edge: .top, spacing: 0) {
                if kinds.count > 1 {
                    Picker("Show", selection: Binding(get: { kind }, set: { router.libraryKind = $0 })) {
                        ForEach(kinds) { Text(label($0)).tag($0) }
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                    .padding(.horizontal)
                    .padding(.vertical, 8)
                    .background(.bar)
                }
            }
            #endif
    }

    @ViewBuilder
    private var content: some View {
        switch kind {
        case .books: BooksGrid(query: query, sort: sort, filter: $filter, allItems: allItems)
        case .series: SeriesGridView(query: query)
        case .authors: AuthorsGridView(query: query)
        case .playlists: ListsGridView(query: query)
        }
    }

    private var searchPrompt: String {
        switch kind {
        case .books: isPodcastLibrary ? "Podcasts" : "Titles, authors, series"
        case .series: "Series"
        case .authors: "Authors"
        case .playlists: "Collections and playlists"
        }
    }
}

/// Every book (or podcast) in the library, paged in as you scroll, with server-side search.
struct BooksGrid: View {
    @Environment(AppModel.self) private var model
    @Environment(NetworkMonitor.self) private var network
    let query: String
    let sort: Sort
    @Binding var filter: BookFilter
    let allItems: [LibraryItem]

    @State private var items: [LibraryItem] = []
    @State private var total = 0
    @State private var page = 0
    @State private var isLoading = false
    @State private var error: String?
    @State private var searchResults: [LibraryItem]?

    enum Sort: String, CaseIterable, Identifiable {
        case title, author, added, duration
        var id: String { rawValue }
        var label: String {
            switch self {
            case .title: "Title"
            case .author: "Author"
            case .added: "Recently Added"
            case .duration: "Length"
            }
        }
        var key: String {
            switch self {
            case .title: "media.metadata.title"
            case .author: "media.metadata.authorName"
            case .added: "addedAt"
            case .duration: "media.duration"
            }
        }
        var descending: Bool { self == .added }

        /// The same order the server uses, for lists sorted on the device (filtered results).
        func sorted(_ items: [LibraryItem]) -> [LibraryItem] {
            switch self {
            case .title:
                return items.sorted { Self.sortKey($0.title).localizedStandardCompare(Self.sortKey($1.title)) == .orderedAscending }
            case .author:
                return items.sorted { ($0.author ?? "").localizedStandardCompare($1.author ?? "") == .orderedAscending }
            case .added:
                return items.sorted { ($0.addedAt ?? 0) > ($1.addedAt ?? 0) }
            case .duration:
                return items.sorted { ($0.media.duration ?? 0) < ($1.media.duration ?? 0) }
            }
        }

        /// Titles sort without a leading "The", "A" or "An", as Audiobookshelf does.
        private static func sortKey(_ title: String) -> String {
            for prefix in ["The ", "A ", "An "] where title.hasPrefix(prefix) {
                return String(title.dropFirst(prefix.count))
            }
            return title
        }
    }

    private let columns = [GridItem(.adaptive(minimum: 150), spacing: 16)]

    var body: some View {
        // Filtering works on the whole library at once, so it doesn't page.
        let filtering = filter.isActive
        let shown = filtering
            ? (searchResults ?? sort.sorted(allItems)).filter { filter.matches($0) }
            : (searchResults ?? items)
        ScrollView {
            if filtering {
                ActiveFilters(filter: $filter, count: shown.count)
            }
            LazyVGrid(columns: columns, alignment: .leading, spacing: 20) {
                ForEach(shown) { item in
                    ItemLink(item: item)
                        .onAppear {
                            if !filtering, searchResults == nil, item.id == items.last?.id { Task { await loadMore() } }
                        }
                }
            }
            .padding()

            if filtering, shown.isEmpty, searchResults == nil {
                ContentUnavailableView {
                    Label("No Matching Books", systemImage: "line.3.horizontal.decrease.circle")
                } description: {
                    Text(allItems.isEmpty ? "The library is still loading." : "Nothing in this library matches these filters.")
                } actions: {
                    Button("Clear Filters") { filter = BookFilter() }
                }
            }

            if !network.isOnline && items.isEmpty { OfflineBanner() }
            if isLoading { ProgressView().padding() }
            if let error, items.isEmpty, network.isOnline {
                ContentUnavailableView("Couldn't load library", systemImage: "wifi.exclamationmark", description: Text(error))
            }
            if searchResults?.isEmpty == true {
                ContentUnavailableView.search(text: query)
            }
        }
        .task(id: query) { await search() }
        .refreshable { await reload() }
        // Books added or removed on the server (the live connection says so).
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisLibraryChanged)) { _ in Task { await reload() } }
        .task(id: "\(model.selectedLibrary?.id ?? "")-\(sort.rawValue)") { await reload() }
    }

    private func reload() async {
        page = 0
        total = 0
        items = []
        await loadMore()
    }

    private func loadMore() async {
        guard let library = model.selectedLibrary, !isLoading else { return }
        guard items.isEmpty || items.count < total else { return }
        isLoading = true
        defer { isLoading = false }
        do {
            let response = try await APIClient.shared.items(libraryId: library.id, page: page, sort: sort.key, desc: sort.descending)
            items += response.results.elements
            total = response.total
            page += 1
            error = nil
        } catch {
            self.error = error.localizedDescription
        }
    }

    private func search() async {
        let q = query.trimmingCharacters(in: .whitespaces)
        guard !q.isEmpty, let library = model.selectedLibrary else { searchResults = nil; return }
        try? await Task.sleep(for: .milliseconds(350)) // debounce; cancelled when the query changes
        guard !Task.isCancelled else { return }
        searchResults = (try? await APIClient.shared.search(libraryId: library.id, query: q)) ?? []
    }
}

// MARK: - Filters

/// What the book list is narrowed to. Not remembered between launches.
struct BookFilter: Equatable {
    enum Progress: String, CaseIterable, Identifiable {
        case any, inProgress, notStarted, finished
        var id: String { rawValue }
        var label: String {
            switch self {
            case .any: "Any Progress"
            case .inProgress: "In Progress"
            case .notStarted: "Not Started"
            case .finished: "Finished"
            }
        }
    }

    var progress = Progress.any
    var genre: String?
    var narrator: String?

    var isActive: Bool { progress != .any || genre != nil || narrator != nil }

    @MainActor
    func matches(_ item: LibraryItem) -> Bool {
        if let genre, !Self.genres(of: item).contains(genre) { return false }
        if let narrator, !Self.narrators(of: item).contains(narrator) { return false }
        let p = AppModel.shared.progress(itemId: item.id, episodeId: nil)
        switch progress {
        case .any: return true
        case .finished: return p?.isFinished == true
        case .inProgress: return p.map { !$0.isFinished && $0.currentTime > 0 } ?? false
        case .notStarted: return p.map { !$0.isFinished && $0.currentTime <= 0 } ?? true
        }
    }

    /// Libraries matched from Audible often store a book's genres as one string
    /// ("Action & Adventure, Fantasy"), so they're split into single genres.
    static func genres(of item: LibraryItem) -> [String] {
        split(item.media.metadata.genres ?? [])
    }

    static func narrators(of item: LibraryItem) -> [String] {
        split([item.media.metadata.narratorName ?? ""])
    }

    private static func split(_ values: [String]) -> [String] {
        values.flatMap { $0.split(separator: ",") }
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty }
    }

    /// Every distinct value across the library, alphabetically.
    static func options(_ items: [LibraryItem], _ values: (LibraryItem) -> [String]) -> [String] {
        Set(items.flatMap(values)).sorted { $0.localizedStandardCompare($1) == .orderedAscending }
    }
}

/// The toolbar's filter button: progress, genre and narrator.
private struct FilterMenu: View {
    @Binding var filter: BookFilter
    let items: [LibraryItem]

    var body: some View {
        let genres = BookFilter.options(items, BookFilter.genres)
        let narrators = BookFilter.options(items, BookFilter.narrators)
        Menu {
            Picker("Progress", selection: $filter.progress) {
                ForEach(BookFilter.Progress.allCases) { Text($0.label).tag($0) }
            }
            .pickerStyle(.inline)
            if !genres.isEmpty {
                Menu(filter.genre.map { "Genre: \($0)" } ?? "Genre") {
                    Picker("Genre", selection: $filter.genre) {
                        Text("Any Genre").tag(String?.none)
                        ForEach(genres, id: \.self) { Text($0).tag(Optional($0)) }
                    }
                    .pickerStyle(.inline)
                }
            }
            if !narrators.isEmpty {
                Menu(filter.narrator.map { "Narrator: \($0)" } ?? "Narrator") {
                    Picker("Narrator", selection: $filter.narrator) {
                        Text("Any Narrator").tag(String?.none)
                        ForEach(narrators, id: \.self) { Text($0).tag(Optional($0)) }
                    }
                    .pickerStyle(.inline)
                }
            }
            if filter.isActive {
                Divider()
                Button("Clear Filters", role: .destructive) { filter = BookFilter() }
            }
        } label: {
            Image(systemName: filter.isActive ? "line.3.horizontal.decrease.circle.fill" : "line.3.horizontal.decrease.circle")
        }
        .help("Filter")
    }
}

/// The filters in use, above the list. Tap one to remove it.
private struct ActiveFilters: View {
    @Binding var filter: BookFilter
    let count: Int

    var body: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                if filter.progress != .any {
                    chip(filter.progress.label) { filter.progress = .any }
                }
                if let genre = filter.genre {
                    chip(genre) { filter.genre = nil }
                }
                if let narrator = filter.narrator {
                    chip(narrator) { filter.narrator = nil }
                }
                Text(count == 1 ? "1 book" : "\(count) books")
                    .font(.caption).foregroundStyle(.secondary)
                    .padding(.leading, 4)
            }
            .padding(.horizontal)
        }
        .padding(.top, 8)
    }

    private func chip(_ title: String, remove: @escaping () -> Void) -> some View {
        Button(action: remove) {
            HStack(spacing: 4) {
                Text(title).lineLimit(1)
                Image(systemName: "xmark").font(.caption2.weight(.bold))
            }
            .font(.subheadline)
            .padding(.horizontal, 10)
            .padding(.vertical, 5)
            .background(Color.accentColor.opacity(0.15), in: Capsule())
            .foregroundStyle(Color.accentColor)
        }
        .buttonStyle(.plain)
        .accessibilityLabel("Remove filter \(title)")
    }
}
