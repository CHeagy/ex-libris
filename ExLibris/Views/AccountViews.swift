import SwiftUI

/// Round badge with the user's first initial, used on the Mac account button and in admin lists.
struct AccountAvatar: View {
    let name: String
    var size: CGFloat = 28

    var body: some View {
        Circle()
            .fill(Color.accentColor.gradient)
            .frame(width: size, height: size)
            .overlay {
                Text(name.first.map { String($0).uppercased() } ?? "?")
                    .font(.system(size: size * 0.46, weight: .semibold))
                    .foregroundStyle(.white)
            }
    }
}

/// Changes the signed-in user's own password. Shown as a sheet.
struct ChangePasswordView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var current = ""
    @State private var new = ""
    @State private var confirm = ""
    @State private var isWorking = false
    @State private var error: String?
    @State private var done = false

    private var problem: String? {
        if new.isEmpty || confirm.isEmpty { return nil }
        if new != confirm { return "The new passwords don't match." }
        if new == current { return "The new password is the same as the current one." }
        return nil
    }

    private var canSave: Bool {
        !current.isEmpty && !new.isEmpty && new == confirm && new != current && !isWorking
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    SecureField("Current password", text: $current)
                        .textContentType(.password)
                } footer: {
                    Text("Signed in as \(model.username ?? "") on \(model.serverDisplay).")
                }
                Section {
                    SecureField("New password", text: $new)
                        #if os(iOS)
                        .textContentType(.newPassword)
                        #endif
                    SecureField("Confirm new password", text: $confirm)
                        #if os(iOS)
                        .textContentType(.newPassword)
                        #endif
                        .onSubmit { Task { await save() } }
                } footer: {
                    if let message = error ?? problem {
                        Text(message).foregroundStyle(.red)
                    } else {
                        Text("Other devices signed in to this account will need to sign in again with the new password.")
                    }
                }
            }
            .formStyle(.grouped)
            .navigationTitle("Change Password")
            .inlineTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    if isWorking {
                        ProgressView().controlSize(.small)
                    } else {
                        Button("Change") { Task { await save() } }.disabled(!canSave)
                    }
                }
            }
            .alert("Password changed", isPresented: $done) {
                Button("OK") { dismiss() }
            } message: {
                Text("Use your new password next time you sign in on another device.")
            }
        }
        #if os(macOS)
        .frame(width: 420, height: 340)
        #endif
    }

    private func save() async {
        guard canSave else { return }
        isWorking = true
        error = nil
        defer { isWorking = false }
        do {
            try await APIClient.shared.changePassword(current: current, new: new)
            current = ""; new = ""; confirm = ""
            done = true
        } catch APIError.http(400, let message) where message == "Invalid password" {
            error = "The current password is wrong."
        } catch {
            self.error = error.localizedDescription
        }
    }
}
