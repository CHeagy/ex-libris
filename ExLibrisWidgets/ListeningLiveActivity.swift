import ActivityKit
import AppIntents
import SwiftUI
import WidgetKit

/// The Lock Screen banner and Dynamic Island while a book plays. While playing, the progress bar
/// and the time left run on their own from the chapter's start and end times; paused, they show
/// fixed values and a play button.
struct ListeningLiveActivity: Widget {
    var body: some WidgetConfiguration {
        ActivityConfiguration(for: ListeningActivityAttributes.self) { context in
            LockScreenView(context: context)
                .padding(14)
                .activityBackgroundTint(Color.black.opacity(0.55))
                .activitySystemActionForegroundColor(.white)
        } dynamicIsland: { context in
            DynamicIsland {
                DynamicIslandExpandedRegion(.leading) {
                    SmallCover(cornerRadius: 10).frame(width: 52, height: 52)
                }
                DynamicIslandExpandedRegion(.trailing) {
                    LiveButton(isPlaying: context.state.isPlaying, size: 44)
                }
                DynamicIslandExpandedRegion(.center) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(context.attributes.title).font(.subheadline.weight(.semibold)).lineLimit(1)
                        Text(context.state.chapter ?? context.attributes.author)
                            .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                DynamicIslandExpandedRegion(.bottom) {
                    VStack(spacing: 6) {
                        ChapterProgress(state: context.state)
                        HStack {
                            TimeLeft(state: context.state)
                            Spacer()
                            if let sleep = context.state.sleepEnds, sleep > Date() {
                                SleepLabel(ends: sleep)
                            }
                        }
                        .font(.caption2.monospacedDigit())
                        .foregroundStyle(.secondary)
                    }
                    .padding(.horizontal, 6)
                }
            } compactLeading: {
                SmallCover(cornerRadius: 5).frame(width: 24, height: 24)
            } compactTrailing: {
                if context.state.isPlaying {
                    Text(timerInterval: Date()...max(Date(), context.state.chapterEnd), countsDown: true)
                        .monospacedDigit()
                        .font(.caption2)
                        .frame(maxWidth: 44)
                        .foregroundStyle(Color("AccentColor"))
                } else {
                    Image(systemName: "pause.fill").foregroundStyle(Color("AccentColor"))
                }
            } minimal: {
                SmallCover(cornerRadius: 5).frame(width: 22, height: 22)
            }
            .keylineTint(Color("AccentColor"))
        }
    }
}

private struct LockScreenView: View {
    let context: ActivityViewContext<ListeningActivityAttributes>

    var body: some View {
        VStack(spacing: 10) {
            HStack(spacing: 12) {
                SmallCover(cornerRadius: 8).frame(width: 56, height: 56)
                VStack(alignment: .leading, spacing: 2) {
                    Text(context.attributes.title).font(.subheadline.weight(.semibold)).lineLimit(1)
                    Text(context.state.chapter ?? context.attributes.author)
                        .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
                Spacer(minLength: 8)
                Button(intent: SkipBackwardIntent()) {
                    Image(systemName: "gobackward").font(.title3)
                }
                .buttonStyle(.plain)
                .foregroundStyle(.white)
                LiveButton(isPlaying: context.state.isPlaying, size: 40)
            }
            VStack(spacing: 4) {
                ChapterProgress(state: context.state)
                HStack {
                    TimeLeft(state: context.state)
                    Spacer()
                    if let sleep = context.state.sleepEnds, sleep > Date() {
                        SleepLabel(ends: sleep)
                    }
                }
                .font(.caption2.monospacedDigit())
                .foregroundStyle(.secondary)
            }
        }
        .foregroundStyle(.white)
    }
}

/// Progress through the chapter (or the whole book when it has no chapters).
private struct ChapterProgress: View {
    let state: ListeningActivityAttributes.ContentState

    var body: some View {
        Group {
            if state.isPlaying, state.chapterEnd > Date() {
                ProgressView(timerInterval: state.chapterStart...state.chapterEnd, countsDown: false) {
                    EmptyView()
                } currentValueLabel: {
                    EmptyView()
                }
            } else {
                ProgressView(value: state.pausedProgress)
            }
        }
        .progressViewStyle(.linear)
        .tint(Color("AccentColor"))
    }
}

private struct TimeLeft: View {
    let state: ListeningActivityAttributes.ContentState

    var body: some View {
        let label = state.chapter == nil ? "left" : "left in chapter"
        if state.isPlaying, state.chapterEnd > Date() {
            HStack(spacing: 3) {
                // A timer text takes all the width it's offered, so give it just enough.
                Text(timerInterval: Date()...state.chapterEnd, countsDown: true)
                    .frame(width: timerWidth(until: state.chapterEnd), alignment: .leading)
                Text(label)
            }
        } else {
            Text("\(state.pausedRemaining.widgetDuration) \(label) · Paused")
        }
    }
}

/// Room for "mm:ss", or "h:mm:ss" when there's an hour or more to go.
private func timerWidth(until end: Date) -> CGFloat {
    end.timeIntervalSinceNow >= 3600 ? 50 : 36
}

private struct SleepLabel: View {
    let ends: Date

    var body: some View {
        HStack(spacing: 3) {
            Image(systemName: "moon.fill")
            Text(timerInterval: Date()...ends, countsDown: true)
                .frame(width: timerWidth(until: ends), alignment: .trailing)
        }
        .accessibilityLabel("Sleep timer")
    }
}

private struct LiveButton: View {
    let isPlaying: Bool
    var size: CGFloat = 40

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

private struct SmallCover: View {
    var cornerRadius: CGFloat = 6

    var body: some View {
        Group {
            if let url = SharedStore.smallCoverURL, let image = UIImage(contentsOfFile: url.path) {
                Image(uiImage: image).resizable().aspectRatio(contentMode: .fill)
            } else {
                Rectangle().fill(Color.white.opacity(0.15))
                    .overlay { Image(systemName: "headphones").foregroundStyle(.white.opacity(0.7)) }
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
    }
}
