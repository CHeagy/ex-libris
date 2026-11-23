import SwiftUI

/// The player's bookmark button. Click to bookmark the current moment; press and hold
/// (or use the menu on the Mac) to see the book's bookmarks.
struct BookmarkButton: View {
    @Environment(BookmarkStore.self) private var bookmarks
    @Environment(PlayerManager.self) private var player
    let showList: () -> Void

    var body: some View {
        let count = player.current.map { bookmarks.bookmarks(itemId: $0.itemId).count } ?? 0
        Menu {
            Button { bookmarks.addAtCurrentPosition() } label: {
                Label("Add Bookmark", systemImage: "bookmark")
            }
            Button(action: showList) {
                Label(count > 0 ? "Show Bookmarks (\(count))" : "Show Bookmarks", systemImage: "list.bullet")
            }
        } label: {
            Image(systemName: bookmarks.justAdded == nil ? "bookmark" : "bookmark.fill")
                .contentTransition(.symbolEffect(.replace))
        } primaryAction: {
            bookmarks.addAtCurrentPosition()
        }
        .disabled(!BookmarkStore.canBookmarkCurrent)
        .accessibilityLabel("Add Bookmark")
        .help("Add Bookmark")
        .sensoryFeedback(.success, trigger: bookmarks.justAdded?.id) { _, new in new != nil }
    }
}

/// "Bookmarked at 1:23:45" with a button to name it, shown briefly after adding one.
struct BookmarkToast: View {
    let bookmark: Bookmark
    let rename: () -> Void

    var body: some View {
        HStack(spacing: 10) {
            Image(systemName: "bookmark.fill").foregroundStyle(.tint)
            Text("Bookmarked at \(bookmark.time.clock)").font(.subheadline.weight(.medium)).monospacedDigit()
            Button("Rename", action: rename).font(.subheadline.weight(.semibold))
                .buttonStyle(.borderless)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
        .background(.regularMaterial, in: Capsule())
        .shadow(color: .black.opacity(0.15), radius: 8, y: 2)
    }
}

/// One bookmark: its name and time. Swipe or right-click to rename or delete.
struct BookmarkRow: View {
    @Environment(BookmarkStore.self) private var bookmarks
    let bookmark: Bookmark
    var isCurrent = false
    let select: () -> Void
    let rename: () -> Void

    var body: some View {
        Button(action: select) {
            HStack {
                Image(systemName: "bookmark.fill").foregroundStyle(.tint).imageScale(.small)
                Text(bookmark.title.isEmpty ? "Bookmark" : bookmark.title)
                    .fontWeight(isCurrent ? .bold : .regular)
                    .lineLimit(2)
                Spacer()
                Text(bookmark.time.clock).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
            }
            .contentShape(Rectangle())
        }
        .tint(.primary)
        .swipeActions {
            Button(role: .destructive) { bookmarks.delete(bookmark) } label: { Label("Delete", systemImage: "trash") }
            Button(action: rename) { Label("Rename", systemImage: "pencil") }
        }
        .contextMenu {
            Button(action: rename) { Label("Rename…", systemImage: "pencil") }
            Button(role: .destructive) { bookmarks.delete(bookmark) } label: { Label("Delete", systemImage: "trash") }
        }
    }
}

extension View {
    /// Asks for a new name for `bookmark` while it's set.
    func bookmarkRenameAlert(_ bookmark: Binding<Bookmark?>) -> some View {
        modifier(BookmarkRenameAlert(bookmark: bookmark))
    }
}

private struct BookmarkRenameAlert: ViewModifier {
    @Environment(BookmarkStore.self) private var bookmarks
    @Binding var bookmark: Bookmark?
    @State private var title = ""

    func body(content: Content) -> some View {
        content
            .alert("Rename Bookmark", isPresented: Binding(get: { bookmark != nil }, set: { if !$0 { bookmark = nil } })) {
                TextField("Name", text: $title)
                Button("Cancel", role: .cancel) {}
                Button("Save") { if let bookmark { bookmarks.rename(bookmark, to: title) } }
            } message: {
                if let bookmark { Text("At \(bookmark.time.clock)") }
            }
            .onChange(of: bookmark?.id) { _, _ in title = bookmark?.title ?? "" }
    }
}

/// The player's chapters and bookmarks, in one sheet with a switch between them.
struct PlayerListsView: View {
    enum Tab: Hashable { case chapters, bookmarks }

    @Environment(PlayerManager.self) private var player
    @Environment(BookmarkStore.self) private var bookmarks
    @Environment(\.dismiss) private var dismiss
    @State var tab: Tab
    @State private var renaming: Bookmark?

    init(tab: Tab = .chapters) {
        _tab = State(initialValue: tab)
    }

    private var tabs: [Tab] {
        var tabs: [Tab] = []
        if !player.chapters.isEmpty { tabs.append(.chapters) }
        if BookmarkStore.canBookmarkCurrent { tabs.append(.bookmarks) }
        return tabs
    }

    var body: some View {
        let shown = tabs.contains(tab) ? tab : (tabs.first ?? .chapters)
        NavigationStack {
            Group {
                switch shown {
                case .chapters: chapterList
                case .bookmarks: bookmarkList
                }
            }
            .safeAreaInset(edge: .top, spacing: 0) {
                if tabs.count > 1 {
                    Picker("Show", selection: $tab) {
                        Text("Chapters").tag(Tab.chapters)
                        Text("Bookmarks").tag(Tab.bookmarks)
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                    .padding(.horizontal)
                    .padding(.vertical, 8)
                    .background(.bar)
                }
            }
            .navigationTitle(shown == .chapters ? "Chapters" : "Bookmarks")
            .inlineTitle()
            .toolbar {
                ToolbarItem(placement: .confirmationAction) { Button("Done") { dismiss() } }
                if shown == .bookmarks {
                    ToolbarItem(placement: .primaryAction) {
                        Button { bookmarks.addAtCurrentPosition() } label: {
                            Label("Add Bookmark", systemImage: "bookmark.badge.plus" )
                        }
                        .help("Bookmark \(player.currentTime.clock)")
                    }
                }
            }
            .bookmarkRenameAlert($renaming)
        }
        #if os(macOS)
        .frame(width: 420, height: 520)
        #endif
    }

    private var chapterList: some View {
        ScrollViewReader { proxy in
            List(player.chapters) { chapter in
                Button {
                    player.seek(to: chapter.start)
                    dismiss()
                } label: {
                    HStack {
                        Text(chapter.title)
                            .fontWeight(chapter.id == player.currentChapter?.id ? .bold : .regular)
                        Spacer()
                        Text(chapter.start.clock).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                    }
                }
                .tint(.primary)
                .id(chapter.id)
                .listRowBackground(chapter.id == player.currentChapter?.id ? Color.accentColor.opacity(0.15) : nil)
            }
            .onAppear { if let id = player.currentChapter?.id { proxy.scrollTo(id, anchor: .center) } }
        }
    }

    @ViewBuilder
    private var bookmarkList: some View {
        let list = player.current.map { bookmarks.bookmarks(itemId: $0.itemId) } ?? []
        if list.isEmpty {
            ContentUnavailableView {
                Label("No Bookmarks", systemImage: "bookmark")
            } description: {
                Text("Tap the bookmark button while listening to save the moment.")
            } actions: {
                Button("Bookmark \(player.currentTime.clock)") { bookmarks.addAtCurrentPosition() }
                    .buttonStyle(.borderedProminent)
            }
        } else {
            List(list) { bookmark in
                BookmarkRow(bookmark: bookmark, isCurrent: bookmark.id == bookmarks.justAdded?.id) {
                    player.seek(to: bookmark.time)
                    dismiss()
                } rename: {
                    renaming = bookmark
                }
            }
        }
    }
}
