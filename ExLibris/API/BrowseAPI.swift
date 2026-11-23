import Foundation

// Browsing a library by series, author or playlist. Shapes follow Audiobookshelf 2.38.

// MARK: - Models

/// A series with its books (minified, in reading order).
struct SeriesSummary: Decodable, Identifiable, Hashable {
    let id: String
    let name: String
    let books: LossyArray<LibraryItem>?
    /// Milliseconds since 1970.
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

    static func == (a: Playlist, b: Playlist) -> Bool { a.id == b.id }
    func hash(into h: inout Hasher) { h.combine(id) }
}

private struct PlaylistsPage: Decodable { let results: LossyArray<Playlist> }

// MARK: - Endpoints

extension APIClient {
    /// Every series in the library, alphabetically, each with its books.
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

    /// Every author in the library, alphabetically.
    func allAuthors(libraryId: String) async throws -> [AuthorSummary] {
        let response: AuthorsResponse = try await get("api/libraries/\(libraryId)/authors", query: ["sort": "name"])
        return response.authors.elements
            .filter { ($0.numBooks ?? 1) > 0 }
            .sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    /// The signed-in user's playlists in this library.
    func playlists(libraryId: String) async throws -> [Playlist] {
        let page: PlaylistsPage = try await get("api/libraries/\(libraryId)/playlists")
        return page.results.elements
    }

    func playlist(_ id: String) async throws -> Playlist {
        try await get("api/playlists/\(id)")
    }
}
