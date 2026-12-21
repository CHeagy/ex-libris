namespace ExLibris.Core.Playback;

/// <summary>When playback on another device pauses this one.</summary>
public static class Handoff
{
    /// <summary>After this device first reports that it's playing, updates from other devices are ignored this long:
    /// the device that was playing sends one last update as it pauses, which must not pause this one in turn.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(3);

    /// <summary>Whether a progress update from the server pauses this device. Only updates naming a playback
    /// session that this device didn't open count; edits without a session (marking finished, progress edits) don't.</summary>
    /// <param name="sinceAnnounced">Time since this device first reported playing after starting or resuming; null
    /// until it has. Until then another device can't know this one is playing, so its updates are ignored.</param>
    public static bool ShouldPause(bool enabled, bool isPlaying, string? sessionId, Func<string, bool> isOwnSession, TimeSpan? sinceAnnounced) =>
        enabled && isPlaying && !string.IsNullOrEmpty(sessionId) && !isOwnSession(sessionId) && sinceAnnounced >= Grace;
}
