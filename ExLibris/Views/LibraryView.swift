import SwiftUI

/// The Library tab: Books, Series, Authors or Playlists for the selected library.
/// The iPhone switches between them at the top of the screen; the Mac uses the sidebar.
struct LibraryView: View {
    @Environment(AppModel.self) private var model
    @Environment(Router.self) private var router
    @AppStorage("librarySort") private var sort: BooksGrid.Sort = .title
    @State private var query = ""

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
            .toolbar {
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
        case .books: BooksGrid(query: query, sort: sort)
        case .series: SeriesGridView(query: query)
        case .authors: AuthorsGridView(query: query)
        case .playlists: PlaylistsGridView(query: query)
        }
    }

    private var searchPrompt: String {
        switch kind {
        case .books: isPodcastLibrary ? "Podcasts" : "Titles, authors, series"
        case .series: "Series"
        case .authors: "Authors"
        case .playlists: "Playlists"
        }
    }
}

/// Every book (or podcast) in the library, paged in as you scroll, with server-side search.
struct BooksGrid: View {
    @Environment(AppModel.self) private var model
    @Environment(NetworkMonitor.self) private var network
    let query: String
    let sort: Sort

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
    }

    private let columns = [GridItem(.adaptive(minimum: 150), spacing: 16)]

    var body: some View {
        ScrollView {
            LazyVGrid(columns: columns, alignment: .leading, spacing: 20) {
                ForEach(searchResults ?? items) { item in
                    ItemLink(item: item)
                        .onAppear {
                            if searchResults == nil, item.id == items.last?.id { Task { await loadMore() } }
                        }
                }
            }
            .padding()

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
