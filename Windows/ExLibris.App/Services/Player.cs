using CommunityToolkit.Mvvm.ComponentModel;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using ExLibris.Core.Playback;
using ExLibris.Core.Storage;
using ExLibris.Core.Text;
using Microsoft.UI.Dispatching;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.Streaming.Adaptive;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ExLibris.App.Services;

public sealed class NowPlaying
{
    public required string ItemId { get; init; }
    public string? EpisodeId { get; init; }
    public required string Title { get; init; }
    public required string Author { get; init; }
    public required double Duration { get; init; }
    public required IReadOnlyList<Chapter> Chapters { get; init; }
    public required List<PlayableTrack> Tracks { get; set; }
    public bool IsLocal { get; set; }
}

public sealed record SleepTimer(DateTime? Until, double? ChapterEnd);

public sealed partial class Player : ObservableObject
{
    public static readonly double[] Rates = [0.75, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0];
    public static double SkipForwardSeconds => Preferences.SkipForward;
    public static double SkipBackSeconds => Preferences.SkipBackward;

    private static readonly bool Muted = Helpers.TestHooks.Has("--mute");
    private static readonly bool NoProgress = Helpers.TestHooks.Has("--no-progress");

    private readonly AbsClient _api;
    private readonly AppState _state;
    private readonly LocalProgressStore _store;
    private readonly Settings _settings;
    private readonly DownloadManager _downloads;
    private readonly MediaPlayer _player = new();
    private readonly SystemMediaTransportControls _smtc;
    private readonly DispatcherQueueTimer _timer;

    private Core.Api.PlaybackSession? _sessionValue;
    private readonly HashSet<string> _ownSessions = [];

    /// <summary>The server playback session. Every session this app opens is remembered, so a late update from an
    /// earlier one is never taken for another device.</summary>
    private Core.Api.PlaybackSession? _session
    {
        get => _sessionValue;
        set
        {
            _sessionValue = value;
            if (value?.Id is { Length: > 0 } id) _ownSessions.Add(id);
        }
    }

    public string? ServerSessionId => _session?.Id;

    public bool IsOwnSession(string sessionId) => _ownSessions.Contains(sessionId);
    private int _trackIndex;
    private MediaSource? _source;
    private bool _trackLoading;
    private double _pendingOffset;
    private int _loadGeneration;
    private DateTime _seekedAt;
    private DateTime _lastTick = DateTime.UtcNow;
    private DateTime _lastSync = DateTime.UtcNow;
    private DateTime _lastTimeline;
    private double _listenedSinceSync;
    private bool _movedSinceSync;
    private bool _isSyncing;
    private bool _syncAgain;
    private int _recoveryAttempts;
    private DateTime? _pausedAt;
    private DateTime? _announcedAt;
    private bool _announce;
    private double _lastActivity;
    private RandomAccessStreamReference? _thumbnail;
    private bool _attaching;
    private bool _switchingToStream;

    public Player(AbsClient api, AppState state, LocalProgressStore store, Settings settings, DownloadManager downloads,
                  DispatcherQueue ui)
    {
        _api = api;
        _downloads = downloads;
        _state = state;
        _store = store;
        _settings = settings;
        var saved = settings.GetDouble(SettingKeys.PlaybackRate) ?? 1.0;
        Rate = saved is > 0.4 and < 4 ? saved : 1.0;
        Volume = Math.Clamp(settings.GetDouble(SettingKeys.Volume) ?? 1.0, 0, 1);
        IsMuted = settings.GetBool(SettingKeys.VolumeMuted);

        _player.AudioCategory = MediaPlayerAudioCategory.Media;
        _player.AutoPlay = false;
        ApplyVolume();
        _player.CommandManager.IsEnabled = false;
        _player.MediaOpened += (_, _) => AppServices.OnUI(OnMediaOpened);
        _player.MediaEnded += (_, _) => AppServices.OnUI(OnMediaEnded);
        _player.MediaFailed += (_, e) => AppServices.OnUI(() => OnMediaFailed(e.ErrorMessage));

        _smtc = _player.SystemMediaTransportControls;
        _smtc.IsEnabled = false;
        _smtc.IsPlayEnabled = _smtc.IsPauseEnabled = _smtc.IsStopEnabled = true;
        _smtc.IsNextEnabled = _smtc.IsPreviousEnabled = true;
        _smtc.IsFastForwardEnabled = _smtc.IsRewindEnabled = true;
        _smtc.ButtonPressed += (_, e) => AppServices.OnUI(() => OnMediaButton(e.Button));
        _smtc.PlaybackPositionChangeRequested += (_, e) =>
            AppServices.OnUI(() => Seek(MediaSpanStart + e.RequestedPlaybackPosition.TotalSeconds));
        _smtc.PlaybackRateChangeRequested += (_, e) => AppServices.OnUI(() => SetRate(e.RequestedPlaybackRate));

        _timer = ui.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(500);
        _timer.Tick += (_, _) => Tick();

        state.ProgressChanged += AdoptNewerProgressFromServer;
        state.ConnectionRestored += () => _ = AttachServerSessionAsync();
        downloads.Changed += DownloadsChanged;
    }

    public event Action? SessionChanged;

    /// <summary>The end of a book or episode was reached; it's then marked finished.</summary>
    public event Action<NowPlaying>? Finished;

    /// <summary>The sleep timer will pause playback in about a minute.</summary>
    public event Action? SleepTimerEnding;

    private bool _sleepWarned;
    private DateTime _sleepSetAt;

    partial void OnSleepChanged(SleepTimer? value)
    {
        _sleepWarned = false;
        _sleepSetAt = DateTime.UtcNow;
    }

    /// <summary>Roughly how many seconds until the sleep timer pauses, or null with no timer.</summary>
    public double? SleepSecondsLeft => Sleep switch
    {
        { Until: { } until } => Math.Max(0, (until - DateTime.UtcNow).TotalSeconds),
        { ChapterEnd: { } end } => Math.Max(0, end - CurrentTime) / Math.Max(Rate, 0.1),
        _ => null,
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItem), nameof(ItemId), nameof(IsPlayingDownload), nameof(Title), nameof(Author), nameof(Chapters), nameof(Subtitle), nameof(BookLeftText))]
    public partial NowPlaying? Current { get; private set; }

    [ObservableProperty] public partial bool IsPlaying { get; private set; }
    [ObservableProperty] public partial bool IsBuffering { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial double CurrentTime { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(RateText))]
    public partial double Rate { get; private set; }
    /// <summary>The app's own volume, 0 to 1, on top of Windows' volume.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VolumeText))]
    public partial double Volume { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(VolumeText))]
    public partial bool IsMuted { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SleepText), nameof(HasSleepTimer))]
    public partial SleepTimer? Sleep { get; private set; }
    [ObservableProperty] public partial CoverArt? Cover { get; private set; }
    [ObservableProperty] public partial string? ErrorMessage { get; set; }

    public bool HasItem => Current is not null;
    public string Title => Current?.Title ?? "";
    public string Author => Current?.Author ?? "";
    public IReadOnlyList<Chapter> Chapters => Current?.Chapters ?? [];
    public string? ItemId => Current?.ItemId;
    public bool IsPlayingDownload => Current?.IsLocal == true;

    public int? ChapterIndex => Timeline.ChapterIndex(Chapters, CurrentTime);
    public Chapter? CurrentChapter => ChapterIndex is { } i ? Chapters[i] : null;

    private Chapter? SpanChapter => Chapters.Count > 1 && CurrentChapter is { } c && c.End > c.Start ? c : null;
    public double SpanStart => SpanChapter?.Start ?? 0;
    public double SpanLength => SpanChapter?.Length ?? Current?.Duration ?? 0;
    public double SpanPosition => Math.Clamp(CurrentTime - SpanStart, 0, Math.Max(0, SpanLength));
    public string ElapsedText => TextFormat.Clock(SpanPosition);
    public string RemainingText => "-" + TextFormat.Clock(Math.Max(0, SpanLength - SpanPosition));

    public string Subtitle => CurrentChapter is { } c && Chapters.Count > 1 ? ChapterName(c.Title, ChapterIndex!.Value) : Author;

    public static string ChapterName(string title, int index) =>
        string.IsNullOrWhiteSpace(title) ? $"Chapter {index + 1}"
        : title.Trim().All(char.IsDigit) ? $"Chapter {title.Trim()}"
        : title;

    public string BookLeftText => Current is { } item
        ? TextFormat.ShortDuration(Math.Max(0, item.Duration - CurrentTime)) + " left in the book"
        : "";

    public string RateText => $"{Rate:0.##}×";
    public bool HasSleepTimer => Sleep is not null;
    public string SleepText => Sleep switch
    {
        { Until: { } until } => TextFormat.Clock(Math.Max(0, (until - DateTime.UtcNow).TotalSeconds)),
        { ChapterEnd: not null } => "End of chapter",
        _ => "",
    };

    partial void OnCurrentTimeChanged(double value)
    {
        foreach (var name in TimeProperties) OnPropertyChanged(name);
    }

    private static readonly string[] TimeProperties =
        [nameof(ChapterIndex), nameof(CurrentChapter), nameof(SpanStart), nameof(SpanLength), nameof(SpanPosition),
         nameof(ElapsedText), nameof(RemainingText), nameof(Subtitle), nameof(BookLeftText)];

    public bool IsCurrent(string itemId, string? episodeId = null) =>
        Current is { } c && c.ItemId == itemId && c.EpisodeId == episodeId;

    private static double NowMillis => LocalProgressStore.NowMillis;

    public async Task PlayAsync(string itemId, string? episodeId = null, double? startAt = null)
    {
        if (IsCurrent(itemId, episodeId))
        {
            if (startAt is { } t) Seek(t);
            Resume();
            return;
        }
        if (IsLoading) return;

        await StopAsync();
        IsLoading = true;
        ErrorMessage = null;

        if (_downloads.Record(itemId, episodeId) is { IsComplete: true } record)
        {
            IsLoading = false;
            var local = new NowPlaying
            {
                ItemId = itemId,
                EpisodeId = episodeId,
                Title = record.Title,
                Author = record.Author ?? record.PodcastTitle ?? "",
                Duration = record.Duration,
                Chapters = record.Chapters,
                Tracks = LocalTracks(record),
                IsLocal = true,
            };
            var savedHere = Timeline.SavedPosition(_state.ServerProgress(itemId, episodeId), _store.Entry(itemId, episodeId), null);
            Begin(local, startAt ?? Rewound(savedHere, itemId, episodeId));
            _ = AttachServerSessionAsync();
            return;
        }

        try
        {
            var session = await _api.StartPlaybackAsync(itemId, episodeId, Device);
            if (session.AudioTracks.Count == 0)
            {
                ErrorMessage = "This has no audio to play.";
                _ = CloseQuietlyAsync(session.Id);
                return;
            }
            _session = session;
            var item = new NowPlaying
            {
                ItemId = itemId,
                EpisodeId = episodeId,
                Title = session.DisplayTitle ?? "",
                Author = session.DisplayAuthor ?? "",
                Duration = session.Duration,
                Chapters = session.Chapters,
                Tracks = Timeline.StreamingTracks(session, path => _api.Url(path)),
            };
            var saved = Timeline.SavedPosition(_state.ServerProgress(itemId, episodeId), _store.Entry(itemId, episodeId), session.CurrentTime);
            Begin(item, startAt ?? Rewound(saved, itemId, episodeId));
        }
        catch (Exception e)
        {
            Log.Error("Couldn't start playback", e);
            ErrorMessage = _api.Connectivity.IsOnline
                ? $"Couldn't start playing. {e.Message}"
                : "The server can't be reached, and this isn't downloaded.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Begin(NowPlaying item, double start)
    {
        Current = item;
        var position = Timeline.StartPosition(start, item.Duration);
        CurrentTime = position;
        _recoveryAttempts = 0;
        _listenedSinceSync = 0;
        _movedSinceSync = false;
        _lastActivity = NowMillis;
        _lastSync = _lastTick = DateTime.UtcNow;
        _announce = true;
        _announcedAt = null;
        _pausedAt = null;
        Log.Info($"Playing {item.ItemId} from {position:F1}s of {item.Duration:F0}s ({item.Tracks.Count} file(s), {(item.IsLocal ? "downloaded" : "streaming")})");
        IsPlaying = true;
        LoadTrack(position);
        _smtc.IsEnabled = true;
        _thumbnail = null;
        Cover = CoverLoader.Cached(item.ItemId);
        UpdateMediaControls();
        _ = LoadCoverAsync(item.ItemId);
        _timer.Start();
        SessionChanged?.Invoke();
    }

    private double Rewound(double position, string itemId, string? episodeId)
    {
        if (position <= 0 || !Preferences.RewindOnResume) return position;
        var lastSaved = Math.Max(_state.Progress(itemId, episodeId)?.LastUpdate ?? 0, _store.Entry(itemId, episodeId)?.UpdatedAt ?? 0);
        if (lastSaved <= 0) return position;
        var back = Timeline.RewindAfterPause(TimeSpan.FromMilliseconds(NowMillis - lastSaved));
        if (back > 0) Log.Info($"Starting after a long break: back {back}s from {position:F1}s");
        return Math.Max(0, position - back);
    }

    public async Task StopAsync(bool markFinished = false, bool wait = false)
    {
        if (Current is not { } item) return;
        _timer.Stop();
        _loadGeneration++;
        _player.Pause();
        _player.Source = null;
        _source = null;
        var time = markFinished ? item.Duration : CurrentTime;
        var listened = _listenedSinceSync;
        var changed = markFinished || listened >= 1 || _movedSinceSync;
        var session = _session;
        _session = null;
        _listenedSinceSync = 0;
        _movedSinceSync = false;
        Current = null;
        IsPlaying = IsBuffering = false;
        Sleep = null;
        Cover = null;
        _thumbnail = null;
        _smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
        _smtc.DisplayUpdater.ClearAll();
        _smtc.IsEnabled = false;
        SessionChanged?.Invoke();

        var save = SaveOnStopAsync(item, session, time, listened, changed, markFinished);
        if (wait) await save;
    }

    private async Task SaveOnStopAsync(NowPlaying item, Core.Api.PlaybackSession? session, double time, double listened,
                                       bool changed, bool markFinished)
    {
        try
        {
            if (!changed || NoProgress)
            {
                Log.Info(changed ? $"Stop at {time:F1}s (not sent: --no-progress)" : "Stop: nothing played or moved, closing without a position");
                if (session is not null) await CloseQuietlyAsync(session.Id);
                return;
            }

            _state.UpdateLocalProgress(item.ItemId, item.EpisodeId, time, item.Duration, markFinished);
            _store.Record(item.ItemId, item.EpisodeId, time, item.Duration, pending: true, addListening: listened);

            for (var waits = 0; _isSyncing && waits < 150; waits++) await Task.Delay(100);
            var unsent = _store.Entry(item.ItemId, item.EpisodeId)?.UnsentListening ?? 0;
            var saved = false;
            if (session is not null)
            {
                try
                {
                    await _api.CloseSessionAsync(session.Id, time, unsent, item.Duration);
                    saved = true;
                    Log.Info($"Closed session at {time:F1}s, listened {unsent:F1}s");
                }
                catch (Exception e) { Log.Info($"Close failed, kept on this PC: {e.Message}"); }
            }
            if (markFinished)
            {
                try
                {
                    await _api.SetFinishedAsync(item.ItemId, item.EpisodeId, true);
                    saved = true;
                }
                catch (Exception e) { Log.Info($"Couldn't mark finished yet: {e.Message}"); }
            }
            if (saved) _store.MarkSynced(item.ItemId, item.EpisodeId, session is null ? 0 : unsent);
            else await _state.FlushPendingProgressAsync();
            await _state.RefreshProgressAsync();
        }
        catch (Exception e)
        {
            Log.Error("Saving on stop failed", e);
        }
    }

    private async Task CloseQuietlyAsync(string sessionId)
    {
        try { await _api.CloseSessionWithoutProgressAsync(sessionId); }
        catch (Exception e) { Log.Info($"Couldn't close session: {e.Message}"); }
    }

    public void Forget()
    {
        if (Current is null) return;
        _session = null;
        _listenedSinceSync = 0;
        _movedSinceSync = false;
        _ = StopAsync();
    }

    public void Resume()
    {
        if (Current is null) return;
        if (_pausedAt is { } pausedAt)
        {
            var back = Preferences.RewindOnResume ? Timeline.RewindAfterPause(DateTime.UtcNow - pausedAt) : 0;
            _pausedAt = null;
            if (back > 0)
            {
                Log.Info($"Resuming after a long pause: back {back}s");
                Seek(Math.Max(Timeline.RewindFloor(Chapters, CurrentTime), CurrentTime - back));
            }
        }
        _pausedAt = null;
        IsPlaying = true;
        ErrorMessage = null;
        _lastTick = DateTime.UtcNow;
        _announce = true;
        _announcedAt = null;
        if (_player.Source is null) LoadTrack(CurrentTime);
        else if (!_trackLoading) _player.Play();
        UpdateMediaControls();
    }

    public void Pause()
    {
        var wasPlaying = IsPlaying;
        IsPlaying = false;
        IsBuffering = false;
        _player.Pause();
        if (wasPlaying) _pausedAt = DateTime.UtcNow;
        UpdateMediaControls();
        if (wasPlaying) _ = SyncAsync();
    }

    /// <summary>Another device on this account reported playback (Pause When Another Device Plays).</summary>
    public void OtherDevicePlayed(string? sessionId)
    {
        if (!Handoff.ShouldPause(Preferences.PauseWhenOtherDevicePlays, IsPlaying, sessionId, IsOwnSession, DateTime.UtcNow - _announcedAt)) return;
        Log.Info("Pausing: another device is playing");
        Pause();
    }

    public void TogglePlayPause()
    {
        if (IsPlaying) Pause();
        else Resume();
    }

    public void SkipForward() => Seek(CurrentTime + SkipForwardSeconds);
    public void SkipBack() => Seek(CurrentTime - SkipBackSeconds);

    public void NextChapter()
    {
        if (Timeline.NextChapterStart(Chapters, CurrentTime) is { } start) Seek(start);
    }

    public void PreviousChapter() => Seek(Timeline.PreviousChapterStart(Chapters, CurrentTime));

    public void Seek(double time) => Seek(time, byUser: true);

    private void Seek(double time, bool byUser)
    {
        if (Current is not { } item || item.Tracks.Count == 0) return;
        if (byUser)
        {
            _movedSinceSync = true;
            _lastActivity = NowMillis;
        }
        var t = Math.Clamp(time, 0, Math.Max(0, item.Duration - 1));
        var index = Timeline.TrackIndex(item.Tracks, t);
        if (index == _trackIndex && _player.Source is not null)
        {
            var offset = t - item.Tracks[index].StartOffset;
            if (_trackLoading) _pendingOffset = offset;
            else _player.PlaybackSession.Position = TimeSpan.FromSeconds(offset);
        }
        else
        {
            LoadTrack(t);
        }
        _seekedAt = DateTime.UtcNow;
        CurrentTime = t;
        if (!IsPlaying) _pausedAt = null;
        if (Sleep is { ChapterEnd: not null } && CurrentChapter is { } chapter) Sleep = new SleepTimer(null, chapter.End);
        UpdateMediaControls();
    }

    public void SetRate(double rate)
    {
        Rate = Math.Clamp(rate, 0.5, 3);
        _settings.Set(SettingKeys.PlaybackRate, Rate);
        if (!_trackLoading && _player.Source is not null) _player.PlaybackSession.PlaybackRate = Rate;
        _smtc.PlaybackRate = Rate;
    }

    /// <summary>"60%", or "Muted".</summary>
    public string VolumeText => IsMuted ? "Muted" : $"{Math.Round(Volume * 100)}%";

    /// <summary>Sets the volume (0 to 1). Turning it up also turns mute off.</summary>
    public void SetVolume(double volume)
    {
        Volume = Math.Clamp(Math.Round(volume, 2), 0, 1);
        if (IsMuted && Volume > 0) IsMuted = false;
        SaveVolume();
    }

    /// <summary>
    /// Turns the volume up or down by a step, as the Ctrl+Up and Ctrl+Down keys do. While muted, up unmutes
    /// (from the level it had) and down leaves it muted.
    /// </summary>
    public void ChangeVolume(double step)
    {
        if (IsMuted && step < 0) return;
        SetVolume(Volume + step);
    }

    public void ToggleMute()
    {
        IsMuted = !IsMuted;
        if (!IsMuted && Volume == 0) Volume = 0.5;
        SaveVolume();
    }

    private void SaveVolume()
    {
        _settings.Set(SettingKeys.Volume, Volume);
        _settings.Set(SettingKeys.VolumeMuted, IsMuted);
        ApplyVolume();
    }

    private void ApplyVolume()
    {
        _player.Volume = Volume;
        _player.IsMuted = Muted || IsMuted;
    }

    public void SetSleepTimer(int? minutes) =>
        Sleep = minutes is { } m ? new SleepTimer(DateTime.UtcNow.AddMinutes(m), null) : null;

    public void SetSleepTimerEndOfChapter() =>
        Sleep = CurrentChapter is { } c ? new SleepTimer(null, c.End) : null;

    /// <summary>Gives the sleep timer more time (from a notification's button). With no timer, starts one.</summary>
    public void AddSleepTime(int minutes)
    {
        var now = DateTime.UtcNow;
        var from = SleepSecondsLeft is { } left ? now.AddSeconds(left) : now;
        Sleep = new SleepTimer(from.AddMinutes(minutes), null);
    }

    private async void LoadTrack(double time)
    {
        if (Current is not { } item || item.Tracks.Count == 0) return;
        var generation = ++_loadGeneration;
        var index = Timeline.TrackIndex(item.Tracks, time);
        var track = item.Tracks[index];
        _trackIndex = index;
        _trackLoading = true;
        _pendingOffset = Math.Max(0, time - track.StartOffset);

        MediaSource source;
        try
        {
            if (track.NeedsAuth)
            {
                var http = new Windows.Web.Http.HttpClient();
                if (_api.CurrentAccessToken is { } token)
                    http.DefaultRequestHeaders.Authorization = new Windows.Web.Http.Headers.HttpCredentialsHeaderValue("Bearer", token);
                var result = await AdaptiveMediaSource.CreateFromUriAsync(track.Url, http);
                if (generation != _loadGeneration) return;
                if (result.Status != AdaptiveMediaSourceCreationStatus.Success)
                {
                    OnMediaFailed($"The stream couldn't be opened ({result.Status}).");
                    return;
                }
                source = MediaSource.CreateFromAdaptiveMediaSource(result.MediaSource);
            }
            else
            {
                source = MediaSource.CreateFromUri(track.Url);
            }
        }
        catch (Exception e)
        {
            Log.Error("Couldn't open the stream", e);
            if (generation == _loadGeneration) OnMediaFailed($"The stream couldn't be opened ({e.Message}).");
            return;
        }
        _source = source;
        _player.Source = source;
    }

    private void OnMediaOpened()
    {
        if (_player.Source is null || !ReferenceEquals(_player.Source, _source)) return;
        _trackLoading = false;
        var session = _player.PlaybackSession;
        if (_pendingOffset > 0.5) session.Position = TimeSpan.FromSeconds(_pendingOffset);
        _seekedAt = DateTime.UtcNow;
        session.PlaybackRate = Rate;
        if (IsPlaying) _player.Play();
    }

    private void OnMediaEnded()
    {
        if (Current is not { } item || _trackLoading) return;
        var track = item.Tracks[_trackIndex];
        CurrentTime = track.StartOffset + track.Duration;
        if (_trackIndex + 1 < item.Tracks.Count)
        {
            LoadTrack(item.Tracks[_trackIndex + 1].StartOffset);
        }
        else if (CurrentTime >= item.Duration - 60)
        {
            Log.Info("Reached the end: marking finished");
            CurrentTime = item.Duration;
            Finished?.Invoke(item);
            _ = StopAsync(markFinished: true);
        }
        else
        {
            _ = HandleFailureAsync("The stream ended early.");
        }
    }

    private void OnMediaFailed(string message)
    {
        if (Current is null) return;
        Log.Info($"Playback failed: {message}");
        _ = HandleFailureAsync(message);
    }

    private async Task HandleFailureAsync(string message)
    {
        if (IsPlayingDownload)
        {
            if (!await SwitchToStreamingAsync())
            {
                Pause();
                ErrorMessage = _api.Connectivity.IsOnline
                    ? "The downloaded file couldn't be played, and the server couldn't stream it either."
                    : "The downloaded file couldn't be played, and the server can't be reached.";
            }
            return;
        }
        if (_recoveryAttempts >= 2)
        {
            Pause();
            ErrorMessage = $"Playback stopped: {message}";
            return;
        }
        _recoveryAttempts++;
        await RecoverSessionAsync();
    }

    private async Task RecoverSessionAsync()
    {
        if (Current is not { } item) return;
        if (item.IsLocal)
        {
            _session = null;
            await AttachServerSessionAsync();
            return;
        }
        var time = CurrentTime;
        try
        {
            var fresh = await _api.StartPlaybackAsync(item.ItemId, item.EpisodeId, Device);
            if (!IsCurrent(item.ItemId, item.EpisodeId))
            {
                await CloseQuietlyAsync(fresh.Id);
                return;
            }
            Log.Info("Opened a fresh playback session");
            _session = fresh;
            item.Tracks = Timeline.StreamingTracks(fresh, path => _api.Url(path));
            LoadTrack(time);
            CurrentTime = time;
        }
        catch (Exception e)
        {
            Log.Error("Couldn't reopen the playback session", e);
            if (Current is null) return;
            Pause();
            ErrorMessage = _api.Connectivity.IsOnline
                ? $"Playback stopped: {e.Message}"
                : "Playback stopped: the server can't be reached.";
        }
    }

    private List<PlayableTrack> LocalTracks(DownloadRecord record) =>
        [.. record.Tracks.Select(t => new PlayableTrack(t.StartOffset, t.Duration, new Uri(_downloads.LocalFile(record, t)), NeedsAuth: false))];

    private async Task AttachServerSessionAsync()
    {
        if (Current is not { IsLocal: true } item || _session is not null || _attaching || !_api.Connectivity.IsOnline) return;
        _attaching = true;
        try
        {
            var session = await _api.StartPlaybackAsync(item.ItemId, item.EpisodeId, Device);
            if (!IsCurrent(item.ItemId, item.EpisodeId) || _session is not null)
            {
                await CloseQuietlyAsync(session.Id);
                return;
            }
            _session = session;
            Log.Info("Playing a download: session opened for syncing");
            await _state.FlushPendingProgressAsync();
        }
        catch (Exception e)
        {
            Log.Info($"No session for the download yet: {e.Message}");
        }
        finally
        {
            _attaching = false;
        }
    }

    private void DownloadsChanged()
    {
        if (Current is not { IsLocal: false } item) return;
        if (_downloads.Record(item.ItemId, item.EpisodeId) is not { IsComplete: true } record || record.Tracks.Count == 0) return;
        Log.Info("Download finished while streaming: moving to the download");
        var time = CurrentTime;
        item.Tracks = LocalTracks(record);
        item.IsLocal = true;
        OnPropertyChanged(nameof(IsPlayingDownload));
        LoadTrack(time);
        CurrentTime = time;
        _recoveryAttempts = 0;
        SessionChanged?.Invoke();
    }

    public async Task<bool> SwitchToStreamingAsync()
    {
        if (Current is not { IsLocal: true } item || _switchingToStream || !_api.Connectivity.IsOnline) return false;
        _switchingToStream = true;
        try
        {
            var time = CurrentTime;
            var session = _session;
            if (session is null || session.AudioTracks.Count == 0)
            {
                session = await _api.StartPlaybackAsync(item.ItemId, item.EpisodeId, Device);
                if (!IsCurrent(item.ItemId, item.EpisodeId))
                {
                    await CloseQuietlyAsync(session.Id);
                    return false;
                }
                if (_session is { } old && old.Id != session.Id) await CloseQuietlyAsync(old.Id);
                _session = session;
            }
            Log.Info("Moving from the download to streaming");
            item.Tracks = Timeline.StreamingTracks(session, path => _api.Url(path));
            item.IsLocal = false;
            OnPropertyChanged(nameof(IsPlayingDownload));
            LoadTrack(time);
            CurrentTime = time;
            SessionChanged?.Invoke();
            return true;
        }
        catch (Exception e)
        {
            Log.Error("Couldn't move to streaming", e);
            return false;
        }
        finally
        {
            _switchingToStream = false;
        }
    }

    public async Task SyncAsync()
    {
        if (_isSyncing)
        {
            _syncAgain = true;
            return;
        }
        do
        {
            _syncAgain = false;
            await SyncOnceAsync();
        } while (_syncAgain);
    }

    private async Task SyncOnceAsync()
    {
        if (Current is not { } item) return;
        var listened = _listenedSinceSync;
        if (listened < 1 && !_movedSinceSync) return;
        if (_announce) _announcedAt = DateTime.UtcNow;
        _announce = false;
        _isSyncing = true;
        try
        {
            var time = CurrentTime;
            _listenedSinceSync = 0;
            _movedSinceSync = false;
            _lastSync = DateTime.UtcNow;
            if (NoProgress)
            {
                Log.Info($"Sync at {time:F1}s, listened {listened:F1}s (not sent: --no-progress)");
                return;
            }

            _store.Record(item.ItemId, item.EpisodeId, time, item.Duration, pending: true, addListening: listened);
            _state.UpdateLocalProgress(item.ItemId, item.EpisodeId, time, item.Duration);
            if (_session is not { } session)
            {
                await AttachServerSessionAsync();
                return;
            }

            var unsent = _store.Entry(item.ItemId, item.EpisodeId)?.UnsentListening ?? listened;
            try
            {
                await _api.SyncSessionAsync(session.Id, time, unsent, item.Duration);
                _store.MarkSynced(item.ItemId, item.EpisodeId, unsent);
                Log.Info($"Synced {time:F1}s, listened {unsent:F1}s");
            }
            catch (ApiException e) when (e.Kind == ApiErrorKind.Http && e.Status == 404)
            {
                await RecoverSessionAsync();
            }
            catch (Exception e)
            {
                Log.Info($"Sync failed, kept on this PC: {time:F1}s ({e.Message})");
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void AdoptNewerProgressFromServer()
    {
        if (Current is not { } item || IsPlaying || IsLoading || _listenedSinceSync >= 1 || _movedSinceSync) return;
        if (_state.Progress(item.ItemId, item.EpisodeId) is not { LastUpdate: { } updated } server
            || updated <= _lastActivity + 2000 || server.IsFinished || Math.Abs(server.CurrentTime - CurrentTime) <= 5) return;
        Log.Info($"Moving to newer progress from another device: {server.CurrentTime:F1}s");
        Seek(server.CurrentTime, byUser: false);
        _lastActivity = updated;
        _pausedAt = null;
    }

    private void Tick()
    {
        if (Current is not { } item || _trackIndex >= item.Tracks.Count) return;
        var now = DateTime.UtcNow;
        var state = _player.PlaybackSession.PlaybackState;
        if (IsPlaying && state == MediaPlaybackState.Playing)
        {
            var delta = (now - _lastTick).TotalSeconds;
            if (delta is > 0 and < 5) _listenedSinceSync += delta;
            _recoveryAttempts = 0;
            _lastActivity = NowMillis;
        }
        _lastTick = now;
        IsBuffering = IsPlaying && (_trackLoading || state is MediaPlaybackState.Opening or MediaPlaybackState.Buffering);

        if (!_trackLoading && now - _seekedAt > TimeSpan.FromMilliseconds(400))
        {
            var chapterBefore = ChapterIndex;
            CurrentTime = item.Tracks[_trackIndex].StartOffset + _player.PlaybackSession.Position.TotalSeconds;
            if (ChapterIndex != chapterBefore) UpdateMediaControls();
        }

        switch (Sleep)
        {
            case { Until: { } until } when now >= until:
            case { ChapterEnd: { } end } when CurrentTime >= end - 0.5:
                Log.Info("Sleep timer: pausing");
                Sleep = null;
                Pause();
                break;
            case not null:
                OnPropertyChanged(nameof(SleepText));
                // A minute's warning, unless the timer was only just set.
                if (!_sleepWarned && IsPlaying && SleepSecondsLeft is <= 60 and > 5 && now - _sleepSetAt > TimeSpan.FromSeconds(30))
                {
                    _sleepWarned = true;
                    SleepTimerEnding?.Invoke();
                }
                break;
        }

        // The first sync after starting or resuming goes out after a second, so other devices pause promptly.
        if (IsPlaying && (now - _lastSync >= TimeSpan.FromSeconds(15) || _announce && _listenedSinceSync >= 1)) _ = SyncAsync();
        if (now - _lastTimeline >= TimeSpan.FromSeconds(1)) UpdateTimeline();
    }

    private void OnMediaButton(SystemMediaTransportControlsButton button)
    {
        switch (button)
        {
            case SystemMediaTransportControlsButton.Play: Resume(); break;
            case SystemMediaTransportControlsButton.Pause: Pause(); break;
            case SystemMediaTransportControlsButton.Stop: _ = StopAsync(); break;
            case SystemMediaTransportControlsButton.Next: NextChapter(); break;
            case SystemMediaTransportControlsButton.Previous: PreviousChapter(); break;
            case SystemMediaTransportControlsButton.FastForward: SkipForward(); break;
            case SystemMediaTransportControlsButton.Rewind: SkipBack(); break;
        }
    }

    private void UpdateMediaControls()
    {
        if (Current is not { } item) return;
        _smtc.PlaybackStatus = IsPlaying ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
        _smtc.PlaybackRate = Rate;
        var display = _smtc.DisplayUpdater;
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = item.Title;
        display.MusicProperties.Artist = item.Author;
        display.MusicProperties.AlbumTitle = Chapters.Count > 1 ? Subtitle : item.Title;
        display.Thumbnail = _thumbnail;
        display.Update();
        UpdateTimeline();
    }

    private double MediaSpanStart => Preferences.ChapterProgressInMediaControls ? SpanStart : 0;
    private double MediaSpanLength => Preferences.ChapterProgressInMediaControls ? SpanLength : Current?.Duration ?? 0;

    public void RefreshMediaControls() => UpdateTimeline();

    private void UpdateTimeline()
    {
        if (Current is null) return;
        _lastTimeline = DateTime.UtcNow;
        var length = TimeSpan.FromSeconds(MediaSpanLength);
        _smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero,
            EndTime = length,
            MinSeekTime = TimeSpan.Zero,
            MaxSeekTime = length,
            Position = TimeSpan.FromSeconds(Math.Clamp(CurrentTime - MediaSpanStart, 0, Math.Max(0, MediaSpanLength))),
        });
    }

    private async Task LoadCoverAsync(string itemId)
    {
        try
        {
            var art = await CoverLoader.GetAsync(itemId);
            if (!IsCurrentItem(itemId)) return;
            Cover = art;
            if (CoverLoader.SavedFile(itemId) is { } path)
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                if (!IsCurrentItem(itemId)) return;
                _thumbnail = RandomAccessStreamReference.CreateFromFile(file);
                UpdateMediaControls();
            }
        }
        catch (Exception e)
        {
            Log.Error("Couldn't load the cover for the media controls", e);
        }
    }

    private bool IsCurrentItem(string itemId) => Current?.ItemId == itemId;

    private static DeviceInfo? _device;

    private DeviceInfo Device => _device ??= MakeDevice(_api.DeviceId);

    private static DeviceInfo MakeDevice(string deviceId)
    {
        string manufacturer = "", model = "";
        try
        {
            var info = new Windows.Security.ExchangeActiveSyncProvisioning.EasClientDeviceInformation();
            manufacturer = info.SystemManufacturer;
            model = info.SystemProductName;
        }
        catch (Exception e)
        {
            Log.Info($"Couldn't read the PC's make and model: {e.Message}");
        }
        return new DeviceInfo(deviceId, "Ex Libris for Windows", AbsClient.ClientVersion,
                              string.IsNullOrWhiteSpace(manufacturer) ? "PC" : manufacturer.Trim(),
                              string.IsNullOrWhiteSpace(model) ? "Windows" : model.Trim());
    }
}
