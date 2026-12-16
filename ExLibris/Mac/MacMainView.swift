#if os(macOS)
import SwiftUI

enum SidebarItem: Hashable {
    case home
    case library(LibraryKind)
}

struct MacMainView: View {
    @Environment(AppModel.self) private var model
    @Environment(PlayerManager.self) private var player
    @Environment(Router.self) private var router

    var body: some View {
        @Bindable var model = model
        @Bindable var router = router
        VStack(spacing: 0) {
            NavigationSplitView {
                List(selection: Binding<SidebarItem?>(
                    get: { router.selectedTab == .library ? .library(router.libraryKind) : .home },
                    set: { item in
                        switch item {
                        case .home: router.selectedTab = .home
                        case .library(let kind): router.showLibrary(kind)
                        case nil: break
                        }
                    }
                )) {
                    Label("Home", systemImage: "house").tag(SidebarItem.home)
                    Section("Library") {
                        ForEach(LibraryKind.available(podcasts: model.selectedLibrary?.isPodcastLibrary == true)) { kind in
                            Label(kind == .books && model.selectedLibrary?.isPodcastLibrary == true ? "Podcasts" : kind.title,
                                  systemImage: kind.icon)
                                .tag(SidebarItem.library(kind))
                        }
                    }
                }
                .navigationSplitViewColumnWidth(min: 180, ideal: 210, max: 280)
                .safeAreaInset(edge: .bottom, spacing: 0) { MacAccountButton() }
            } detail: {
                switch router.selectedTab {
                case .library: NavigationStack(path: $router.libraryPath) { LibraryView() }
                default: NavigationStack(path: $router.homePath) { HomeView() }
                }
            }
            .frame(minHeight: 0, maxHeight: .infinity)
            MacPlayerBar()
        }
        .sheet(isPresented: $model.isNowPlayingPresented) { NowPlayingView() }
        .sheet(isPresented: Binding(get: { model.readingItemId != nil },
                                    set: { if !$0 { model.readingItemId = nil } })) {
            if let id = model.readingItemId { EbookReaderView(itemId: id).appEnvironment() }
        }
        .playerErrorAlert(player)
        .newCollectionPrompt()
        .newPlaylistPrompt()
    }
}

// MARK: - Player bar

struct MacPlayerBar: View {
    @Environment(PlayerManager.self) private var player
    @Environment(AppModel.self) private var model
    @State private var scrubValue: Double?
    @State private var showLists = false
    @State private var listTab = PlayerListsView.Tab.chapters

    var body: some View {
        if let current = player.current {
            VStack(spacing: 0) {
                Divider()
                HStack(spacing: 20) {
                    Button { model.isNowPlayingPresented = true } label: {
                        HStack(spacing: 10) {
                            CoverView(itemId: current.itemId, cornerRadius: 5).frame(width: 46, height: 46)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(player.title).font(.callout.weight(.semibold)).lineLimit(1)
                                Text(player.currentChapter?.title ?? player.author)
                                    .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                            }
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .help("Show Now Playing")
                    .frame(minWidth: 170, maxWidth: 280, alignment: .leading)
                    .contextMenu {
                        ItemMenuItems(itemId: current.itemId, episodeId: current.episodeId,
                                      isPodcast: current.episodeId != nil, inSeries: !player.currentSeries.isEmpty,
                                      fromPlayer: true)
                    }

                    VStack(spacing: 2) {
                        transport
                        scrubber
                    }
                    .frame(maxWidth: 520)
                    .frame(maxWidth: .infinity)

                    extras.frame(minWidth: 170, alignment: .trailing)
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 8)
            }
            .background(.bar)
            .sheet(isPresented: $showLists) { PlayerListsView(tab: listTab) }
        } else if player.isLoading {
            VStack(spacing: 0) {
                Divider()
                HStack { ProgressView().controlSize(.small); Text("Starting…").foregroundStyle(.secondary) }
                    .frame(maxWidth: .infinity).padding(12)
            }
            .background(.bar)
        }
    }

    private var transport: some View {
        HStack(spacing: 22) {
            Button { player.previousChapter() } label: { Image(systemName: "backward.end.fill") }
                .disabled(player.chapters.isEmpty)
                .help("Previous Chapter")
            Button { player.skipBackward() } label: {
                Image(systemName: "gobackward.\(Int(PlayerManager.skipBackwardInterval))").font(.title3)
            }
            .help("Skip Back")
            Button { player.togglePlayPause() } label: {
                Group {
                    if player.isBuffering {
                        ProgressView().controlSize(.small)
                    } else {
                        Image(systemName: player.isPlaying ? "pause.fill" : "play.fill").font(.title2)
                    }
                }
                .frame(width: 28, height: 28)
            }
            .help(player.isPlaying ? "Pause" : "Play")
            Button { player.skipForward() } label: {
                Image(systemName: "goforward.\(Int(PlayerManager.skipForwardInterval))").font(.title3)
            }
            .help("Skip Forward")
            Button { player.nextChapter() } label: { Image(systemName: "forward.end.fill") }
                .disabled(player.chapters.isEmpty)
                .help("Next Chapter")
        }
        .buttonStyle(.plain)
    }

    private var scrubber: some View {
        let range = player.scrubRange
        let value = scrubValue ?? min(max(player.currentTime, range.lowerBound), range.upperBound)
        return HStack(spacing: 8) {
            Text((value - range.lowerBound).clock).frame(width: 52, alignment: .trailing)
            Slider(value: Binding(get: { value }, set: { scrubValue = $0 }), in: range) { editing in
                if !editing, let v = scrubValue {
                    player.seek(to: v)
                    scrubValue = nil
                }
            }
            .controlSize(.mini)
            Text("-" + (range.upperBound - value).clock).frame(width: 52, alignment: .leading)
        }
        .font(.caption2.monospacedDigit())
        .foregroundStyle(.secondary)
    }

    private var extras: some View {
        HStack(spacing: 14) {
            VolumeButton()

            Menu {
                Picker("Speed", selection: Binding(get: { player.playbackRate }, set: { player.setRate($0) })) {
                    ForEach(PlayerManager.rates, id: \.self) { Text($0.rateLabel).tag($0) }
                }
                .pickerStyle(.inline)
            } label: {
                Text(player.playbackRate.rateLabel).monospacedDigit()
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
            .help("Playback Speed")

            Menu {
                SleepTimerItems()
            } label: {
                SleepTimerLabel()
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
            .help("Sleep Timer")

            BookmarkButton { listTab = .bookmarks; showLists = true }
                .menuStyle(.borderlessButton)
                .menuIndicator(.hidden)
                .fixedSize()

            Button { listTab = .chapters; showLists = true } label: { Image(systemName: "list.bullet") }
                .buttonStyle(.plain)
                .disabled(player.chapters.isEmpty && !BookmarkStore.canBookmarkCurrent)
                .help("Chapters and Bookmarks")

            RoutePicker().frame(width: 24, height: 24).help("Output")

            Button { MiniPlayerWindow.shared.open() } label: { Image(systemName: "pip.enter") }
                .buttonStyle(.plain)
                .help("Mini Player")
                .accessibilityLabel("Mini Player")
        }
    }
}

// MARK: - Menu bar

struct NavigationCommands: Commands {
    var body: some Commands {
        CommandMenu("Go") {
            Button("Home") { Router.shared.selectedTab = .home }
                .keyboardShortcut("1", modifiers: .command)
            ForEach(Array(LibraryKind.allCases.enumerated()), id: \.element) { index, kind in
                Button(kind.title) { Router.shared.showLibrary(kind) }
                    .keyboardShortcut(KeyEquivalent(Character("\(index + 2)")), modifiers: .command)
            }
            Divider()
            Button("Back") { Router.shared.pop() }
                .keyboardShortcut("[", modifiers: .command)
        }
    }
}

struct PlaybackCommands: Commands {
    var body: some Commands {
        CommandMenu("Controls") {
            PlaybackMenuItems().environment(PlayerManager.shared)
        }
        CommandGroup(before: .windowList) {
            MiniPlayerMenuItem().environment(PlayerManager.shared)
            Divider()
        }
    }
}

private struct MiniPlayerMenuItem: View {
    @Environment(PlayerManager.self) private var player

    var body: some View {
        Button("Mini Player") { MiniPlayerWindow.shared.toggle() }
            .keyboardShortcut("m", modifiers: [.command, .option])
            .disabled(player.current == nil)
    }
}

private struct PlaybackMenuItems: View {
    @Environment(PlayerManager.self) private var player

    var body: some View {
        let idle = player.current == nil
        Button(player.isPlaying ? "Pause" : "Play") { player.togglePlayPause() }
            .disabled(idle)
        Divider()
        Button("Skip Back \(Int(PlayerManager.skipBackwardInterval)) Seconds") { player.skipBackward() }
            .keyboardShortcut(.leftArrow, modifiers: .command)
            .disabled(idle)
        Button("Skip Forward \(Int(PlayerManager.skipForwardInterval)) Seconds") { player.skipForward() }
            .keyboardShortcut(.rightArrow, modifiers: .command)
            .disabled(idle)
        Button("Previous Chapter") { player.previousChapter() }
            .keyboardShortcut(.leftArrow, modifiers: [.command, .option])
            .disabled(player.chapters.isEmpty)
        Button("Next Chapter") { player.nextChapter() }
            .keyboardShortcut(.rightArrow, modifiers: [.command, .option])
            .disabled(player.chapters.isEmpty)
        Divider()
        Picker("Speed", selection: Binding(get: { player.playbackRate }, set: { player.setRate($0) })) {
            ForEach(PlayerManager.rates, id: \.self) { Text($0.rateLabel).tag($0) }
        }
        .disabled(idle)
        Menu("Sleep Timer") { SleepTimerItems() }
            .disabled(idle)
        Divider()
        Button("Volume Up") { MacVolume.change(1) }
            .keyboardShortcut(.upArrow, modifiers: .command)
            .disabled(idle)
        Button("Volume Down") { MacVolume.change(-1) }
            .keyboardShortcut(.downArrow, modifiers: .command)
            .disabled(idle)
        Button(player.isMuted ? "Unmute" : "Mute") { player.toggleMute() }
            .disabled(idle)
        Divider()
        Button("Add Bookmark") { BookmarkStore.shared.addAtCurrentPosition() }
            .keyboardShortcut("b", modifiers: .command)
            .disabled(!BookmarkStore.canBookmarkCurrent)
        Divider()
        Button("Show Now Playing") { AppModel.shared.isNowPlayingPresented = true }
            .keyboardShortcut("l", modifiers: .command)
            .disabled(idle)
    }
}
#endif
