namespace ExLibris.Core.Playback;

/// <summary>When playback on another device pauses this one.</summary>
public static class Handoff
{
    /// <summary>After starting or resuming, updates from other devices are ignored this long: the device that was
    /// playing sends one last update as it pauses, which must not pause this one in turn.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    /// <summary>Whether a progress update from the server pauses this device. Only updates naming a playback
    /// session that this device didn't open count; edits without a session (marking finished, progress edits) don't.</summary>
    public static bool ShouldPause(bool enabled, bool isPlaying, string? sessionId, Func<string, bool> isOwnSession, TimeSpan playingFor) =>
        enabled && isPlaying && !string.IsNullOrEmpty(sessionId) && !isOwnSession(sessionId) && playingFor >= Grace;
}
