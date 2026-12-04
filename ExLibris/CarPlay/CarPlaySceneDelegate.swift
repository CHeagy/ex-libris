import CarPlay
import UIKit

extension Notification.Name {
    static let exLibrisCarPlaySettingChanged = Notification.Name("exLibrisCarPlaySettingChanged")
}

/// Entry point for the CarPlay scene (wired up in Info.plist).
final class CarPlaySceneDelegate: UIResponder, CPTemplateApplicationSceneDelegate {
    private var controller: CarPlayController?

    func templateApplicationScene(_ templateApplicationScene: CPTemplateApplicationScene,
                                  didConnect interfaceController: CPInterfaceController) {
        controller = CarPlayController(interfaceController: interfaceController)
    }

    func templateApplicationScene(_ templateApplicationScene: CPTemplateApplicationScene,
                                  didDisconnectInterfaceController interfaceController: CPInterfaceController) {
        controller = nil
    }
}

/// Builds and refreshes the CarPlay templates.
@MainActor
final class CarPlayController: NSObject {
    private let interfaceController: CPInterfaceController
    private let api = APIClient.shared
    private let continueTemplate = CPListTemplate(title: "Continue", sections: [])
    private let recentTemplate = CPListTemplate(title: "Recent", sections: [])
    private let libraryTemplate = CPListTemplate(title: "Library", sections: [])
    private lazy var tabBar = CPTabBarTemplate(templates: [continueTemplate, recentTemplate, libraryTemplate])
    private var observers: [NSObjectProtocol] = []
    private var bookmarkButton: CPNowPlayingImageButton?

    private var maxItems: Int { min(CPListTemplate.maximumItemCount, 100) }

    init(interfaceController: CPInterfaceController) {
        self.interfaceController = interfaceController
        super.init()

        continueTemplate.tabTitle = "Continue"
        continueTemplate.tabImage = UIImage(systemName: "play.circle")
        continueTemplate.emptyViewTitleVariants = ["Nothing in progress"]
        continueTemplate.emptyViewSubtitleVariants = ["Books and episodes you've started will show up here."]
        recentTemplate.tabTitle = "Recent"
        recentTemplate.tabImage = UIImage(systemName: "clock")
        libraryTemplate.tabTitle = "Library"
        libraryTemplate.tabImage = UIImage(systemName: "books.vertical")
        tabBar.delegate = self

        configureNowPlaying()

        let center = NotificationCenter.default
        observers.append(center.addObserver(forName: .exLibrisAuthChanged, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.showRoot() }
        })
        observers.append(center.addObserver(forName: .exLibrisCarPlaySettingChanged, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.showRoot() }
        })
        observers.append(center.addObserver(forName: .exLibrisLibrariesChanged, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.refreshAll() }
        })
        observers.append(center.addObserver(forName: .exLibrisPlayerSessionChanged, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.updateNowPlayingButtons()
                Task { await self?.refreshContinue() }
            }
        })
        observers.append(center.addObserver(forName: .exLibrisDownloadsChanged, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { Task { await self?.refreshContinue() } }
        })
        // Finished, reset or hidden from Continue Listening on the phone.
        observers.append(center.addObserver(forName: .exLibrisProgressChanged, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { Task { await self?.refreshContinue() } }
        })
        observers.append(center.addObserver(forName: .exLibrisBookmarksChanged, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.updateNowPlayingButtons() }
        })

        showRoot()
    }

    deinit {
        for observer in observers { NotificationCenter.default.removeObserver(observer) }
    }

    // MARK: Root

    /// The CarPlay switch in Settings. The app still appears on the car's screen when it's off
    /// (iOS decides that), but shows only a note saying it's turned off.
    static var isEnabled: Bool {
        UserDefaults.standard.object(forKey: "carPlayEnabled") as? Bool ?? true
    }

    private func showRoot() {
        if !Self.isEnabled {
            let off = CPListTemplate(title: "Ex Libris", sections: [])
            off.emptyViewTitleVariants = ["CarPlay is turned off"]
            off.emptyViewSubtitleVariants = ["Turn it on in Ex Libris Settings on your iPhone."]
            interfaceController.setRootTemplate(off, animated: false, completion: nil)
        } else if AppModel.shared.isSignedIn {
            interfaceController.setRootTemplate(tabBar, animated: false, completion: nil)
            Task {
                // CarPlay can launch the app without the phone UI ever appearing.
                if AppModel.shared.libraries.isEmpty { await AppModel.shared.bootstrap() }
                refreshAll()
            }
        } else {
            let signIn = CPListTemplate(title: "Ex Libris", sections: [])
            signIn.emptyViewTitleVariants = ["Sign in on your iPhone"]
            signIn.emptyViewSubtitleVariants = ["Open Ex Libris on your phone and sign in to your Audiobookshelf server."]
            interfaceController.setRootTemplate(signIn, animated: false, completion: nil)
        }
    }

    private func refreshAll() {
        guard Self.isEnabled else { return }
        Task { await refreshContinue() }
        Task { await refreshRecent() }
        Task { await refreshLibrary() }
    }

    // MARK: Tabs

    private func refreshContinue() async {
        guard AppModel.shared.isSignedIn else { return }
        // While a slow connection is still reaching the server, show the list from last time
        // (or the downloads) rather than an empty screen.
        if continueTemplate.sections.isEmpty {
            if let saved = api.cachedItemsInProgress(), !saved.isEmpty {
                showContinue(saved)
            } else {
                showDownloadsInContinue()
            }
        }
        // Offline (or on Wi-Fi that blocks the server), only downloads can play, so list those.
        guard NetworkMonitor.shared.isOnline, let items = try? await api.itemsInProgress(),
              NetworkMonitor.shared.isOnline else {
            showDownloadsInContinue()
            return
        }
        showContinue(items)
    }

    /// Offline: what's downloaded, since that's all that can play.
    private func showDownloadsInContinue() {
        let rows = downloadRows()
        continueTemplate.emptyViewTitleVariants = ["You're offline"]
        continueTemplate.emptyViewSubtitleVariants = ["Download titles on your iPhone to listen without a connection."]
        continueTemplate.updateSections(rows.isEmpty ? [] : [CPListSection(items: rows, header: "Downloaded", sectionIndexTitle: nil)])
    }

    private func showContinue(_ items: [LibraryItem]) {
        continueTemplate.emptyViewTitleVariants = ["Nothing in progress"]
        continueTemplate.emptyViewSubtitleVariants = ["Books and episodes you've started will show up here."]
        let rows = AppModel.shared.continueListening(items).prefix(maxItems).map { item -> CPListItem in
            if let episode = item.recentEpisode {
                return listItem(for: item, episode: episode)
            }
            return listItem(for: item)
        }
        continueTemplate.updateSections([CPListSection(items: Array(rows))])
    }

    /// Reads from the phone only, so it works with no connection.
    private func downloadRows() -> [CPListItem] {
        let rows = DownloadManager.shared.completed.prefix(maxItems).map { record -> CPListItem in
            let row = CPListItem(text: record.title, detailText: record.podcastTitle ?? record.author,
                                 image: ImageCache.shared.cached(itemId: record.itemId) ?? UIImage(systemName: "book.closed"))
            let progress = AppModel.shared.progress(itemId: record.itemId, episodeId: record.episodeId)
            let local = LocalProgressStore.shared.entry(itemId: record.itemId, episodeId: record.episodeId)
            if let progress, !progress.isFinished, (progress.lastUpdate ?? 0) >= (local?.updatedAt ?? 0) {
                row.playbackProgress = CGFloat(progress.progress)
            } else if let local, local.duration > 0 {
                row.playbackProgress = CGFloat(min(1, local.currentTime / local.duration))
            }
            row.isPlaying = PlayerManager.shared.isCurrent(itemId: record.itemId, episodeId: record.episodeId)
            row.handler = { [weak self] _, completion in
                Task { @MainActor in
                    await self?.play(itemId: record.itemId, episodeId: record.episodeId)
                    completion()
                }
            }
            if ImageCache.shared.cached(itemId: record.itemId) == nil {
                Task { if let image = await ImageCache.shared.cover(itemId: record.itemId) { row.setImage(image) } }
            }
            row.setAccessoryImage(Self.downloadedMark)
            return row
        }
        return Array(rows)
    }

    /// Checkmark shown on downloaded titles, same as on the phone.
    private static let downloadedMark = UIImage(systemName: "checkmark.circle.fill")

    private func refreshRecent() async {
        let libraries = AppModel.shared.libraries
        guard !libraries.isEmpty else { return }
        var sections: [CPListSection] = []
        let perLibrary = max(5, maxItems / libraries.count)
        for library in libraries {
            guard let response = try? await api.items(libraryId: library.id, page: 0, limit: perLibrary, sort: "addedAt", desc: true) else { continue }
            let rows = response.results.elements.map { listItem(for: $0) }
            if !rows.isEmpty {
                sections.append(CPListSection(items: rows, header: libraries.count > 1 ? library.name : nil, sectionIndexTitle: nil))
            }
        }
        recentTemplate.updateSections(Array(sections.prefix(CPListTemplate.maximumSectionCount)))
    }

    private func refreshLibrary() async {
        let libraries = AppModel.shared.libraries
        if libraries.count == 1, let library = libraries.first {
            libraryTemplate.updateSections([CPListSection(items: await libraryRows(library))])
        } else {
            let rows = libraries.map { library -> CPListItem in
                let row = CPListItem(text: library.name, detailText: nil,
                                     image: UIImage(systemName: library.isPodcastLibrary ? "mic" : "books.vertical"))
                row.accessoryType = .disclosureIndicator
                row.handler = { [weak self] _, completion in
                    Task { @MainActor in
                        guard let self else { return completion() }
                        let template = CPListTemplate(title: library.name, sections: [CPListSection(items: await self.libraryRows(library))])
                        self.interfaceController.pushTemplate(template, animated: true, completion: nil)
                        completion()
                    }
                }
                return row
            }
            libraryTemplate.updateSections([CPListSection(items: rows)])
        }
    }

    private func libraryRows(_ library: Library) async -> [CPListItem] {
        guard let response = try? await api.items(libraryId: library.id, page: 0, limit: maxItems) else { return [] }
        return response.results.elements.map { listItem(for: $0) }
    }

    // MARK: Rows

    private func listItem(for item: LibraryItem, episode: PodcastEpisode? = nil) -> CPListItem {
        let row = CPListItem(
            text: episode?.displayTitle ?? item.title,
            detailText: episode != nil ? item.title : item.author,
            image: ImageCache.shared.cached(itemId: item.id) ?? UIImage(systemName: "book.closed")
        )
        let progress = AppModel.shared.progress(itemId: item.id, episodeId: episode?.id)
        if let progress, !progress.isFinished { row.playbackProgress = CGFloat(progress.progress) }
        let isPodcastShow = item.isPodcast && episode == nil
        row.accessoryType = isPodcastShow ? .disclosureIndicator : .none
        if !isPodcastShow, DownloadManager.shared.isDownloaded(itemId: item.id, episodeId: episode?.id) {
            row.setAccessoryImage(Self.downloadedMark)
        }
        row.isPlaying = !isPodcastShow && PlayerManager.shared.isCurrent(itemId: item.id, episodeId: episode?.id)

        row.handler = { [weak self] _, completion in
            Task { @MainActor in
                if isPodcastShow {
                    await self?.showEpisodes(item)
                } else {
                    await self?.play(itemId: item.id, episodeId: episode?.id)
                }
                completion()
            }
        }

        if ImageCache.shared.cached(itemId: item.id) == nil {
            Task { if let image = await ImageCache.shared.cover(itemId: item.id) { row.setImage(image) } }
        }
        return row
    }

    private func showEpisodes(_ podcast: LibraryItem) async {
        guard let full = try? await api.item(podcast.id) else { return }
        let episodes = (full.media.episodes?.elements ?? [])
            .sorted { ($0.publishedAt ?? 0) > ($1.publishedAt ?? 0) }
            .prefix(maxItems)
        let rows = episodes.map { listItem(for: full, episode: $0) }
        let template = CPListTemplate(title: full.title, sections: [CPListSection(items: Array(rows))])
        interfaceController.pushTemplate(template, animated: true, completion: nil)
    }

    private func play(itemId: String, episodeId: String?) async {
        let player = PlayerManager.shared
        await player.play(itemId: itemId, episodeId: episodeId)
        if let message = player.errorMessage {
            player.errorMessage = nil
            let alert = CPAlertTemplate(titleVariants: [message], actions: [
                CPAlertAction(title: "OK", style: .cancel) { [weak self] _ in
                    self?.interfaceController.dismissTemplate(animated: true, completion: nil)
                },
            ])
            interfaceController.presentTemplate(alert, animated: true, completion: nil)
            return
        }
        showNowPlaying()
    }

    private func showNowPlaying() {
        let nowPlaying = CPNowPlayingTemplate.shared
        if interfaceController.topTemplate !== nowPlaying {
            interfaceController.pushTemplate(nowPlaying, animated: true, completion: nil)
        }
    }

    // MARK: Now Playing

    private func configureNowPlaying() {
        let nowPlaying = CPNowPlayingTemplate.shared
        nowPlaying.add(self)
        nowPlaying.isAlbumArtistButtonEnabled = false
        nowPlaying.upNextTitle = "Chapters"
        let rate = CPNowPlayingPlaybackRateButton { _ in
            PlayerManager.shared.cycleRate()
        }
        let bookmark = CPNowPlayingImageButton(image: UIImage(systemName: "bookmark")!) { [weak self] button in
            MainActor.assumeIsolated { self?.addBookmark(button) }
        }
        bookmarkButton = bookmark
        nowPlaying.updateNowPlayingButtons([rate, bookmark])
        updateNowPlayingButtons()
    }

    private var currentBookmarks: [Bookmark] {
        guard BookmarkStore.canBookmarkCurrent, let current = PlayerManager.shared.current else { return [] }
        return BookmarkStore.shared.bookmarks(itemId: current.itemId)
    }

    private func updateNowPlayingButtons() {
        let nowPlaying = CPNowPlayingTemplate.shared
        let hasChapters = PlayerManager.shared.chapters.count > 1
        nowPlaying.isUpNextButtonEnabled = hasChapters || !currentBookmarks.isEmpty
        nowPlaying.upNextTitle = hasChapters ? "Chapters" : "Bookmarks"
        bookmarkButton?.isEnabled = BookmarkStore.canBookmarkCurrent
    }

    /// Bookmarks the moment; the button lights up for a couple of seconds to confirm.
    private func addBookmark(_ button: CPNowPlayingButton) {
        guard BookmarkStore.shared.addAtCurrentPosition() != nil else { return }
        button.isSelected = true
        Task {
            try? await Task.sleep(for: .seconds(2))
            button.isSelected = false
        }
    }

    /// The "Up Next" list: the book's bookmarks, then its chapters.
    private func showChapters() {
        let player = PlayerManager.shared
        var sections: [CPListSection] = []
        let limit = CPListTemplate.maximumItemCount
        let marks = currentBookmarks.prefix(limit / 2).map { bookmark -> CPListItem in
            let row = CPListItem(text: bookmark.title.isEmpty ? "Bookmark" : bookmark.title, detailText: bookmark.time.clock,
                                 image: UIImage(systemName: "bookmark.fill"))
            row.handler = { [weak self] _, completion in
                Task { @MainActor in
                    PlayerManager.shared.seek(to: bookmark.time)
                    self?.interfaceController.popTemplate(animated: true, completion: nil)
                    completion()
                }
            }
            return row
        }
        if !marks.isEmpty {
            sections.append(CPListSection(items: Array(marks), header: "Bookmarks", sectionIndexTitle: nil))
        }
        let current = player.currentChapter?.id
        let chapters = player.chapters.prefix(limit - marks.count).map { chapter -> CPListItem in
            let row = CPListItem(text: chapter.title, detailText: chapter.start.clock)
            row.isPlaying = chapter.id == current
            row.handler = { [weak self] _, completion in
                Task { @MainActor in
                    PlayerManager.shared.seek(to: chapter.start)
                    self?.interfaceController.popTemplate(animated: true, completion: nil)
                    completion()
                }
            }
            return row
        }
        if chapters.count > 1 {
            sections.append(CPListSection(items: Array(chapters), header: marks.isEmpty ? nil : "Chapters", sectionIndexTitle: nil))
        }
        let title = chapters.count > 1 ? "Chapters" : "Bookmarks"
        let template = CPListTemplate(title: title, sections: sections)
        interfaceController.pushTemplate(template, animated: true, completion: nil)
    }
}

extension CarPlayController: CPTabBarTemplateDelegate {
    nonisolated func tabBarTemplate(_ tabBarTemplate: CPTabBarTemplate, didSelect selectedTemplate: CPTemplate) {
        MainActor.assumeIsolated {
            if selectedTemplate === continueTemplate { Task { await refreshContinue() } }
        }
    }
}

extension CarPlayController: CPNowPlayingTemplateObserver {
    nonisolated func nowPlayingTemplateUpNextButtonTapped(_ nowPlayingTemplate: CPNowPlayingTemplate) {
        MainActor.assumeIsolated { showChapters() }
    }
}
