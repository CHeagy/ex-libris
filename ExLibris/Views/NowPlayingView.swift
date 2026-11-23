import AVKit
import SwiftUI

struct NowPlayingView: View {
    @Environment(PlayerManager.self) private var player
    @Environment(Router.self) private var router
    @Environment(\.dismiss) private var dismiss
    @State private var scrubValue: Double?
    @State private var showChapters = false

    private var range: ClosedRange<Double> { player.scrubRange }

    var body: some View {
        VStack(spacing: 20) {
            ZStack {
                #if os(iOS)
                Capsule().fill(.secondary.opacity(0.5)).frame(width: 40, height: 5)
                #endif
                if let current = player.current {
                    HStack {
                        #if os(macOS)
                        Button("Close") { dismiss() }
                            .keyboardShortcut(.cancelAction)
                        #endif
                        if current.isLocal {
                            Label("Downloaded", systemImage: "arrow.down.circle.fill")
                                .font(.caption.weight(.medium)).foregroundStyle(.secondary)
                        }
                        Spacer()
                        Menu {
                            ItemMenuItems(itemId: current.itemId, episodeId: current.episodeId,
                                          isPodcast: current.episodeId != nil, inSeries: !player.currentSeries.isEmpty,
                                          fromPlayer: true)
                        } label: {
                            Image(systemName: "ellipsis.circle").font(.title2)
                                .frame(width: 44, height: 44)
                        }
                        .accessibilityLabel("More")
                    }
                }
            }
            .padding(.top, 8)

            if let current = player.current {
                CoverView(itemId: current.itemId, cornerRadius: 14)
                    .frame(maxWidth: 320)
                    .shadow(color: .black.opacity(0.3), radius: 20, y: 10)
                    .scaleEffect(player.isPlaying ? 1 : 0.92)
                    .animation(.spring(duration: 0.4), value: player.isPlaying)
                    .contextMenu {
                        ItemMenuItems(itemId: current.itemId, episodeId: current.episodeId,
                                      isPodcast: current.episodeId != nil, inSeries: !player.currentSeries.isEmpty,
                                      fromPlayer: true)
                    }

                VStack(spacing: 4) {
                    // Tap the title or author to open their page.
                    Button { router.showFromPlayer(.item(current.itemId)) } label: {
                        Text(player.title).font(.title3.bold()).multilineTextAlignment(.center).lineLimit(2)
                    }
                    .buttonStyle(.plain)
                    Button {
                        router.showFromPlayer(current.episodeId == nil ? .authorsOf(itemId: current.itemId) : .item(current.itemId))
                    } label: {
                        Text(player.author).foregroundStyle(.secondary).lineLimit(1)
                    }
                    .buttonStyle(.plain)
                    if let chapter = player.currentChapter {
                        Button { showChapters = true } label: {
                            Label(chapter.title, systemImage: "list.bullet").font(.subheadline).lineLimit(1)
                        }
                    }
                }
                .padding(.horizontal)

                scrubber
                controls
                bottomBar
            } else {
                Spacer()
                ContentUnavailableView("Nothing playing", systemImage: "headphones")
            }
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 24)
        #if os(macOS)
        .padding(.bottom, 20)
        .frame(width: 440, height: 720)
        #endif
        .sheet(isPresented: $showChapters) { ChapterList() }
        .playerErrorAlert(player)
        .onChange(of: player.current == nil) { _, isNil in if isNil { dismiss() } }
    }

    private var scrubber: some View {
        let value = scrubValue ?? min(max(player.currentTime, range.lowerBound), range.upperBound)
        return VStack(spacing: 4) {
            Slider(value: Binding(get: { value }, set: { scrubValue = $0 }), in: range, onEditingChanged: { editing in
                if !editing, let v = scrubValue {
                    player.seek(to: v)
                    scrubValue = nil
                }
            })
            HStack {
                Text((value - range.lowerBound).clock)
                Spacer()
                if player.currentChapter != nil {
                    Text("\(max(0, player.duration - player.currentTime).shortDuration) left in book")
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Text("-" + (range.upperBound - value).clock)
            }
            .font(.caption.monospacedDigit())
            .foregroundStyle(.secondary)
        }
    }

    private var controls: some View {
        HStack {
            Button { player.previousChapter() } label: { Image(systemName: "backward.end.fill").font(.title2) }
                .disabled(player.chapters.isEmpty)
            Spacer()
            Button { player.skipBackward() } label: {
                Image(systemName: "gobackward.\(Int(PlayerManager.skipBackwardInterval))").font(.system(size: 34))
            }
            Spacer()
            Button { player.togglePlayPause() } label: {
                ZStack {
                    Circle().fill(.tint).frame(width: 76, height: 76)
                    if player.isBuffering {
                        ProgressView().tint(.white)
                    } else {
                        Image(systemName: player.isPlaying ? "pause.fill" : "play.fill")
                            .font(.system(size: 32)).foregroundStyle(.white)
                    }
                }
            }
            Spacer()
            Button { player.skipForward() } label: {
                Image(systemName: "goforward.\(Int(PlayerManager.skipForwardInterval))").font(.system(size: 34))
            }
            Spacer()
            Button { player.nextChapter() } label: { Image(systemName: "forward.end.fill").font(.title2) }
                .disabled(player.chapters.isEmpty)
        }
        .buttonStyle(.plain)
    }

    private var bottomBar: some View {
        HStack {
            Menu {
                ForEach(PlayerManager.rates, id: \.self) { rate in
                    Button { player.setRate(rate) } label: {
                        if rate == player.playbackRate { Label(rate.rateLabel, systemImage: "checkmark") } else { Text(rate.rateLabel) }
                    }
                }
            } label: {
                Text(player.playbackRate.rateLabel).font(.headline.monospacedDigit()).frame(minWidth: 56)
            }

            Spacer()

            Menu {
                SleepTimerItems()
            } label: {
                SleepTimerLabel()
            }

            Spacer()

            RoutePicker().frame(width: 44, height: 44)
        }
        .font(.title3)
        .padding(.top, 8)
    }
}

struct SleepTimerLabel: View {
    @Environment(PlayerManager.self) private var player

    var body: some View {
        switch player.sleepTimer {
        case .until(let date):
            TimelineView(.periodic(from: .now, by: 1)) { context in
                Label(max(0, date.timeIntervalSince(context.date)).clock, systemImage: "moon.zzz.fill")
                    .font(.subheadline.monospacedDigit())
            }
        case .endOfChapter:
            Label("Chapter end", systemImage: "moon.zzz.fill").font(.subheadline)
        case nil:
            Image(systemName: "moon.zzz")
        }
    }
}

struct ChapterList: View {
    @Environment(PlayerManager.self) private var player
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            ScrollViewReader { proxy in
                List(player.chapters) { chapter in
                    Button {
                        player.seek(to: chapter.start)
                        dismiss()
                    } label: {
                        HStack {
                            Text(chapter.title)
                                .fontWeight(chapter.id == player.currentChapter?.id ? .bold : .regular)
                            Spacer()
                            Text(chapter.start.clock).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                        }
                    }
                    .tint(.primary)
                    .id(chapter.id)
                    .listRowBackground(chapter.id == player.currentChapter?.id ? Color.accentColor.opacity(0.15) : nil)
                }
                .onAppear { if let id = player.currentChapter?.id { proxy.scrollTo(id, anchor: .center) } }
            }
            .navigationTitle("Chapters")
            .inlineTitle()
            .toolbar {
                ToolbarItem(placement: .confirmationAction) { Button("Done") { dismiss() } }
            }
        }
        #if os(macOS)
        .frame(width: 420, height: 520)
        #endif
    }
}

/// AirPlay / Bluetooth output picker.
#if os(iOS)
struct RoutePicker: UIViewRepresentable {
    func makeUIView(context: Context) -> AVRoutePickerView {
        let view = AVRoutePickerView()
        view.prioritizesVideoDevices = false
        return view
    }
    func updateUIView(_ uiView: AVRoutePickerView, context: Context) {}
}
#else
struct RoutePicker: NSViewRepresentable {
    func makeNSView(context: Context) -> AVRoutePickerView {
        let view = AVRoutePickerView()
        view.isRoutePickerButtonBordered = false
        return view
    }
    func updateNSView(_ nsView: AVRoutePickerView, context: Context) {}
}
#endif

extension PlayerManager {
    /// The scrubber covers the current chapter when there are chapters, otherwise the whole item.
    var scrubRange: ClosedRange<Double> {
        if let c = currentChapter, c.end > c.start { return c.start...c.end }
        return 0...max(duration, 1)
    }
}

/// Sleep timer choices, shared by the Now Playing screen, the Mac player bar and the Controls menu.
struct SleepTimerItems: View {
    @Environment(PlayerManager.self) private var player

    var body: some View {
        Button("Off") { player.setSleepTimer(minutes: nil) }
        ForEach([5, 10, 15, 30, 45, 60], id: \.self) { m in
            Button("\(m) minutes") { player.setSleepTimer(minutes: m) }
        }
        if player.currentChapter != nil {
            Button("End of chapter") { player.setSleepTimerEndOfChapter() }
        }
    }
}

extension Float {
    var rateLabel: String {
        let s = String(format: "%.2f", self)
            .replacingOccurrences(of: "0+$", with: "", options: .regularExpression)
            .replacingOccurrences(of: "\\.$", with: "", options: .regularExpression)
        return s + "×"
    }
}
