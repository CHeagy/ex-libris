import Foundation
import Observation
import SwiftUI

/// Your playlists in the selected library, shared by the Lists screen, playlist pages and the
/// "Add to Playlist" menu. Playlists are your own (unlike collections), so any account can edit them.
/// In a book library they hold books; in a podcast library, episodes.
@MainActor
@Observable
final class PlaylistsModel {
    static let shared = PlaylistsModel()

    private(set) var playlists: [Playlist] = []
    private(set) var loaded = false
    private(set) var error: String?
    /// Set to ask for a name for a new playlist that starts with this item.
    var pendingNewPlaylistItem: PlaylistItemRef?

    @ObservationIgnored private var libraryId: String?

    func load() async {
        let model = AppModel.shared
        guard model.isSignedIn, let library = model.selectedLibrary else {
            playlists = []
            loaded = true
            return
        }
        if library.id != libraryId {
            playlists = []
            loaded = false
            error = nil
            libraryId = library.id
        }
        do {
            let list = try await APIClient.shared.playlists(libraryId: library.id)
            guard libraryId == library.id else { return }
            playlists = list
            error = nil
        } catch {
            if playlists.isEmpty { self.error = error.localizedDescription }
        }
        loaded = true
    }

    func contains(_ playlist: Playlist, _ item: PlaylistItemRef) -> Bool {
        playlist.entries.contains { $0.ref == item }
    }

    /// Adds the item, or takes it out if it's already there.
    func toggle(_ playlist: Playlist, _ item: PlaylistItemRef) async {
        if contains(playlist, item) {
            await remove(item, from: playlist.id)
            return
        }
        do { try await APIClient.shared.addToPlaylist(playlist.id, item) }
        catch { report("Couldn't change the playlist", error) }
        await load()
    }

    /// Taking out the last item deletes the playlist (the server does that).
    func remove(_ item: PlaylistItemRef, from playlistId: String) async {
        do { try await APIClient.shared.removeFromPlaylist(playlistId, item) }
        catch { report("Couldn't change the playlist", error) }
        await load()
    }

    func create(named name: String, with item: PlaylistItemRef) async {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty, let library = AppModel.shared.selectedLibrary else { return }
        do { try await APIClient.shared.createPlaylist(libraryId: library.id, name: name, first: item) }
        catch { report("Couldn't make the playlist", error) }
        await load()
    }

    func rename(_ id: String, to name: String) async {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        do { try await APIClient.shared.renamePlaylist(id, to: name) }
        catch { report("Couldn't rename the playlist", error) }
        await load()
    }

    /// `items` is the whole playlist in its new order.
    func reorder(_ id: String, items: [PlaylistItemRef]) async {
        do { try await APIClient.shared.reorderPlaylist(id, items: items) }
        catch { report("Couldn't reorder the playlist", error) }
        await load()
    }

    func delete(_ id: String) async {
        do { try await APIClient.shared.deletePlaylist(id) }
        catch { report("Couldn't delete the playlist", error) }
        await load()
    }

    func reset() {
        playlists = []
        loaded = false
        error = nil
        libraryId = nil
    }

    private func report(_ what: String, _ error: Error) {
        PlayerManager.shared.errorMessage = "\(what): \(error.localizedDescription)"
    }
}

/// "Add to Playlist" in a book's or episode's menu: each playlist with a checkmark if the item is in
/// it (choose it again to take it out), and New Playlist.
struct AddToPlaylistMenu: View {
    @Environment(PlaylistsModel.self) private var playlists
    let item: PlaylistItemRef

    var body: some View {
        Menu {
            ForEach(playlists.playlists) { playlist in
                Button {
                    Task { await playlists.toggle(playlist, item) }
                } label: {
                    if playlists.contains(playlist, item) {
                        Label(playlist.name, systemImage: "checkmark")
                    } else {
                        Text(playlist.name)
                    }
                }
            }
            if !playlists.playlists.isEmpty { Divider() }
            Button {
                playlists.pendingNewPlaylistItem = item
            } label: {
                Label("New Playlist…", systemImage: "plus")
            }
        } label: {
            Label("Add to Playlist", systemImage: "text.badge.plus")
        }
        .task { if !playlists.loaded { await playlists.load() } }
    }
}

extension View {
    /// Asks for the name of a new playlist. Attach once near the top of each window.
    func newPlaylistPrompt() -> some View {
        modifier(NewPlaylistPrompt())
    }
}

private struct NewPlaylistPrompt: ViewModifier {
    @Environment(PlaylistsModel.self) private var playlists
    @State private var name = ""

    func body(content: Content) -> some View {
        content.alert("New Playlist", isPresented: Binding(
            get: { playlists.pendingNewPlaylistItem != nil },
            set: { if !$0 { playlists.pendingNewPlaylistItem = nil } }
        )) {
            TextField("Name", text: $name)
            Button("Cancel", role: .cancel) { name = "" }
            Button("Create") {
                if let item = playlists.pendingNewPlaylistItem {
                    let chosen = name
                    Task { await playlists.create(named: chosen, with: item) }
                }
                name = ""
            }
        } message: {
            Text("Only you can see your playlists.")
        }
    }
}
