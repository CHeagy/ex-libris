import SwiftUI

@main
struct ExLibrisApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @Environment(\.scenePhase) private var scenePhase
    @State private var model = AppModel.shared
    @State private var player = PlayerManager.shared
    @State private var downloads = DownloadManager.shared
    @State private var network = NetworkMonitor.shared
    @State private var router = Router.shared

    var body: some Scene {
        WindowGroup {
            RootView()
                .environment(model)
                .environment(player)
                .environment(downloads)
                .environment(network)
                .environment(router)
                .task {
                    await model.bootstrap()
                    await LocalProgressStore.shared.flushPending()
                }
                .onReceive(NotificationCenter.default.publisher(for: .shelfNetworkRestored)) { _ in
                    Task {
                        await LocalProgressStore.shared.flushPending()
                        await model.bootstrap()
                        await downloads.resumeIncomplete()
                    }
                }
        }
        .onChange(of: scenePhase) { _, phase in
            switch phase {
            case .background: Task { await player.sync() }
            case .active:
                Task {
                    await LocalProgressStore.shared.flushPending()
                    await model.refreshProgress()
                }
            default: break
            }
        }
    }
}

struct RootView: View {
    @Environment(AppModel.self) private var model
    @AppStorage("appearance") private var appearance: AppAppearance = .system

    var body: some View {
        Group {
            if model.isSignedIn {
                MainTabView()
            } else {
                LoginView()
            }
        }
        .onAppear { appearance.apply() }
        .onChange(of: appearance) { _, new in new.apply() }
    }
}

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
        .playerErrorAlert(player)
    }
}

// MARK: - Formatting

extension Double {
    /// 1:02:03 or 2:03
    var clock: String {
        guard isFinite else { return "--:--" }
        let total = Int(self.rounded(.down))
        let h = total / 3600, m = (total % 3600) / 60, s = total % 60
        return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%d:%02d", m, s)
    }

    /// "5h 12m" / "12m"
    var shortDuration: String {
        guard isFinite, self > 0 else { return "" }
        let total = Int(self)
        let h = total / 3600, m = (total % 3600) / 60
        if h > 0 { return m > 0 ? "\(h)h \(m)m" : "\(h)h" }
        return m > 0 ? "\(m)m" : "<1m"
    }
}
