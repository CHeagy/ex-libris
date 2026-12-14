import Observation
import SwiftUI

enum Route: Hashable {
    case item(String)
    case author(String)
    case authorsOf(itemId: String)
    case series(id: String, libraryId: String)
    case seriesOf(itemId: String)
    case playlist(String)
    case collection(String)
}

enum LibraryKind: String, CaseIterable, Identifiable, Hashable {
    case books, series, authors, playlists

    var id: String { rawValue }

    var title: String {
        switch self {
        case .books: "Books"
        case .series: "Series"
        case .authors: "Authors"
        case .playlists: "Lists"
        }
    }

    var icon: String {
        switch self {
        case .books: "books.vertical"
        case .series: "square.stack"
        case .authors: "person.2"
        case .playlists: "list.bullet.rectangle"
        }
    }

    static func available(podcasts: Bool) -> [LibraryKind] {
        podcasts ? [.books, .playlists] : allCases
    }
}

enum AppTab: Hashable {
    case home, library, settings
}

@MainActor
@Observable
final class Router {
    static let shared = Router()

    var selectedTab: AppTab = .home
    var homePath: [Route] = []
    var libraryPath: [Route] = []
    var settingsPath: [Route] = []

    var libraryKind: LibraryKind = LibraryKind(rawValue: UserDefaults.standard.string(forKey: "libraryKind") ?? "") ?? .books {
        didSet {
            guard libraryKind != oldValue else { return }
            UserDefaults.standard.set(libraryKind.rawValue, forKey: "libraryKind")
            libraryPath = []
        }
    }

    func showLibrary(_ kind: LibraryKind) {
        selectedTab = .library
        libraryKind = kind
    }

    func push(_ route: Route) {
        switch selectedTab {
        case .home: homePath.append(route)
        case .library: libraryPath.append(route)
        case .settings: settingsPath.append(route)
        }
    }

    func pop() {
        switch selectedTab {
        case .home: _ = homePath.popLast()
        case .library: _ = libraryPath.popLast()
        case .settings: _ = settingsPath.popLast()
        }
    }

    func showFromPlayer(_ route: Route) {
        AppModel.shared.isNowPlayingPresented = false
        Task {
            try? await Task.sleep(for: .milliseconds(450))
            if selectedTab == .settings { selectedTab = .home }
            push(route)
        }
    }
}

extension View {
    func routeDestinations() -> some View {
        navigationDestination(for: Route.self) { route in
            switch route {
            case .item(let id): ItemDetailView(itemId: id)
            case .author(let id): AuthorView(authorId: id)
            case .authorsOf(let itemId): AuthorsOfItemView(itemId: itemId)
            case .series(let id, let libraryId): SeriesView(seriesId: id, libraryId: libraryId)
            case .seriesOf(let itemId): SeriesOfItemView(itemId: itemId)
            case .playlist(let id): PlaylistView(playlistId: id)
            case .collection(let id): CollectionView(collectionId: id)
            }
        }
    }
}
