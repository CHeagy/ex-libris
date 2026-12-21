import SwiftUI

#if os(iOS)
@main
struct ExLibrisApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @Environment(\.scenePhase) private var scenePhase

    var body: some Scene {
        WindowGroup {
            RootView().appEnvironment().appLifecycle()
        }
        .onChange(of: scenePhase) { _, phase in
            switch phase {
            case .background:
                LiveUpdates.shared.stop()
                Task { await PlayerManager.shared.sync() }
            case .active: Task { await AppLifecycle.didBecomeActive() }
            default: break
            }
        }
    }
}
#endif

@MainActor
enum AppLifecycle {
    static func launched() async {
        await BookmarkStore.shared.flush()
        await AppModel.shared.bootstrap()
        LiveUpdates.shared.start()
        await LocalProgressStore.shared.flushPending()
        await AppModel.shared.warmOfflineCache()
    }

    static func didBecomeActive() async {
        #if os(iOS)
        WidgetBridge.shared.appBecameActive(player: PlayerManager.shared)
        #endif
        await BookmarkStore.shared.flush()
        await LocalProgressStore.shared.flushPending()
        await AppModel.shared.refreshProgress()
        LiveUpdates.shared.start()
    }

    static func networkRestored() async {
        LiveUpdates.shared.reconnectNow()
        await BookmarkStore.shared.flush()
        await LocalProgressStore.shared.flushPending()
        await AppModel.shared.bootstrap()
        await EbookStore.shared.flushPending()
        await DownloadManager.shared.resumeIncomplete()
        await AppModel.shared.warmOfflineCache()
    }
}

extension View {
    func appEnvironment() -> some View {
        environment(AppModel.shared)
            .environment(PlayerManager.shared)
            .environment(DownloadManager.shared)
            .environment(NetworkMonitor.shared)
            .environment(Router.shared)
            .environment(BookmarkStore.shared)
            .environment(CollectionsModel.shared)
            .environment(PlaylistsModel.shared)
    }

    func appLifecycle() -> some View {
        task { await AppLifecycle.launched() }
            .onReceive(NotificationCenter.default.publisher(for: .exLibrisNetworkRestored)) { _ in
                Task { await AppLifecycle.networkRestored() }
            }
    }
}

struct RootView: View {
    @Environment(AppModel.self) private var model
    @AppStorage("appearance") private var appearance: AppAppearance = .system

    var body: some View {
        Group {
            if model.isSignedIn {
                #if os(iOS)
                MainTabView()
                #else
                MacMainView()
                #endif
            } else {
                LoginView()
            }
        }
        .onAppear { appearance.apply() }
        .onChange(of: appearance) { _, new in new.apply() }
    }
}

#if os(iOS)
struct MainTabView: View {
    @Environment(AppModel.self) private var model
    @Environment(PlayerManager.self) private var player
    @Environment(Router.self) private var router

    var body: some View {
        @Bindable var model = model
        @Bindable var router = router
        TabView(selection: $router.selectedTab) {
            NavigationStack(path: $router.homePath) { HomeView() }
                .withMiniPlayer()
                .tabItem { Label("Home", systemImage: "house") }
                .tag(AppTab.home)
            NavigationStack(path: $router.libraryPath) { LibraryView() }
                .withMiniPlayer()
                .tabItem { Label("Library", systemImage: "books.vertical") }
                .tag(AppTab.library)
            NavigationStack(path: $router.settingsPath) { SettingsView().routeDestinations() }
                .withMiniPlayer()
                .tabItem { Label("Settings", systemImage: "gearshape") }
                .tag(AppTab.settings)
        }
        .sheet(isPresented: $model.isNowPlayingPresented) {
            NowPlayingView()
        }
        .fullScreenCover(isPresented: Binding(get: { model.readingItemId != nil },
                                              set: { if !$0 { model.readingItemId = nil } })) {
            if let id = model.readingItemId { EbookReaderView(itemId: id).appEnvironment() }
        }
        .playerErrorAlert(player)
        .newCollectionPrompt()
        .newPlaylistPrompt()
    }
}
#endif

// MARK: - Formatting

extension Chapter {
    /// "0:29 / 56m23s long"
    var startAndLength: String { "\(start.clock) / \((end - start).chapterLength)" }
}

extension Double {
    var clock: String {
        guard isFinite else { return "--:--" }
        let total = Int(self.rounded(.down))
        let h = total / 3600, m = (total % 3600) / 60, s = total % 60
        return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%d:%02d", m, s)
    }

    /// A chapter's length: "56m23s long", "1h0m5s long", "8s long".
    var chapterLength: String {
        let total = isFinite && self > 0 ? Int(self.rounded(.down)) : 0
        let h = total / 3600, m = (total % 3600) / 60, s = total % 60
        let text = h > 0 ? "\(h)h\(m)m\(s)s" : m > 0 ? "\(m)m\(s)s" : "\(s)s"
        return text + " long"
    }

    var shortDuration: String {
        guard isFinite, self > 0 else { return "" }
        let total = Int(self)
        let h = total / 3600, m = (total % 3600) / 60
        if h > 0 { return m > 0 ? "\(h)h \(m)m" : "\(h)h" }
        return m > 0 ? "\(m)m" : "<1m"
    }
}
