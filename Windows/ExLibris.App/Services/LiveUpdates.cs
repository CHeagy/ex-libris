using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Net;
using Microsoft.UI.Dispatching;

namespace ExLibris.App.Services;

[Flags]
public enum LiveTargets
{
    None = 0,
    Home = 1,
    Library = 2,
    Lists = 4,
    All = Home | Library | Lists,
}

public sealed class LiveUpdates
{
    private readonly LiveConnection _connection;
    private readonly AppState _state;
    private readonly Player _player;
    private readonly DispatcherQueueTimer _timer;
    private LiveTargets _pending;
    private string? _userId;

    public LiveUpdates(AbsClient api, AppState state, Player player, DispatcherQueue ui)
    {
        _state = state;
        _player = player;
        _connection = new LiveConnection(api);
        _connection.EventReceived += (name, data) => AppServices.OnUI(() => Handle(name, data));
        _connection.Connected += gap => AppServices.OnUI(() => OnConnected(gap));
        _timer = ui.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(2);
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Fire();

        state.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppState.IsSignedIn)) Update();
        };
        api.Connectivity.Changed += () => { if (api.Connectivity.HasNetwork) _connection.ReconnectNow(); };
        state.ConnectionRestored += _connection.ReconnectNow;
        Update();
    }

    private void Update()
    {
        if (_state.IsSignedIn) _connection.Start();
        else
        {
            _connection.Stop();
            _userId = null;
            _pending = LiveTargets.None;
            _timer.Stop();
        }
    }

    public void Stop() => _connection.Stop();

    private void OnConnected(bool afterGap)
    {
        if (!afterGap) return;
        _ = _state.RefreshProgressAsync();
        Schedule(LiveTargets.All);
    }

    private void Handle(string name, JsonElement? data)
    {
        if (!_state.IsSignedIn) return;
        switch (name)
        {
            case "init":
                break;

            case "user_item_progress_updated":
                if (data is not { ValueKind: JsonValueKind.Object } update
                    || !update.TryGetProperty("data", out var progressJson)
                    || Decode<MediaProgress>(progressJson) is not { } progress) return;
                var sessionId = update.TryGetProperty("sessionId", out var session) && session.ValueKind == JsonValueKind.String
                    ? session.GetString() : null;
                var own = sessionId is not null && _player.IsOwnSession(sessionId);
                if (!own) _player.OtherDevicePlayed(sessionId);
                if (!_state.ApplyLiveProgress(progress) || own) return;
                Log.Info($"Live updates: progress for {progress.Key} from another device");
                Schedule(LiveTargets.Home);
                break;

            case "user_updated":
                if (Decode<User>(data) is not { } user || (_userId ??= _state.UserId) is { } me && user.Id != me) return;
                if (!_state.ApplyLiveAccount(user)) return;
                Log.Info("Live updates: your account changed");
                Schedule(LiveTargets.Home);
                break;

            case "item_updated":
                Log.Info($"Live updates: {IdOf(data)} edited");
                if (IdOf(data) is { } id)
                {
                    _ = CoverLoader.RefreshAsync(id);
                    _state.RaiseItemChanged(id);
                }
                Schedule(LiveTargets.Home);
                break;

            case "items_updated":
                if (data is { ValueKind: JsonValueKind.Array } items)
                    foreach (var item in items.EnumerateArray())
                        if (IdOf(item) is { } itemId) _state.RaiseItemChanged(itemId);
                Schedule(LiveTargets.Home);
                break;

            case "item_added" or "items_added" or "item_removed" or "episode_added":
                Log.Info($"Live updates: {name}");
                if (name == "episode_added" && data is { ValueKind: JsonValueKind.Object } episode
                    && episode.TryGetProperty("libraryItemId", out var podcast) && podcast.ValueKind == JsonValueKind.String)
                    _state.RaiseItemChanged(podcast.GetString()!);
                Schedule(LiveTargets.Home | LiveTargets.Library);
                break;

            case "collection_added" or "collection_updated" or "collection_removed"
                 or "playlist_added" or "playlist_updated" or "playlist_removed":
                Log.Info($"Live updates: {name}");
                Schedule(LiveTargets.Lists);
                break;

            case "library_added" or "library_updated" or "library_removed":
                Log.Info($"Live updates: {name}");
                _ = _state.LoadLibrariesAsync();
                break;
        }
    }

    private void Schedule(LiveTargets targets)
    {
        _pending |= targets;
        _timer.Stop();
        _timer.Start();
    }

    private void Fire()
    {
        var targets = _pending;
        _pending = LiveTargets.None;
        if (targets == LiveTargets.None || !_state.IsSignedIn) return;
        Log.Info($"Live updates: reloading {targets}");
        _state.RaiseLiveRefresh(targets);
    }

    private static string? IdOf(JsonElement? data) =>
        data is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
            ? id.GetString() : null;

    private static T? Decode<T>(JsonElement? data) where T : class
    {
        if (data is not { ValueKind: JsonValueKind.Object } value) return null;
        try { return value.Deserialize<T>(Json.Options); }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            Log.Info($"Live updates: couldn't read a {typeof(T).Name} ({e.Message})");
            return null;
        }
    }
}
