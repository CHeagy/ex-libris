#if os(iOS)
import UIKit

final class AppDelegate: NSObject, UIApplicationDelegate {
    func application(_ application: UIApplication,
                     didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]? = nil) -> Bool {
        _ = DownloadManager.shared // reconnect to background downloads early
        _ = NetworkMonitor.shared
        // Before any Watch message arrives: one can launch the app in the background.
        WatchBridge.shared.activate()
        return true
    }

    /// iOS relaunches the app in the background when downloads finish while it isn't running.
    func application(_ application: UIApplication, handleEventsForBackgroundURLSession identifier: String,
                     completionHandler: @escaping () -> Void) {
        DownloadManager.shared.backgroundCompletionHandler = completionHandler
    }
}
#endif
