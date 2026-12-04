import AppIntents
import Foundation

// Siri and Shortcuts actions. Both are audio-playback intents, so they can start
// playing without opening the app: from Siri in the car, the lock screen, or a
// Shortcuts automation such as "when CarPlay connects".

/// "Hey Siri, resume my book in Ex Libris"
struct ResumeListeningIntent: AudioPlaybackIntent {
    static let title: LocalizedStringResource = "Resume Listening"
    static let description = IntentDescription("Continues the book or episode you were last listening to.")

    @MainActor
    func perform() async throws -> some IntentResult {
        let player = PlayerManager.shared
        if player.current != nil {
            player.resume()
            return .result()
        }
        guard AppModel.shared.isSignedIn else { throw ListeningIntentError.signedOut }
        guard let latest = await RecentListening.mostRecent() else { throw ListeningIntentError.nothingInProgress }
        await player.play(itemId: latest.itemId, episodeId: latest.episodeId)
        if let message = player.errorMessage {
            player.errorMessage = nil
            throw ListeningIntentError.couldNotPlay(message)
        }
        return .result()
    }
}

/// "Hey Siri, play Dragondrums in Ex Libris"
struct PlayBookIntent: AudioPlaybackIntent {
    static let title: LocalizedStringResource = "Play Book"
    static let description = IntentDescription("Plays a book from your library, picking up where you left off.")

    @Parameter(title: "Book")
    var book: BookEntity

    static var parameterSummary: some ParameterSummary {
        Summary("Play \(\.$book)")
    }

    @MainActor
    func perform() async throws -> some IntentResult {
        guard AppModel.shared.isSignedIn else { throw ListeningIntentError.signedOut }
        let player = PlayerManager.shared
        await player.play(itemId: book.id)
        if let message = player.errorMessage {
            player.errorMessage = nil
            throw ListeningIntentError.couldNotPlay(message)
        }
        return .result()
    }
}

struct ExLibrisShortcuts: AppShortcutsProvider {
    static var appShortcuts: [AppShortcut] {
        AppShortcut(
            intent: ResumeListeningIntent(),
            phrases: [
                "Resume my book in \(.applicationName)",
                "Continue listening in \(.applicationName)",
                "Resume \(.applicationName)",
                "Play my audiobook in \(.applicationName)",
            ],
            shortTitle: "Resume Listening",
            systemImageName: "play.circle"
        )
        AppShortcut(
            intent: PlayBookIntent(),
            phrases: [
                "Play \(\.$book) in \(.applicationName)",
                "Listen to \(\.$book) in \(.applicationName)",
            ],
            shortTitle: "Play Book",
            systemImageName: "book"
        )
    }
}

enum ListeningIntentError: Error, CustomLocalizedStringResourceConvertible {
    case signedOut
    case nothingInProgress
    case couldNotPlay(String)

    var localizedStringResource: LocalizedStringResource {
        switch self {
        case .signedOut: "Open Ex Libris on your \(Device.kind) and sign in first."
        case .nothingInProgress: "There's nothing in progress to resume."
        case .couldNotPlay(let message): "\(message)"
        }
    }
}

// MARK: - Books for Siri

struct BookEntity: AppEntity {
    static let typeDisplayRepresentation: TypeDisplayRepresentation = "Book"
    static let defaultQuery = BookQuery()

    let id: String
    let title: String
    let author: String?

    var displayRepresentation: DisplayRepresentation {
        DisplayRepresentation(title: "\(title)", subtitle: author.map { "\($0)" })
    }

    init(id: String, title: String, author: String?) {
        self.id = id
        self.title = title
        self.author = author
    }

    init(_ item: LibraryItem) {
        self.init(id: item.id, title: item.title, author: item.author)
    }
}

struct BookQuery: EntityStringQuery {
    @MainActor
    func entities(for identifiers: [String]) async throws -> [BookEntity] {
        var result: [BookEntity] = []
        for id in identifiers {
            if let item = try? await APIClient.shared.item(id) {
                result.append(BookEntity(item))
            } else if let record = DownloadManager.shared.record(itemId: id) {
                result.append(BookEntity(id: id, title: record.title, author: record.author)) // offline
            }
        }
        return result
    }

    @MainActor
    func entities(matching string: String) async throws -> [BookEntity] {
        let downloaded = DownloadManager.shared.completed
            .filter { $0.episodeId == nil && $0.title.localizedCaseInsensitiveContains(string) }
            .map { BookEntity(id: $0.itemId, title: $0.title, author: $0.author) }
        guard let library = AppModel.shared.selectedLibrary,
              let found = try? await APIClient.shared.search(libraryId: library.id, query: string) else { return downloaded }
        let books = found.filter { !$0.isPodcast }.map(BookEntity.init)
        return books + downloaded.filter { d in !books.contains { $0.id == d.id } }
    }

    /// What Siri listens for by name: books in progress and books on the phone.
    @MainActor
    func suggestedEntities() async throws -> [BookEntity] {
        var books = AppModel.shared.continueListening((try? await APIClient.shared.itemsInProgress()) ?? [])
            .filter { !$0.isPodcast }
            .map(BookEntity.init)
        for record in DownloadManager.shared.completed where record.episodeId == nil && !books.contains(where: { $0.id == record.itemId }) {
            books.append(BookEntity(id: record.itemId, title: record.title, author: record.author))
        }
        return books
    }
}

// MARK: - Most recent listening

enum RecentListening {
    /// The newest unfinished position, from the server or saved on the phone. With no
    /// connection, only downloaded items count, since nothing else can play.
    @MainActor
    static func mostRecent() async -> (itemId: String, episodeId: String?)? {
        await AppModel.shared.refreshProgress()
        let online = NetworkMonitor.shared.isOnline
        let downloads = DownloadManager.shared

        var candidates: [(itemId: String, episodeId: String?, updated: Double)] =
            AppModel.shared.progressByKey.values
                .filter { !$0.isFinished && $0.currentTime > 0 }
                .map { ($0.libraryItemId, $0.episodeId, $0.lastUpdate ?? 0) }
        candidates += LocalProgressStore.shared.allEntries.map { ($0.itemId, $0.episodeId, $0.updatedAt) }
        if !online {
            candidates = candidates.filter { downloads.isDownloaded(itemId: $0.itemId, episodeId: $0.episodeId) }
        }
        guard let best = candidates.max(by: { $0.updated < $1.updated }) else { return nil }
        return (best.itemId, best.episodeId)
    }
}
