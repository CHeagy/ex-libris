import Foundation
import Network
import Observation

extension Notification.Name {
    static let exLibrisNetworkRestored = Notification.Name("exLibrisNetworkRestored")
}

/// Tracks whether the server can be reached, and whether the connection is cellular.
///
/// "Online" needs two things: a network path, and the server actually answering. Airplane and hotel
/// Wi-Fi often has a path but blocks everything behind a sign-in page, so a request that fails for
/// network reasons also counts as offline until the server answers again.
@MainActor
@Observable
final class NetworkMonitor {
    static let shared = NetworkMonitor()

    private(set) var hasNetworkPath = true
    private(set) var serverReachable = true
    private(set) var isExpensive = false

    var isOnline: Bool { hasNetworkPath && serverReachable }

    #if DEBUG
    /// Launch with `-SimulateOffline YES` to try offline behaviour without turning the network off.
    /// Debug builds only.
    static let simulateOffline = UserDefaults.standard.bool(forKey: "SimulateOffline")
    #endif

    @ObservationIgnored private let monitor = NWPathMonitor()
    @ObservationIgnored private var probe: Task<Void, Never>?

    private init() {
        monitor.pathUpdateHandler = { [weak self] path in
            var satisfied = path.status == .satisfied
            #if DEBUG
            if NetworkMonitor.simulateOffline { satisfied = false }
            #endif
            let expensive = path.isExpensive
            Task { @MainActor in
                guard let self else { return }
                let wasOnline = self.isOnline
                self.hasNetworkPath = satisfied
                self.isExpensive = expensive
                if satisfied, !self.serverReachable { self.startProbing() }
                if !wasOnline, self.isOnline { self.announceRestored() }
            }
        }
        monitor.start(queue: DispatchQueue(label: "in.lyfa.exlibris.network"))
    }

    /// Called by the API client after the server answered.
    func noteServerAnswered() {
        guard !serverReachable else { return }
        let wasOnline = isOnline
        serverReachable = true
        probe?.cancel()
        probe = nil
        if !wasOnline, isOnline { announceRestored() }
    }

    /// Called by the API client when a request failed because the server couldn't be reached.
    func noteServerUnreachable() {
        guard serverReachable else { return }
        serverReachable = false
        startProbing()
    }

    /// While the server is out of reach on a working network, check every 30 seconds so syncing
    /// resumes on its own once it's back (when the plane's Wi-Fi is paid for, say).
    private func startProbing() {
        guard probe == nil, hasNetworkPath else { return }
        probe = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(30))
                guard let self, !Task.isCancelled, self.hasNetworkPath, !self.serverReachable else { break }
                if await APIClient.shared.ping() { self.noteServerAnswered() }
            }
            // A cancelled probe was already let go by `noteServerAnswered`, and a newer one may have
            // started since: clearing `probe` here would let a third start alongside it.
            if !Task.isCancelled { self?.probe = nil }
        }
    }

    private func announceRestored() {
        NotificationCenter.default.post(name: .exLibrisNetworkRestored, object: nil)
    }

    /// Errors that mean "no connection to the server" rather than "the server said no".
    nonisolated static func isConnectivityError(_ error: Error) -> Bool {
        guard let error = error as? URLError else { return false }
        switch error.code {
        case .notConnectedToInternet, .networkConnectionLost, .cannotConnectToHost, .cannotFindHost,
             .timedOut, .dnsLookupFailed, .dataNotAllowed, .internationalRoamingOff, .callIsActive,
             .cannotLoadFromNetwork, .secureConnectionFailed, .serverCertificateUntrusted,
             .serverCertificateHasBadDate, .serverCertificateNotYetValid, .serverCertificateHasUnknownRoot,
             .badServerResponse, .resourceUnavailable:
            return true
        default:
            return false
        }
    }
}
