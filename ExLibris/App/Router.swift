import Observation
import SwiftUI

/// Screens that can be pushed onto any tab.
enum Route: Hashable {
    case item(String)
    case author(String)
    /// Author page for a book: goes straight to the author, or lists them when there are several.
    case authorsOf(itemId: String)
    case series(id: String, libraryId: String)
    /// Series page for a book, resolved the same way as `authorsOf`.
    case seriesOf(itemId: String)
    case playlist(String)
    case collection(String)
}

/// What the Library tab lists. On the iPhone it's the switcher at the top of Library;
/// on the Mac each kind is its own sidebar item.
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

    /// Podcast libraries have no series or authors.
    static func available(podcasts: Bool) -> [LibraryKind] {
        podcasts ? [.books, .playlists] : allCases
    }
}

enum AppTab: Hashable {
    case home, library, settings
}

/// Tab selection and each tab's navigation stack, so menus anywhere (including the player sheet) can navigate.
@MainActor
@Observable
final class Router {
    static let shared = Router()

    var selectedTab: AppTab = .home
    var homePath: [Route] = []
    var libraryPath: [Route] = []
    var settingsPath: [Route] = []

    /// Remembered between launches. Changing it returns Library to its top level.
    var libraryKind: LibraryKind = LibraryKind(rawValue: UserDefaults.standard.string(forKey: "libraryKind") ?? "") ?? .books {
        didSet {
            guard libraryKind != oldValue else { return }
            UserDefaults.standard.set(libraryKind.rawValue, forKey: "libraryKind")
            libraryPath = []
        }
    }

    /// Shows the Library tab listing `kind`.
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

    /// Goes back one screen on the current tab.
    func pop() {
        switch selectedTab {
        case .home: _ = homePath.popLast()
        case .library: _ = libraryPath.popLast()
        case .settings: _ = settingsPath.popLast()
        }
    }

    /// Closes the Now Playing sheet, then opens the screen on the current tab.
    func showFromPlayer(_ route: Route) {
        AppModel.shared.isNowPlayingPresented = false
        Task {
            try? await Task.sleep(for: .milliseconds(450)) // let the sheet finish dismissing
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
