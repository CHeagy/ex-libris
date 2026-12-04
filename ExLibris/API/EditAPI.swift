import Foundation

// Editing a book's details and cover, and Match (looking a book up on Audible, Google Books and
// other providers through the server). Shapes follow Audiobookshelf 2.38. The server checks the
// account's "update" permission for edits and "upload" for covers.

// MARK: - Edits

/// Everything the edit form changes, sent as one PATCH to `api/items/:id/media`.
struct BookEdit: Encodable {
    var title: String
    var subtitle: String
    var authors: [String]
    var narrators: [String]
    var series: [SeriesEntry]
    var genres: [String]
    var tags: [String]
    var publishedYear: String
    var publisher: String
    var description: String
    var isbn: String
    var asin: String
    var language: String
    var explicit: Bool
    var abridged: Bool

    struct SeriesEntry: Encodable, Hashable, Identifiable {
        var id = UUID()
        var name: String
        var sequence: String

        enum CodingKeys: String, CodingKey { case name, sequence }
        func encode(to encoder: Encoder) throws {
            var c = encoder.container(keyedBy: CodingKeys.self)
            try c.encode(name.trimmed, forKey: .name)
            // The server stores no sequence as null.
            if sequence.trimmed.isEmpty { try c.encodeNil(forKey: .sequence) } else { try c.encode(sequence.trimmed, forKey: .sequence) }
        }
    }

    /// The form's starting values, from an expanded item.
    init(_ item: LibraryItem) {
        let meta = item.media.metadata
        title = meta.title ?? ""
        subtitle = meta.subtitle ?? ""
        authors = meta.authors?.elements.map(\.name) ?? meta.authorName.map(Self.split) ?? []
        narrators = meta.narrators ?? meta.narratorName.map(Self.split) ?? []
        series = meta.series?.items.map { SeriesEntry(name: $0.name, sequence: $0.sequence ?? "") } ?? []
        genres = meta.genres ?? []
        tags = item.media.tags ?? []
        publishedYear = meta.publishedYear?.value ?? ""
        publisher = meta.publisher ?? ""
        description = meta.description ?? ""
        isbn = meta.isbn ?? ""
        asin = meta.asin ?? ""
        language = meta.language ?? ""
        explicit = meta.explicit ?? false
        abridged = meta.abridged ?? false
    }

    /// "A, B" → ["A", "B"], dropping blanks and repeats.
    static func split(_ text: String) -> [String] {
        var seen = Set<String>()
        return text.split(separator: ",").map { String($0).trimmed }
            .filter { !$0.isEmpty && seen.insert($0.lowercased()).inserted }
    }

    private enum Keys: String, CodingKey {
        case metadata, tags
        case title, subtitle, authors, narrators, series, genres, publishedYear, publisher, description
        case isbn, asin, language, explicit, abridged
    }
    private struct Name: Encodable { let name: String }

    func encode(to encoder: Encoder) throws {
        var root = encoder.container(keyedBy: Keys.self)
        try root.encode(tags.map(\.trimmed).filter { !$0.isEmpty }, forKey: .tags)
        var m = root.nestedContainer(keyedBy: Keys.self, forKey: .metadata)
        // Blank text fields are sent as null, which clears them on the server.
        for (key, value) in [(Keys.title, title), (.subtitle, subtitle), (.publishedYear, publishedYear),
                             (.publisher, publisher), (.description, description), (.isbn, isbn),
                             (.asin, asin), (.language, language)] {
            if value.trimmed.isEmpty { try m.encodeNil(forKey: key) } else { try m.encode(value.trimmed, forKey: key) }
        }
        try m.encode(authors.map(\.trimmed).filter { !$0.isEmpty }.map(Name.init), forKey: .authors)
        try m.encode(narrators.map(\.trimmed).filter { !$0.isEmpty }, forKey: .narrators)
        try m.encode(series.filter { !$0.name.trimmed.isEmpty }, forKey: .series)
        try m.encode(genres.map(\.trimmed).filter { !$0.isEmpty }, forKey: .genres)
        try m.encode(explicit, forKey: .explicit)
        try m.encode(abridged, forKey: .abridged)
    }
}

// MARK: - Match results

/// One book a provider found. Providers fill in different fields, and a few send lists as text, so
/// everything is optional and lenient.
struct BookMatch: Decodable, Identifiable, Hashable {
    let id = UUID()
    let title: String?
    let subtitle: String?
    let author: String?
    let narrator: String?
    let publisher: String?
    let publishedYear: FlexibleString?
    let description: String?
    let cover: String?
    let isbn: String?
    let asin: String?
    let language: String?
    let genres: TextList?
    let tags: TextList?
    let series: MatchSeries?
    let explicit: Bool?
    let abridged: Bool?

    enum CodingKeys: String, CodingKey {
        case title, subtitle, author, narrator, publisher, publishedYear, description, cover, isbn, asin
        case language, genres, tags, series, explicit, abridged
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        func text(_ key: CodingKeys) -> String? {
            (try? c.decodeIfPresent(FlexibleString.self, forKey: key))??.value.trimmed.nilIfEmpty
        }
        title = text(.title)
        subtitle = text(.subtitle)
        author = text(.author)
        narrator = text(.narrator)
        publisher = text(.publisher)
        publishedYear = (try? c.decodeIfPresent(FlexibleString.self, forKey: .publishedYear)) ?? nil
        description = text(.description)
        cover = text(.cover)
        isbn = text(.isbn)
        asin = text(.asin)
        language = text(.language)
        genres = (try? c.decodeIfPresent(TextList.self, forKey: .genres)) ?? nil
        tags = (try? c.decodeIfPresent(TextList.self, forKey: .tags)) ?? nil
        series = (try? c.decodeIfPresent(MatchSeries.self, forKey: .series)) ?? nil
        explicit = (try? c.decodeIfPresent(Bool.self, forKey: .explicit)) ?? nil
        abridged = (try? c.decodeIfPresent(Bool.self, forKey: .abridged)) ?? nil
    }

    static func == (a: BookMatch, b: BookMatch) -> Bool { a.id == b.id }
    func hash(into h: inout Hasher) { h.combine(id) }
}

/// A list sent as `["A", "B"]` or as `"A, B"`.
struct TextList: Decodable, Hashable {
    let items: [String]
    init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        if let list = try? c.decode([String].self) {
            items = list.map(\.trimmed).filter { !$0.isEmpty }
        } else {
            items = BookEdit.split(try c.decode(String.self))
        }
    }
}

/// Series sent as `[{series, sequence}]` or as a name.
struct MatchSeries: Decodable, Hashable {
    let items: [BookEdit.SeriesEntry]
    private struct Entry: Decodable { let series: String?; let sequence: FlexibleString? }
    init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        if let list = try? c.decode(LossyArray<Entry>.self) {
            items = list.elements.compactMap { e in
                e.series?.trimmed.nilIfEmpty.map { BookEdit.SeriesEntry(name: $0, sequence: e.sequence?.value ?? "") }
            }
        } else if let name = try? c.decode(String.self), let n = name.trimmed.nilIfEmpty {
            items = [BookEdit.SeriesEntry(name: n, sequence: "")]
        } else {
            items = []
        }
    }
}

struct MatchProvider: Decodable, Hashable, Identifiable {
    let value: String
    let text: String
    var id: String { value }
}

private struct ProvidersResponse: Decodable {
    struct Lists: Decodable {
        let books: LossyArray<MatchProvider>?
        let booksCovers: LossyArray<MatchProvider>?
    }
    let providers: Lists
}

private struct CoversResponse: Decodable { let results: [String]? }
private struct CoverURLBody: Encodable { let url: String }

// MARK: - Endpoints

extension APIClient {
    func updateItem(_ id: String, _ edit: BookEdit) async throws {
        try await send("PATCH", "api/items/\(id)/media", body: edit)
    }

    /// The server downloads the picture at `url` and makes it the cover.
    func setCover(itemId: String, url: String) async throws {
        try await send("POST", "api/items/\(itemId)/cover", body: CoverURLBody(url: url))
    }

    /// Providers for Match (books) and for cover search, as the server names them.
    func matchProviders() async throws -> (books: [MatchProvider], covers: [MatchProvider]) {
        let response: ProvidersResponse = try await get("api/search/providers", cached: false)
        return (response.providers.books?.elements ?? [], response.providers.booksCovers?.elements ?? [])
    }

    func searchBooks(title: String, author: String, provider: String, itemId: String) async throws -> [BookMatch] {
        let results: LossyArray<BookMatch> = try await get(
            "api/search/books", query: ["title": title, "author": author, "provider": provider, "id": itemId],
            cached: false)
        return results.elements
    }

    func searchCovers(title: String, author: String, provider: String) async throws -> [String] {
        let response: CoversResponse = try await get(
            "api/search/covers", query: ["title": title, "author": author, "provider": provider], cached: false)
        var seen = Set<String>()
        return (response.results ?? []).filter { seen.insert($0).inserted }
    }
}

extension String {
    var trimmed: String { trimmingCharacters(in: .whitespacesAndNewlines) }
    var nilIfEmpty: String? { isEmpty ? nil : self }
}
