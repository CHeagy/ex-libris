import SwiftUI

/// What's playing on the iPhone: cover, title, chapter progress, and the controls. The bottom
/// bar opens the chapter list, adds a bookmark, and opens speed and sleep timer.
struct NowPlayingScreen: View {
    @Environment(PhoneLink.self) private var link
    let showShelf: () -> Void
    @State private var showChapters = false
    @State private var showOptions = false

    var body: some View {
        if let state = link.player, let context = link.context {
            // Ticks every second while playing, so the bar and the countdown move between updates.
            TimelineView(.periodic(from: .now, by: state.isPlaying ? 1 : 60)) { timeline in
                content(state, context: context, now: timeline.date)
            }
            .containerBackground(Color.accentColor.opacity(0.35).gradient, for: .navigation)
            .toolbar {
                ToolbarItem(placement: .topBarLeading) {
                    Button(action: showShelf) {
                        Image(systemName: "books.vertical")
                    }
                    .accessibilityLabel("Continue Listening")
                }
                ToolbarItemGroup(placement: .bottomBar) {
                    Button { showChapters = true } label: {
                        Image(systemName: "list.bullet")
                    }
                    .disabled(state.chapters.isEmpty)
                    .accessibilityLabel("Chapters")
                    Button { Task { await link.addBookmark() } } label: {
                        Image(systemName: "bookmark")
                    }
                    .disabled(!state.canBookmark)
                    .accessibilityLabel("Add Bookmark")
                    Button { showOptions = true } label: {
                        Image(systemName: "ellipsis")
                    }
                    .accessibilityLabel("Speed and Sleep Timer")
                }
            }
            .sheet(isPresented: $showChapters) { ChaptersView() }
            .sheet(isPresented: $showOptions) { PlayerOptionsView() }
        }
    }

    private func content(_ state: WatchPlayerState, context: WatchContext, now: Date) -> some View {
        let span = state.span(at: now)
        let elapsed = (state.position(at: now) - span.start) / state.rate
        return VStack(spacing: 6) {
            HStack(spacing: 8) {
                CoverView(itemId: state.itemId, side: 96)
                    .frame(width: 40, height: 40)
                VStack(alignment: .leading, spacing: 0) {
                    Text(state.title)
                        .font(.headline)
                        .lineLimit(2)
                        .minimumScaleFactor(0.8)
                    Text(state.chapter(at: now)?.title ?? state.author)
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }

            VStack(spacing: 2) {
                ProgressView(value: state.spanProgress(at: now))
                    .tint(.accentColor)
                HStack(spacing: 4) {
                    Text(elapsed.clock)
                    Spacer(minLength: 0)
                    if let ends = state.sleepEnds {
                        Label(max(0, ends.timeIntervalSince(now)).clock, systemImage: "moon.zzz.fill")
                            .foregroundStyle(.tint)
                        Spacer(minLength: 0)
                    }
                    Text("-" + state.spanRemaining(at: now).clock)
                }
                .font(.caption2.monospacedDigit())
                .foregroundStyle(.secondary)
                .labelStyle(.titleAndIcon)
            }
            .accessibilityElement(children: .combine)

            controls(context: context)
        }
    }

    private func controls(context: WatchContext) -> some View {
        HStack {
            Button { Task { await link.send(.skipBackward) } } label: {
                Image(systemName: Self.skipSymbol("gobackward", context.skipBackward))
                    .font(.title3)
                    .frame(width: 44, height: 44)
            }
            .accessibilityLabel("Skip Back \(Int(context.skipBackward)) Seconds")
            Spacer(minLength: 0)
            Button { Task { await link.togglePlay() } } label: {
                Image(systemName: link.isPlaying ? "pause.fill" : "play.fill")
                    .font(.title2.weight(.semibold))
                    .foregroundStyle(.white)
                    .frame(width: 56, height: 56)
                    .background(Circle().fill(Color.accentColor))
            }
            .accessibilityLabel(link.isPlaying ? "Pause" : "Play")
            Spacer(minLength: 0)
            Button { Task { await link.send(.skipForward) } } label: {
                Image(systemName: Self.skipSymbol("goforward", context.skipForward))
                    .font(.title3)
                    .frame(width: 44, height: 44)
            }
            .accessibilityLabel("Skip Forward \(Int(context.skipForward)) Seconds")
        }
        .buttonStyle(.plain)
    }

    /// "gobackward.15" where SF Symbols has a numbered version, otherwise the plain arrow.
    static func skipSymbol(_ base: String, _ seconds: Double) -> String {
        let s = Int(seconds)
        return [5, 10, 15, 30, 45, 60, 75, 90].contains(s) ? "\(base).\(s)" : base
    }
}

/// The book's chapters. The current one is marked; tap one to jump there.
struct ChaptersView: View {
    @Environment(PhoneLink.self) private var link
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            if let state = link.player {
                let current = state.chapterIndex(at: Date())
                ScrollViewReader { proxy in
                    List(Array(state.chapters.enumerated()), id: \.element.id) { index, chapter in
                        Button {
                            Task {
                                await link.send(.seek(to: chapter.start))
                                dismiss()
                            }
                        } label: {
                            HStack {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(chapter.title)
                                        .lineLimit(2)
                                    Text(((chapter.end - chapter.start) / state.rate).clock)
                                        .font(.caption2.monospacedDigit())
                                        .foregroundStyle(.secondary)
                                }
                                Spacer(minLength: 4)
                                if index == current {
                                    Image(systemName: "speaker.wave.2.fill")
                                        .foregroundStyle(.tint)
                                        .accessibilityLabel("Now Playing")
                                }
                            }
                        }
                        .id(chapter.id)
                    }
                    .onAppear {
                        if let current { proxy.scrollTo(state.chapters[current].id, anchor: .center) }
                    }
                }
                .navigationTitle("Chapters")
            }
        }
    }
}

/// Speed, sleep timer, and previous or next chapter.
struct PlayerOptionsView: View {
    @Environment(PhoneLink.self) private var link
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            if let state = link.player, let context = link.context {
                List {
                    if !state.chapters.isEmpty {
                        Section {
                            Button { perform(.previousChapter) } label: {
                                Label("Previous Chapter", systemImage: "backward.end.fill")
                            }
                            Button { perform(.nextChapter) } label: {
                                Label("Next Chapter", systemImage: "forward.end.fill")
                            }
                        }
                    }

                    Section("Speed") {
                        ForEach(context.rates, id: \.self) { rate in
                            Button { perform(.setRate(rate)) } label: {
                                checkRow(rate.rateLabel, checked: abs(rate - state.rate) < 0.01)
                            }
                        }
                    }

                    Section {
                        Button { perform(.sleep(minutes: nil)) } label: {
                            checkRow("Off", checked: state.sleepEnds == nil)
                        }
                        ForEach(context.sleepMinutes, id: \.self) { minutes in
                            Button { perform(.sleep(minutes: minutes)) } label: {
                                Text("\(minutes) minutes")
                            }
                        }
                        if !state.chapters.isEmpty {
                            Button { perform(.sleepAtChapterEnd) } label: {
                                checkRow("End of chapter", checked: state.sleepAtChapterEnd)
                            }
                        }
                    } header: {
                        Text("Sleep Timer")
                    } footer: {
                        if let ends = state.sleepEnds, !state.sleepAtChapterEnd {
                            Text("Stops at \(ends.formatted(date: .omitted, time: .shortened)).")
                        }
                    }
                }
                .navigationTitle("Playback")
            }
        }
    }

    private func checkRow(_ title: String, checked: Bool) -> some View {
        HStack {
            Text(title)
            Spacer()
            if checked {
                Image(systemName: "checkmark").foregroundStyle(.tint)
            }
        }
    }

    private func perform(_ request: WatchRequest) {
        Task {
            await link.send(request)
            dismiss()
        }
    }
}
