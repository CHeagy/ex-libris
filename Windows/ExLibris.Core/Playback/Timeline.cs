using ExLibris.Core.Api;

namespace ExLibris.Core.Playback;

public sealed record PlayableTrack(double StartOffset, double Duration, Uri Url, bool NeedsAuth);

public static class Timeline
{
    public static int TrackIndex(IReadOnlyList<PlayableTrack> tracks, double time)
    {
        var index = 0;
        for (var i = 0; i < tracks.Count; i++)
            if (tracks[i].StartOffset <= time + 0.01) index = i;
        return index;
    }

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

    public static int? ChapterIndex(IReadOnlyList<Chapter> chapters, double time)
    {
        int? found = null;
        for (var i = 0; i < chapters.Count; i++)
            if (chapters[i].Start <= time + 0.25) found = i;
        return found;
    }

    public static double PreviousChapterStart(IReadOnlyList<Chapter> chapters, double time)
    {
        if (ChapterIndex(chapters, time) is not { } i) return 0;
        return time - chapters[i].Start > 3 || i == 0 ? chapters[i].Start : chapters[i - 1].Start;
    }

    public static double? NextChapterStart(IReadOnlyList<Chapter> chapters, double time) =>
        ChapterIndex(chapters, time) is { } i && i + 1 < chapters.Count ? chapters[i + 1].Start : null;

    public static double RewindAfterPause(TimeSpan paused) => paused >= TimeSpan.FromHours(1) ? 15 : 0;

    public static double RewindFloor(IReadOnlyList<Chapter> chapters, double time) =>
        ChapterIndex(chapters, time) is { } i && time - chapters[i].Start > 5 ? chapters[i].Start : 0;

    public static double StartPosition(double saved, double duration) =>
        duration > 0 && saved >= duration - 5 ? 0 : Math.Max(0, saved);

    public static double SavedPosition(MediaProgress? server, LocalProgressEntry? local, double? sessionTime)
    {
        if (local is not null && local.UpdatedAt > (server?.LastUpdate ?? 0)) return local.CurrentTime;
        if (sessionTime is { } t) return t;
        if (server is not null) return server.IsFinished ? 0 : server.CurrentTime;
        return local?.CurrentTime ?? 0;
    }
}
