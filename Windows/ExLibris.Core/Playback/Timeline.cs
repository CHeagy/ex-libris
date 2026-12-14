using ExLibris.Core.Api;

namespace ExLibris.Core.Playback;

/// <summary>One audio file of what's playing: streamed from the server, or (later) a download.</summary>
public sealed record PlayableTrack(double StartOffset, double Duration, Uri Url, bool NeedsAuth);

/// <summary>
/// A book can be many files; these treat them as one timeline, and work out chapters and the small
/// rules about where to start. The same rules as PlayerManager.swift.
/// </summary>
public static class Timeline
{
    /// <summary>The file that holds a moment of the book.</summary>
    public static int TrackIndex(IReadOnlyList<PlayableTrack> tracks, double time)
    {
        var index = 0;
        for (var i = 0; i < tracks.Count; i++)
            if (tracks[i].StartOffset <= time + 0.01) index = i;
        return index;
    }

    /// <summary>The streaming address of each file. The per-session address needs no token, so it keeps
    /// working after the token rotates; a transcoded stream uses its own address and the token.</summary>
    public static List<PlayableTrack> StreamingTracks(PlaybackSession session, Func<string, Uri> url)
    {
        var transcode = session.PlayMethod == PlayMethod.Transcode;
        return session.AudioTracks
            .OrderBy(t => t.StartOffset)
            .Select(t => new PlayableTrack(t.StartOffset, t.Duration,
                url(transcode ? t.ContentUrl.TrimStart('/') : $"public/session/{session.Id}/track/{t.Index ?? 1}"),
                NeedsAuth: transcode))
            .ToList();
    }

    /// <summary>The chapter playing at a moment (a quarter-second early, so a skip to a chapter's start lands in it).</summary>
    public static int? ChapterIndex(IReadOnlyList<Chapter> chapters, double time)
    {
        int? found = null;
        for (var i = 0; i < chapters.Count; i++)
            if (chapters[i].Start <= time + 0.25) found = i;
        return found;
    }

    /// <summary>
    /// Previous chapter: the start of this one if you're more than three seconds in (or in the first),
    /// otherwise the one before.
    /// </summary>
    public static double PreviousChapterStart(IReadOnlyList<Chapter> chapters, double time)
    {
        if (ChapterIndex(chapters, time) is not { } i) return 0;
        return time - chapters[i].Start > 3 || i == 0 ? chapters[i].Start : chapters[i - 1].Start;
    }

    public static double? NextChapterStart(IReadOnlyList<Chapter> chapters, double time) =>
        ChapterIndex(chapters, time) is { } i && i + 1 < chapters.Count ? chapters[i + 1].Start : null;

    /// <summary>After a pause of an hour or more, back up 15 seconds so you don't lose the thread.</summary>
    public static double RewindAfterPause(TimeSpan paused) => paused >= TimeSpan.FromHours(1) ? 15 : 0;

    /// <summary>
    /// Rewinding stops at the start of the chapter rather than spilling into the previous one,
    /// unless you're right at its start.
    /// </summary>
    public static double RewindFloor(IReadOnlyList<Chapter> chapters, double time) =>
        ChapterIndex(chapters, time) is { } i && time - chapters[i].Start > 5 ? chapters[i].Start : 0;

    /// <summary>Where to begin: a finished book (or one within five seconds of the end) starts over.</summary>
    public static double StartPosition(double saved, double duration) =>
        duration > 0 && saved >= duration - 5 ? 0 : Math.Max(0, saved);

    /// <summary>
    /// The newest known position: this PC's unsent one if newer than the server's, else the new
    /// session's, else the server's progress.
    /// </summary>
    public static double SavedPosition(MediaProgress? server, LocalProgressEntry? local, double? sessionTime)
    {
        if (local is not null && local.UpdatedAt > (server?.LastUpdate ?? 0)) return local.CurrentTime;
        if (sessionTime is { } t) return t;
        if (server is not null) return server.IsFinished ? 0 : server.CurrentTime;
        return local?.CurrentTime ?? 0;
    }
}
