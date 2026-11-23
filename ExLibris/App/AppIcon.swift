import SwiftUI
#if os(iOS)
import UIKit
#else
import AppKit
#endif

/// The app icon the user picked in Settings. The artwork comes from Design/AppIcons;
/// scripts/make-icons.swift turns it into the asset catalog's icon sets.
///
/// On iPhone this changes the Home Screen icon. The Mac can't change an app's icon in Finder,
/// so there it changes the Dock icon while Ex Libris is open.
enum AppIconChoice: String, CaseIterable, Identifiable {
    case light, named, dark, automatic

    var id: String { rawValue }

    var title: String {
        switch self {
        case .light: "Light"
        case .named: "With Name"
        case .dark: "Dark"
        case .automatic: "Automatic"
        }
    }

    /// The picture shown in the picker.
    var previewImage: String {
        #if os(iOS)
        switch self {
        case .light: "IconPreviewLight"
        case .named: "IconPreviewNamed"
        case .dark: "IconPreviewDark"
        case .automatic: "IconPreviewAuto"
        }
        #else
        switch self {
        case .light: "MacIconLight"
        case .named: "MacIconNamed"
        case .dark: "MacIconDark"
        case .automatic: "IconPreviewAuto"
        }
        #endif
    }

    #if os(iOS)
    /// The alternate icon set in the asset catalog; nil is the default, AppIcon.
    /// "Automatic" has light and dark versions and follows the Home Screen (iOS 18 and later).
    var alternateIconName: String? {
        switch self {
        case .light: nil
        case .named: "AppIconNamed"
        case .dark: "AppIconDark"
        case .automatic: "AppIconAuto"
        }
    }

    @MainActor
    static var current: AppIconChoice {
        let name = UIApplication.shared.alternateIconName
        return allCases.first { $0.alternateIconName == name } ?? .light
    }

    @MainActor
    func apply() async throws {
        guard UIApplication.shared.supportsAlternateIcons,
              UIApplication.shared.alternateIconName != alternateIconName else { return }
        do {
            try await UIApplication.shared.setAlternateIconName(alternateIconName)
        } catch {
            // iOS can report a failure to show its "icon changed" notice after the icon has
            // already changed (the simulator always does). Only a change that didn't happen counts.
            if UIApplication.shared.alternateIconName != alternateIconName { throw error }
        }
    }
    #else
    @MainActor
    static var current: AppIconChoice {
        AppIconChoice(rawValue: UserDefaults.standard.string(forKey: "appIcon") ?? "") ?? .light
    }

    @MainActor
    func apply() async throws {
        UserDefaults.standard.set(rawValue, forKey: "appIcon")
        Self.updateDockIcon()
    }

    /// Sets the Dock icon from the saved choice. "Automatic" follows the Mac's light or dark mode
    /// (not Ex Libris's own Appearance setting), so it matches the rest of the Dock.
    @MainActor
    static func updateDockIcon() {
        let name: String
        switch current {
        case .light: name = "MacIconLight"
        case .named: name = "MacIconNamed"
        case .dark: name = "MacIconDark"
        case .automatic: name = systemIsDark ? "MacIconDark" : "MacIconLight"
        }
        // Always set it, even for Light: handing the Dock back to the app's own icon (nil) shows
        // whatever macOS has cached for the app, which can be an older icon.
        NSApp.applicationIconImage = NSImage(named: name)
    }

    private static var systemIsDark: Bool {
        UserDefaults.standard.string(forKey: "AppleInterfaceStyle") == "Dark"
    }
    #endif
}

/// A row of icons to choose from, for Settings.
struct AppIconPicker: View {
    @State private var selection = AppIconChoice.current
    @State private var error: String?

    var body: some View {
        HStack(alignment: .top, spacing: 0) {
            ForEach(AppIconChoice.allCases) { choice in
                Button {
                    select(choice)
                } label: {
                    VStack(spacing: 6) {
                        tile(choice)
                        Text(choice.title)
                            .font(.caption)
                            .foregroundStyle(selection == choice ? Color.accentColor : .secondary)
                            .lineLimit(1)
                            .minimumScaleFactor(0.8)
                    }
                    .frame(maxWidth: .infinity)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("\(choice.title) icon")
                .accessibilityAddTraits(selection == choice ? .isSelected : [])
            }
        }
        .padding(.vertical, 6)
        .alert("Couldn't change the icon", isPresented: Binding(get: { error != nil }, set: { if !$0 { error = nil } })) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(error ?? "")
        }
    }

    @ViewBuilder
    private func tile(_ choice: AppIconChoice) -> some View {
        let image = Image(choice.previewImage).resizable().interpolation(.high).aspectRatio(1, contentMode: .fit)
        #if os(iOS)
        image
            .frame(width: 60, height: 60)
            .clipShape(RoundedRectangle(cornerRadius: 13.5, style: .continuous))
            .overlay {
                RoundedRectangle(cornerRadius: 13.5, style: .continuous)
                    .strokeBorder(Color.primary.opacity(0.1), lineWidth: 0.5)
            }
            .padding(3)
            .overlay {
                RoundedRectangle(cornerRadius: 16, style: .continuous)
                    .strokeBorder(Color.accentColor, lineWidth: 2.5)
                    .opacity(selection == choice ? 1 : 0)
            }
        #else
        Group {
            if choice == .automatic {
                // Shaped like the other Mac icons: the artwork in a rounded square with margins.
                image
                    .clipShape(RoundedRectangle(cornerRadius: 11, style: .continuous))
                    .padding(5)
            } else {
                image
            }
        }
        .frame(width: 60, height: 60)
        .padding(3)
        .background {
            RoundedRectangle(cornerRadius: 14, style: .continuous)
                .fill(Color.accentColor.opacity(selection == choice ? 0.2 : 0))
        }
        #endif
    }

    private func select(_ choice: AppIconChoice) {
        let previous = selection
        selection = choice
        Task {
            do {
                try await choice.apply()
            } catch {
                selection = previous
                self.error = error.localizedDescription
            }
        }
    }
}
