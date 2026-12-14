import Foundation

// MARK: - Auth

struct LoginResponse: Decodable {
    let user: User
    let userDefaultLibraryId: String?
}

struct User: Decodable {
    let id: String
    let username: String
    let type: String?
    let mediaProgress: LossyArray<MediaProgress>?
    let bookmarks: LossyArray<Bookmark>?
    let accessToken: String?
    let refreshToken: String?
    let token: String?
    let permissions: Permissions?

    struct Permissions: Decodable {
        let update: Bool?
        let upload: Bool?
        let delete: Bool?
    }
}

// MARK: - Libraries

struct Library: Decodable, Identifiable, Hashable {
    let id: String
    let name: String
    let mediaType: String
    let icon: String?

    var isPodcastLibrary: Bool { mediaType == "podcast" }
}

struct LibrariesResponse: Decodable {
    let libraries: [Library]
}

struct LibraryItemsResponse: Decodable {
    let results: LossyArray<LibraryItem>
    let total: Int
}

struct ItemsInProgressResponse: Decodable {
    let libraryItems: LossyArray<LibraryItem>
}

struct SearchResponse: Decodable {
    struct Hit: Decodable { let libraryItem: LibraryItem }
    let book: LossyArray<Hit>?
    let podcast: LossyArray<Hit>?

    var items: [LibraryItem] {
        (book?.elements ?? []).map(\.libraryItem) + (podcast?.elements ?? []).map(\.libraryItem)
    }
}

struct HomeShelf: Decodable, Identifiable {
    let id: String
    let label: String
    let type: String
    let items: [LibraryItem]

    private enum CodingKeys: String, CodingKey { case id, label, type, entities }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = try c.decode(String.self, forKey: .id)
        label = try c.decode(String.self, forKey: .label)
        type = try c.decode(String.self, forKey: .type)
        if ["book", "podcast", "episode"].contains(type) {
            items = (try? c.decode(LossyArray<LibraryItem>.self, forKey: .entities))?.elements ?? []
        } else {
            items = []
        }
    }
}

// MARK: - Items

struct LibraryItem: Decodable, Identifiable, Hashable {
    let id: String
    let libraryId: String?
    let mediaType: String
    let media: Media
    let addedAt: Double?
    let recentEpisode: PodcastEpisode?

    var isPodcast: Bool { mediaType == "podcast" }
    var title: String { BookTitle.clean(media.metadata.title ?? "Untitled", abridged: isAbridged) }

    var isAbridged: Bool {
        let meta = media.metadata
        if meta.abridged == true { return true }
        let hints = [meta.subtitle, meta.seriesName] + (meta.series?.items.map(\.name) ?? [])
        return hints.compactMap { $0 }.contains { $0.range(of: #"\babridged\b"#, options: [.regularExpression, .caseInsensitive]) != nil }
    }
    var author: String? { media.metadata.authorName ?? media.metadata.author }

    static func == (a: LibraryItem, b: LibraryItem) -> Bool { a.id == b.id && a.recentEpisode?.id == b.recentEpisode?.id }
    func hash(into h: inout Hasher) { h.combine(id); h.combine(recentEpisode?.id) }
}

struct Media: Decodable {
    let metadata: Metadata
    let coverPath: String?
    let duration: Double?
    let chapters: [Chapter]?
    let episodes: LossyArray<PodcastEpisode>?
    let tracks: [AudioTrack]?
    let numTracks: Int?
    let numEpisodes: Int?
    let tags: [String]?
    let ebookFile: EbookFile?
    let ebookFormat: String?

    var ebookKind: String? { (ebookFile?.ebookFormat ?? ebookFormat)?.lowercased() }
    var hasAudio: Bool { (numTracks ?? tracks?.count ?? 0) > 0 || (duration ?? 0) > 0 }
}

struct EbookFile: Decodable, Hashable {
    struct FileMetadata: Decodable, Hashable {
        let filename: String?
        let size: Double?
    }
    let ino: String?
    let ebookFormat: String?
    let metadata: FileMetadata?
}

struct Metadata: Decodable {
    let title: String?
    let subtitle: String?
    let authorName: String?
    let author: String?
    let narratorName: String?
    let seriesName: String?
    let description: String?
    let genres: [String]?
    let abridged: Bool?
    let explicit: Bool?
    let narrators: [String]?
    let publishedYear: FlexibleString?
    let publisher: String?
    let isbn: String?
    let asin: String?
    let language: String?
    let authors: LossyArray<AuthorRef>?
    let series: SeriesList?
}

struct FlexibleString: Decodable, Hashable {
    let value: String

    init(from decoder: Decoder) throws {
        let container = try decoder.singleValueContainer()
        if let text = try? container.decode(String.self) {
            value = text
        } else if let number = try? container.decode(Double.self) {
            value = number == number.rounded() ? String(Int(number)) : String(number)
        } else {
            throw DecodingError.typeMismatch(String.self, .init(codingPath: decoder.codingPath, debugDescription: "Not text or a number"))
        }
    }
}

struct SeriesRef: Codable, Identifiable, Hashable {
    let id: String
    let name: String
    let sequence: String?
}

struct SeriesList: Decodable {
    let items: [SeriesRef]

    init(from decoder: Decoder) throws {
        if let list = try? LossyArray<SeriesRef>(from: decoder) {
            items = list.elements
        } else if let one = try? SeriesRef(from: decoder) {
            items = [one]
        } else {
            items = []
        }
    }
}

struct AuthorRef: Decodable, Identifiable, Hashable {
    let id: String
    let name: String
}

struct AuthorDetail: Decodable {
    let id: String
    let name: String
    let description: String?
    let imagePath: String?
    let libraryItems: LossyArray<LibraryItem>?
}

struct PodcastEpisode: Decodable, Identifiable, Hashable {
    struct AudioFile: Decodable { let duration: Double? }

    let id: String
    let libraryItemId: String?
    let title: String?
    let subtitle: String?
    let description: String?
    let publishedAt: Double?
    let season: String?
    let episode: String?
    let duration: Double?
    let audioFile: AudioFile?
    let audioTrack: AudioTrack?

    var displayTitle: String { title ?? "Episode" }
    var totalDuration: Double? { duration ?? audioFile?.duration }
    var publishedDate: Date? { publishedAt.map { Date(timeIntervalSince1970: $0 / 1000) } }

    static func == (a: PodcastEpisode, b: PodcastEpisode) -> Bool { a.id == b.id }
    func hash(into h: inout Hasher) { h.combine(id) }
}

struct Chapter: Codable, Identifiable, Hashable {
    let id: Int
    let start: Double
    let end: Double
    let title: String
}

// MARK: - Progress

struct MediaProgress: Decodable {
    var id: String? = nil
    let libraryItemId: String
    let episodeId: String?
    let duration: Double?
    let progress: Double
    let currentTime: Double
    let isFinished: Bool
    let lastUpdate: Double?
    var hideFromContinueListening: Bool? = nil
    var ebookLocation: String? = nil
    var ebookProgress: Double? = nil

    var key: String { MediaProgress.key(libraryItemId, episodeId) }
    static func key(_ itemId: String, _ episodeId: String?) -> String {
        episodeId.map { "\(itemId)-\($0)" } ?? itemId
    }
}

// MARK: - Playback

enum PlayMethod: Int, Decodable {
    case directPlay = 0, directStream = 1, transcode = 2, local = 3
}

struct PlaybackSession: Decodable {
    let id: String
    let libraryItemId: String
    let episodeId: String?
    let mediaType: String?
    let displayTitle: String?
    let displayAuthor: String?
    let duration: Double
    let playMethod: PlayMethod?
    let currentTime: Double
    let audioTracks: [AudioTrack]
    let chapters: [Chapter]?
}

struct AudioTrack: Decodable {
    struct FileMetadata: Decodable {
        let filename: String?
        let ext: String?
        let size: Double?
    }

    let index: Int?
    let startOffset: Double
    let duration: Double
    let title: String?
    let contentUrl: String
    let mimeType: String?
    let metadata: FileMetadata?

    var fileExtension: String {
        if let ext = metadata?.ext?.trimmingCharacters(in: CharacterSet(charactersIn: ".")), !ext.isEmpty { return ext.lowercased() }
        if let name = metadata?.filename ?? title, let dot = name.lastIndex(of: "."), dot < name.endIndex {
            let ext = name[name.index(after: dot)...]
            if !ext.isEmpty, ext.count <= 5 { return ext.lowercased() }
        }
        switch mimeType ?? "" {
        case "audio/mpeg", "audio/mp3": return "mp3"
        case "audio/x-m4b": return "m4b"
        case "audio/mp4", "audio/x-m4a", "audio/m4a": return "m4a"
        case "audio/aac": return "aac"
        case "audio/flac", "audio/x-flac": return "flac"
        case "audio/wav", "audio/x-wav": return "wav"
        case "audio/ogg": return "ogg"
        case "audio/opus": return "opus"
        default: return "mp3"
        }
    }
}

// MARK: - Helpers

enum BookTitle {
    private static let unabridgedPatterns = [
        #"\s*[\(\[]\s*unabridged[^\)\]]*[\)\]]"#,
        #"\s*[-–—:,]\s*unabridged(\s+(edition|version|audiobook))?\s*$"#,
        #"\s+unabridged(\s+(edition|version|audiobook))?\s*$"#,
    ]

    static func clean(_ raw: String, abridged: Bool = false) -> String {
        var title = raw
        for pattern in unabridgedPatterns {
            title = title.replacingOccurrences(of: pattern, with: "", options: [.regularExpression, .caseInsensitive])
        }
        title = title.trimmingCharacters(in: CharacterSet.whitespaces.union(CharacterSet(charactersIn: ":-–—,")))
        if title.isEmpty { title = raw }
        if abridged, title.range(of: "abridged", options: .caseInsensitive) == nil {
            title += " (Abridged)"
        }
        return title
    }
}

struct LossyArray<Element: Decodable>: Decodable {
    let elements: [Element]

    init(from decoder: Decoder) throws {
        var container = try decoder.unkeyedContainer()
        var result: [Element] = []
        while !container.isAtEnd {
            guard let wrapped = try? container.decode(Failable.self) else { break }
            if let value = wrapped.value { result.append(value) }
        }
        elements = result
    }

    private struct Failable: Decodable {
        let value: Element?
        init(from decoder: Decoder) throws { value = try? Element(from: decoder) }
    }
}
