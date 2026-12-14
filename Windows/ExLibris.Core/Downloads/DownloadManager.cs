using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Net;

namespace ExLibris.Core.Downloads;

public enum DownloadState { Downloading, Completed, Failed }

/// <summary>One audio file of a download.</summary>
public sealed class DownloadTrack
{
    public int Index { get; set; }
    public double StartOffset { get; set; }
    public double Duration { get; set; }
    public string FileName { get; set; } = "";
    public string RemotePath { get; set; } = "";
    public bool Done { get; set; }
}

/// <summary>A book or podcast episode saved on this PC for listening without a connection.</summary>
public sealed class DownloadRecord
{
    public string Key { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string? EpisodeId { get; set; }
    public string Title { get; set; } = "";
    public string? Author { get; set; }
    /// <summary>For episodes: the show's name.</summary>
    public string? PodcastTitle { get; set; }
    public double Duration { get; set; }
    public List<Chapter> Chapters { get; set; } = [];
    public List<SeriesRef> Series { get; set; } = [];
    public List<DownloadTrack> Tracks { get; set; } = [];
    public DownloadState State { get; set; }
    public long Bytes { get; set; }
    public DateTimeOffset AddedAt { get; set; }
    public string? ErrorMessage { get; set; }

    public bool IsComplete => State == DownloadState.Completed;
}

/// <summary>
/// Saves books' audio files under %LOCALAPPDATA%\ExLibris\Downloads (one folder per book, plus
/// downloads.json listing them) so they play with no connection. Transfers run in the background
/// while the app is open and pick up again at the next launch or when the server is back.
/// Mirrors ExLibris/Downloads/DownloadManager.swift. Its state is only touched on the thread that
/// <c>post</c> runs actions on (the UI thread in the app).
/// </summary>
public sealed class DownloadManager
{
    private readonly AbsClient _api;
    private readonly Action<Action> _post;
    private readonly string _manifest;
    private readonly Dictionary<string, DownloadRecord> _records;
    private readonly Dictionary<string, double> _progress = [];
    private readonly Dictionary<string, Dictionary<int, double>> _trackFractions = [];
    private readonly Dictionary<string, (Task Task, CancellationTokenSource Cancel)> _running = [];
    /// <summary>Books waiting for the server to be reachable again.</summary>
    private readonly HashSet<string> _waiting = [];
    /// <summary>A few books at a time, so one big queue doesn't swamp the connection.</summary>
    private readonly SemaphoreSlim _slots = new(2);

    /// <summary>How long to wait before trying a failed file again (times the attempt number).</summary>
    public static TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    public DownloadManager(AbsClient api, string folder, Action<Action> post)
    {
        _api = api;
        _post = post;
        Folder = folder;
        _manifest = Path.Combine(folder, "downloads.json");
        _records = Load(_manifest);
    }

    /// <summary>
    /// Whether transfers may start now. False holds new ones as waiting (on a metered connection,
    /// say) until <see cref="ResumeIncomplete"/> is called and it says yes.
    /// </summary>
    public Func<bool> MayTransfer { get; set; } = () => true;

    /// <summary>Something was added, finished, failed, removed, or moved on.</summary>
    public event Action? Changed;

    public string Folder { get; }

    // ---- Queries ----

    public static string KeyFor(string itemId, string? episodeId) => MediaProgress.KeyFor(itemId, episodeId);

    public IReadOnlyList<DownloadRecord> All => [.. _records.Values.OrderByDescending(r => r.AddedAt)];
    public IReadOnlyList<DownloadRecord> Completed => [.. All.Where(r => r.IsComplete)];
    public long TotalBytes => _records.Values.Sum(r => r.Bytes);

    public DownloadRecord? Record(string itemId, string? episodeId = null) => _records.GetValueOrDefault(KeyFor(itemId, episodeId));
    public bool IsDownloaded(string itemId, string? episodeId = null) => Record(itemId, episodeId)?.IsComplete == true;
    /// <summary>The book, or any episode of the show, is on this PC.</summary>
    public bool HasAnyDownload(string itemId) => _records.Values.Any(r => r.ItemId == itemId && r.IsComplete);

    /// <summary>0 to 1 while downloading.</summary>
    public double? Progress(string itemId, string? episodeId = null) => _progress.TryGetValue(KeyFor(itemId, episodeId), out var p) ? p : null;
    public bool IsWaiting(string itemId, string? episodeId = null) => _waiting.Contains(KeyFor(itemId, episodeId));

    public string FolderFor(string key) => Path.Combine(Folder, SafeName(key));
    public string LocalFile(DownloadRecord record, DownloadTrack track) => Path.Combine(FolderFor(record.Key), track.FileName);
    /// <summary>A copy of the cover kept with the downloads, for showing them with no connection.</summary>
    public string CoverFile(string itemId) => Path.Combine(Folder, "covers", SafeName(itemId) + ".jpg");

    // ---- Starting and removing ----

    /// <summary>
    /// Starts downloading a book (or an episode) from its full, expanded copy. Does nothing if it's
    /// already here or on its way.
    /// </summary>
    public void Download(LibraryItem item, string? episodeId = null)
    {
        var key = KeyFor(item.Id, episodeId);
        if (_records.TryGetValue(key, out var existing) && existing.State != DownloadState.Failed) return;

        List<AudioTrack> audio;
        string title;
        double duration;
        List<Chapter> chapters;
        string? podcastTitle = null;
        if (episodeId is not null)
        {
            var episode = item.Media.Episodes.FirstOrDefault(e => e.Id == episodeId);
            if (episode?.AudioTrack is not { } track) throw new InvalidOperationException("The server didn't list an audio file for this episode.");
            audio = [track];
            title = episode.DisplayTitle;
            duration = episode.TotalDuration ?? track.Duration;
            chapters = [];
            podcastTitle = item.Title;
        }
        else
        {
            if (item.Media.Tracks.Count == 0) throw new InvalidOperationException("The server didn't list any audio files for this book.");
            audio = [.. item.Media.Tracks.OrderBy(t => t.StartOffset)];
            title = item.Title;
            duration = item.Media.Duration ?? audio.Sum(t => t.Duration);
            chapters = [.. item.Media.Chapters.OrderBy(c => c.Start)];
        }

        var record = new DownloadRecord
        {
            Key = key,
            ItemId = item.Id,
            EpisodeId = episodeId,
            Title = title,
            Author = item.Author,
            PodcastTitle = podcastTitle,
            Duration = duration,
            Chapters = chapters,
            Series = episodeId is null ? item.Media.Metadata.Series : [],
            Tracks = [.. audio.Select((t, i) => new DownloadTrack
            {
                Index = i,
                StartOffset = t.StartOffset,
                Duration = t.Duration,
                FileName = $"track-{i + 1}.{SafeName(Extension(t))}",
                RemotePath = t.ContentUrl,
            })],
            State = DownloadState.Downloading,
            AddedAt = DateTimeOffset.UtcNow,
        };
        _records[key] = record;
        _progress[key] = 0;
        _trackFractions[key] = [];
        Log.Info($"Downloading {item.Id} ({record.Tracks.Count} file(s))");
        Save();
        Start(key);
    }

    /// <summary>Stops a download on its way, or deletes a finished one.</summary>
    public async Task CancelOrRemoveAsync(string itemId, string? episodeId = null)
    {
        var key = KeyFor(itemId, episodeId);
        if (!_records.Remove(key, out var record)) return;
        _progress.Remove(key);
        _trackFractions.Remove(key);
        _waiting.Remove(key);
        if (_running.Remove(key, out var run))
        {
            await run.Cancel.CancelAsync();
            try { await run.Task; } catch { /* it was cancelled */ }
        }
        try
        {
            if (Directory.Exists(FolderFor(key))) Directory.Delete(FolderFor(key), recursive: true);
            if (!_records.Values.Any(r => r.ItemId == record.ItemId) && File.Exists(CoverFile(record.ItemId)))
                File.Delete(CoverFile(record.ItemId));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't delete the download of {itemId}", e);
        }
        Log.Info($"Removed download {key}");
        Save();
    }

    public async Task RemoveAllAsync()
    {
        foreach (var record in _records.Values.ToList()) await CancelOrRemoveAsync(record.ItemId, record.EpisodeId);
    }

    public void Retry(string itemId, string? episodeId = null)
    {
        var key = KeyFor(itemId, episodeId);
        if (!_records.TryGetValue(key, out var record)) return;
        record.State = DownloadState.Downloading;
        record.ErrorMessage = null;
        Save();
        Start(key);
    }

    /// <summary>Picks up downloads left unfinished (at launch, or when the server is back).</summary>
    public void ResumeIncomplete()
    {
        foreach (var record in _records.Values.Where(r => r.State == DownloadState.Downloading).ToList())
            Start(record.Key);
    }

    /// <summary>Saves a cover with the downloads (for showing them offline).</summary>
    public void KeepCover(string itemId, byte[] jpeg)
    {
        try
        {
            var file = CoverFile(itemId);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, jpeg);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't keep the cover with the download", e);
        }
    }

    // ---- Transfers ----

    private void Start(string key)
    {
        if (_running.ContainsKey(key) || !_records.ContainsKey(key)) return;
        if (!MayTransfer())
        {
            if (_waiting.Add(key)) Log.Info($"Download of {key} waiting: not allowed on this connection");
            Changed?.Invoke();
            return;
        }
        _waiting.Remove(key);
        if (!_progress.ContainsKey(key)) _progress[key] = 0;
        var cancel = new CancellationTokenSource();
        _running[key] = (Task.Run(() => RunAsync(key, cancel.Token)), cancel);
        Changed?.Invoke();
    }

    /// <summary>Fetches each file not yet here, in order. Runs off the UI thread; state changes are posted back.</summary>
    private async Task RunAsync(string key, CancellationToken ct)
    {
        try
        {
            await _slots.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        try
        {
            DownloadRecord? record = null;
            await OnPostAsync(() => record = _records.GetValueOrDefault(key));
            if (record is null) return;
            Directory.CreateDirectory(FolderFor(key));

            foreach (var track in record.Tracks.Where(t => !t.Done).ToList())
            {
                var file = LocalFile(record, track);
                var last = DateTime.MinValue;
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        await _api.DownloadFileAsync(track.RemotePath, file, (done, total) =>
                        {
                            if (total is not > 0 || DateTime.UtcNow - last < TimeSpan.FromMilliseconds(300)) return;
                            last = DateTime.UtcNow;
                            var fraction = (double)done / total.Value;
                            _post(() => TrackProgress(key, track.Index, fraction));
                        }, ct);
                        break;
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested && Connectivity.IsConnectivityError(e))
                    {
                        // The server is out of reach: wait for it to come back (ResumeIncomplete).
                        Log.Info($"Download of {key} waiting for the server: {e.Message}");
                        _post(() =>
                        {
                            _waiting.Add(key);
                            Changed?.Invoke();
                        });
                        return;
                    }
                    catch (Exception e) when (!ct.IsCancellationRequested && attempt < 3)
                    {
                        Log.Info($"Download of {key} file {track.Index + 1} failed, trying again: {e.Message}");
                        await Task.Delay(RetryDelay * attempt, ct);
                    }
                }
                await OnPostAsync(() =>
                {
                    track.Done = true;
                    TrackProgress(key, track.Index, 1);
                    Save();
                });
            }
            await OnPostAsync(() => Finish(key));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Log.Error($"Download of {key} failed", e);
            _post(() =>
            {
                if (!_records.TryGetValue(key, out var r)) return;
                r.State = DownloadState.Failed;
                r.ErrorMessage = ApiException.Describe(e);
                _progress.Remove(key);
                Save();
            });
        }
        finally
        {
            _slots.Release();
            _post(() =>
            {
                if (_running.TryGetValue(key, out var run) && run.Cancel.Token == ct) _running.Remove(key);
            });
        }
    }

    private Task OnPostAsync(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() =>
        {
            try
            {
                action();
                done.SetResult();
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        return done.Task;
    }

    /// <summary>The whole download's progress, each file weighted by its length.</summary>
    private void TrackProgress(string key, int index, double fraction)
    {
        if (!_records.TryGetValue(key, out var record) || record.State != DownloadState.Downloading) return;
        var fractions = _trackFractions.TryGetValue(key, out var f) ? f : _trackFractions[key] = [];
        fractions[index] = fraction;
        var total = Math.Max(record.Duration, 1);
        var done = record.Tracks.Sum(t => t.Duration * (t.Done ? 1 : fractions.GetValueOrDefault(t.Index)));
        _progress[key] = Math.Min(1, done / total);
        Changed?.Invoke();
    }

    private void Finish(string key)
    {
        if (!_records.TryGetValue(key, out var record) || record.State != DownloadState.Downloading || !record.Tracks.All(t => t.Done)) return;
        record.State = DownloadState.Completed;
        record.Bytes = FolderSize(FolderFor(key));
        _progress.Remove(key);
        _trackFractions.Remove(key);
        Log.Info($"Download of {key} finished ({record.Bytes / 1_048_576} MB)");
        Save();
    }

    // ---- Files ----

    /// <summary>The audio file's extension, so the saved copy keeps a type Windows recognises.</summary>
    public static string Extension(AudioTrack track)
    {
        var ext = track.Metadata?.Ext ?? Path.GetExtension(track.Metadata?.Filename ?? "");
        ext = ext.TrimStart('.');
        if (!string.IsNullOrWhiteSpace(ext)) return ext.ToLowerInvariant();
        return track.MimeType switch
        {
            "audio/mpeg" => "mp3",
            "audio/mp4" or "audio/x-m4a" or "audio/aac" => "m4a",
            "audio/x-m4b" => "m4b",
            "audio/flac" => "flac",
            "audio/ogg" => "ogg",
            _ => "audio",
        };
    }

    /// <summary>
    /// A single, harmless file or folder name. IDs and extensions come from the server, so a "\" or
    /// ".." in one must not reach outside the app's own folders.
    /// </summary>
    public static string SafeName(string value)
    {
        var cleaned = string.Concat(value.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        return cleaned.Length == 0 ? "_" : cleaned;
    }

    private static long FolderSize(string folder) =>
        Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;

    private static Dictionary<string, DownloadRecord> Load(string file)
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<Dictionary<string, DownloadRecord>>(File.ReadAllText(file), Json.Options) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't read the downloads list", e);
        }
        return [];
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var temp = _manifest + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_records, Json.Options));
            File.Move(temp, _manifest, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("Couldn't save the downloads list", e);
        }
        Changed?.Invoke();
    }
}
