import Foundation
import Observation

extension Notification.Name {
    static let exLibrisAuthChanged = Notification.Name("exLibrisAuthChanged")
    static let exLibrisLibrariesChanged = Notification.Name("exLibrisLibrariesChanged")
    static let exLibrisPlayerSessionChanged = Notification.Name("exLibrisPlayerSessionChanged")
    static let exLibrisProgressChanged = Notification.Name("exLibrisProgressChanged")
}

/// App-wide state: sign-in, libraries and listening progress. Shared by the phone UI and CarPlay.
@MainActor
@Observable
final class AppModel {
    static let shared = AppModel()

    private(set) var isSignedIn: Bool
    private(set) var username: String?
    /// "root", "admin", "user" or "guest".
    private(set) var accountType: String?
    /// The account's "update", "upload" and "delete" permissions (admins have them unless turned off).
    private(set) var mayUpdate = UserDefaults.standard.bool(forKey: "mayUpdate")
    private(set) var mayUpload = UserDefaults.standard.bool(forKey: "mayUpload")
    private(set) var mayDelete = UserDefaults.standard.bool(forKey: "mayDelete")
    private(set) var libraries: [Library] = []
    private(set) var selectedLibraryId: String?
    private(set) var progressByKey: [String: MediaProgress] = [:]
    var isNowPlayingPresented = false
    /// The book whose ebook is open in the reader.
    var readingItemId: String?

    @ObservationIgnored private let api = APIClient.shared
    @ObservationIgnored private var warmedLibraryId: String?

    private init() {
        isSignedIn = APIClient.shared.isSignedIn
        username = UserDefaults.standard.string(forKey: "username")
        accountType = UserDefaults.standard.string(forKey: "accountType")
        selectedLibraryId = UserDefaults.standard.string(forKey: "selectedLibraryId")
        // Start from the libraries saved last time, so Home has something to show while a slow
        // connection is still reaching the server.
        if isSignedIn { libraries = APIClient.shared.cachedLibraries() ?? [] }
        APIClient.shared.onSignedOut = { [weak self] in self?.resetSignedOutState() }
    }

    var selectedLibrary: Library? {
        libraries.first { $0.id == selectedLibraryId } ?? libraries.first
    }

    var serverDisplay: String { api.serverURL?.host ?? "" }

    /// Admin and root accounts can scan libraries and manage users, sessions and backups.
    var isAdmin: Bool { accountType == "admin" || accountType == "root" }
    /// May edit a book's details. The server checks the permission itself, for admins too.
    var canEditItems: Bool { mayUpdate }
    /// May change a book's cover, which the server counts as uploading.
    var canChangeCovers: Bool { mayUpload }

    /// "Claire (Admin)"
    var accountSummary: String {
        let name = username ?? ""
        guard let accountType, accountType != "user" else { return name }
        return "\(name) (\(AdminUser.typeLabel(accountType)))"
    }

    private func setAccount(_ user: User) {
        username = user.username
        UserDefaults.standard.set(user.username, forKey: "username")
        accountType = user.type
        UserDefaults.standard.set(user.type, forKey: "accountType")
        mayUpdate = user.permissions?.update == true
        UserDefaults.standard.set(mayUpdate, forKey: "mayUpdate")
        mayUpload = user.permissions?.upload == true
        UserDefaults.standard.set(mayUpload, forKey: "mayUpload")
        mayDelete = user.permissions?.delete == true
        UserDefaults.standard.set(mayDelete, forKey: "mayDelete")
    }

    // MARK: Session

    func signIn(server: String, username: String, password: String) async throws {
        let response = try await api.login(server: server, username: username, password: password)
        setAccount(response.user)
        applyProgress(response.user.mediaProgress?.elements ?? [])
        BookmarkStore.shared.applyServer(response.user.bookmarks?.elements ?? [])
        if selectedLibraryId == nil, let id = response.userDefaultLibraryId { selectLibrary(id) }
        isSignedIn = true
        NotificationCenter.default.post(name: .exLibrisAuthChanged, object: nil)
        await loadLibraries()
        LiveUpdates.shared.start()
    }

    func signOut() async {
        await PlayerManager.shared.stop()
        await EbookStore.shared.flushPending() // your place in a book, before it's cleared
        await api.logout()
        resetSignedOutState()
    }

    private func resetSignedOutState() {
        LiveUpdates.shared.stop()
        isSignedIn = false
        accountType = nil
        mayUpdate = false
        mayUpload = false
        mayDelete = false
        libraries = []
        progressByKey = [:]
        BookmarkStore.shared.reset()
        CollectionsModel.shared.reset()
        PlaylistsModel.shared.reset()
        ResponseCache.shared.removeAll()
        EbookStore.shared.removeAll()
        readingItemId = nil
        NotificationCenter.default.post(name: .exLibrisAuthChanged, object: nil)
    }

    /// Loads everything needed after launch. Safe to call repeatedly.
    func bootstrap() async {
        guard isSignedIn else { return }
        async let progressTask: Void = refreshProgress()
        async let librariesTask: Void = loadLibraries()
        _ = await (progressTask, librariesTask)
    }

    func loadLibraries() async {
        guard let libs = try? await api.libraries() else { return }
        libraries = libs
        if selectedLibrary == nil || !libs.contains(where: { $0.id == selectedLibraryId }) {
            selectedLibraryId = libs.first?.id
        }
        NotificationCenter.default.post(name: .exLibrisLibrariesChanged, object: nil)
        Task { await CollectionsModel.shared.load() }
        Task { await PlaylistsModel.shared.load() }
    }

    func selectLibrary(_ id: String) {
        selectedLibraryId = id
        UserDefaults.standard.set(id, forKey: "selectedLibraryId")
        Task { await CollectionsModel.shared.load() }
        Task { await PlaylistsModel.shared.load() }
    }

    // MARK: Progress

    func refreshProgress() async {
        guard let me = try? await api.me() else { return }
        applyAccount(me)
    }

    private func applyAccount(_ me: User) {
        setAccount(me)
        applyProgress(me.mediaProgress?.elements ?? [])
        if let bookmarks = me.bookmarks { BookmarkStore.shared.applyServer(bookmarks.elements) }
        ExLibrisShortcuts.updateAppShortcutParameters() // Siri learns the names of books in progress
    }

    /// Your account as the live connection sent it (after a change to progress, bookmarks or
    /// permissions, from any device). Returns whether any progress changed.
    @discardableResult
    func applyLiveAccount(_ me: User) -> Bool {
        let before = progressByKey.mapValues { $0.lastUpdate ?? 0 }
        applyAccount(me)
        return progressByKey.mapValues { $0.lastUpdate ?? 0 } != before
    }

    /// One book's progress as the live connection sent it. Returns whether it was news.
    @discardableResult
    func applyLiveProgress(_ progress: MediaProgress) -> Bool {
        let old = progressByKey[progress.key]
        guard (progress.lastUpdate ?? 0) > (old?.lastUpdate ?? 0) else { return false }
        progressByKey[progress.key] = progress
        PlayerManager.shared.adoptNewerProgressFromServer()
        return true
    }

    private func applyProgress(_ list: [MediaProgress]) {
        progressByKey = Dictionary(list.map { ($0.key, $0) }, uniquingKeysWith: { a, b in (a.lastUpdate ?? 0) > (b.lastUpdate ?? 0) ? a : b })
        PlayerManager.shared.adoptNewerProgressFromServer()
    }

    /// The server's progress as of the last refresh, without this device's unsent changes.
    func serverProgress(itemId: String, episodeId: String? = nil) -> MediaProgress? {
        progressByKey[MediaProgress.key(itemId, episodeId)]
    }

    /// The newest known progress: the server's, unless this device has a newer position it hasn't
    /// sent yet (listening offline, say), so progress bars and "Resume" reflect it right away.
    func progress(itemId: String, episodeId: String? = nil) -> MediaProgress? {
        let server = progressByKey[MediaProgress.key(itemId, episodeId)]
        guard let local = LocalProgressStore.shared.entry(itemId: itemId, episodeId: episodeId), local.pending,
              local.updatedAt > (server?.lastUpdate ?? 0) else { return server }
        var merged = MediaProgress(libraryItemId: itemId, episodeId: episodeId, duration: local.duration,
                                   progress: local.duration > 0 ? min(1, local.currentTime / local.duration) : 0,
                                   currentTime: local.currentTime, isFinished: false, lastUpdate: local.updatedAt)
        merged.id = server?.id
        return merged
    }

    /// While online, quietly saves the pages most likely to be wanted offline: the browse lists and
    /// the books in progress or downloaded. Once per launch and library.
    func warmOfflineCache() async {
        guard isSignedIn, NetworkMonitor.shared.isOnline, let library = selectedLibrary,
              warmedLibraryId != library.id else { return }
        warmedLibraryId = library.id
        _ = try? await api.allSeries(libraryId: library.id)
        _ = try? await api.allAuthors(libraryId: library.id)
        _ = try? await api.playlists(libraryId: library.id)
        let inProgress = (try? await api.itemsInProgress())?.map(\.id) ?? []
        let downloaded = DownloadManager.shared.completed.map(\.itemId)
        for id in Array(NSOrderedSet(array: inProgress + downloaded)) as? [String] ?? [] {
            guard NetworkMonitor.shared.isOnline else { break }
            _ = try? await api.item(id)
        }
    }

    /// Optimistically mirrors what the player just synced, so progress bars update without a refetch.
    func updateLocalProgress(itemId: String, episodeId: String?, currentTime: Double, duration: Double, isFinished: Bool = false) {
        let key = MediaProgress.key(itemId, episodeId)
        progressByKey[key] = MediaProgress(
            libraryItemId: itemId,
            episodeId: episodeId,
            duration: duration,
            progress: duration > 0 ? min(1, currentTime / duration) : 0,
            currentTime: currentTime,
            isFinished: isFinished,
            lastUpdate: Date().timeIntervalSince1970 * 1000
        )
    }

    /// Forgets all progress for an item, on the server and on the phone.
    func resetProgress(itemId: String, episodeId: String?) async throws {
        // Not offered for what's loaded in the player: closing its session would save progress again.
        guard !PlayerManager.shared.isCurrent(itemId: itemId, episodeId: episodeId) else { return }
        await refreshProgress()
        if let id = progress(itemId: itemId, episodeId: episodeId)?.id {
            try await api.deleteProgress(id: id)
        }
        LocalProgressStore.shared.remove(itemId: itemId, episodeId: episodeId)
        progressByKey[MediaProgress.key(itemId, episodeId)] = nil
        await refreshProgress()
        NotificationCenter.default.post(name: .exLibrisProgressChanged, object: nil)
    }

    func setFinished(itemId: String, episodeId: String?, finished: Bool) async throws {
        try await api.setFinished(itemId: itemId, episodeId: episodeId, finished: finished)
        await refreshProgress()
        NotificationCenter.default.post(name: .exLibrisProgressChanged, object: nil)
    }

    /// Whether Continue Listening (on Home, in CarPlay and for Siri) should leave this out.
    func isHiddenFromContinueListening(itemId: String, episodeId: String?) -> Bool {
        serverProgress(itemId: itemId, episodeId: episodeId)?.hideFromContinueListening == true
    }

    /// The server's items-in-progress list, without the ones hidden from Continue Listening (the
    /// server leaves them in that list; only Home's row skips them).
    func continueListening(_ items: [LibraryItem]) -> [LibraryItem] {
        items.filter { !isHiddenFromContinueListening(itemId: $0.id, episodeId: $0.recentEpisode?.id) }
    }

    /// Takes a started book or episode off Continue Listening without touching its progress.
    /// Listening to it again brings it back (the server does that when the position changes).
    func hideFromContinueListening(itemId: String, episodeId: String?) async throws {
        await refreshProgress()
        guard let id = serverProgress(itemId: itemId, episodeId: episodeId)?.id else { return }
        try await api.hideFromContinueListening(progressId: id)
        await refreshProgress()
        NotificationCenter.default.post(name: .exLibrisProgressChanged, object: nil)
    }
}
