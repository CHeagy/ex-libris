import SwiftUI

struct AuthorView: View {
    let authorId: String

    @State private var author: AuthorDetail?
    @State private var error: String?
    @State private var showFullBio = false

    private let columns = [GridItem(.adaptive(minimum: 150), spacing: 16)]

    var body: some View {
        Group {
            if let author {
                content(author)
            } else if let error {
                ContentUnavailableView("Couldn't load author", systemImage: "person.crop.circle.badge.exclamationmark",
                                       description: Text(error))
            } else {
                ProgressView()
            }
        }
        .navigationTitle(author?.name ?? "")
        .navigationBarTitleDisplayMode(.inline)
        .task {
            do { author = try await APIClient.shared.author(authorId, libraryId: nil) }
            catch { self.error = error.localizedDescription }
        }
    }

    private func content(_ author: AuthorDetail) -> some View {
        let books = (author.libraryItems?.elements ?? []).sorted {
            $0.title.localizedStandardCompare($1.title) == .orderedAscending
        }
        return ScrollView {
            VStack(spacing: 16) {
                AuthorPhoto(authorId: author.id, name: author.name)
                    .frame(width: 140, height: 140)
                    .shadow(color: .black.opacity(0.2), radius: 10, y: 4)
                Text(author.name).font(.title.bold()).multilineTextAlignment(.center)
                Text(books.count == 1 ? "1 book" : "\(books.count) books")
                    .font(.subheadline).foregroundStyle(.secondary)

                if let bio = author.description?.strippingHTML, !bio.isEmpty {
                    Text(bio)
                        .font(.callout)
                        .lineLimit(showFullBio ? nil : 4)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .onTapGesture { withAnimation { showFullBio.toggle() } }
                }

                LazyVGrid(columns: columns, alignment: .leading, spacing: 20) {
                    ForEach(books) { ItemLink(item: $0) }
                }
                .padding(.top, 8)
            }
            .padding()
        }
    }
}

/// Opens a book's author directly, or lets you pick when the book has several.
struct AuthorsOfItemView: View {
    let itemId: String
    @State private var authors: [AuthorRef]?
    @State private var error: String?

    var body: some View {
        Group {
            if let authors {
                if authors.count == 1, let only = authors.first {
                    AuthorView(authorId: only.id)
                } else if authors.isEmpty {
                    ContentUnavailableView("No author listed", systemImage: "person.crop.circle.badge.questionmark")
                } else {
                    List(authors) { author in
                        NavigationLink(value: Route.author(author.id)) {
                            HStack(spacing: 12) {
                                AuthorPhoto(authorId: author.id, name: author.name).frame(width: 44, height: 44)
                                Text(author.name)
                            }
                        }
                    }
                    .navigationTitle("Authors")
                }
            } else if let error {
                ContentUnavailableView("Couldn't load", systemImage: "exclamationmark.triangle", description: Text(error))
            } else {
                ProgressView()
            }
        }
        .task {
            do { authors = try await APIClient.shared.item(itemId).media.metadata.authors?.elements ?? [] }
            catch { self.error = error.localizedDescription }
        }
    }
}
