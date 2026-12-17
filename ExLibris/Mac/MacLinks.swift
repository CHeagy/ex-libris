#if os(macOS)
import AppKit
import SwiftUI

enum LinkAction: Equatable {
    case resume
    case play(itemId: String, episodeId: String?)
    case pause
    case playPause
    case skip(direction: Int, seconds: Double?)
    case chapter(direction: Int)
    case sleep(minutes: Int?, endOfChapter: Bool)
    case speed(rate: Float?, step: Int)
    case volume(level: Float?, step: Int)
    case mute
    case miniPlayer
    case open
    case showItem(String)

    static let scheme = "exlibris"

    var showsWindow: Bool {
        switch self {
        case .open, .showItem: true
        default: false
        }
    }

    static func playLink(itemId: String, episodeId: String?) -> String {
        let escape = { (id: String) in id.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? id }
        return "\(scheme)://play/\(escape(itemId))" + (episodeId.map { "/" + escape($0) } ?? "")
    }

    static func parse(_ url: URL) -> LinkAction? {
        let link = url.absoluteString
        guard link.count <= 500, url.scheme?.lowercased() == scheme,
              let parts = URLComponents(url: url, resolvingAgainstBaseURL: false) else { return nil }
        let words = ((parts.percentEncodedHost ?? "") + "/" + parts.percentEncodedPath)
            .split(separator: "/")
            .compactMap { String($0).removingPercentEncoding }
        guard !words.isEmpty, words.count <= 3 else { return nil }
        let command = words[0].lowercased()
        let rest = words.count > 1 ? words[1] : nil
        let more = words.count > 2 ? words[2] : nil

        switch command {
        case "play" where rest == nil, "resume" where rest == nil:
            return .resume
        case "play":
            guard let rest, isId(rest), more.map(isId) ?? true else { return nil }
            return .play(itemId: rest, episodeId: more)
        case "pause" where rest == nil:
            return .pause
        case "play-pause" where rest == nil, "playpause" where rest == nil:
            return .playPause
        case "back", "forward":
            let direction = command == "back" ? -1 : 1
            if rest == nil { return .skip(direction: direction, seconds: nil) }
            guard more == nil, let seconds = number(rest, 1, 3600) else { return nil }
            return .skip(direction: direction, seconds: seconds)
        case "next-chapter" where rest == nil:
            return .chapter(direction: 1)
        case "previous-chapter" where rest == nil:
            return .chapter(direction: -1)
        case "sleep" where more == nil:
            switch rest?.lowercased() {
            case "off": return .sleep(minutes: nil, endOfChapter: false)
            case "end-of-chapter", "chapter": return .sleep(minutes: nil, endOfChapter: true)
            default:
                guard let minutes = number(rest, 1, 720), minutes == minutes.rounded(.down) else { return nil }
                return .sleep(minutes: Int(minutes), endOfChapter: false)
            }
        case "speed" where more == nil:
            switch rest?.lowercased() {
            case "faster", "up": return .speed(rate: nil, step: 1)
            case "slower", "down": return .speed(rate: nil, step: -1)
            default: return number(rest, 0.5, 3).map { .speed(rate: Float($0), step: 0) }
            }
        case "volume" where more == nil:
            switch rest?.lowercased() {
            case "up": return .volume(level: nil, step: 1)
            case "down": return .volume(level: nil, step: -1)
            default: return number(rest, 0, 100).map { .volume(level: Float($0 / 100), step: 0) }
            }
        case "mute" where rest == nil:
            return .mute
        case "mini-player" where rest == nil, "mini" where rest == nil:
            return .miniPlayer
        case "open" where rest == nil:
            return .open
        case "book", "item":
            guard let rest, isId(rest), more == nil else { return nil }
            return .showItem(rest)
        default:
            return nil
        }
    }

    private static func isId(_ text: String) -> Bool {
        text.range(of: "^[A-Za-z0-9_-]{1,100}$", options: .regularExpression) != nil
    }

    private static func number(_ text: String?, _ min: Double, _ max: Double) -> Double? {
        guard let text, text.range(of: #"^(\d+\.?\d*|\.\d+)$"#, options: .regularExpression) != nil,
              let value = Double(text), value >= min, value <= max else { return nil }
        return value
    }
}

@MainActor
enum LinkHandler {
    static func handle(_ url: URL) {
        guard let action = LinkAction.parse(url) else { return }
        guard AppModel.shared.isSignedIn else {
            MacWindows.showMain()
            return
        }
        if action.showsWindow {
            MacWindows.showMain()
        } else {
            MacWindows.returnFocusIfActivatedByLink()
        }
        Task { await run(action) }
    }

    static func perform(_ action: LinkAction) {
        if action.showsWindow { MacWindows.showMain() }
        Task { await run(action) }
    }

    private static func run(_ action: LinkAction) async {
        let player = PlayerManager.shared
        let loaded = player.current != nil
        switch action {
        case .resume:
            if loaded {
                player.resume()
            } else if let latest = await RecentListening.mostRecent() {
                await player.play(itemId: latest.itemId, episodeId: latest.episodeId)
            }
        case let .play(itemId, episodeId):
            if player.isCurrent(itemId: itemId, episodeId: episodeId) {
                player.resume()
            } else {
                await player.play(itemId: itemId, episodeId: episodeId)
            }
        case .pause:
            if loaded { player.pause() }
        case .playPause:
            if loaded { player.togglePlayPause() }
        case let .skip(direction, seconds):
            guard loaded else { return }
            if let seconds {
                player.seek(to: player.currentTime + Double(direction) * seconds)
            } else if direction < 0 {
                player.skipBackward()
            } else {
                player.skipForward()
            }
        case let .chapter(direction):
            guard loaded else { return }
            if direction < 0 { player.previousChapter() } else { player.nextChapter() }
        case let .sleep(minutes, endOfChapter):
            guard loaded else { return }
            if endOfChapter { player.setSleepTimerEndOfChapter() } else { player.setSleepTimer(minutes: minutes) }
        case let .speed(rate, step):
            if let rate {
                player.setRate(rate)
            } else {
                let rates = PlayerManager.rates
                let next = step > 0 ? rates.first { $0 > player.playbackRate } : rates.last { $0 < player.playbackRate }
                if let next { player.setRate(next) }
            }
        case let .volume(level, step):
            if let level { player.setVolume(level) } else { MacVolume.change(Float(step)) }
        case .mute:
            player.toggleMute()
        case .miniPlayer:
            if loaded { MiniPlayerWindow.shared.open() }
        case .open:
            break
        case let .showItem(itemId):
            let router = Router.shared
            AppModel.shared.isNowPlayingPresented = false
            if router.selectedTab == .settings { router.selectedTab = .home }
            router.push(.item(itemId))
        }
    }
}

@MainActor
enum MacWindows {
    static var openMainWindow: (() -> Void)?
    static var openSettings: (() -> Void)?
    private static var previousApp: NSRunningApplication?
    private static var activatedAt = Date.distantPast
    private static var observer: NSObjectProtocol?

    static var mainWindow: NSWindow? {
        NSApp.windows.first { $0.identifier?.rawValue.hasPrefix("main") == true }
    }

    static func showMain() {
        if MiniPlayerWindow.shared.isOpen {
            MiniPlayerWindow.shared.close()
        } else {
            bringMainForward()
        }
    }

    static func bringMainForward() {
        MenuBarState.showInDock()
        if let main = mainWindow {
            if main.isMiniaturized { main.deminiaturize(nil) }
            main.makeKeyAndOrderFront(nil)
        } else {
            openMainWindow?()
        }
        NSApp.activate()
    }

    static func closeMainAtLaunch() {
        Task {
            for _ in 0..<20 {
                if let main = mainWindow {
                    main.close()
                    return
                }
                try? await Task.sleep(for: .milliseconds(50))
            }
        }
    }

    static func trackActivation() {
        observer = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main
        ) { note in
            let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            MainActor.assumeIsolated {
                if app?.processIdentifier == ProcessInfo.processInfo.processIdentifier {
                    activatedAt = Date()
                } else {
                    previousApp = app
                }
            }
        }
    }

    static func returnFocusIfActivatedByLink() {
        Task {
            try? await Task.sleep(for: .milliseconds(300))
            guard NSApp.isActive, Date().timeIntervalSince(activatedAt) < 1.5,
                  let previousApp, !previousApp.isTerminated else { return }
            previousApp.activate()
        }
    }
}

struct MainWindowHook: View {
    @Environment(\.openWindow) private var openWindow
    @Environment(\.openSettings) private var openSettings

    var body: some View {
        Color.clear
            .frame(width: 0, height: 0)
            .onAppear {
                MacWindows.openMainWindow = { openWindow(id: "main") }
                MacWindows.openSettings = { openSettings() }
            }
    }
}
#endif
