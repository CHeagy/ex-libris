import AVFoundation
import MediaPlayer
import Observation
import OSLog

let progressLog = Logger(subsystem: "in.lyfa.exlibris", category: "progress")

enum SleepTimer: Equatable {
    case until(Date)
    case endOfChapter(Double)
}

struct PlayableTrack {
    let startOffset: Double
    let duration: Double
    let url: URL
    let needsAuth: Bool
}

struct NowPlayingItem {
    let itemId: String
    let episodeId: String?
    var title: String
    let author: String
    let duration: Double
    let chapters: [Chapter]
    var tracks: [PlayableTrack]
    var isLocal: Bool
}

@MainActor
@Observable
final class PlayerManager {
    static let shared = PlayerManager()

    // MARK: Observable state

    private(set) var current: NowPlayingItem?
    private(set) var isPlaying = false
    private(set) var isBuffering = false
    private(set) var isLoading = false
    private(set) var currentTime: Double = 0
    private(set) var playbackRate: Float
    private(set) var volume: Float
    private(set) var isMuted: Bool
    private(set) var sleepTimer: SleepTimer? {
        didSet {
            guard sleepTimer != oldValue else { return }
            sleepWarned = false
            #if os(macOS)
            MacNotifications.shared.sleepTimerChanged()
            #endif
        }
    }
    @ObservationIgnored private var sleepWarned = false
    private(set) var artwork: PlatformImage?
    private(set) var currentSeries: [SeriesRef] = []
    var errorMessage: String?

    static let rates: [Float] = [0.75, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0]

    var duration: Double { current?.duration ?? 0 }
    var title: String { current?.title ?? "" }
    var author: String { current?.author ?? "" }
    var chapters: [Chapter] { current?.chapters ?? [] }
    var isPlayingLocalFile: Bool { current?.isLocal == true }
    var currentChapter: Chapter? {
        chapters.last { $0.start <= currentTime + 0.25 }
    }
    var currentChapterIndex: Int? {
        currentChapter.flatMap { c in chapters.firstIndex(of: c) }
    }

    static var skipForwardInterval: Double {
        let v = UserDefaults.standard.double(forKey: "skipForward"); return v > 0 ? v : 30
    }
    static var skipBackwardInterval: Double {
        let v = UserDefaults.standard.double(forKey: "skipBackward"); return v > 0 ? v : 15
    }
    static var rewindOnResume: Bool {
        UserDefaults.standard.object(forKey: "rewindOnResume") as? Bool ?? true
    }
    static var pauseWhenOtherDevicePlays: Bool {
        UserDefaults.standard.object(forKey: "pauseWhenOtherDevicePlays") as? Bool ?? true
    }
    static var chapterProgressOnLockScreen: Bool {
        UserDefaults.standard.object(forKey: "chapterProgressOnLockScreen") as? Bool ?? true
    }

    static func rewindAmount(afterPause seconds: TimeInterval) -> Double {
        rewindSteps.first { seconds < $0.pausedUnder }?.rewind ?? 0
    }

    static let rewindSteps: [(pausedUnder: TimeInterval, rewind: Double)] = [
        (3600, 0),
        (.infinity, 15),
    ]

    // MARK: Private

    @ObservationIgnored private let api = APIClient.shared
    @ObservationIgnored private let player = AVPlayer()
    /// Every session this app opens is remembered, so a late update from an earlier one is never taken for
    /// another device.
    @ObservationIgnored private var serverSession: PlaybackSession? {
        didSet { if let id = serverSession?.id, !id.isEmpty { ownSessions.insert(id) } }
    }
    @ObservationIgnored private var ownSessions = Set<String>()
    @ObservationIgnored private var announce = false
    @ObservationIgnored private var announcedAt: Date?
    var serverSessionId: String? { serverSession?.id }
    @ObservationIgnored private var isAttachingSession = false
    @ObservationIgnored private var isSwitchingToStream = false
    @ObservationIgnored private var trackIndex = 0
    @ObservationIgnored private var timeObserver: Any?
    @ObservationIgnored private var statusObservation: NSKeyValueObservation?
    @ObservationIgnored private var itemStatusObservation: NSKeyValueObservation?
    @ObservationIgnored private var lastTick = Date()
    @ObservationIgnored private var lastSync = Date()
    @ObservationIgnored private var listenedSinceSync: Double = 0
    @ObservationIgnored private var isSyncing = false
    @ObservationIgnored private var syncAgain = false
    @ObservationIgnored private var recoveryAttempts = 0
    @ObservationIgnored private var resumeAfterInterruption = false
    @ObservationIgnored private var pausedAt: Date?
    @ObservationIgnored private var movedSinceSync = false
    @ObservationIgnored private var lastActivity: Double = 0

    private static var nowMillis: Double { Date().timeIntervalSince1970 * 1000 }

    private init() {
        let saved = UserDefaults.standard.float(forKey: "playbackRate")
        playbackRate = saved > 0 ? saved : 1.0
        volume = (UserDefaults.standard.object(forKey: "volume") as? NSNumber)?.floatValue ?? 1
        isMuted = UserDefaults.standard.bool(forKey: "volumeMuted")
        player.automaticallyWaitsToMinimizeStalling = true
        applyVolume()
        observePlayer()
        observeAudioSession()
        configureRemoteCommands()
        #if os(iOS)
        WidgetBridge.shared.cleanUpAtLaunch()
        #if DEBUG
        if UserDefaults.standard.bool(forKey: "WidgetDemo") { WidgetBridge.shared.showDemo() }
        #endif
        #endif
        NotificationCenter.default.addObserver(forName: .exLibrisDownloadsChanged, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { PlayerManager.shared.downloadsChanged() }
        }
    }

    // MARK: - Starting & stopping

    func isCurrent(itemId: String, episodeId: String? = nil) -> Bool {
        current?.itemId == itemId && current?.episodeId == episodeId
    }

    func play(itemId: String, episodeId: String? = nil, startAt: Double? = nil) async {
        if isCurrent(itemId: itemId, episodeId: episodeId) {
            if let startAt { seek(to: startAt) }
            resume()
            return
        }

        await stop()
        isLoading = true
        errorMessage = nil
        defer { isLoading = false }

        if let record = DownloadManager.shared.record(itemId: itemId, episodeId: episodeId), record.isComplete {
            let item = NowPlayingItem(itemId: itemId, episodeId: episodeId, title: record.title,
                                      author: record.author ?? record.podcastTitle ?? "", duration: record.duration,
                                      chapters: record.chapters, tracks: localTracks(record), isLocal: true)
            begin(item, at: startAt ?? rewound(savedPosition(itemId: itemId, episodeId: episodeId, duration: record.duration),
                                                itemId: itemId, episodeId: episodeId))
            Task { await attachServerSession() }
            return
        }

        do {
            let session = try await api.startPlayback(itemId: itemId, episodeId: episodeId)
            guard !session.audioTracks.isEmpty else {
                errorMessage = "This item has no playable audio."
                return
            }
            serverSession = session
            let item = NowPlayingItem(itemId: itemId, episodeId: episodeId, title: BookTitle.clean(session.displayTitle ?? ""),
                                      author: session.displayAuthor ?? "", duration: session.duration,
                                      chapters: session.chapters ?? [], tracks: streamingTracks(for: session), isLocal: false)
            let start = startAt ?? rewound(savedPosition(itemId: itemId, episodeId: episodeId, duration: session.duration,
                                                         serverTime: session.currentTime),
                                           itemId: itemId, episodeId: episodeId)
            begin(item, at: start)
        } catch {
            errorMessage = NetworkMonitor.shared.isOnline
                ? error.localizedDescription
                : "You're offline, and this isn't downloaded."
        }
    }

    private func begin(_ item: NowPlayingItem, at start: Double) {
        activateAudioSession()
        current = item
        let position = start >= item.duration - 5 ? 0 : max(0, start)
        currentTime = position
        recoveryAttempts = 0
        listenedSinceSync = 0
        movedSinceSync = false
        lastActivity = Self.nowMillis
        lastSync = Date()
        announce = true
        announcedAt = nil
        artwork = ImageCache.shared.cached(itemId: item.itemId)
        currentSeries = DownloadManager.shared.record(itemId: item.itemId, episodeId: item.episodeId)?.series ?? []
        loadTrack(containing: position, autoplay: true)
        updateNowPlaying()
        NotificationCenter.default.post(name: .exLibrisPlayerSessionChanged, object: nil)
        if artwork == nil {
            Task {
                artwork = await ImageCache.shared.cover(itemId: item.itemId)
                updateNowPlaying()
            }
        }
        if item.episodeId == nil, !item.isLocal || currentSeries.isEmpty {
            Task {
                guard let full = try? await api.item(item.itemId), isCurrent(itemId: item.itemId) else { return }
                currentSeries = full.media.metadata.series?.items ?? []
                if current?.title != full.title {
                    current?.title = full.title
                    updateNowPlaying()
                }
            }
        }
    }

    private func rewound(_ position: Double, itemId: String, episodeId: String?) -> Double {
        guard Self.rewindOnResume, position > 0 else { return position }
        let serverUpdate = AppModel.shared.progress(itemId: itemId, episodeId: episodeId)?.lastUpdate ?? 0
        let localUpdate = LocalProgressStore.shared.entry(itemId: itemId, episodeId: episodeId)?.updatedAt ?? 0
        let lastSaved = max(serverUpdate, localUpdate)
        guard lastSaved > 0 else { return position }
        let pause = Date().timeIntervalSince1970 - lastSaved / 1000
        let back = Self.rewindAmount(afterPause: pause)
        progressLog.info("start \(pause, format: .fixed(precision: 1), privacy: .public)s after last save: rewind \(back, privacy: .public)s from \(position, format: .fixed(precision: 1), privacy: .public)")
        return max(0, position - back)
    }

    private func savedPosition(itemId: String, episodeId: String?, duration: Double, serverTime: Double? = nil) -> Double {
        let server = AppModel.shared.serverProgress(itemId: itemId, episodeId: episodeId)
        let local = LocalProgressStore.shared.entry(itemId: itemId, episodeId: episodeId)
        if let local, local.updatedAt > (server?.lastUpdate ?? 0) { return local.currentTime }
        if let serverTime { return serverTime }
        if let server { return server.isFinished ? 0 : server.currentTime }
        return local?.currentTime ?? 0
    }

    private func attachServerSession() async {
        guard let item = current, item.isLocal, serverSession == nil, !isAttachingSession,
              NetworkMonitor.shared.isOnline else { return }
        isAttachingSession = true
        defer { isAttachingSession = false }
        guard let session = try? await api.startPlayback(itemId: item.itemId, episodeId: item.episodeId),
              isCurrent(itemId: item.itemId, episodeId: item.episodeId) else { return }
        serverSession = session
        await LocalProgressStore.shared.flushPending()
    }

    func stop(markFinished: Bool = false) async {
        guard let item = current else { return }
        player.pause()
        player.replaceCurrentItem(with: nil)
        let time = markFinished ? item.duration : currentTime
        let listened = listenedSinceSync
        let changed = markFinished || listened >= 1 || movedSinceSync
        let session = serverSession
        listenedSinceSync = 0
        movedSinceSync = false
        serverSession = nil
        current = nil
        currentSeries = []
        sleepTimer = nil
        artwork = nil
        MPNowPlayingInfoCenter.default().nowPlayingInfo = nil
        #if os(macOS)
        MPNowPlayingInfoCenter.default().playbackState = .stopped
        #else
        WidgetBridge.shared.clear()
        WatchBridge.shared.clear()
        #endif
        NotificationCenter.default.post(name: .exLibrisPlayerSessionChanged, object: nil)

        guard changed else {
            progressLog.info("stop: nothing played or moved, closing without a position")
            if let session { Task { try? await api.closeSessionWithoutProgress(session.id) } }
            return
        }

        AppModel.shared.updateLocalProgress(itemId: item.itemId, episodeId: item.episodeId,
                                            currentTime: time, duration: item.duration, isFinished: markFinished)
        let store = LocalProgressStore.shared
        store.record(itemId: item.itemId, episodeId: item.episodeId, currentTime: time, duration: item.duration,
                     pending: true, addListening: listened)

        Task {
            var waits = 0
            while isSyncing, waits < 150 { try? await Task.sleep(for: .milliseconds(100)); waits += 1 }
            let unsent = store.entry(itemId: item.itemId, episodeId: item.episodeId)?.unsentListening ?? 0
            var saved = false
            if let session {
                saved = (try? await api.closeSession(session.id, currentTime: time, timeListened: unsent, duration: item.duration)) != nil
            }
            if markFinished {
                saved = (try? await api.setFinished(itemId: item.itemId, episodeId: item.episodeId, finished: true)) != nil
            }
            if saved {
                store.markSynced(itemId: item.itemId, episodeId: item.episodeId, listening: session == nil ? 0 : unsent)
            } else {
                await store.flushPending()
            }
            await AppModel.shared.refreshProgress()
        }
    }

    // MARK: - Transport

    func resume() {
        guard current != nil else { return }
        activateAudioSession()
        if let pausedAt, Self.rewindOnResume {
            let away = Date().timeIntervalSince(pausedAt)
            let back = Self.rewindAmount(afterPause: away)
            self.pausedAt = nil
            let from = currentTime
            if back > 0 { seek(to: max(currentChapterStartForRewind, currentTime - back)) }
            progressLog.info("resume after \(away, format: .fixed(precision: 1), privacy: .public)s paused: rewind \(back, privacy: .public)s, \(from, format: .fixed(precision: 1), privacy: .public) -> \(self.currentTime, format: .fixed(precision: 1), privacy: .public)")
        }
        pausedAt = nil
        if player.currentItem == nil { loadTrack(containing: currentTime, autoplay: false) }
        player.playImmediately(atRate: playbackRate)
        lastTick = Date()
        announce = true
        announcedAt = nil
        updateNowPlaying()
    }

    func isOwnSession(_ sessionId: String) -> Bool { ownSessions.contains(sessionId) }

    /// Another device on this account reported playback (Pause When Another Device Plays).
    func otherDevicePlayed(sessionId: String?) {
        guard Handoff.shouldPause(enabled: Self.pauseWhenOtherDevicePlays, isPlaying: isPlaying, sessionId: sessionId,
                                  isOwnSession: isOwnSession,
                                  sinceAnnounced: announcedAt.map { Date().timeIntervalSince($0) }) else { return }
        progressLog.info("pausing: another device is playing")
        pause()
    }

    func pause() {
        let wasPlaying = isPlaying || player.rate > 0
        player.pause()
        updateNowPlaying()
        if wasPlaying { Task { await sync() } }
    }

    func togglePlayPause() { isPlaying ? pause() : resume() }

    private var currentChapterStartForRewind: Double {
        guard let chapter = currentChapter, currentTime - chapter.start > 5 else { return 0 }
        return chapter.start
    }

    func skipForward() { seek(to: currentTime + Self.skipForwardInterval) }
    func skipBackward() { seek(to: currentTime - Self.skipBackwardInterval) }

    func nextChapter() {
        guard let i = currentChapterIndex, i + 1 < chapters.count else { return }
        seek(to: chapters[i + 1].start)
    }

    func previousChapter() {
        guard let i = currentChapterIndex else { seek(to: 0); return }
        if currentTime - chapters[i].start > 3 || i == 0 {
            seek(to: chapters[i].start)
        } else {
            seek(to: chapters[i - 1].start)
        }
    }

    func seek(to time: Double) { seek(to: time, byUser: true) }

    private func seek(to time: Double, byUser: Bool) {
        guard let item = current, !item.tracks.isEmpty else { return }
        if byUser {
            movedSinceSync = true
            lastActivity = Self.nowMillis
        }
        let t = min(max(0, time), max(0, item.duration - 1))
        let index = trackIndex(for: t)
        if index == trackIndex, player.currentItem != nil {
            let offset = t - item.tracks[index].startOffset
            player.seek(to: CMTime(seconds: offset, preferredTimescale: 1000))
        } else {
            loadTrack(containing: t, autoplay: isPlaying)
        }
        currentTime = t
        if !isPlaying { pausedAt = nil }
        if case .endOfChapter = sleepTimer, let chapter = currentChapter {
            sleepTimer = .endOfChapter(chapter.end)
        }
        updateNowPlaying()
    }

    func setRate(_ rate: Float) {
        playbackRate = rate
        UserDefaults.standard.set(rate, forKey: "playbackRate")
        if isPlaying { player.rate = rate }
        updateNowPlaying()
    }

    var volumeText: String { isMuted ? "Muted" : "\(Int((volume * 100).rounded()))%" }

    func setVolume(_ level: Float) {
        volume = (min(max(level, 0), 1) * 100).rounded() / 100
        if isMuted && volume > 0 { isMuted = false }
        saveVolume()
    }

    func changeVolume(by step: Float) {
        if isMuted && step < 0 { return }
        setVolume(volume + step)
    }

    func toggleMute() {
        isMuted.toggle()
        if !isMuted && volume == 0 { volume = 0.5 }
        saveVolume()
    }

    private func saveVolume() {
        UserDefaults.standard.set(volume, forKey: "volume")
        UserDefaults.standard.set(isMuted, forKey: "volumeMuted")
        applyVolume()
    }

    private func applyVolume() {
        player.volume = volume
        player.isMuted = isMuted
    }

    func cycleRate() {
        let i = Self.rates.firstIndex(of: playbackRate) ?? 1
        setRate(Self.rates[(i + 1) % Self.rates.count])
    }

    func setSleepTimer(minutes: Int?) {
        sleepTimer = minutes.map { .until(Date().addingTimeInterval(Double($0) * 60)) }
        updateNowPlaying()
    }

    func addSleepTime(minutes: Int) {
        let base: Date
        if case .until(let date) = sleepTimer, date > Date() { base = date } else { base = Date() }
        sleepTimer = .until(base.addingTimeInterval(Double(minutes) * 60))
    }

    private func warnBeforeSleep(now: Date) {
        guard !sleepWarned, isPlaying, let sleepTimer else { return }
        let remaining: Double
        switch sleepTimer {
        case .until(let date): remaining = date.timeIntervalSince(now)
        case .endOfChapter(let end): remaining = (end - currentTime) / Double(max(playbackRate, 0.1))
        }
        guard remaining <= 60, remaining > 1 else { return }
        sleepWarned = true
        #if os(macOS)
        if case .endOfChapter = sleepTimer {
            MacNotifications.shared.sleepTimerEnding(title: title, endOfChapter: true, itemId: current?.itemId)
        } else {
            MacNotifications.shared.sleepTimerEnding(title: title, endOfChapter: false, itemId: current?.itemId)
        }
        #endif
    }

    func setSleepTimerEndOfChapter() {
        sleepTimer = currentChapter.map { .endOfChapter($0.end) }
        updateNowPlaying()
    }

    // MARK: - Tracks

    private func localTracks(_ record: DownloadRecord) -> [PlayableTrack] {
        record.tracks.map {
            PlayableTrack(startOffset: $0.startOffset, duration: $0.duration,
                          url: DownloadManager.shared.localFileURL(record, track: $0), needsAuth: false)
        }
    }

    private func downloadsChanged() {
        guard let item = current, !item.isLocal else { return }
        if let record = DownloadManager.shared.record(itemId: item.itemId, episodeId: item.episodeId),
           record.isComplete, !record.tracks.isEmpty {
            let wasPlaying = isPlaying || player.rate > 0
            let time = currentTime
            current?.tracks = localTracks(record)
            current?.isLocal = true
            loadTrack(containing: time, autoplay: wasPlaying)
            currentTime = time
            recoveryAttempts = 0
            NotificationCenter.default.post(name: .exLibrisPlayerSessionChanged, object: nil)
        }
    }

    func switchToStreaming() async -> Bool {
        guard let item = current, item.isLocal, !isSwitchingToStream, NetworkMonitor.shared.isOnline else { return false }
        isSwitchingToStream = true
        defer { isSwitchingToStream = false }
        let wasPlaying = isPlaying || player.rate > 0
        let time = currentTime
        player.pause()
        if let old = serverSession {
            await sync()
            try? await api.closeSessionWithoutProgress(old.id)
            serverSession = nil
        }
        guard let session = try? await api.startPlayback(itemId: item.itemId, episodeId: item.episodeId),
              isCurrent(itemId: item.itemId, episodeId: item.episodeId) else { return false }
        serverSession = session
        current?.tracks = streamingTracks(for: session)
        current?.isLocal = false
        loadTrack(containing: time, autoplay: wasPlaying)
        currentTime = time
        NotificationCenter.default.post(name: .exLibrisPlayerSessionChanged, object: nil)
        return true
    }

    private func streamingTracks(for session: PlaybackSession) -> [PlayableTrack] {
        let transcode = session.playMethod == .transcode
        return session.audioTracks.compactMap { track in
            let path = transcode ? track.contentUrl : "public/session/\(session.id)/track/\(track.index ?? 1)"
            guard let url = try? api.url(path) else { return nil }
            return PlayableTrack(startOffset: track.startOffset, duration: track.duration, url: url, needsAuth: transcode)
        }
    }

    private func trackIndex(for time: Double) -> Int {
        guard let tracks = current?.tracks else { return 0 }
        return tracks.lastIndex { $0.startOffset <= time + 0.01 } ?? 0
    }

    private func loadTrack(containing time: Double, autoplay: Bool) {
        guard let item = current, !item.tracks.isEmpty else { return }
        let index = trackIndex(for: time)
        let track = item.tracks[index]
        trackIndex = index

        var options: [String: Any] = [:]
        if track.needsAuth, let token = api.currentAccessToken {
            options["AVURLAssetHTTPHeaderFieldsKey"] = ["Authorization": "Bearer \(token)"]
        }
        let playerItem = AVPlayerItem(asset: AVURLAsset(url: track.url, options: options))
        playerItem.audioTimePitchAlgorithm = .timeDomain
        itemStatusObservation = playerItem.observe(\.status) { [weak self] observed, _ in
            guard observed.status == .failed else { return }
            Task { @MainActor in await self?.handlePlaybackFailure(observed.error) }
        }
        player.replaceCurrentItem(with: playerItem)

        let offset = time - track.startOffset
        if offset > 0.5 {
            player.seek(to: CMTime(seconds: offset, preferredTimescale: 1000))
        }
        if autoplay { player.playImmediately(atRate: playbackRate) }
    }

    private func trackDidFinish() {
        guard let item = current else { return }
        if trackIndex + 1 < item.tracks.count {
            loadTrack(containing: item.tracks[trackIndex + 1].startOffset, autoplay: true)
        } else if currentTime >= item.duration - 60 {
            currentTime = item.duration
            #if os(macOS)
            MacNotifications.shared.finished(itemId: item.itemId, episodeId: item.episodeId, title: item.title, author: item.author)
            #endif
            Task { await stop(markFinished: true) }
        } else {
            Task { await handlePlaybackFailure(nil) }
        }
    }

    private func handlePlaybackFailure(_ error: Error?) async {
        if isPlayingLocalFile {
            if !(await switchToStreaming()) {
                errorMessage = NetworkMonitor.shared.isOnline
                    ? "The downloaded file couldn't be played, and the server couldn't stream it either."
                    : "The download couldn't be played. Download it again when you're online."
            }
            return
        }
        guard recoveryAttempts < 2 else {
            errorMessage = error?.localizedDescription ?? "Playback failed."
            return
        }
        recoveryAttempts += 1
        await recoverSession()
    }

    private func recoverSession() async {
        guard let item = current else { return }
        if item.isLocal {
            serverSession = nil
            await attachServerSession()
            return
        }
        let wasPlaying = isPlaying || player.rate > 0
        let time = currentTime
        guard let fresh = try? await api.startPlayback(itemId: item.itemId, episodeId: item.episodeId),
              isCurrent(itemId: item.itemId, episodeId: item.episodeId) else { return }
        serverSession = fresh
        current?.tracks = streamingTracks(for: fresh)
        loadTrack(containing: time, autoplay: wasPlaying)
        currentTime = time
    }

    // MARK: - Progress sync

    func sync() async {
        guard !isSyncing else {
            syncAgain = true
            return
        }
        repeat {
            syncAgain = false
            await syncOnce()
        } while syncAgain
    }

    private func syncOnce() async {
        guard let item = current else { return }
        let listened = listenedSinceSync
        guard listened >= 1 || movedSinceSync else {
            progressLog.info("sync skipped: nothing played or moved on this device")
            return
        }
        isSyncing = true
        defer { isSyncing = false }
        let time = currentTime
        listenedSinceSync = 0
        movedSinceSync = false
        lastSync = Date()
        if announce { announcedAt = Date() }
        announce = false

        let store = LocalProgressStore.shared
        store.record(itemId: item.itemId, episodeId: item.episodeId, currentTime: time, duration: item.duration,
                     pending: true, addListening: listened)
        AppModel.shared.updateLocalProgress(itemId: item.itemId, episodeId: item.episodeId,
                                            currentTime: time, duration: item.duration)

        guard let session = serverSession else {
            await attachServerSession()
            return
        }
        let unsent = store.entry(itemId: item.itemId, episodeId: item.episodeId)?.unsentListening ?? listened
        do {
            try await api.syncSession(session.id, currentTime: time, timeListened: unsent, duration: item.duration)
            store.markSynced(itemId: item.itemId, episodeId: item.episodeId, listening: unsent)
            progressLog.info("synced \(time, privacy: .public)s, listened \(unsent, privacy: .public)s")
        } catch APIError.http(let code, _) where code == 404 {
            await recoverSession()
        } catch {
            progressLog.info("sync failed, kept on device: \(time, privacy: .public)s (\(error.localizedDescription, privacy: .public))")
        }
    }

    func adoptNewerProgressFromServer() {
        guard let item = current, !isPlaying, !isLoading, listenedSinceSync < 1, !movedSinceSync,
              let server = AppModel.shared.progress(itemId: item.itemId, episodeId: item.episodeId),
              let updated = server.lastUpdate, updated > lastActivity + 2000,
              !server.isFinished, abs(server.currentTime - currentTime) > 5 else { return }
        progressLog.info("adopting newer progress from another device: \(server.currentTime, privacy: .public)s")
        seek(to: server.currentTime, byUser: false)
        lastActivity = updated
        pausedAt = nil
    }

    private func tick() {
        guard let item = current, trackIndex < item.tracks.count else { return }
        let t = player.currentTime().seconds
        guard t.isFinite else { return }

        let now = Date()
        if player.timeControlStatus == .playing {
            let delta = now.timeIntervalSince(lastTick)
            if delta > 0, delta < 5 { listenedSinceSync += delta }
            recoveryAttempts = 0
            lastActivity = now.timeIntervalSince1970 * 1000
        }
        lastTick = now

        let previousChapter = currentChapter?.id
        currentTime = item.tracks[trackIndex].startOffset + t
        if currentChapter?.id != previousChapter { updateNowPlaying() }

        warnBeforeSleep(now: now)

        switch sleepTimer {
        case .until(let date) where now >= date:
            sleepTimer = nil
            pause()
        case .endOfChapter(let end) where currentTime >= end - 0.5:
            sleepTimer = nil
            pause()
        default: break
        }

        // The first sync after starting or resuming goes out after a second, so other devices pause promptly.
        if isPlaying, now.timeIntervalSince(lastSync) >= 15 || (announce && listenedSinceSync >= 1) {
            Task { await sync() }
        }
    }

    // MARK: - Observers

    private func observePlayer() {
        timeObserver = player.addPeriodicTimeObserver(forInterval: CMTime(seconds: 0.5, preferredTimescale: 600), queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.tick() }
        }
        statusObservation = player.observe(\.timeControlStatus) { [weak self] player, _ in
            Task { @MainActor in
                guard let self else { return }
                let playing = player.timeControlStatus != .paused
                let changed = playing != self.isPlaying
                if changed { self.pausedAt = playing ? nil : Date() }
                self.isPlaying = playing
                self.isBuffering = player.timeControlStatus == .waitingToPlayAtSpecifiedRate
                if changed { self.updateNowPlaying() }
            }
        }
        NotificationCenter.default.addObserver(forName: AVPlayerItem.didPlayToEndTimeNotification, object: nil, queue: .main) { [weak self] note in
            MainActor.assumeIsolated {
                guard let self, (note.object as? AVPlayerItem) === self.player.currentItem else { return }
                self.trackDidFinish()
            }
        }
    }

    #if os(iOS)
    private func activateAudioSession() {
        let audio = AVAudioSession.sharedInstance()
        try? audio.setCategory(.playback, mode: .spokenAudio, policy: .longFormAudio)
        try? audio.setActive(true)
    }

    private func observeAudioSession() {
        let center = NotificationCenter.default
        center.addObserver(forName: AVAudioSession.interruptionNotification, object: nil, queue: .main) { [weak self] note in
            MainActor.assumeIsolated {
                guard let self,
                      let raw = note.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt,
                      let type = AVAudioSession.InterruptionType(rawValue: raw) else { return }
                switch type {
                case .began:
                    self.resumeAfterInterruption = self.isPlaying
                case .ended:
                    let opts = (note.userInfo?[AVAudioSessionInterruptionOptionKey] as? UInt).map { AVAudioSession.InterruptionOptions(rawValue: $0) } ?? []
                    if opts.contains(.shouldResume), self.resumeAfterInterruption { self.resume() }
                    self.resumeAfterInterruption = false
                @unknown default: break
                }
            }
        }
        center.addObserver(forName: AVAudioSession.mediaServicesWereResetNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, self.current != nil else { return }
                self.activateAudioSession()
                self.loadTrack(containing: self.currentTime, autoplay: false)
            }
        }
    }
    #else
    private func activateAudioSession() {}
    private func observeAudioSession() {}
    #endif

    // MARK: - Lock screen / CarPlay controls

    private func configureRemoteCommands() {
        let c = MPRemoteCommandCenter.shared()

        c.playCommand.addTarget { [weak self] _ in
            return Self.onMain { self?.resume() }
        }
        c.pauseCommand.addTarget { [weak self] _ in
            return Self.onMain { self?.pause() }
        }
        c.togglePlayPauseCommand.addTarget { [weak self] _ in
            return Self.onMain { self?.togglePlayPause() }
        }
        c.skipForwardCommand.addTarget { [weak self] _ in
            return Self.onMain { self?.skipForward() }
        }
        c.skipBackwardCommand.addTarget { [weak self] _ in
            return Self.onMain { self?.skipBackward() }
        }
        c.nextTrackCommand.addTarget { [weak self] _ in
            return Self.onMain { self?.nextChapter() }
        }
        c.previousTrackCommand.addTarget { [weak self] _ in
            return Self.onMain { self?.previousChapter() }
        }
        c.changePlaybackPositionCommand.addTarget { [weak self] event in
            guard let event = event as? MPChangePlaybackPositionCommandEvent else { return .commandFailed }
            return Self.onMain { self?.seekFromLockScreen(to: event.positionTime) }
        }
        c.changePlaybackRateCommand.supportedPlaybackRates = Self.rates.map { NSNumber(value: $0) }
        c.changePlaybackRateCommand.addTarget { [weak self] event in
            guard let event = event as? MPChangePlaybackRateCommandEvent else { return .commandFailed }
            return Self.onMain { self?.setRate(event.playbackRate) }
        }
        updateSkipIntervals()
    }

    nonisolated private static func onMain(_ body: @escaping @MainActor () -> Void) -> MPRemoteCommandHandlerStatus {
        Task { @MainActor in body() }
        return .success
    }

    func updateSkipIntervals() {
        let c = MPRemoteCommandCenter.shared()
        c.skipForwardCommand.preferredIntervals = [NSNumber(value: Self.skipForwardInterval)]
        c.skipBackwardCommand.preferredIntervals = [NSNumber(value: Self.skipBackwardInterval)]
    }

    private var lockScreenChapter: Chapter? {
        guard Self.chapterProgressOnLockScreen, chapters.count > 1, let chapter = currentChapter,
              chapter.end > chapter.start else { return nil }
        return chapter
    }

    private func seekFromLockScreen(to position: Double) {
        seek(to: (lockScreenChapter?.start ?? 0) + position)
    }

    func refreshNowPlayingInfo() { updateNowPlaying() }

    private func updateNowPlaying() {
        guard current != nil else { return }
        let chapter = lockScreenChapter
        var info: [String: Any] = [
            MPMediaItemPropertyTitle: title,
            MPMediaItemPropertyArtist: author,
            MPMediaItemPropertyAlbumTitle: currentChapter?.title ?? title,
            MPMediaItemPropertyPlaybackDuration: chapter.map { $0.end - $0.start } ?? duration,
            MPNowPlayingInfoPropertyElapsedPlaybackTime: chapter.map { currentTime - $0.start } ?? currentTime,
            MPNowPlayingInfoPropertyPlaybackRate: isPlaying ? Double(playbackRate) : 0.0,
            MPNowPlayingInfoPropertyDefaultPlaybackRate: Double(playbackRate),
            MPNowPlayingInfoPropertyMediaType: MPNowPlayingInfoMediaType.audio.rawValue,
        ]
        if let i = currentChapterIndex {
            info[MPNowPlayingInfoPropertyChapterNumber] = i
            info[MPNowPlayingInfoPropertyChapterCount] = chapters.count
        }
        if let artwork { info[MPMediaItemPropertyArtwork] = Self.makeArtwork(artwork) }
        MPNowPlayingInfoCenter.default().nowPlayingInfo = info
        #if os(macOS)
        MPNowPlayingInfoCenter.default().playbackState = isPlaying ? .playing : .paused
        #else
        WidgetBridge.shared.update(player: self)
        WatchBridge.shared.update(player: self)
        #endif
    }

    nonisolated private static func makeArtwork(_ image: PlatformImage) -> MPMediaItemArtwork {
        MPMediaItemArtwork(boundsSize: image.size) { _ in image }
    }
}

/// When playback on another device pauses this one.
enum Handoff {
    /// After this device first reports that it's playing, updates from other devices are ignored this long: the
    /// device that was playing sends one last update as it pauses, which must not pause this one in turn.
    static let grace: TimeInterval = 3

    /// Only updates naming a playback session this device didn't open count; edits without a session (marking
    /// finished, progress edits) don't. `sinceAnnounced` is nil until this device has reported playing.
    static func shouldPause(enabled: Bool, isPlaying: Bool, sessionId: String?, isOwnSession: (String) -> Bool,
                            sinceAnnounced: TimeInterval?) -> Bool {
        guard enabled, isPlaying, let sessionId, !sessionId.isEmpty, !isOwnSession(sessionId),
              let sinceAnnounced else { return false }
        return sinceAnnounced >= grace
    }
}
