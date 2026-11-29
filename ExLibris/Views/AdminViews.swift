import SwiftUI

// Server administration, for admin and root accounts. The same screens appear in the
// Mac's Administration window and under Settings → Administration on the iPhone.

enum AdminSection: String, CaseIterable, Identifiable, Hashable {
    case libraries, users, sessions, backups

    var id: String { rawValue }

    var title: String {
        switch self {
        case .libraries: "Libraries"
        case .users: "Users"
        case .sessions: "Listening Sessions"
        case .backups: "Backups"
        }
    }

    var icon: String {
        switch self {
        case .libraries: "books.vertical"
        case .users: "person.2"
        case .sessions: "clock.arrow.circlepath"
        case .backups: "externaldrive"
        }
    }

    @ViewBuilder
    var view: some View {
        switch self {
        case .libraries: AdminLibrariesView()
        case .users: AdminUsersView()
        case .sessions: AdminSessionsView()
        case .backups: AdminBackupsView()
        }
    }
}

/// The iPhone's Administration screen: a list of the four sections.
struct AdminHomeView: View {
    var body: some View {
        List(AdminSection.allCases) { section in
            NavigationLink { section.view } label: { Label(section.title, systemImage: section.icon) }
        }
        .navigationTitle("Administration")
    }
}

extension View {
    /// An explanation under an admin list. The Mac shows it in a bar below the list, because list
    /// section footers there are cut to one line; the iPhone uses the list's own footer instead.
    @ViewBuilder
    func adminNote(_ text: String) -> some View {
        #if os(macOS)
        VStack(spacing: 0) {
            self
            Divider()
            Text(text)
                .font(.footnote).foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 16).padding(.vertical, 10)
                .background(.bar)
        }
        #else
        self
        #endif
    }

    /// Shows `message` as an alert and clears it when dismissed.
    func errorAlert(_ message: Binding<String?>) -> some View {
        alert("Something went wrong", isPresented: Binding(
            get: { message.wrappedValue != nil },
            set: { if !$0 { message.wrappedValue = nil } }
        )) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(message.wrappedValue ?? "")
        }
    }
}

private let relativeFormatter: RelativeDateTimeFormatter = {
    let f = RelativeDateTimeFormatter()
    f.unitsStyle = .short
    return f
}()

private func relative(_ date: Date?) -> String {
    guard let date else { return "never" }
    return relativeFormatter.localizedString(for: date, relativeTo: .now)
}

// MARK: - Libraries

struct AdminLibrariesView: View {
    @Environment(AppModel.self) private var model
    @State private var started: Set<String> = []
    @State private var error: String?

    var body: some View {
        List {
            Section {
                ForEach(model.libraries) { library in
                    HStack {
                        Label(library.name, systemImage: library.isPodcastLibrary ? "mic" : "books.vertical")
                        Spacer()
                        if started.contains(library.id) {
                            Label("Scanning", systemImage: "checkmark.circle.fill")
                                .labelStyle(.titleAndIcon)
                                .font(.callout).foregroundStyle(.secondary)
                        }
                        Menu("Scan") {
                            Button("Force Re-scan") { Task { await scan(library, force: true) } }
                        } primaryAction: {
                            Task { await scan(library, force: false) }
                        }
                        .fixedSize()
                    }
                }
            } footer: {
                #if os(iOS)
                Text("Scan looks for new, changed and removed files. New books show up once the server finishes, usually within a few minutes. Force Re-scan re-reads every book's details, which is slower.")
                #endif
            }
        }
        .navigationTitle("Libraries")
        .adminNote("Scan looks for new, changed and removed files. New books show up once the server finishes, usually within a few minutes. Force Re-scan re-reads every book's details, which is slower.")
        .errorAlert($error)
    }

    private func scan(_ library: Library, force: Bool) async {
        do {
            try await APIClient.shared.scanLibrary(library.id, force: force)
            started.insert(library.id)
            try? await Task.sleep(for: .seconds(8))
            started.remove(library.id)
            NotificationCenter.default.post(name: .exLibrisProgressChanged, object: nil) // refreshes Home
        } catch {
            self.error = error.localizedDescription
        }
    }
}

// MARK: - Users

struct AdminUsersView: View {
    @State private var users: [AdminUser] = []
    @State private var isLoading = false
    @State private var error: String?
    @State private var editing: AdminUser?
    @State private var creating = false

    var body: some View {
        List(users) { user in
            Button { editing = user } label: { UserRow(user: user) }
                .buttonStyle(.plain)
        }
        .overlay { if isLoading && users.isEmpty { ProgressView() } }
        .navigationTitle("Users")
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Button { creating = true } label: { Label("Add User", systemImage: "plus") }
            }
        }
        .sheet(item: $editing, onDismiss: { Task { await load() } }) { UserEditorView(user: $0) }
        .sheet(isPresented: $creating, onDismiss: { Task { await load() } }) { UserEditorView(user: nil) }
        .refreshable { await load() }
        .task { await load() }
        .errorAlert($error)
    }

    private func load() async {
        isLoading = true
        defer { isLoading = false }
        do {
            users = try await APIClient.shared.users()
                .sorted { ($0.isRoot ? 0 : 1, $0.username.lowercased()) < ($1.isRoot ? 0 : 1, $1.username.lowercased()) }
        } catch {
            self.error = error.localizedDescription
        }
    }
}

private struct UserRow: View {
    let user: AdminUser

    var body: some View {
        HStack(spacing: 12) {
            AccountAvatar(name: user.username, size: 34)
                .opacity(user.isActive ? 1 : 0.4)
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 6) {
                    Text(user.username).font(.body.weight(.medium))
                    Text(AdminUser.typeLabel(user.type))
                        .font(.caption2.weight(.semibold))
                        .padding(.horizontal, 6).padding(.vertical, 2)
                        .background(.quaternary, in: Capsule())
                    if !user.isActive {
                        Text("Disabled").font(.caption2.weight(.semibold)).foregroundStyle(.red)
                    }
                }
                Text("Last seen \(relative(user.lastSeenDate))")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
            Image(systemName: "chevron.right").font(.caption.weight(.semibold)).foregroundStyle(.tertiary)
        }
        .contentShape(Rectangle())
        .padding(.vertical, 2)
    }
}

/// Creates a user (`user == nil`) or edits one.
struct UserEditorView: View {
    let user: AdminUser?
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss

    @State private var username = ""
    @State private var password = ""
    @State private var type = "user"
    @State private var isActive = true
    @State private var canDownload = true
    @State private var canUpdate = false
    @State private var canDelete = false
    @State private var canUpload = false
    @State private var explicitContent = false
    @State private var isWorking = false
    @State private var error: String?
    @State private var confirmDelete = false

    private var isNew: Bool { user == nil }
    private var isRoot: Bool { user?.isRoot == true }
    private var isSelf: Bool { user?.username == model.username }

    var body: some View {
        NavigationStack {
            Form {
                Section("Account") {
                    TextField("Username", text: $username)
                        .autocorrectionDisabled()
                        #if os(iOS)
                        .textInputAutocapitalization(.never)
                        #endif
                    if isRoot {
                        LabeledContent("Account type", value: "Root")
                    } else {
                        Picker("Account type", selection: $type) {
                            Text("User").tag("user")
                            Text("Admin").tag("admin")
                            Text("Guest").tag("guest")
                        }
                        .onChange(of: type) { _, new in if isNew { applyDefaults(for: new) } }
                    }
                    if !isRoot && !isSelf {
                        Toggle("Account enabled", isOn: $isActive)
                    }
                }

                Section {
                    SecureField(isNew ? "Password" : "New password", text: $password)
                        #if os(iOS)
                        .textContentType(.newPassword)
                        #endif
                } header: {
                    Text("Password")
                } footer: {
                    if !isNew {
                        Text(isSelf ? "Leave blank to keep the current password. Changing it here signs you out everywhere, so use Change Password for your own account instead."
                                    : "Leave blank to keep the current password. Setting one signs this user out on all their devices.")
                    }
                }

                if !isRoot {
                    Section {
                        Toggle("Can download", isOn: $canDownload)
                        Toggle("Can edit books", isOn: $canUpdate)
                        Toggle("Can delete books", isOn: $canDelete)
                        Toggle("Can upload", isOn: $canUpload)
                        Toggle("Can see explicit content", isOn: $explicitContent)
                    } header: {
                        Text("Permissions")
                    } footer: {
                        Text("Limits on which libraries or tags someone can see are set in the Audiobookshelf web app.")
                    }
                }

                if !isNew && !isRoot && !isSelf {
                    Section {
                        Button("Delete User", role: .destructive) { confirmDelete = true }
                    }
                }

                if let error {
                    Section { Text(error).foregroundStyle(.red) }
                }
            }
            .formStyle(.grouped)
            .navigationTitle(isNew ? "New User" : (user?.username ?? "User"))
            .inlineTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    if isWorking {
                        ProgressView().controlSize(.small)
                    } else {
                        Button(isNew ? "Create" : "Save") { Task { await save() } }
                            .disabled(username.trimmingCharacters(in: .whitespaces).isEmpty || (isNew && password.isEmpty))
                    }
                }
            }
            .confirmationDialog("Delete \(user?.username ?? "this user")?", isPresented: $confirmDelete, titleVisibility: .visible) {
                Button("Delete User", role: .destructive) { Task { await delete() } }
            } message: {
                Text("Their progress, bookmarks and playlists are removed. This can't be undone.")
            }
        }
        .onAppear(perform: fill)
        #if os(macOS)
        .frame(width: 460, height: 560)
        #endif
    }

    private func fill() {
        guard let user else { applyDefaults(for: type); return }
        username = user.username
        type = user.type
        isActive = user.isActive
        canDownload = user.permissions?.download ?? true
        canUpdate = user.permissions?.update ?? false
        canDelete = user.permissions?.delete ?? false
        canUpload = user.permissions?.upload ?? false
        explicitContent = user.permissions?.accessExplicitContent ?? false
    }

    /// The server's defaults for each account type.
    private func applyDefaults(for type: String) {
        let admin = type == "admin"
        canDownload = true
        canUpdate = admin
        canDelete = false
        canUpload = admin
        explicitContent = admin
    }

    private var permissions: [String: Bool] {
        ["download": canDownload, "update": canUpdate, "delete": canDelete,
         "upload": canUpload, "accessExplicitContent": explicitContent]
    }

    private func save() async {
        isWorking = true
        error = nil
        defer { isWorking = false }
        let name = username.trimmingCharacters(in: .whitespaces)
        do {
            if let user {
                var changes = UserChanges()
                if name != user.username { changes.username = name }
                if !password.isEmpty { changes.password = password }
                if !isRoot {
                    if type != user.type { changes.type = type }
                    if !isSelf && isActive != user.isActive { changes.isActive = isActive }
                    changes.permissions = permissions
                }
                try await APIClient.shared.updateUser(user.id, changes)
            } else {
                try await APIClient.shared.createUser(username: name, password: password, type: type, permissions: permissions)
            }
            dismiss()
        } catch {
            self.error = error.localizedDescription
        }
    }

    private func delete() async {
        guard let user else { return }
        isWorking = true
        defer { isWorking = false }
        do {
            try await APIClient.shared.deleteUser(user.id)
            dismiss()
        } catch {
            self.error = error.localizedDescription
        }
    }
}

// MARK: - Listening sessions

struct AdminSessionsView: View {
    @State private var sessions: [ListeningSession] = []
    @State private var users: [AdminUser] = []
    @State private var userFilter: String?
    @State private var page = 0
    @State private var total = 0
    @State private var numPages = 0
    @State private var isLoading = false
    @State private var selection: Set<String> = []
    @State private var pendingDelete: [String] = []
    @State private var error: String?
    #if os(iOS)
    @Environment(\.editMode) private var editMode
    #endif

    var body: some View {
        List(selection: $selection) {
            Section {
                ForEach(sessions) { session in
                    SessionRow(session: session)
                        .tag(session.id)
                        .contextMenu {
                            Button("Delete Session", systemImage: "trash", role: .destructive) {
                                pendingDelete = selection.contains(session.id) ? Array(selection) : [session.id]
                            }
                        }
                        .swipeActions {
                            Button("Delete", role: .destructive) { pendingDelete = [session.id] }
                        }
                        .onAppear {
                            if session.id == sessions.last?.id, page + 1 < numPages { Task { await load(page: page + 1) } }
                        }
                }
            } header: {
                if total > 0 { Text("\(total) sessions, newest first") }
            } footer: {
                #if os(iOS)
                Text("Deleting a session removes its time from listening stats. It doesn't change anyone's progress in a book.")
                #endif
            }
            if isLoading && !sessions.isEmpty {
                ProgressView().frame(maxWidth: .infinity)
            }
        }
        .overlay {
            if isLoading && sessions.isEmpty { ProgressView() }
            else if !isLoading && sessions.isEmpty { ContentUnavailableView("No Listening Sessions", systemImage: "clock") }
        }
        .navigationTitle("Listening Sessions")
        .adminNote("Deleting a session removes its time from listening stats. It doesn't change anyone's progress in a book.")
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Menu {
                    Picker("User", selection: $userFilter) {
                        Text("Everyone").tag(String?.none)
                        ForEach(users) { Text($0.username).tag(String?.some($0.id)) }
                    }
                    .pickerStyle(.inline)
                } label: {
                    Label("Filter", systemImage: userFilter == nil ? "line.3.horizontal.decrease.circle" : "line.3.horizontal.decrease.circle.fill")
                }
            }
            #if os(iOS)
            ToolbarItem(placement: .topBarTrailing) { EditButton() }
            if editMode?.wrappedValue.isEditing == true && !selection.isEmpty {
                ToolbarItem(placement: .bottomBar) {
                    Button("Delete \(selection.count)", role: .destructive) { pendingDelete = Array(selection) }
                }
            }
            #else
            ToolbarItem(placement: .primaryAction) {
                Button { pendingDelete = Array(selection) } label: { Label("Delete", systemImage: "trash") }
                    .disabled(selection.isEmpty)
                    .help("Delete the selected sessions")
            }
            #endif
        }
        #if os(macOS)
        .onDeleteCommand { if !selection.isEmpty { pendingDelete = Array(selection) } }
        #endif
        .confirmationDialog(pendingDelete.count == 1 ? "Delete this listening session?" : "Delete \(pendingDelete.count) listening sessions?",
                            isPresented: Binding(get: { !pendingDelete.isEmpty }, set: { if !$0 { pendingDelete = [] } }),
                            titleVisibility: .visible) {
            Button("Delete", role: .destructive) {
                // Read the ids now: closing the dialog clears pendingDelete before the task runs.
                let ids = pendingDelete
                Task { await delete(ids) }
            }
        } message: {
            Text("Their listening time is removed from stats. This can't be undone.")
        }
        .refreshable { await load(page: 0) }
        .task(id: userFilter) { await load(page: 0) }
        .task { users = (try? await APIClient.shared.users()) ?? [] }
        .errorAlert($error)
    }

    private func load(page: Int) async {
        guard !isLoading || page == 0 else { return }
        isLoading = true
        defer { isLoading = false }
        do {
            let result = try await APIClient.shared.listeningSessions(page: page, userId: userFilter)
            if page == 0 { sessions = result.sessions.elements; selection = [] }
            else { sessions += result.sessions.elements.filter { s in !sessions.contains { $0.id == s.id } } }
            self.page = page
            total = result.total
            numPages = result.numPages
        } catch {
            self.error = error.localizedDescription
        }
    }

    private func delete(_ ids: [String]) async {
        pendingDelete = []
        do {
            try await APIClient.shared.deleteSessions(ids)
            sessions.removeAll { ids.contains($0.id) }
            selection.subtract(ids)
            total -= ids.count
        } catch {
            self.error = error.localizedDescription
        }
    }
}

private struct SessionRow: View {
    let session: ListeningSession

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            if let itemId = session.libraryItemId {
                CoverView(itemId: itemId, cornerRadius: 4).frame(width: 40, height: 40)
            }
            VStack(alignment: .leading, spacing: 2) {
                Text(session.displayTitle ?? "Unknown title").font(.body.weight(.medium)).lineLimit(1)
                Text([session.user?.username, session.deviceDescription].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: " · "))
                    .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                if let start = session.startTime, let end = session.currentTime {
                    // Where in the book it began and ended: shows a session that moved someone backwards.
                    Text("\(start.clock) → \(end.clock)")
                        .font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                }
            }
            Spacer(minLength: 8)
            VStack(alignment: .trailing, spacing: 2) {
                Text((session.timeListening ?? 0).shortDuration.isEmpty ? "0m" : (session.timeListening ?? 0).shortDuration)
                    .font(.callout.monospacedDigit())
                Text(relative(session.updatedDate)).font(.caption).foregroundStyle(.secondary)
                if let date = session.updatedDate {
                    Text(date, format: .dateTime.month(.abbreviated).day().hour().minute())
                        .font(.caption).foregroundStyle(.tertiary)
                }
            }
        }
        .padding(.vertical, 2)
    }
}

// MARK: - Backups

struct AdminBackupsView: View {
    @State private var backups: [ServerBackup] = []
    @State private var isLoading = false
    @State private var isBackingUp = false
    @State private var pendingDelete: ServerBackup?
    @State private var error: String?

    var body: some View {
        List {
            Section {
                ForEach(backups) { backup in
                    HStack {
                        Image(systemName: "archivebox").foregroundStyle(.secondary)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(backup.createdDate.map { $0.formatted(date: .abbreviated, time: .shortened) } ?? backup.filename ?? backup.id)
                            Text([backup.fileSize.map { ByteCountFormatter.string(fromByteCount: $0, countStyle: .file) },
                                  backup.serverVersion.map { "Server \($0)" }].compactMap { $0 }.joined(separator: " · "))
                                .font(.caption).foregroundStyle(.secondary)
                        }
                    }
                    .contextMenu {
                        Button("Delete Backup", systemImage: "trash", role: .destructive) { pendingDelete = backup }
                    }
                    .swipeActions {
                        Button("Delete", role: .destructive) { pendingDelete = backup }
                    }
                }
            } footer: {
                #if os(iOS)
                Text("Backups hold the server's database: users, progress, library details and settings, but not the audio files. To restore or download one, use the Audiobookshelf web app (Settings → Backups).")
                #endif
            }
        }
        .overlay {
            if isLoading && backups.isEmpty { ProgressView() }
            else if !isLoading && backups.isEmpty { ContentUnavailableView("No Backups", systemImage: "archivebox") }
        }
        .navigationTitle("Backups")
        .adminNote("Backups hold the server's database: users, progress, library details and settings, but not the audio files. To restore or download one, use the Audiobookshelf web app (Settings → Backups).")
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                if isBackingUp {
                    HStack(spacing: 6) { ProgressView().controlSize(.small); Text("Backing up…").foregroundStyle(.secondary) }
                } else {
                    Button { Task { await backUp() } } label: { Label("Back Up Now", systemImage: "plus") }
                        .help("Back Up Now")
                }
            }
        }
        .confirmationDialog("Delete this backup?", isPresented: Binding(get: { pendingDelete != nil }, set: { if !$0 { pendingDelete = nil } }),
                            titleVisibility: .visible, presenting: pendingDelete) { backup in
            Button("Delete Backup", role: .destructive) { Task { await delete(backup) } }
        } message: { _ in
            Text("The backup file is removed from the server. This can't be undone.")
        }
        .refreshable { await load() }
        .task { await load() }
        .errorAlert($error)
    }

    private func load() async {
        isLoading = true
        defer { isLoading = false }
        do {
            backups = try await APIClient.shared.backups().sorted { ($0.createdAt ?? 0) > ($1.createdAt ?? 0) }
        } catch {
            self.error = error.localizedDescription
        }
    }

    private func backUp() async {
        isBackingUp = true
        defer { isBackingUp = false }
        do {
            try await APIClient.shared.createBackup()
            await load()
        } catch {
            self.error = error.localizedDescription
        }
    }

    private func delete(_ backup: ServerBackup) async {
        do {
            try await APIClient.shared.deleteBackup(backup.id)
            backups.removeAll { $0.id == backup.id }
        } catch {
            self.error = error.localizedDescription
        }
    }
}
