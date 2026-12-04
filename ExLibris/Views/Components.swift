import SwiftUI

/// Cover + title + author + progress, used in grids and shelves.
struct ItemCard: View {
    @Environment(AppModel.self) private var model
    @Environment(DownloadManager.self) private var downloads
    let item: LibraryItem

    private var episode: PodcastEpisode? { item.recentEpisode }
    private var progress: MediaProgress? { model.progress(itemId: item.id, episodeId: episode?.id) }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            CoverView(itemId: item.id)
                .overlay(alignment: .bottomLeading) {
                    if progress?.isFinished == true {
                        Text("Finished")
                            .font(.caption2.weight(.semibold))
                            .padding(.horizontal, 6).padding(.vertical, 2)
                            .background(.regularMaterial, in: Capsule())
                            .padding(6)
                    } else if let progress, max(progress.progress, progress.ebookProgress ?? 0) > 0 {
                        // A book you're reading rather than listening to shows how far you've read.
                        ProgressBar(value: max(progress.progress, progress.ebookProgress ?? 0)).padding(6)
                    }
                }
                .overlay(alignment: .topTrailing) {
                    // A checkmark means the title is downloaded and plays (or, for a book with no
                    // audio, reads) without a connection.
                    if downloads.isDownloaded(itemId: item.id, episodeId: episode?.id)
                        || (!item.isPodcast && !item.media.hasAudio && EbookStore.shared.isSaved(itemId: item.id)) {
                        Image(systemName: "checkmark.circle.fill")
                            .symbolRenderingMode(.palette)
                            .foregroundStyle(.white, Color.accentColor)
                            .font(.title3)
                            .shadow(color: .black.opacity(0.3), radius: 2)
                            .padding(6)
                            .accessibilityLabel("Downloaded")
                    }
                }
                .shadow(color: .black.opacity(0.15), radius: 4, y: 2)
            Text(episode?.displayTitle ?? item.title)
                .font(.subheadline.weight(.semibold))
                .lineLimit(2)
            Text(episode != nil ? item.title : (item.author ?? " "))
                .font(.caption).foregroundStyle(.secondary).lineLimit(1)
        }
    }
}

struct ProgressBar: View {
    let value: Double
    var body: some View {
        GeometryReader { geo in
            let clamped = max(0, min(1, value))
            ZStack(alignment: .leading) {
                // Material stays visible over both dark and light covers, in either appearance.
                Capsule().fill(.regularMaterial)
                // Any progress at all shows at least a dot, so "just started" is still visible.
                Capsule().fill(.tint)
                    .frame(width: clamped > 0 ? max(geo.size.height, geo.size.width * clamped) : 0)
            }
        }
        .frame(height: 4)
    }
}

/// Opens the detail screen, or for podcast episode cards, plays the episode straight away.
/// Long-press for quick actions.
struct ItemLink: View {
    @Environment(PlayerManager.self) private var player
    let item: LibraryItem

    var body: some View {
        Group {
            if let episode = item.recentEpisode {
                Button {
                    Task { await player.play(itemId: item.id, episodeId: episode.id) }
                } label: { ItemCard(item: item) }
            } else {
                NavigationLink(value: Route.item(item.id)) { ItemCard(item: item) }
            }
        }
        .buttonStyle(.plain)
        .contextMenu {
            ItemMenuItems(itemId: item.id, episodeId: item.recentEpisode?.id, isPodcast: item.isPodcast,
                          inSeries: !(item.media.metadata.seriesName ?? "").isEmpty || !(item.media.metadata.series?.items.isEmpty ?? true),
                          ebookFormat: item.media.ebookKind, hasAudio: item.isPodcast || item.media.hasAudio)
        }
    }
}

/// Shared quick actions for long-press menus and the player's "…" menu.
struct ItemMenuItems: View {
    @Environment(PlayerManager.self) private var player
    @Environment(AppModel.self) private var model
    @Environment(DownloadManager.self) private var downloads
    @Environment(Router.self) private var router

    let itemId: String
    var episodeId: String?
    let isPodcast: Bool
    /// Whether to offer "View Series".
    var inSeries = false
    /// In the Now Playing sheet: close it before navigating, and skip the Play button.
    var fromPlayer = false
    /// The book's ebook format, when known, for "Read".
    var ebookFormat: String? = nil
    /// False for a book that's only an ebook: no Play or Download.
    var hasAudio = true

    var body: some View {
        let isCurrent = player.isCurrent(itemId: itemId, episodeId: episodeId)
        let progress = model.progress(itemId: itemId, episodeId: episodeId)
        let download = downloads.record(itemId: itemId, episodeId: episodeId)

        if let ebookFormat, EbookStore.readableFormats.contains(ebookFormat), !isPodcast {
            Button { model.readingItemId = itemId } label: {
                Label("Read \(ebookFormat.uppercased())", systemImage: "book")
            }
        }

        if !fromPlayer && hasAudio {
            Button {
                if isCurrent { player.togglePlayPause() } else { Task { await player.play(itemId: itemId, episodeId: episodeId) } }
            } label: {
                if isCurrent && player.isPlaying {
                    Label("Pause", systemImage: "pause.fill")
                } else {
                    Label(isCurrent || (progress?.currentTime ?? 0) > 0 ? "Resume" : "Play", systemImage: "play.fill")
                }
            }
        }

        Section {
            Button { navigate(.item(itemId)) } label: {
                Label(isPodcast ? "View Podcast" : "View Book", systemImage: isPodcast ? "mic" : "book")
            }
            if !isPodcast {
                Button { navigate(.authorsOf(itemId: itemId)) } label: {
                    Label("View Author", systemImage: "person")
                }
            }
            if inSeries {
                Button { navigate(.seriesOf(itemId: itemId)) } label: {
                    Label("View Series", systemImage: "books.vertical")
                }
            }
            if canAddToPlaylist {
                AddToPlaylistMenu(item: PlaylistItemRef(libraryItemId: itemId, episodeId: episodeId))
            }
            if !isPodcast, model.mayUpdate {
                AddToCollectionMenu(bookId: itemId)
            }
        }

        Section {
            if (isPodcast && episodeId == nil) || !hasAudio {
                EmptyView() // whole shows aren't downloadable (episodes are), nor are ebook-only books
            } else if let download, download.isComplete {
                Button(role: .destructive) {
                    Task { await downloads.cancelOrRemove(itemId: itemId, episodeId: episodeId) }
                } label: { Label("Remove Download", systemImage: "trash") }
            } else if download?.state == .downloading {
                Button(role: .destructive) {
                    Task { await downloads.cancelOrRemove(itemId: itemId, episodeId: episodeId) }
                } label: { Label("Cancel Download", systemImage: "xmark.circle") }
            } else {
                Button {
                    Task {
                        do { try await downloads.download(itemId: itemId, episodeId: episodeId) }
                        catch { player.errorMessage = "Couldn't start the download: \(error.localizedDescription)" }
                    }
                } label: { Label("Download", systemImage: "arrow.down.circle") }
            }

            if let ebookFormat, EbookStore.readableFormats.contains(ebookFormat), !isPodcast {
                let ebooks = EbookStore.shared
                if ebooks.isSaved(itemId: itemId) {
                    Button(role: .destructive) { ebooks.remove(itemId: itemId) } label: {
                        Label(hasAudio ? "Remove E-book Download" : "Remove Download", systemImage: "trash")
                    }
                } else if !ebooks.saving.contains(itemId) {
                    Button {
                        Task {
                            do { try await ebooks.download(itemId: itemId) }
                            catch { player.errorMessage = "Couldn't download the e-book: \(error.localizedDescription)" }
                        }
                    } label: { Label(hasAudio ? "Download E-book" : "Download", systemImage: "arrow.down.circle") }
                }
            }

            if !(isPodcast && episodeId == nil) {
                let finished = progress?.isFinished == true
                Button {
                    Task { try? await model.setFinished(itemId: itemId, episodeId: episodeId, finished: !finished) }
                } label: {
                    Label(finished ? "Mark as Not Finished" : "Mark as Finished",
                          systemImage: finished ? "arrow.uturn.backward.circle" : "checkmark.circle")
                }
                // Offered for the loaded book too: the player only saves (and so un-hides it) once
                // you play or move in it again.
                if let progress, !progress.isFinished, progress.currentTime > 0,
                   !model.isHiddenFromContinueListening(itemId: itemId, episodeId: episodeId) {
                    Button {
                        Task {
                            do { try await model.hideFromContinueListening(itemId: itemId, episodeId: episodeId) }
                            catch { player.errorMessage = "Couldn't hide it from Continue Listening: \(error.localizedDescription)" }
                        }
                    } label: {
                        Label("Hide from Continue Listening", systemImage: "eye.slash")
                    }
                }
                if progress != nil && !isCurrent {
                    Button(role: .destructive) {
                        Task { try? await model.resetProgress(itemId: itemId, episodeId: episodeId) }
                    } label: {
                        Label("Reset Progress", systemImage: "arrow.counterclockwise")
                    }
                }
            }
        }
    }

    /// Playlists hold books in a book library and episodes in a podcast library, not whole podcasts.
    private var canAddToPlaylist: Bool {
        guard let library = model.selectedLibrary else { return false }
        return library.isPodcastLibrary ? (isPodcast && episodeId != nil) : !isPodcast
    }

    private func navigate(_ route: Route) {
        if fromPlayer { router.showFromPlayer(route) } else { router.push(route) }
    }
}

// MARK: - Mini player

struct MiniPlayer: View {
    @Environment(PlayerManager.self) private var player
    @Environment(AppModel.self) private var model

    var body: some View {
        if let current = player.current {
            VStack(spacing: 0) {
                HStack(spacing: 12) {
                    CoverView(itemId: current.itemId, cornerRadius: 6)
                        .frame(width: 44, height: 44)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(player.title).font(.subheadline.weight(.semibold)).lineLimit(1)
                        Text(player.currentChapter?.title ?? player.author)
                            .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    }
                    Spacer(minLength: 0)
                    Button { player.skipBackward() } label: {
                        Image(systemName: "gobackward.\(Int(PlayerManager.skipBackwardInterval))")
                            .font(.title3)
                    }
                    Button { player.togglePlayPause() } label: {
                        Group {
                            if player.isBuffering || player.isLoading {
                                ProgressView()
                            } else {
                                Image(systemName: player.isPlaying ? "pause.fill" : "play.fill")
                            }
                        }
                        .font(.title2)
                        .frame(width: 36, height: 36)
                    }
                }
                .buttonStyle(.plain)
                .padding(.horizontal, 12)
                .padding(.vertical, 8)

                ProgressBar(value: player.duration > 0 ? player.currentTime / player.duration : 0)
                    .frame(height: 2)
                    .clipShape(Rectangle())
            }
            .background(.regularMaterial)
            .contentShape(Rectangle())
            .onTapGesture { model.isNowPlayingPresented = true }
            .contextMenu {
                ItemMenuItems(itemId: current.itemId, episodeId: current.episodeId,
                              isPodcast: current.episodeId != nil, inSeries: !player.currentSeries.isEmpty)
            }
            .transition(.move(edge: .bottom).combined(with: .opacity))
        } else if player.isLoading {
            HStack { ProgressView(); Text("Starting…").foregroundStyle(.secondary) }
                .frame(maxWidth: .infinity).padding().background(.regularMaterial)
        }
    }
}

extension View {
    func withMiniPlayer() -> some View {
        safeAreaInset(edge: .bottom, spacing: 0) { MiniPlayer() }
    }

    /// Shows the player's error message as an alert.
    func playerErrorAlert(_ player: PlayerManager) -> some View {
        alert("Playback problem", isPresented: Binding(
            get: { player.errorMessage != nil },
            set: { if !$0 { player.errorMessage = nil } }
        )) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(player.errorMessage ?? "")
        }
    }
}

// MARK: - Download button

/// Download / progress / remove control. `compact` shows just an icon (for episode rows).
struct DownloadButton: View {
    @Environment(DownloadManager.self) private var downloads
    @Environment(NetworkMonitor.self) private var network
    let itemId: String
    var episodeId: String? = nil
    var compact = false

    @State private var confirmRemove = false
    @State private var errorText: String?

    var body: some View {
        let record = downloads.record(itemId: itemId, episodeId: episodeId)
        let progress = downloads.progress[MediaProgress.key(itemId, episodeId)] ?? 0
        let waitingForWiFi = record?.state == .downloading && !downloads.allowCellular && network.isExpensive

        Button {
            switch record?.state {
            case .completed?, .downloading?: confirmRemove = true
            case .failed?: downloads.retry(itemId: itemId, episodeId: episodeId)
            case nil: start()
            }
        } label: {
            if compact {
                compactLabel(record?.state, progress: progress)
            } else {
                fullLabel(record, progress: progress, waitingForWiFi: waitingForWiFi)
            }
        }
        .buttonStyle(.plain)
        .confirmationDialog(record?.state == .completed ? "Remove this download from your \(Device.kind)?" : "Cancel this download?",
                            isPresented: $confirmRemove, titleVisibility: .visible) {
            Button(record?.state == .completed ? "Remove Download" : "Cancel Download", role: .destructive) {
                Task { await downloads.cancelOrRemove(itemId: itemId, episodeId: episodeId) }
            }
        }
        .alert("Couldn't download", isPresented: Binding(get: { errorText != nil }, set: { if !$0 { errorText = nil } })) {
            Button("OK", role: .cancel) {}
        } message: { Text(errorText ?? "") }
    }

    private func start() {
        Task {
            do { try await downloads.download(itemId: itemId, episodeId: episodeId) }
            catch { errorText = error.localizedDescription }
        }
    }

    @ViewBuilder
    private func fullLabel(_ record: DownloadRecord?, progress: Double, waitingForWiFi: Bool) -> some View {
        Group {
            switch record?.state {
            case .completed?:
                Label("Downloaded · \(ByteCountFormatter.string(fromByteCount: record?.bytes ?? 0, countStyle: .file))",
                      systemImage: "checkmark.circle.fill")
            case .downloading?:
                HStack(spacing: 8) {
                    ProgressRing(value: progress).frame(width: 18, height: 18)
                    Text(waitingForWiFi ? "Waiting for Wi-Fi…" : "Downloading \(Int(progress * 100))%")
                        .monospacedDigit()
                }
            case .failed?:
                Label("Download failed · Tap to retry", systemImage: "exclamationmark.arrow.circlepath")
                    .foregroundStyle(.red)
            case nil:
                Label("Download for Offline", systemImage: "arrow.down.circle")
            }
        }
        .font(.subheadline.weight(.medium))
        .foregroundStyle(.tint)
        .frame(maxWidth: .infinity)
        .padding(.vertical, 10)
        .background(.tint.opacity(0.12), in: RoundedRectangle(cornerRadius: 12, style: .continuous))
    }

    @ViewBuilder
    private func compactLabel(_ state: DownloadRecord.State?, progress: Double) -> some View {
        Group {
            switch state {
            case .completed?: Image(systemName: "arrow.down.circle.fill")
            case .downloading?: ProgressRing(value: progress).padding(4)
            case .failed?: Image(systemName: "exclamationmark.circle").foregroundStyle(.red)
            case nil: Image(systemName: "arrow.down.circle")
            }
        }
        .font(.system(size: 24))
        .foregroundStyle(.tint)
        .frame(width: 32, height: 32)
    }
}

struct ProgressRing: View {
    let value: Double
    var body: some View {
        ZStack {
            Circle().stroke(.tint.opacity(0.25), lineWidth: 3)
            Circle().trim(from: 0, to: max(0.02, min(1, value)))
                .stroke(.tint, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                .rotationEffect(.degrees(-90))
        }
    }
}

/// Download for a book that's only an ebook: saves it on the device to read offline, or removes it.
/// (Opening a book saves it too.)
struct EbookDownloadButton: View {
    let itemId: String
    @State private var confirmRemove = false
    @State private var errorText: String?

    var body: some View {
        let ebooks = EbookStore.shared
        let entry = ebooks.saved[itemId]
        Button {
            if entry != nil {
                confirmRemove = true
            } else {
                Task {
                    do { try await ebooks.download(itemId: itemId) }
                    catch { errorText = error.localizedDescription }
                }
            }
        } label: {
            Group {
                if let entry {
                    Label("Downloaded · \(ByteCountFormatter.string(fromByteCount: entry.bytes, countStyle: .file))",
                          systemImage: "checkmark.circle.fill")
                } else if ebooks.saving.contains(itemId) {
                    HStack(spacing: 8) {
                        ProgressView().controlSize(.small)
                        Text("Downloading…")
                    }
                } else {
                    Label("Download for Offline", systemImage: "arrow.down.circle")
                }
            }
            .font(.subheadline.weight(.medium))
            .foregroundStyle(.tint)
            .frame(maxWidth: .infinity)
            .padding(.vertical, 10)
            .background(.tint.opacity(0.12), in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        }
        .buttonStyle(.plain)
        .disabled(ebooks.saving.contains(itemId))
        .confirmationDialog("Remove this book from your \(Device.kind)?", isPresented: $confirmRemove, titleVisibility: .visible) {
            Button("Remove Download", role: .destructive) { ebooks.remove(itemId: itemId) }
        } message: {
            Text("Your place in it is kept.")
        }
        .alert("Couldn't download", isPresented: Binding(get: { errorText != nil }, set: { if !$0 { errorText = nil } })) {
            Button("OK", role: .cancel) {}
        } message: { Text(errorText ?? "") }
    }
}
