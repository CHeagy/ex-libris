import SwiftUI

/// The books of a series, in reading order.
struct SeriesView: View {
    let seriesId: String
    let libraryId: String

    @State private var books: [LibraryItem]?
    @State private var error: String?

    private var seriesName: String {
        books?.lazy.compactMap { $0.media.metadata.series?.items.first { $0.id == seriesId }?.name }.first ?? "Series"
    }

    var body: some View {
        Group {
            if let books {
                List {
                    Section {
                        ForEach(books) { book in
                            SeriesBookRow(book: book, seriesId: seriesId)
                        }
                    } header: {
                        Text(books.count == 1 ? "1 book" : "\(books.count) books")
                    }
                }
                .listStyle(.insetGrouped)
            } else if let error {
                ContentUnavailableView("Couldn't load series", systemImage: "exclamationmark.triangle", description: Text(error))
            } else {
                ProgressView()
            }
        }
        .navigationTitle(seriesName)
        .navigationBarTitleDisplayMode(.inline)
        .task {
            do { books = try await APIClient.shared.seriesBooks(libraryId: libraryId, seriesId: seriesId) }
            catch { self.error = error.localizedDescription }
        }
    }
}

private struct SeriesBookRow: View {
    @Environment(AppModel.self) private var model
    @Environment(DownloadManager.self) private var downloads
    @Environment(Router.self) private var router
    let book: LibraryItem
    let seriesId: String

    var body: some View {
        let progress = model.progress(itemId: book.id)
        let sequence = book.media.metadata.series?.items.first { $0.id == seriesId }?.sequence

        Button { router.push(.item(book.id)) } label: {
            HStack(spacing: 12) {
                CoverView(itemId: book.id, cornerRadius: 6).frame(width: 56, height: 56)
                VStack(alignment: .leading, spacing: 3) {
                    if let sequence, !sequence.isEmpty {
                        Text("Book \(sequence)").font(.caption.weight(.semibold)).foregroundStyle(.tint)
                    }
                    Text(book.title).font(.subheadline.weight(.semibold)).lineLimit(2)
                    HStack(spacing: 6) {
                        if progress?.isFinished == true {
                            Text("Finished").foregroundStyle(.green)
                        } else if let progress, progress.currentTime > 0, let d = book.media.duration {
                            Text("\(max(0, d - progress.currentTime).shortDuration) left")
                        } else if let d = book.media.duration {
                            Text(d.shortDuration)
                        }
                        if downloads.isDownloaded(itemId: book.id) {
                            Image(systemName: "checkmark.circle.fill").foregroundStyle(.tint)
                                .accessibilityLabel("Downloaded")
                        }
                    }
                    .font(.caption).foregroundStyle(.secondary)
                }
                Spacer(minLength: 0)
                Image(systemName: "chevron.right").font(.caption).foregroundStyle(.tertiary)
            }
        }
        .buttonStyle(.plain)
        .contextMenu {
            ItemMenuItems(itemId: book.id, isPodcast: false, inSeries: false)
        }
    }
}

/// Opens a book's series directly, or lets you pick when it belongs to several.
struct SeriesOfItemView: View {
    let itemId: String
    @State private var item: LibraryItem?
    @State private var error: String?

    var body: some View {
        Group {
            if let item, let libraryId = item.libraryId {
                let series = item.media.metadata.series?.items ?? []
                if series.count == 1, let only = series.first {
                    SeriesView(seriesId: only.id, libraryId: libraryId)
                } else if series.isEmpty {
                    ContentUnavailableView("Not part of a series", systemImage: "books.vertical")
                } else {
                    List(series) { s in
                        NavigationLink(value: Route.series(id: s.id, libraryId: libraryId)) {
                            Text(s.name)
                        }
                    }
                    .navigationTitle("Series")
                }
            } else if let error {
                ContentUnavailableView("Couldn't load", systemImage: "exclamationmark.triangle", description: Text(error))
            } else {
                ProgressView()
            }
        }
        .task {
            do { item = try await APIClient.shared.item(itemId) }
            catch { self.error = error.localizedDescription }
        }
    }
}
