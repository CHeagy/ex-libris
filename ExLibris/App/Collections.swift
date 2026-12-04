import Foundation
import Observation
import SwiftUI

/// The selected library's collections, shared by the Lists screen and the "Add to Collection" menu.
/// Making and changing collections needs the account's "update" permission, and deleting one its
/// "delete" permission, as the server checks.
/// Unlike a playlist, a collection stays when its last book is taken out.
@MainActor
@Observable
final class CollectionsModel {
    static let shared = CollectionsModel()

    private(set) var collections: [BookCollection] = []
    private(set) var loaded = false
    private(set) var error: String?
    /// Set to ask for a name for a new collection that starts with this book.
    var pendingNewCollectionBookId: String?

    @ObservationIgnored private var libraryId: String?

    var canEdit: Bool { AppModel.shared.mayUpdate }
    var canDelete: Bool { AppModel.shared.mayDelete }

    func load() async {
        let model = AppModel.shared
        guard model.isSignedIn, let library = model.selectedLibrary, !library.isPodcastLibrary else {
            collections = []
            loaded = true
            return
        }
        if library.id != libraryId {
            collections = []
            loaded = false
            libraryId = library.id
        }
        do {
            let list = try await APIClient.shared.collections(libraryId: library.id)
            guard libraryId == library.id else { return }
            collections = list
            error = nil
        } catch {
            if collections.isEmpty { self.error = error.localizedDescription }
        }
        loaded = true
    }

    func contains(_ collection: BookCollection, bookId: String) -> Bool {
        collection.bookList.contains { $0.id == bookId }
    }

    /// Adds the book, or takes it out if it's already there.
    func toggle(_ collection: BookCollection, bookId: String) async {
        do {
            if contains(collection, bookId: bookId) {
                try await APIClient.shared.removeFromCollection(collection.id, bookId: bookId)
            } else {
                try await APIClient.shared.addToCollection(collection.id, bookId: bookId)
            }
        } catch {
            PlayerManager.shared.errorMessage = "Couldn't change the collection: \(error.localizedDescription)"
        }
        await load()
    }

    func remove(bookId: String, from collectionId: String) async {
        do { try await APIClient.shared.removeFromCollection(collectionId, bookId: bookId) }
        catch { PlayerManager.shared.errorMessage = "Couldn't change the collection: \(error.localizedDescription)" }
        await load()
    }

    func create(named name: String, with bookId: String) async {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty, let library = AppModel.shared.selectedLibrary else { return }
        do { try await APIClient.shared.createCollection(libraryId: library.id, name: name, firstBookId: bookId) }
        catch { PlayerManager.shared.errorMessage = "Couldn't make the collection: \(error.localizedDescription)" }
        await load()
    }

    func update(_ id: String, name: String, description: String) async {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        do {
            try await APIClient.shared.updateCollection(id, name: name,
                                                        description: description.trimmingCharacters(in: .whitespacesAndNewlines))
        } catch {
            PlayerManager.shared.errorMessage = "Couldn't change the collection: \(error.localizedDescription)"
        }
        await load()
    }

    /// `bookIds` is the whole collection in its new order.
    func reorder(_ id: String, bookIds: [String]) async {
        do { try await APIClient.shared.reorderCollection(id, bookIds: bookIds) }
        catch { PlayerManager.shared.errorMessage = "Couldn't reorder the collection: \(error.localizedDescription)" }
        await load()
    }

    func delete(_ id: String) async {
        do { try await APIClient.shared.deleteCollection(id) }
        catch { PlayerManager.shared.errorMessage = "Couldn't delete the collection: \(error.localizedDescription)" }
        await load()
    }

    func reset() {
        collections = []
        loaded = false
        libraryId = nil
    }
}

/// "Add to Collection" in a book's menu: each collection with a checkmark if the book is in it
/// (choose it again to take the book out), and New Collection.
struct AddToCollectionMenu: View {
    @Environment(CollectionsModel.self) private var collections
    let bookId: String

    var body: some View {
        Menu {
            ForEach(collections.collections) { collection in
                Button {
                    Task { await collections.toggle(collection, bookId: bookId) }
                } label: {
                    if collections.contains(collection, bookId: bookId) {
                        Label(collection.name, systemImage: "checkmark")
                    } else {
                        Text(collection.name)
                    }
                }
            }
            if !collections.collections.isEmpty { Divider() }
            Button {
                collections.pendingNewCollectionBookId = bookId
            } label: {
                Label("New Collection…", systemImage: "plus")
            }
        } label: {
            Label("Add to Collection", systemImage: "rectangle.stack.badge.plus")
        }
        .task { if !collections.loaded { await collections.load() } }
    }
}

extension View {
    /// Asks for the name of a new collection. Attach once near the top of each window.
    func newCollectionPrompt() -> some View {
        modifier(NewCollectionPrompt())
    }
}

private struct NewCollectionPrompt: ViewModifier {
    @Environment(CollectionsModel.self) private var collections
    @State private var name = ""

    func body(content: Content) -> some View {
        content.alert("New Collection", isPresented: Binding(
            get: { collections.pendingNewCollectionBookId != nil },
            set: { if !$0 { collections.pendingNewCollectionBookId = nil } }
        )) {
            TextField("Name", text: $name)
            Button("Cancel", role: .cancel) { name = "" }
            Button("Create") {
                if let bookId = collections.pendingNewCollectionBookId {
                    let chosen = name
                    Task { await collections.create(named: chosen, with: bookId) }
                }
                name = ""
            }
        } message: {
            Text("Everyone who can see this library will see the collection.")
        }
    }
}
