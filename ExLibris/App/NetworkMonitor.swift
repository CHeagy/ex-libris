import Foundation
import Network
import Observation

extension Notification.Name {
    static let shelfNetworkRestored = Notification.Name("shelfNetworkRestored")
}

/// Tracks whether there's a connection, and whether it's cellular.
@MainActor
@Observable
final class NetworkMonitor {
    static let shared = NetworkMonitor()

    private(set) var isOnline = true
    private(set) var isExpensive = false

    @ObservationIgnored private let monitor = NWPathMonitor()

    private init() {
        monitor.pathUpdateHandler = { [weak self] path in
            let online = path.status == .satisfied
            let expensive = path.isExpensive
            Task { @MainActor in
                guard let self else { return }
                let restored = online && !self.isOnline
                self.isOnline = online
                self.isExpensive = expensive
                if restored { NotificationCenter.default.post(name: .shelfNetworkRestored, object: nil) }
            }
        }
        monitor.start(queue: DispatchQueue(label: "in.lyfa.shelf.network"))
    }
}
