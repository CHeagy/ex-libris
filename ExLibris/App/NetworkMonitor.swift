import Foundation
import Network
import Observation

extension Notification.Name {
    static let exLibrisNetworkRestored = Notification.Name("exLibrisNetworkRestored")
}

@MainActor
@Observable
final class NetworkMonitor {
    static let shared = NetworkMonitor()

    private(set) var hasNetworkPath = true
    private(set) var serverReachable = true
    private(set) var isExpensive = false

    var isOnline: Bool { hasNetworkPath && serverReachable }

    #if DEBUG
    nonisolated static let simulateOffline = UserDefaults.standard.bool(forKey: "SimulateOffline")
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

    func noteServerAnswered() {
        guard !serverReachable else { return }
        let wasOnline = isOnline
        serverReachable = true
        probe?.cancel()
        probe = nil
        if !wasOnline, isOnline { announceRestored() }
    }

    func noteServerUnreachable() {
        guard serverReachable else { return }
        serverReachable = false
        startProbing()
    }

    private func startProbing() {
        guard probe == nil, hasNetworkPath else { return }
        probe = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(30))
                guard let self, !Task.isCancelled, self.hasNetworkPath, !self.serverReachable else { break }
                if await APIClient.shared.ping() { self.noteServerAnswered() }
            }
            if !Task.isCancelled { self?.probe = nil }
        }
    }

    private func announceRestored() {
        NotificationCenter.default.post(name: .exLibrisNetworkRestored, object: nil)
    }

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
