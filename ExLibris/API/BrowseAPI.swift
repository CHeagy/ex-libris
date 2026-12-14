import Foundation

// MARK: - Models

struct SeriesSummary: Decodable, Identifiable, Hashable {
    let id: String
    let name: String
    let books: LossyArray<LibraryItem>?
    let addedAt: Double?

    var bookList: [LibraryItem] { books?.elements ?? [] }

    static func == (a: SeriesSummary, b: SeriesSummary) -> Bool { a.id == b.id }
    func hash(into h: inout Hasher) { h.combine(id) }
}

private struct SeriesPage: Decodable {
    let results: LossyArray<SeriesSummary>
    let total: Int
}

struct AuthorSummary: Decodable, Identifiable, Hashable {
    let id: String
    let name: String
    let numBooks: Int?
    let imagePath: String?
}

private struct AuthorsResponse: Decodable { let authors: LossyArray<AuthorSummary> }

struct Playlist: Decodable, Identifiable, Hashable {
    struct Entry: Decodable, Identifiable, Hashable {
        let libraryItemId: String
        let episodeId: String?
        let libraryItem: LibraryItem?
        let episode: PodcastEpisode?

        var id: String { MediaProgress.key(libraryItemId, episodeId) }
        var title: String { episode?.displayTitle ?? libraryItem?.title ?? "Untitled" }
        var subtitle: String? { episode == nil ? libraryItem?.author : libraryItem?.media.metadata.title }
        var duration: Double? { episode?.totalDuration ?? libraryItem?.media.duration }
    }

    let id: String
    let name: String
    let description: String?
    let items: LossyArray<Entry>?

    var entries: [Entry] { items?.elements ?? [] }
    var totalDuration: Double { entries.compactMap(\.duration).reduce(0, +) }

    static func == (a: Playlist, b: Playlist) -> Bool {
        a.id == b.id && a.name == b.name && a.description == b.description && a.entries.map(\.id) == b.entries.map(\.id)
    }
    func hash(into h: inout Hasher) { h.combine(id) }
}

private struct PlaylistsPage: Decodable { let results: LossyArray<Playlist> }

struct BookCollection: Decodable, Identifiable, Hashable {
    let id: String
    let libraryId: String?
    let name: String
    let description: String?
    let books: LossyArray<LibraryItem>?

    var bookList: [LibraryItem] { books?.elements ?? [] }
    var totalDuration: Double { bookList.compactMap(\.media.duration).reduce(0, +) }

    static func == (a: BookCollection, b: BookCollection) -> Bool {
        a.id == b.id && a.name == b.name && a.description == b.description && a.bookList.map(\.id) == b.bookList.map(\.id)
    }
    func hash(into h: inout Hasher) { h.combine(id) }
}

private struct CollectionsPage: Decodable { let results: LossyArray<BookCollection> }

private struct NewCollectionBody: Encodable {
    let libraryId: String
    let name: String
    let books: [String]
}

struct PlaylistItemRef: Encodable, Hashable {
    let libraryItemId: String
    let episodeId: String?
}

extension Playlist.Entry {
    var ref: PlaylistItemRef { PlaylistItemRef(libraryItemId: libraryItemId, episodeId: episodeId) }
}

private struct NewPlaylistBody: Encodable {
    let libraryId: String
    let name: String
    let items: [PlaylistItemRef]
}

private struct PlaylistOrderBody: Encodable { let items: [PlaylistItemRef] }

private struct BookIdBody: Encodable { let id: String }
private struct NameBody: Encodable { let name: String }
private struct CollectionDetailsBody: Encodable { let name: String; let description: String }
private struct CollectionOrderBody: Encodable { let books: [String] }

// MARK: - Endpoints

extension APIClient {
    func allSeries(libraryId: String) async throws -> [SeriesSummary] {
        var all: [SeriesSummary] = []
        var page = 0
        while true {
            let result: SeriesPage = try await get("api/libraries/\(libraryId)/series",
                                                   query: ["limit": "100", "page": "\(page)", "sort": "name"])
            all += result.results.elements
            page += 1
            if result.results.elements.isEmpty || all.count >= result.total || page > 50 { break }
        }
        return all
    }

    func allAuthors(libraryId: String) async throws -> [AuthorSummary] {
        let response: AuthorsResponse = try await get("api/libraries/\(libraryId)/authors", query: ["sort": "name"])
        return response.authors.elements
            .filter { ($0.numBooks ?? 1) > 0 }
            .sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    func playlists(libraryId: String) async throws -> [Playlist] {
        let page: PlaylistsPage = try await get("api/libraries/\(libraryId)/playlists")
        return page.results.elements
    }

    func playlist(_ id: String) async throws -> Playlist {
        try await get("api/playlists/\(id)")
    }

    func createPlaylist(libraryId: String, name: String, first: PlaylistItemRef) async throws {
        try await send("POST", "api/playlists", body: NewPlaylistBody(libraryId: libraryId, name: name, items: [first]))
    }

    func addToPlaylist(_ id: String, _ item: PlaylistItemRef) async throws {
        try await send("POST", "api/playlists/\(id)/item", body: item)
    }

    func removeFromPlaylist(_ id: String, _ item: PlaylistItemRef) async throws {
        let path = item.episodeId.map { "api/playlists/\(id)/item/\(item.libraryItemId)/\($0)" }
            ?? "api/playlists/\(id)/item/\(item.libraryItemId)"
        try await send("DELETE", path)
    }

    func renamePlaylist(_ id: String, to name: String) async throws {
        try await send("PATCH", "api/playlists/\(id)", body: NameBody(name: name))
    }

    func reorderPlaylist(_ id: String, items: [PlaylistItemRef]) async throws {
        try await send("PATCH", "api/playlists/\(id)", body: PlaylistOrderBody(items: items))
    }

    func deletePlaylist(_ id: String) async throws {
        try await send("DELETE", "api/playlists/\(id)")
    }

    // MARK: Collections

    func collections(libraryId: String) async throws -> [BookCollection] {
        let page: CollectionsPage = try await get("api/libraries/\(libraryId)/collections")
        return page.results.elements
    }

    func collection(_ id: String) async throws -> BookCollection {
        try await get("api/collections/\(id)")
    }

    func createCollection(libraryId: String, name: String, firstBookId: String) async throws {
        try await send("POST", "api/collections", body: NewCollectionBody(libraryId: libraryId, name: name, books: [firstBookId]))
    }

    func addToCollection(_ id: String, bookId: String) async throws {
        try await send("POST", "api/collections/\(id)/book", body: BookIdBody(id: bookId))
    }

    func removeFromCollection(_ id: String, bookId: String) async throws {
        try await send("DELETE", "api/collections/\(id)/book/\(bookId)")
    }

    func updateCollection(_ id: String, name: String, description: String) async throws {
        try await send("PATCH", "api/collections/\(id)", body: CollectionDetailsBody(name: name, description: description))
    }

    func reorderCollection(_ id: String, bookIds: [String]) async throws {
        try await send("PATCH", "api/collections/\(id)", body: CollectionOrderBody(books: bookIds))
    }

    func deleteCollection(_ id: String) async throws {
        try await send("DELETE", "api/collections/\(id)")
    }

    // MARK: All items

    func allItems(libraryId: String, sort: String, desc: Bool) async throws -> [LibraryItem] {
        let response: LibraryItemsResponse = try await get("api/libraries/\(libraryId)/items",
            query: ["limit": "0", "sort": sort, "desc": desc ? "1" : "0", "minified": "1"])
        return response.results.elements
    }
}
