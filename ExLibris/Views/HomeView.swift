import SwiftUI

struct HomeView: View {
    @Environment(AppModel.self) private var model
    @Environment(NetworkMonitor.self) private var network
    @Environment(DownloadManager.self) private var downloads
    @State private var shelves: [HomeShelf] = []
    @State private var isLoading = false
    @State private var error: String?

    var body: some View {
        let visible = shelves.filter { !$0.items.isEmpty }
        let hasDownloads = !downloads.completed.isEmpty || !EbookStore.shared.saved.isEmpty
        let serverFailed = error != nil && visible.isEmpty
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 28) {
                if !network.isOnline {
                    OfflineBanner(message: hasDownloads
                                  ? "Your downloaded titles are below and work without a connection."
                                  : "Nothing is downloaded yet. Download titles to listen or read without a connection.")
                } else if serverFailed && hasDownloads {
                    OfflineBanner(title: "Can't reach your server",
                                  message: "Your downloaded titles are below and work without it.")
                }
                // Downloads come first whenever the server's shelves aren't here: offline, still
                // connecting, or the server failing. They always play.
                if !network.isOnline || visible.isEmpty {
                    DownloadedShelf()
                }
                ForEach(visible) { shelf in
                    ShelfRow(shelf: shelf)
                }
                if visible.isEmpty && !hasDownloads && !isLoading && network.isOnline && model.selectedLibrary != nil {
                    ContentUnavailableView(
                        error == nil ? "Nothing here yet" : "Couldn't load your library",
                        systemImage: error == nil ? "books.vertical" : "wifi.exclamationmark",
                        description: Text(error ?? "Start listening to something from the Library tab.")
                    )
                    .padding(.top, 60)
                }
            }
            .padding(.vertical)
        }
        .overlay {
            // Still connecting with nothing to show yet.
            if visible.isEmpty && !hasDownloads && network.isOnline && error == nil
                && (isLoading || model.selectedLibrary == nil) {
                ProgressView()
            }
        }
        .navigationTitle(model.selectedLibrary?.name ?? "Home")
        .routeDestinations()
        .toolbar { LibraryPicker() }
        .refreshable { await load() }
        .task(id: model.selectedLibrary?.id) { await load() }
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisPlayerSessionChanged)) { _ in
            Task { await load() }
        }
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisProgressChanged)) { _ in
            Task { await load() }
        }
        .onReceive(NotificationCenter.default.publisher(for: .exLibrisNetworkRestored)) { _ in
            Task { await load() }
        }
    }

    private func load() async {
        guard let library = model.selectedLibrary else { return }
        // Show the shelves from last time straight away; the server's answer replaces them.
        if shelves.isEmpty, let saved = APIClient.shared.cachedPersonalized(libraryId: library.id) {
            shelves = saved
        }
        isLoading = true
        defer { isLoading = false }
        do {
            shelves = try await APIClient.shared.personalized(libraryId: library.id)
            error = nil
        } catch {
            if shelves.isEmpty { self.error = error.localizedDescription }
        }
    }
}

private struct ShelfRow: View {
    let shelf: HomeShelf

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(shelf.label).font(.title3.bold()).padding(.horizontal)
            ScrollView(.horizontal, showsIndicators: false) {
                LazyHStack(alignment: .top, spacing: 14) {
                    ForEach(shelf.items) { item in
                        ItemLink(item: item).frame(width: 140)
                    }
                }
                .padding(.horizontal)
            }
        }
    }
}

struct LibraryPicker: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        if model.libraries.count > 1 {
            Menu {
                ForEach(model.libraries) { library in
                    Button {
                        model.selectLibrary(library.id)
                    } label: {
                        if library.id == model.selectedLibrary?.id {
                            Label(library.name, systemImage: "checkmark")
                        } else {
                            Text(library.name)
                        }
                    }
                }
            } label: {
                Image(systemName: "square.stack")
            }
        }
    }
}

/// Shown on screens that need the server when there's no connection.
struct OfflineBanner: View {
    var title = "You're offline"
    var message = "Downloaded titles still play. They're on Home."

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: "wifi.slash").font(.title3)
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.subheadline.weight(.semibold))
                Text(message).font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
        }
        .padding()
        .background(.quaternary.opacity(0.6), in: RoundedRectangle(cornerRadius: 14, style: .continuous))
        .padding(.horizontal)
    }
}

/// Downloaded titles and saved e-books as a Home row, so they're one tap away with no connection.
private struct DownloadedShelf: View {
    @Environment(DownloadManager.self) private var downloads
    @Environment(PlayerManager.self) private var player
    @Environment(AppModel.self) private var model

    var body: some View {
        // A book saved both ways is shown once, as the audio download.
        let ebooks = EbookStore.shared.savedList.filter { !downloads.hasAnyDownload(itemId: $0.itemId) }
        if !downloads.completed.isEmpty || !ebooks.isEmpty {
            VStack(alignment: .leading, spacing: 10) {
                Text("Downloaded").font(.title3.bold()).padding(.horizontal)
                ScrollView(.horizontal, showsIndicators: false) {
                    LazyHStack(alignment: .top, spacing: 14) {
                        ForEach(downloads.completed) { record in
                            Button {
                                Task { await player.play(itemId: record.itemId, episodeId: record.episodeId) }
                            } label: {
                                VStack(alignment: .leading, spacing: 6) {
                                    CoverView(itemId: record.itemId)
                                        .overlay(alignment: .topTrailing) {
                                            Image(systemName: "checkmark.circle.fill")
                                                .symbolRenderingMode(.palette)
                                                .foregroundStyle(.white, Color.accentColor)
                                                .font(.title3).padding(6)
                                        }
                                    Text(record.title).font(.subheadline.weight(.semibold)).lineLimit(2)
                                    Text(record.podcastTitle ?? record.author ?? " ")
                                        .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                                }
                            }
                            .buttonStyle(.plain)
                            .frame(width: 140)
                            .contextMenu {
                                ItemMenuItems(itemId: record.itemId, episodeId: record.episodeId,
                                              isPodcast: record.episodeId != nil, inSeries: !(record.series?.isEmpty ?? true))
                            }
                        }
                        ForEach(ebooks) { book in
                            Button {
                                model.readingItemId = book.itemId
                            } label: {
                                VStack(alignment: .leading, spacing: 6) {
                                    CoverView(itemId: book.itemId)
                                        .overlay(alignment: .topTrailing) {
                                            Image(systemName: "checkmark.circle.fill")
                                                .symbolRenderingMode(.palette)
                                                .foregroundStyle(.white, Color.accentColor)
                                                .font(.title3).padding(6)
                                        }
                                    Text(book.title.isEmpty ? "E-book" : book.title).font(.subheadline.weight(.semibold)).lineLimit(2)
                                    Text(book.author ?? " ").font(.caption).foregroundStyle(.secondary).lineLimit(1)
                                }
                            }
                            .buttonStyle(.plain)
                            .frame(width: 140)
                            .contextMenu {
                                ItemMenuItems(itemId: book.itemId, isPodcast: false, ebookFormat: book.format, hasAudio: book.hasAudio ?? false)
                            }
                        }
                    }
                    .padding(.horizontal)
                }
            }
        }
    }
}
