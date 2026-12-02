#if os(macOS)
import SwiftUI

/// Bottom of the sidebar: who's signed in. Click for a panel with account options.
struct MacAccountButton: View {
    @Environment(AppModel.self) private var model
    @State private var showPanel = false
    @State private var showChangePassword = false
    @State private var confirmSignOut = false
    @State private var isHovering = false

    var body: some View {
        Button { showPanel.toggle() } label: {
            HStack(spacing: 8) {
                AccountAvatar(name: model.username ?? "?", size: 26)
                VStack(alignment: .leading, spacing: 0) {
                    Text(model.username ?? "").font(.callout.weight(.medium)).lineLimit(1)
                    Text(model.serverDisplay).font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                }
                Spacer(minLength: 0)
                Image(systemName: "chevron.up.chevron.down").font(.caption2).foregroundStyle(.tertiary)
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 6)
            .background(RoundedRectangle(cornerRadius: 8).fill(isHovering || showPanel ? Color.primary.opacity(0.08) : .clear))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovering = $0 }
        .help("Account")
        .padding(.horizontal, 10)
        .padding(.bottom, 10)
        .popover(isPresented: $showPanel, arrowEdge: .top) {
            AccountPanel(
                changePassword: { showPanel = false; showChangePassword = true },
                signOut: { showPanel = false; confirmSignOut = true },
                close: { showPanel = false }
            )
        }
        .sheet(isPresented: $showChangePassword) { ChangePasswordView() }
        .confirmationDialog("Sign out of \(model.serverDisplay)?", isPresented: $confirmSignOut, titleVisibility: .visible) {
            Button("Sign Out", role: .destructive) { Task { await model.signOut() } }
        } message: {
            Text("Downloaded titles stay on this Mac.")
        }
    }
}

private struct AccountPanel: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    @Environment(\.openSettings) private var openSettings
    let changePassword: () -> Void
    let signOut: () -> Void
    let close: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 12) {
                AccountAvatar(name: model.username ?? "?", size: 40)
                VStack(alignment: .leading, spacing: 2) {
                    Text(model.username ?? "").font(.headline)
                    Text([model.accountType.map(AdminUser.typeLabel), model.serverDisplay]
                        .compactMap { $0 }.joined(separator: " · "))
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            .padding(12)

            Divider().padding(.horizontal, 8)

            VStack(spacing: 2) {
                PanelRow("Listening Stats", systemImage: "chart.bar") {
                    close()
                    openWindow(id: "stats")
                }
                PanelRow("Change Password…", systemImage: "key", action: changePassword)
                if model.isAdmin {
                    PanelRow("Administration…", systemImage: "wrench.and.screwdriver") {
                        close()
                        openWindow(id: "admin")
                    }
                }
                PanelRow("Settings…", systemImage: "gearshape") {
                    close()
                    openSettings()
                }
            }
            .padding(6)

            Divider().padding(.horizontal, 8)

            PanelRow("Sign Out…", systemImage: "rectangle.portrait.and.arrow.right", action: signOut)
                .padding(6)
        }
        .frame(width: 260)
    }
}

/// A full-width row that highlights on hover, like a menu item.
private struct PanelRow: View {
    let title: String
    let systemImage: String
    let action: () -> Void
    @State private var isHovering = false

    init(_ title: String, systemImage: String, action: @escaping () -> Void) {
        self.title = title
        self.systemImage = systemImage
        self.action = action
    }

    var body: some View {
        Button(action: action) {
            Label(title, systemImage: systemImage)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 8)
                .padding(.vertical, 5)
                .background(RoundedRectangle(cornerRadius: 5).fill(isHovering ? Color.accentColor : .clear))
                .foregroundStyle(isHovering ? Color.white : Color.primary)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovering = $0 }
    }
}

/// The Administration window: libraries, users, listening sessions and backups.
struct MacAdminView: View {
    @Environment(AppModel.self) private var model
    @State private var section: AdminSection? = .libraries

    var body: some View {
        if model.isAdmin {
            NavigationSplitView {
                List(AdminSection.allCases, selection: $section) { s in
                    Label(s.title, systemImage: s.icon).tag(s)
                }
                .navigationSplitViewColumnWidth(min: 170, ideal: 190, max: 240)
            } detail: {
                NavigationStack {
                    (section ?? .libraries).view
                }
                .id(section)
            }
            .navigationTitle((section ?? .libraries).title)
        } else {
            ContentUnavailableView("Admins Only", systemImage: "lock",
                                   description: Text("Sign in with an admin account to manage the server."))
        }
    }
}
#endif
