import SwiftUI

struct LibraryView: View {
    @Environment(AppModel.self) private var model
    @Environment(NetworkMonitor.self) private var network
    @AppStorage("librarySort") private var sort: Sort = .title

    @State private var items: [LibraryItem] = []
    @State private var total = 0
    @State private var page = 0
    @State private var isLoading = false
    @State private var error: String?

    @State private var query = ""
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
        .navigationTitle(model.selectedLibrary?.name ?? "Library")
        .routeDestinations()
        .searchable(text: $query, prompt: "Titles, authors, series")
        .task(id: query) { await search() }
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Menu {
                    Picker("Sort", selection: $sort) {
                        ForEach(Sort.allCases) { Text($0.label).tag($0) }
                    }
                } label: {
                    Image(systemName: "arrow.up.arrow.down")
                }
            }
            ToolbarItem(placement: .topBarLeading) { LibraryPicker() }
        }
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
