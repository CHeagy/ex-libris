import Charts
import SwiftUI

// Your own listening, from the server's record of your listening sessions (`/api/me/listening-stats`).
// Each account sees only its own.

struct ListeningStats: Decodable {
    struct Book: Decodable, Identifiable {
        struct Meta: Decodable {
            let title: String?
            let authors: LossyArray<AuthorRef>?
        }
        let id: String
        let timeListening: Double
        let mediaMetadata: Meta?

        var title: String { BookTitle.clean(mediaMetadata?.title ?? "Untitled") }
        var author: String? {
            let names = mediaMetadata?.authors?.elements.map(\.name) ?? []
            return names.isEmpty ? nil : names.joined(separator: ", ")
        }
    }

    let totalTime: Double
    let today: Double
    /// Seconds listened per day, keyed "yyyy-MM-dd".
    let days: [String: Double]
    let items: [String: Book]
}

extension APIClient {
    func listeningStats() async throws -> ListeningStats {
        try await get("api/me/listening-stats")
    }
}

struct StatsView: View {
    @State private var stats: ListeningStats?
    @State private var error: String?

    var body: some View {
        Group {
            if let stats {
                StatsContent(stats: stats)
            } else if let error {
                ContentUnavailableView("Couldn't load stats", systemImage: "chart.bar", description: Text(error))
            } else {
                ProgressView()
            }
        }
        .navigationTitle("Listening Stats")
        .inlineTitle()
        .task { await load() }
    }

    private func load() async {
        do {
            stats = try await APIClient.shared.listeningStats()
            error = nil
        } catch {
            if stats == nil { self.error = error.localizedDescription }
        }
    }
}

private struct StatsContent: View {
    let stats: ListeningStats

    private static let dayKey: DateFormatter = {
        let f = DateFormatter()
        f.calendar = Calendar(identifier: .gregorian)
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyy-MM-dd"
        return f
    }()

    /// The last `count` days, oldest first, with days you didn't listen as zero.
    private func lastDays(_ count: Int) -> [(date: Date, seconds: Double)] {
        let calendar = Calendar.current
        let today = calendar.startOfDay(for: Date())
        return (0..<count).reversed().compactMap { offset in
            guard let date = calendar.date(byAdding: .day, value: -offset, to: today) else { return nil }
            return (date, stats.days[Self.dayKey.string(from: date)] ?? 0)
        }
    }

    /// Days in a row with some listening, up to today (or yesterday, if you haven't listened yet today).
    private var streak: Int {
        let calendar = Calendar.current
        var day = calendar.startOfDay(for: Date())
        if (stats.days[Self.dayKey.string(from: day)] ?? 0) <= 0 {
            day = calendar.date(byAdding: .day, value: -1, to: day) ?? day
        }
        var count = 0
        while (stats.days[Self.dayKey.string(from: day)] ?? 0) > 0 {
            count += 1
            guard let previous = calendar.date(byAdding: .day, value: -1, to: day) else { break }
            day = previous
        }
        return count
    }

    var body: some View {
        let week = lastDays(7).reduce(0) { $0 + $1.seconds }
        let month = lastDays(30)
        let books = stats.items.values.filter { $0.timeListening >= 60 }.sorted { $0.timeListening > $1.timeListening }

        ScrollView {
            VStack(alignment: .leading, spacing: 28) {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 130), spacing: 12)], spacing: 12) {
                    StatTile(title: "Today", value: Self.duration(stats.today))
                    StatTile(title: "Last 7 Days", value: Self.duration(week))
                    StatTile(title: "All Time", value: Self.duration(stats.totalTime))
                    StatTile(title: "Streak", value: streak == 1 ? "1 day" : "\(streak) days")
                }

                VStack(alignment: .leading, spacing: 10) {
                    Text("Last 30 Days").font(.title3.bold())
                    DailyChart(days: month)
                        .frame(height: 200)
                }

                if !books.isEmpty {
                    VStack(alignment: .leading, spacing: 10) {
                        Text("Most Listened").font(.title3.bold())
                        VStack(spacing: 0) {
                            ForEach(Array(books.prefix(10).enumerated()), id: \.element.id) { index, book in
                                if index > 0 { Divider().padding(.leading, 64) }
                                BookStatRow(book: book)
                            }
                        }
                    }
                }
            }
            .padding()
            .frame(maxWidth: 720)
            .frame(maxWidth: .infinity)
        }
    }

    /// "0m" rather than an empty string for no listening.
    static func duration(_ seconds: Double) -> String {
        seconds >= 30 ? seconds.shortDuration : "0m"
    }
}

/// A headline number: the label above, the value large.
private struct StatTile: View {
    let title: String
    let value: String

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.caption.weight(.medium)).foregroundStyle(.secondary)
            Text(value).font(.title2.weight(.semibold)).monospacedDigit()
                .lineLimit(1).minimumScaleFactor(0.7)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(14)
        .background(.quaternary.opacity(0.5), in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        .accessibilityElement(children: .combine)
    }
}

/// Minutes listened per day. Hover (Mac) or touch and drag (iPhone) to read a day.
private struct DailyChart: View {
    let days: [(date: Date, seconds: Double)]
    @State private var selected: Date?

    /// Round steps for the scale: every 15 or 30 minutes, or whole hours.
    static func tickMinutes(for days: [(date: Date, seconds: Double)]) -> Double {
        let most = (days.map(\.seconds).max() ?? 0) / 60
        switch most {
        case ..<45: return 15
        case ..<120: return 30
        case ..<360: return 60
        default: return 120
        }
    }

    var body: some View {
        let calendar = Calendar.current
        let picked = selected.flatMap { s in days.first { calendar.isDate($0.date, inSameDayAs: s) } }

        Chart {
            ForEach(days, id: \.date) { day in
                BarMark(
                    x: .value("Day", day.date, unit: .day),
                    y: .value("Minutes", day.seconds / 60),
                    width: .ratio(0.7)
                )
                .cornerRadius(4, style: .continuous)
                .foregroundStyle(Color.accentColor.opacity(picked == nil || picked?.date == day.date ? 1 : 0.35))
                .accessibilityLabel(day.date.formatted(.dateTime.weekday(.wide).month().day()))
                .accessibilityValue(StatsContent.duration(day.seconds))
            }
            if let picked {
                RuleMark(x: .value("Day", picked.date, unit: .day))
                    .foregroundStyle(.secondary.opacity(0.4))
                    .lineStyle(StrokeStyle(lineWidth: 1))
                    .zIndex(-1)
                    .annotation(position: .top, overflowResolution: .init(x: .fit(to: .chart), y: .disabled)) {
                        VStack(spacing: 2) {
                            Text(picked.date.formatted(.dateTime.weekday(.abbreviated).month(.abbreviated).day()))
                                .font(.caption2).foregroundStyle(.secondary)
                            Text(StatsContent.duration(picked.seconds)).font(.caption.weight(.semibold)).monospacedDigit()
                        }
                        .padding(.horizontal, 8)
                        .padding(.vertical, 4)
                        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 6))
                    }
            }
        }
        .chartXSelection(value: $selected)
        .chartXAxis {
            AxisMarks(values: .stride(by: .day, count: 7)) { _ in
                AxisValueLabel(format: .dateTime.month(.abbreviated).day())
            }
        }
        .chartYAxis {
            AxisMarks(position: .leading, values: .stride(by: Self.tickMinutes(for: days))) { value in
                AxisGridLine().foregroundStyle(.secondary.opacity(0.25))
                AxisValueLabel {
                    if let minutes = value.as(Double.self) {
                        Text(minutes <= 0 ? "0" : (minutes * 60).shortDuration)
                    }
                }
            }
        }
    }
}

private struct BookStatRow: View {
    @Environment(Router.self) private var router
    #if os(macOS)
    @Environment(\.openWindow) private var openWindow
    #endif
    let book: ListeningStats.Book

    var body: some View {
        Button {
            #if os(macOS)
            // Stats has its own window on the Mac; the book opens in the main one.
            openWindow(id: "main")
            #endif
            router.push(.item(book.id))
        } label: {
            HStack(spacing: 12) {
                CoverView(itemId: book.id, cornerRadius: 6).frame(width: 52, height: 52)
                VStack(alignment: .leading, spacing: 3) {
                    Text(book.title).font(.subheadline.weight(.semibold)).lineLimit(2)
                    if let author = book.author {
                        Text(author).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    }
                }
                Spacer(minLength: 8)
                Text(StatsContent.duration(book.timeListening))
                    .font(.subheadline).monospacedDigit().foregroundStyle(.secondary)
            }
            .padding(.vertical, 8)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}
