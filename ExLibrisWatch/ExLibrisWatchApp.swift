import SwiftUI

/// Ex Libris on the Apple Watch: a remote for the iPhone app's player, plus watch-face
/// complications. Audio stays on the iPhone.
@main
struct ExLibrisWatchApp: App {
    @Environment(\.scenePhase) private var scenePhase

    init() {
        PhoneLink.shared.activate()
    }

    var body: some Scene {
        WindowGroup {
            WatchRootView()
                .environment(PhoneLink.shared)
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active { Task { await PhoneLink.shared.refresh() } }
        }
        // The phone wakes the app in the background to update the complications.
        .backgroundTask(.watchConnectivity) {
            await PhoneLink.shared.receivePending()
        }
    }
}

struct WatchRootView: View {
    @Environment(PhoneLink.self) private var link
    @State private var showShelf = false

    var body: some View {
        NavigationStack {
            content
                .navigationDestination(isPresented: $showShelf) {
                    ContinueListeningView()
                }
        }
        .overlay(alignment: .top) {
            if let notice = link.notice {
                Text(notice)
                    .font(.footnote.weight(.semibold))
                    .lineLimit(2)
                    .multilineTextAlignment(.center)
                    .padding(.horizontal, 12)
                    .padding(.vertical, 8)
                    .background(.ultraThinMaterial, in: Capsule())
                    .padding(.horizontal, 8)
                    .transition(.move(edge: .top).combined(with: .opacity))
            }
        }
        .animation(.snappy, value: link.notice)
        .alert(link.errorMessage ?? "", isPresented: Binding(
            get: { link.errorMessage != nil },
            set: { if !$0 { link.errorMessage = nil } }
        )) {
            Button("OK", role: .cancel) {}
        }
    }

    @ViewBuilder
    private var content: some View {
        if let context = link.context {
            if !context.isSignedIn {
                MessageView(symbol: "iphone", title: "Sign In on Your iPhone",
                            message: "Open Ex Libris on your iPhone and sign in to your Audiobookshelf server.")
            } else if context.player != nil {
                NowPlayingScreen(showShelf: { showShelf = true })
            } else {
                ContinueListeningView()
            }
        } else if link.isReachable {
            ProgressView()
        } else {
            MessageView(symbol: "iphone.slash", title: "Can't Reach Your iPhone",
                        message: "Ex Libris on your Watch controls the app on your iPhone. Keep your iPhone nearby with Bluetooth on.")
        }
    }
}

struct MessageView: View {
    let symbol: String
    let title: String
    let message: String
    var retry: (() -> Void)? = nil

    var body: some View {
        ScrollView {
            VStack(spacing: 8) {
                Image(systemName: symbol)
                    .font(.title2)
                    .foregroundStyle(.tint)
                Text(title)
                    .font(.headline)
                    .multilineTextAlignment(.center)
                Text(message)
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
                if let retry {
                    Button("Try Again", action: retry)
                        .padding(.top, 4)
                }
            }
            .padding(.top, 8)
        }
    }
}

/// A cover fetched from the phone, or a placeholder while it comes.
struct CoverView: View {
    @Environment(PhoneLink.self) private var link
    let itemId: String
    /// Pixels to ask the phone for. Points are about half that on Watch screens.
    var side: Int = 96
    var cornerRadius: CGFloat = 6
    @State private var image: UIImage?

    var body: some View {
        Group {
            if let image {
                Image(uiImage: image).resizable().aspectRatio(contentMode: .fill)
            } else {
                Rectangle().fill(.quaternary)
                    .overlay { Image(systemName: "book.closed").foregroundStyle(.secondary) }
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
        .task(id: itemId) {
            image = await link.cover(itemId: itemId, side: side)
        }
    }
}

// MARK: - Formatting

extension Double {
    /// 1:02:03 or 2:03
    var clock: String {
        guard isFinite else { return "--:--" }
        let total = Int(max(0, self).rounded(.down))
        let h = total / 3600, m = (total % 3600) / 60, s = total % 60
        return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%d:%02d", m, s)
    }

    /// 1.25 → "1.25×", 1.0 → "1×"
    var rateLabel: String {
        let s = String(format: "%.2f", self)
            .replacingOccurrences(of: "0+$", with: "", options: .regularExpression)
            .replacingOccurrences(of: "\\.$", with: "", options: .regularExpression)
        return s + "×"
    }
}
