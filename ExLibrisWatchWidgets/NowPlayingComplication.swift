import SwiftUI
import WidgetKit

// Watch-face complications (and the Smart Stack): the book playing on the iPhone, with how much
// is left. The Watch app writes what's playing into its App Group whenever the phone sends an
// update (the phone wakes it in the background for that), the same way the iPhone app feeds its
// own widgets. Tapping one opens the Watch app.

@main
struct ExLibrisWatchWidgets: WidgetBundle {
    var body: some Widget {
        NowPlayingComplication()
    }
}

struct NowPlayingEntry: TimelineEntry {
    let date: Date
    let snapshot: NowPlayingSnapshot?
}

struct NowPlayingProvider: TimelineProvider {
    func placeholder(in context: Context) -> NowPlayingEntry {
        NowPlayingEntry(date: Date(), snapshot: .preview)
    }

    func getSnapshot(in context: Context, completion: @escaping (NowPlayingEntry) -> Void) {
        let saved = SharedStore.load()
        completion(NowPlayingEntry(date: Date(), snapshot: saved ?? (context.isPreview ? .preview : nil)))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<NowPlayingEntry>) -> Void) {
        let now = Date()
        let saved = SharedStore.load()
        guard let saved, saved.isPlaying else {
            // Paused or nothing loaded: nothing changes until the phone says so.
            completion(Timeline(entries: [NowPlayingEntry(date: now, snapshot: saved)], policy: .never))
            return
        }
        // Playing: step the time left forward every 5 minutes for the next 2 hours.
        let entries = (0..<24).map { step in
            NowPlayingEntry(date: now.addingTimeInterval(Double(step) * 300), snapshot: saved)
        }
        completion(Timeline(entries: entries, policy: .atEnd))
    }
}

extension NowPlayingSnapshot {
    static let preview = NowPlayingSnapshot(
        itemId: "", episodeId: nil, title: "The Name of the Book", author: "An Author", chapter: "Chapter 12",
        isPlaying: false, position: 18_000, duration: 43_000, rate: 1, updatedAt: Date()
    )
}

struct NowPlayingComplication: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: WidgetKinds.nowPlaying, provider: NowPlayingProvider()) { entry in
            NowPlayingComplicationView(entry: entry)
                .containerBackground(.fill.tertiary, for: .widget)
        }
        .configurationDisplayName("Now Playing")
        .description("The book playing on your iPhone, and how much is left.")
        .supportedFamilies([.accessoryCircular, .accessoryCorner, .accessoryRectangular, .accessoryInline])
    }
}

struct NowPlayingComplicationView: View {
    @Environment(\.widgetFamily) private var family
    let entry: NowPlayingEntry

    var body: some View {
        if let s = entry.snapshot {
            switch family {
            case .accessoryRectangular: rectangular(s)
            case .accessoryCorner: corner(s)
            case .accessoryInline: inline(s)
            default: circular(s)
            }
        } else {
            empty
        }
    }

    private func timeLeft(_ s: NowPlayingSnapshot) -> String {
        "\(s.timeLeft(at: entry.date).widgetDuration) left"
    }

    private func rectangular(_ s: NowPlayingSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 4) {
                Image(systemName: s.isPlaying ? "headphones" : "pause.fill")
                    .font(.caption2)
                    .widgetAccentable()
                Text(s.isPlaying ? "Ex Libris" : "Paused")
                    .font(.caption2)
                    .foregroundStyle(.secondary)
            }
            Text(s.title).font(.headline).lineLimit(1)
            Text(timeLeft(s)).font(.caption).lineLimit(1)
            ProgressView(value: s.progress(at: entry.date))
                .widgetAccentable()
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private func circular(_ s: NowPlayingSnapshot) -> some View {
        Gauge(value: s.progress(at: entry.date)) {
            Image(systemName: "headphones")
        }
        .gaugeStyle(.accessoryCircularCapacity)
        .widgetAccentable()
    }

    private func corner(_ s: NowPlayingSnapshot) -> some View {
        Image(systemName: "headphones")
            .font(.title3)
            .widgetAccentable()
            .widgetLabel {
                ProgressView(value: s.progress(at: entry.date))
            }
    }

    private func inline(_ s: NowPlayingSnapshot) -> some View {
        Label("\(s.title) · \(s.timeLeft(at: entry.date).widgetDuration)", systemImage: "headphones")
    }

    @ViewBuilder
    private var empty: some View {
        switch family {
        case .accessoryInline:
            Label("Ex Libris", systemImage: "headphones")
        case .accessoryRectangular:
            VStack(alignment: .leading, spacing: 2) {
                Image(systemName: "headphones").font(.caption).widgetAccentable()
                Text("Nothing playing").font(.headline)
                Text("Start a book in Ex Libris.").font(.caption).foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        case .accessoryCorner:
            Image(systemName: "headphones").font(.title3).widgetAccentable()
        default:
            ZStack {
                AccessoryWidgetBackground()
                Image(systemName: "headphones").font(.title3)
            }
            .widgetAccentable()
        }
    }
}
