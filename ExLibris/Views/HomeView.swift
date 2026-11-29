import SwiftUI

struct HomeView: View {
    @Environment(AppModel.self) private var model
    @Environment(NetworkMonitor.self) private var network
    @Environment(DownloadManager.self) private var downloads
    @State private var shelves: [HomeShelf] = []
    @State private var isLoading = false
    @State private var error: String?

    var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 28) {
                // Offline, what can actually play comes first; the saved shelves follow.
                if !network.isOnline {
                    OfflineBanner(message: downloads.completed.isEmpty
                                  ? "Nothing is downloaded yet. Download titles to listen without a connection."
                                  : "Your downloaded titles are below and play without a connection.")
                    DownloadedShelf()
                }
                ForEach(shelves.filter { !$0.items.isEmpty }) { shelf in
                    ShelfRow(shelf: shelf)
                }
                if shelves.allSatisfy({ $0.items.isEmpty }) && !isLoading && network.isOnline {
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
        .overlay { if isLoading && shelves.isEmpty { ProgressView() } }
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
    }

    private func load() async {
        guard let library = model.selectedLibrary else { return }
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
    var message = "Downloaded titles still play. They're on Home."

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: "wifi.slash").font(.title3)
            VStack(alignment: .leading, spacing: 2) {
                Text("You're offline").font(.subheadline.weight(.semibold))
                Text(message).font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
        }
        .padding()
        .background(.quaternary.opacity(0.6), in: RoundedRectangle(cornerRadius: 14, style: .continuous))
        .padding(.horizontal)
    }
}

/// Downloaded titles as a Home row, so they're one tap away with no connection.
private struct DownloadedShelf: View {
    @Environment(DownloadManager.self) private var downloads
    @Environment(PlayerManager.self) private var player

    var body: some View {
        if !downloads.completed.isEmpty {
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
                    }
                    .padding(.horizontal)
                }
            }
        }
    }
}
