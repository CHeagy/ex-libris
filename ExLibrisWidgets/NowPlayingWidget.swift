import AppIntents
import SwiftUI
import WidgetKit

@main
struct ExLibrisWidgets: WidgetBundle {
    var body: some Widget {
        NowPlayingWidget()
        ListeningLiveActivity()
    }
}

// MARK: - Timeline

struct NowPlayingEntry: TimelineEntry {
    let date: Date
    let snapshot: NowPlayingSnapshot?
    let cover: UIImage?
}

struct NowPlayingProvider: TimelineProvider {
    func placeholder(in context: Context) -> NowPlayingEntry {
        NowPlayingEntry(date: Date(), snapshot: .preview, cover: nil)
    }

    func getSnapshot(in context: Context, completion: @escaping (NowPlayingEntry) -> Void) {
        let saved = SharedStore.load()
        completion(NowPlayingEntry(date: Date(), snapshot: saved ?? (context.isPreview ? .preview : nil), cover: Self.cover()))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<NowPlayingEntry>) -> Void) {
        let now = Date()
        let saved = SharedStore.load()
        let cover = Self.cover()
        guard let saved, saved.isPlaying else {
            // Paused or nothing loaded: nothing changes until the app says so.
            completion(Timeline(entries: [NowPlayingEntry(date: now, snapshot: saved, cover: cover)], policy: .never))
            return
        }
        // Playing: step the time left forward every 5 minutes for the next 2 hours.
        let entries = (0..<24).map { step in
            NowPlayingEntry(date: now.addingTimeInterval(Double(step) * 300), snapshot: saved, cover: cover)
        }
        completion(Timeline(entries: entries, policy: .atEnd))
    }

    static func cover() -> UIImage? {
        SharedStore.coverURL.flatMap { UIImage(contentsOfFile: $0.path) }
    }
}

extension NowPlayingSnapshot {
    static let preview = NowPlayingSnapshot(
        itemId: "", episodeId: nil, title: "The Name of the Book", author: "An Author", chapter: "Chapter 12",
        isPlaying: false, position: 18_000, duration: 43_000, rate: 1, updatedAt: Date()
    )
}

// MARK: - Widget

struct NowPlayingWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: WidgetKinds.nowPlaying, provider: NowPlayingProvider()) { entry in
            NowPlayingWidgetView(entry: entry)
                .containerBackground(.fill.tertiary, for: .widget)
        }
        .configurationDisplayName("Now Playing")
        .description("The book you're listening to, with play and pause.")
        .supportedFamilies([.systemSmall, .systemMedium, .accessoryRectangular, .accessoryCircular, .accessoryInline])
    }
}

struct NowPlayingWidgetView: View {
    @Environment(\.widgetFamily) private var family
    let entry: NowPlayingEntry

    var body: some View {
        if let s = entry.snapshot {
            switch family {
            case .systemMedium: medium(s)
            case .accessoryRectangular: rectangular(s)
            case .accessoryCircular: circular(s)
            case .accessoryInline: inline(s)
            default: small(s)
            }
        } else {
            empty
        }
    }

    private func timeLeft(_ s: NowPlayingSnapshot) -> String {
        "\(s.timeLeft(at: entry.date).widgetDuration) left"
    }

    private func small(_ s: NowPlayingSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(alignment: .top) {
                CoverImage(image: entry.cover, cornerRadius: 8).frame(width: 64, height: 64)
                Spacer(minLength: 4)
                PlayPauseButton(isPlaying: s.isPlaying, size: 34)
            }
            Spacer(minLength: 0)
            Text(s.title).font(.caption.weight(.semibold)).lineLimit(2)
            Text(timeLeft(s)).font(.caption2).foregroundStyle(.secondary).lineLimit(1)
        }
    }

    private func medium(_ s: NowPlayingSnapshot) -> some View {
        HStack(spacing: 14) {
            CoverImage(image: entry.cover, cornerRadius: 10).frame(width: 112, height: 112)
            VStack(alignment: .leading, spacing: 4) {
                Text(s.title).font(.subheadline.weight(.semibold)).lineLimit(2)
                Text(s.chapter ?? s.author).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                Spacer(minLength: 0)
                ProgressView(value: s.progress(at: entry.date)).tint(Color("AccentColor"))
                HStack(spacing: 0) {
                    Text(timeLeft(s)).font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                    Spacer(minLength: 6)
                    Button(intent: SkipBackwardIntent()) {
                        Image(systemName: "gobackward").font(.body)
                    }
                    .buttonStyle(.plain)
                    .padding(.trailing, 14)
                    PlayPauseButton(isPlaying: s.isPlaying, size: 32)
                }
            }
        }
    }

    private func rectangular(_ s: NowPlayingSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(s.title).font(.headline).lineLimit(1)
            Text(s.chapter ?? timeLeft(s)).font(.caption).lineLimit(1)
            ProgressView(value: s.progress(at: entry.date))
        }
        .widgetAccentable()
    }

    private func circular(_ s: NowPlayingSnapshot) -> some View {
        Gauge(value: s.progress(at: entry.date)) {
            Image(systemName: "headphones")
        }
        .gaugeStyle(.accessoryCircularCapacity)
        .widgetAccentable()
    }

    private func inline(_ s: NowPlayingSnapshot) -> some View {
        Label("\(s.title) · \(s.timeLeft(at: entry.date).widgetDuration)", systemImage: "headphones")
    }

    @ViewBuilder
    private var empty: some View {
        switch family {
        case .accessoryCircular:
            Image(systemName: "headphones").font(.title2)
        case .accessoryInline:
            Label("Ex Libris", systemImage: "headphones")
        default:
            VStack(alignment: .leading, spacing: 4) {
                Image(systemName: "headphones").font(.title2).foregroundStyle(Color("AccentColor"))
                Spacer(minLength: 0)
                Text("Nothing playing").font(.caption.weight(.semibold))
                Text("Start a book in Ex Libris.").font(.caption2).foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}

struct CoverImage: View {
    let image: UIImage?
    var cornerRadius: CGFloat = 8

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
    }
}

struct PlayPauseButton: View {
    let isPlaying: Bool
    var size: CGFloat = 34

    var body: some View {
        Button(intent: TogglePlaybackIntent()) {
            Image(systemName: isPlaying ? "pause.fill" : "play.fill")
                .font(.system(size: size * 0.42, weight: .semibold))
                .foregroundStyle(.white)
                .frame(width: size, height: size)
                .background(Circle().fill(Color("AccentColor")))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(isPlaying ? "Pause" : "Play")
    }
}
