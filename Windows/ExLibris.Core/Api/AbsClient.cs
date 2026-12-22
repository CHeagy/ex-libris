using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Net;
using ExLibris.Core.Storage;

namespace ExLibris.Core.Api;

public sealed class AbsClient
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan OfflineTimeout = TimeSpan.FromSeconds(8);
    private const string AccessTokenName = "accessToken";
    private const string RefreshTokenName = "refreshToken";

    private readonly HttpClient _http;
    private readonly Settings _settings;
    private readonly ITokenStore _tokens;
    private readonly ResponseCache _cache;
    private readonly object _lock = new();
    private string? _accessToken;
    private string? _refreshToken;
    private Task? _refreshTask;

    public Connectivity Connectivity { get; }
    public Uri? ServerUrl { get; private set; }

    public event Action? SignedOut;

    public AbsClient(Settings settings, ITokenStore tokens, ResponseCache cache, Connectivity connectivity,
                     HttpMessageHandler? handler = null)
    {
        _settings = settings;
        _tokens = tokens;
        _cache = cache;
        Connectivity = connectivity;
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ExLibris-Windows", ClientVersion));

        UseAccount(settings.ActiveAccountId);
        connectivity.Ping = PingAsync;
    }

    /// <summary>The saved account whose sign-in this uses; null for the sign-in saved before multiple accounts.</summary>
    public string? AccountId { get; private set; }

    private string TokenName(string name) => AccountId is null ? name : $"{AccountId}:{name}";

    /// <summary>Switches to a saved account's server and sign-in, as the settings and saved tokens have them.</summary>
    public void UseAccount(string? id)
    {
        lock (_lock)
        {
            AccountId = id;
            ServerUrl = _settings.GetString(SettingKeys.ServerUrl) is { } saved && Uri.TryCreate(saved, UriKind.Absolute, out var url)
                ? url : null;
            _accessToken = _tokens.Get(TokenName(AccessTokenName));
            _refreshToken = _tokens.Get(TokenName(RefreshTokenName));
            _refreshTask = null;
        }
    }

    /// <summary>Saves the current sign-in under another account id, and forgets it under this one.</summary>
    public void MoveSignIn(string id)
    {
        string? access, refresh;
        lock (_lock) (access, refresh) = (_accessToken, _refreshToken);
        _tokens.Set(TokenName(AccessTokenName), null);
        _tokens.Set(TokenName(RefreshTokenName), null);
        lock (_lock) AccountId = id;
        Store(access, refresh);
    }

    /// <summary>Moves a sign-in saved before multiple accounts to the account it became.</summary>
    public static void MoveSingleSignIn(ITokenStore tokens, string id)
    {
        foreach (var name in new[] { AccessTokenName, RefreshTokenName })
        {
            if (tokens.Get(name) is not { } value) continue;
            tokens.Set($"{id}:{name}", value);
            tokens.Set(name, null);
        }
    }

    public static string ClientVersion { get; set; } = "1.0";

    public bool IsSignedIn => ServerUrl is not null && CurrentAccessToken is not null;
    public string? CurrentAccessToken { get { lock (_lock) return _accessToken; } }
    private string? CurrentRefreshToken { get { lock (_lock) return _refreshToken; } }

    public string DeviceId
    {
        get
        {
            if (_settings.GetString(SettingKeys.DeviceId) is { } id) return id;
            id = Guid.NewGuid().ToString().ToUpperInvariant();
            _settings.Set(SettingKeys.DeviceId, id);
            return id;
        }
    }

    public static Uri? Normalize(string raw)
    {
        var s = raw.Trim();
        var hasScheme = HasScheme(s);
        if (!hasScheme && s.Contains("://", StringComparison.Ordinal)) return null;
        s = s.TrimEnd('/');
        if (s.Length == 0) return null;
        if (!hasScheme) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var url) || string.IsNullOrEmpty(url.Host)) return null;
        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) return null;
        return url;
    }

    private static bool HasScheme(string s) =>
        s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        s.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    public static Uri? Upgraded(Uri baseUrl, Uri? final)
    {
        if (final is null || baseUrl.Scheme != Uri.UriSchemeHttp || final.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(baseUrl.Host, final.Host, StringComparison.OrdinalIgnoreCase)) return null;
        var builder = new UriBuilder(baseUrl) { Scheme = Uri.UriSchemeHttps, Port = final.IsDefaultPort ? -1 : final.Port };
        return builder.Uri;
    }

    public static string Display(Uri url) => url.AbsoluteUri.TrimEnd('/');

    public Uri Url(string path, IReadOnlyDictionary<string, string>? query = null) =>
        ServerUrl is null ? throw ApiException.NotConfigured() : BuildUrl(ServerUrl, path, query);

    public static Uri BuildUrl(Uri server, string path, IReadOnlyDictionary<string, string>? query = null)
    {
        var builder = new UriBuilder(server);
        var basePath = builder.Path.EndsWith('/') ? builder.Path : builder.Path + "/";
        builder.Path = basePath + path.TrimStart('/');
        builder.Query = query is null || query.Count == 0 ? "" : string.Join("&",
            query.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return builder.Uri;
    }

    public async Task<LoginResponse> LoginAsync(string server, string username, string password, CancellationToken ct = default)
    {
        var url = Normalize(server) ?? throw ApiException.BadUrl();
        var body = JsonSerializer.SerializeToUtf8Bytes(new { username, password }, Json.Options);
        var headers = new Dictionary<string, string> { ["x-return-tokens"] = "true" };

        Reply reply;
        try
        {
            reply = await SendOnceAsync(HttpMethod.Post, BuildUrl(url, "login"), headers, body, auth: false, DefaultTimeout, ct);
        }
        catch (Exception e) when (!HasScheme(server.Trim()) && url.Scheme == Uri.UriSchemeHttps && IsWorthTryingHttp(e))
        {
            Log.Info($"HTTPS sign-in to {url.Host} failed ({e.GetType().Name}); trying plain HTTP");
            url = Normalize("http://" + server.Trim()) ?? throw ApiException.BadUrl();
            reply = await SendOnceAsync(HttpMethod.Post, BuildUrl(url, "login"), headers, body, auth: false, DefaultTimeout, ct);
        }
        Check(reply);
        var login = Deserialize<LoginResponse>(reply.Body);

        url = Upgraded(url, reply.FinalUrl) ?? url;
        ServerUrl = url;
        _settings.Set(SettingKeys.ServerUrl, Display(url));
        Store(login.User.AccessToken ?? login.User.Token, login.User.RefreshToken);
        Connectivity.NoteServerAnswered();
        Log.Info($"Signed in to {url.Host} (server gave {(login.User.RefreshToken is null ? "a legacy token" : "access and refresh tokens")})");
        return login;
    }

    private static bool IsWorthTryingHttp(Exception e) =>
        e is TimeoutException ||
        e is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError
            or HttpRequestError.NameResolutionError or HttpRequestError.ResponseEnded or HttpRequestError.InvalidResponse };

    public async Task LogoutAsync()
    {
        if (ServerUrl is { } server && CurrentRefreshToken is { } refresh)
        {
            try
            {
                var headers = new Dictionary<string, string> { ["x-refresh-token"] = refresh };
                await SendOnceAsync(HttpMethod.Post, BuildUrl(server, "logout"), headers, null, auth: false,
                                    TimeSpan.FromSeconds(10), CancellationToken.None);
            }
            catch (Exception e) { Log.Error("Signing out on the server failed; forgetting the tokens anyway", e); }
        }
        Store(null, null);
        Log.Info("Signed out");
    }

    private void Store(string? access, string? refresh)
    {
        lock (_lock)
        {
            _accessToken = access;
            _refreshToken = refresh;
        }
        _tokens.Set(TokenName(AccessTokenName), access);
        _tokens.Set(TokenName(RefreshTokenName), refresh);
    }

    public Task RefreshAsync()
    {
        lock (_lock) return _refreshTask ??= DoRefreshAsync();
    }

    private async Task DoRefreshAsync()
    {
        await Task.Yield();
        try
        {
            var server = ServerUrl;
            var token = CurrentRefreshToken;
            var account = AccountId;
            if (server is null || token is null) throw ApiException.Unauthorized();
            var headers = new Dictionary<string, string> { ["x-refresh-token"] = token };
            var reply = await SendOnceAsync(HttpMethod.Post, BuildUrl(server, "auth/refresh"), headers, null, auth: false,
                                            DefaultTimeout, CancellationToken.None);
            // Another account was opened meanwhile: this answer is about the one that was left.
            if (AccountId != account) throw ApiException.Unauthorized();
            NoteRedirect(reply.FinalUrl);
            if (reply.Status == 401)
            {
                // The server replaces the refresh token each time it's used. If another copy of Ex Libris sharing this
                // saved sign-in renewed it first, ours is out of date but the saved one is current: use that.
                if (_tokens.Get(TokenName(RefreshTokenName)) is { } saved && saved != token)
                {
                    lock (_lock)
                    {
                        _accessToken = _tokens.Get(TokenName(AccessTokenName));
                        _refreshToken = saved;
                    }
                    Log.Info("Another copy of Ex Libris renewed the sign-in first; using its tokens");
                    return;
                }
                Log.Info("The server turned down the refresh token: signed out");
                Store(null, null);
                SignedOut?.Invoke();
                throw ApiException.Unauthorized();
            }
            Check(reply);
            var tokens = Deserialize<TokensResponse>(reply.Body);
            if (tokens.User?.AccessToken is not { } access) throw ApiException.Http(reply.Status, "The server didn't send a new token.");
            Store(access, tokens.User.RefreshToken ?? token);
            Log.Info("Access token refreshed");
        }
        finally
        {
            lock (_lock) _refreshTask = null;
        }
    }

    public void SpoilAccessTokenForTesting()
    {
        if (CurrentAccessToken is null) return;
        Store("expired-for-testing", CurrentRefreshToken);
        Log.Info("Access token spoiled for testing");
    }

    private void NoteRedirect(Uri? final)
    {
        if (ServerUrl is not { } server || Upgraded(server, final) is not { } https) return;
        Log.Info($"{server.Host} redirected to HTTPS; using it from now on");
        ServerUrl = https;
        _settings.Set(SettingKeys.ServerUrl, Display(https));
        if (_settings.GetString(SettingKeys.LastServer) is { } last && Normalize(last) == server)
            _settings.Set(SettingKeys.LastServer, Display(https));
    }

    public async Task<byte[]> SendAsync(string method, string path, IReadOnlyDictionary<string, string>? query = null,
        object? body = null, IReadOnlyDictionary<string, string>? headers = null, TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        var url = Url(path, query);
        var json = body is null ? null : JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), Json.Options);
        var wait = timeout ?? (Connectivity.ServerReachable ? DefaultTimeout : OfflineTimeout);
        var httpMethod = new HttpMethod(method);

        var reply = await LoadAsync(httpMethod, url, headers, json, wait, ct);
        NoteRedirect(reply.FinalUrl);
        if (reply.Status == 401 && CurrentRefreshToken is not null)
        {
            await RefreshAsync();
            reply = await LoadAsync(httpMethod, url, headers, json, wait, ct);
        }
        Check(reply);
        return reply.Body;
    }

    private async Task<Reply> LoadAsync(HttpMethod method, Uri url, IReadOnlyDictionary<string, string>? headers,
                                        byte[]? body, TimeSpan timeout, CancellationToken ct)
    {
        if (Connectivity.SimulateOffline) throw new HttpRequestException(HttpRequestError.ConnectionError, "Simulated offline");
        try
        {
            var reply = await SendOnceAsync(method, url, headers, body, auth: true, timeout, ct);
            if (reply.Status is >= 502 and <= 504) Connectivity.NoteServerUnreachable();
            else Connectivity.NoteServerAnswered();
            return reply;
        }
        catch (Exception e) when (Connectivity.IsConnectivityError(e))
        {
            Connectivity.NoteServerUnreachable();
            throw;
        }
    }

    public async Task<long> DownloadFileAsync(string path, string destination, Action<long, long?>? progress = null,
                                              CancellationToken ct = default)
    {
        var url = Url(path.TrimStart('/'));
        for (var attempt = 0; ; attempt++)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(DefaultTimeout);
            HttpResponseMessage? response = null;
            try
            {
                response = await OpenForDownloadAsync(url, cts.Token);
                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0 && CurrentRefreshToken is not null)
                {
                    response.Dispose();
                    await RefreshAsync();
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    throw ApiException.Http((int)response.StatusCode, await response.Content.ReadAsStringAsync(cts.Token));
                Connectivity.NoteServerAnswered();

                var total = response.Content.Headers.ContentLength;
                var part = destination + ".part";
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                long done = 0;
                await using (var input = await response.Content.ReadAsStreamAsync(cts.Token))
                await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                {
                    var buffer = new byte[1 << 16];
                    while (true)
                    {
                        cts.CancelAfter(DefaultTimeout);
                        var read = await input.ReadAsync(buffer, cts.Token);
                        if (read == 0) break;
                        await output.WriteAsync(buffer.AsMemory(0, read), cts.Token);
                        done += read;
                        progress?.Invoke(done, total);
                    }
                }
                if (total is { } expected && done != expected)
                    throw new IOException($"The transfer stopped early ({done} of {expected} bytes)");
                File.Move(part, destination, overwrite: true);
                return done;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"The download from {url.Host} stalled");
            }
            catch (Exception e) when (Connectivity.IsConnectivityError(e))
            {
                Connectivity.NoteServerUnreachable();
                throw;
            }
            finally
            {
                response?.Dispose();
            }
        }
    }

    private async Task<HttpResponseMessage> OpenForDownloadAsync(Uri url, CancellationToken ct)
    {
        if (Connectivity.SimulateOffline) throw new HttpRequestException(HttpRequestError.ConnectionError, "Simulated offline");
        var current = url;
        for (var hop = 0; hop <= 5; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            if (string.Equals(current.Host, url.Host, StringComparison.OrdinalIgnoreCase) && CurrentAccessToken is { } token)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
            {
                current = location.IsAbsoluteUri ? location : new Uri(current, location);
                response.Dispose();
                continue;
            }
            return response;
        }
        throw new HttpRequestException(HttpRequestError.InvalidResponse, "Too many redirects");
    }

    private sealed record Reply(int Status, byte[] Body, Uri FinalUrl);

    private async Task<Reply> SendOnceAsync(HttpMethod method, Uri url, IReadOnlyDictionary<string, string>? headers,
                                            byte[]? body, bool auth, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var current = url;
        var sameHost = true;
        try
        {
            for (var hop = 0; hop <= 5; hop++)
            {
                using var request = new HttpRequestMessage(method, current);
                if (sameHost && headers is not null)
                    foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
                if (sameHost && auth && CurrentAccessToken is { } token)
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                if (body is not null)
                {
                    request.Content = new ByteArrayContent(body);
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                }

                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cts.Token);
                var status = (int)response.StatusCode;
                if (status is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
                {
                    var next = location.IsAbsoluteUri ? location : new Uri(current, location);
                    sameHost &= string.Equals(next.Host, url.Host, StringComparison.OrdinalIgnoreCase);
                    if (status == 303 || (!sameHost && status is 301 or 302))
                    {
                        method = HttpMethod.Get;
                        body = null;
                    }
                    current = next;
                    continue;
                }
                var bytes = await response.Content.ReadAsByteArrayAsync(cts.Token);
                return new Reply(status, bytes, current);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"No answer from {current.Host} within {timeout.TotalSeconds:0} seconds");
        }
        throw new HttpRequestException(HttpRequestError.InvalidResponse, "Too many redirects");
    }

    private static void Check(Reply reply)
    {
        if (reply.Status is >= 200 and < 300) return;
        throw ApiException.Http(reply.Status, reply.Body.Length == 0 ? null : Encoding.UTF8.GetString(reply.Body));
    }

    private static T Deserialize<T>(byte[] data) =>
        JsonSerializer.Deserialize<T>(data, Json.Options) ?? throw new JsonException("Empty answer");

    public async Task<T> GetAsync<T>(string path, IReadOnlyDictionary<string, string>? query = null, bool cached = true,
                                     CancellationToken ct = default) where T : class
    {
        var key = ResponseCache.Key(ServerUrl, path, query);
        if (cached && !Connectivity.HasNetwork && CachedValue<T>(path, query) is { } offline) return offline;
        try
        {
            var data = await SendAsync("GET", path, query, ct: ct);
            var value = Deserialize<T>(data);
            if (cached) _cache.Store(data, key);
            return value;
        }
        catch (Exception e) when (cached && (Connectivity.IsConnectivityError(e) || e is ApiException { Status: >= 500 }))
        {
            if (CachedValue<T>(path, query) is { } saved) return saved;
            throw;
        }
    }

    public T? CachedValue<T>(string path, IReadOnlyDictionary<string, string>? query = null) where T : class
    {
        if (_cache.Data(ResponseCache.Key(ServerUrl, path, query)) is not { } data) return null;
        try { return JsonSerializer.Deserialize<T>(data, Json.Options); }
        catch (JsonException) { return null; }
    }

    public async Task<bool> PingAsync()
    {
        if (ServerUrl is not { } server || Connectivity.SimulateOffline) return false;
        try
        {
            var reply = await SendOnceAsync(HttpMethod.Get, BuildUrl(server, "ping"), null, null, auth: false,
                                            OfflineTimeout, CancellationToken.None);
            return reply.Status is >= 200 and < 300;
        }
        catch (Exception) { return false; }
    }

    public Task<User> MeAsync(CancellationToken ct = default) => GetAsync<User>("api/me", cached: false, ct: ct);

    public Task<ListeningStats> ListeningStatsAsync(CancellationToken ct = default) =>
        GetAsync<ListeningStats>("api/me/listening-stats", ct: ct);

    public async Task<List<Library>> LibrariesAsync(CancellationToken ct = default) =>
        (await GetAsync<LibrariesResponse>("api/libraries", ct: ct)).Libraries;

    public List<Library>? CachedLibraries() => CachedValue<LibrariesResponse>("api/libraries")?.Libraries;

    private static readonly Dictionary<string, string> PersonalizedQuery = new() { ["limit"] = "12" };

    public async Task<List<HomeShelf>> PersonalizedAsync(string libraryId, CancellationToken ct = default) =>
        await GetAsync<HomeShelfList>($"api/libraries/{libraryId}/personalized", PersonalizedQuery, ct: ct);

    public List<HomeShelf>? CachedPersonalized(string libraryId) =>
        CachedValue<HomeShelfList>($"api/libraries/{libraryId}/personalized", PersonalizedQuery);

    public Task<LibraryItemsResponse> ItemsAsync(string libraryId, int page, int limit = 50, string sort = "media.metadata.title",
                                                 bool desc = false, string? filter = null, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string>
        {
            ["limit"] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["page"] = page.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["sort"] = sort, ["desc"] = desc ? "1" : "0", ["minified"] = "1",
        };
        if (filter is not null) query["filter"] = filter;
        return GetAsync<LibraryItemsResponse>($"api/libraries/{libraryId}/items", query, ct: ct);
    }

    public async Task<List<LibraryItem>> AllItemsAsync(string libraryId, CancellationToken ct = default) =>
        (await GetAsync<LibraryItemsResponse>($"api/libraries/{libraryId}/items", new Dictionary<string, string>
        {
            ["limit"] = "0", ["sort"] = "media.metadata.title", ["desc"] = "0", ["minified"] = "1",
        }, ct: ct)).Results;

    public async Task<List<LibraryItem>> SearchAsync(string libraryId, string query, CancellationToken ct = default) =>
        (await GetAsync<SearchResponse>($"api/libraries/{libraryId}/search",
            new Dictionary<string, string> { ["q"] = query, ["limit"] = "25" }, ct: ct)).Items.ToList();

    public async Task<List<SeriesSummary>> AllSeriesAsync(string libraryId, CancellationToken ct = default)
    {
        var all = new List<SeriesSummary>();
        for (var page = 0; page <= 50; page++)
        {
            var result = await GetAsync<SeriesPage>($"api/libraries/{libraryId}/series", new Dictionary<string, string>
            {
                ["limit"] = "100", ["page"] = page.ToString(System.Globalization.CultureInfo.InvariantCulture), ["sort"] = "name",
            }, ct: ct);
            all.AddRange(result.Results);
            if (result.Results.Count == 0 || all.Count >= result.Total) break;
        }
        return all;
    }

    public async Task<List<LibraryItem>> SeriesBooksAsync(string libraryId, string seriesId, CancellationToken ct = default)
    {
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(seriesId));
        return (await ItemsAsync(libraryId, 0, 200, "sequence", false, $"series.{encoded}", ct)).Results;
    }

    public async Task<List<AuthorSummary>> AllAuthorsAsync(string libraryId, CancellationToken ct = default)
    {
        var response = await GetAsync<AuthorsResponse>($"api/libraries/{libraryId}/authors",
            new Dictionary<string, string> { ["sort"] = "name" }, ct: ct);
        var natural = StringComparer.Create(System.Globalization.CultureInfo.CurrentCulture,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.NumericOrdering);
        return response.Authors.Where(a => (a.NumBooks ?? 1) > 0).OrderBy(a => a.Name, natural).ToList();
    }

    public Task<AuthorDetail> AuthorAsync(string authorId, CancellationToken ct = default) =>
        GetAsync<AuthorDetail>($"api/authors/{authorId}", new Dictionary<string, string> { ["include"] = "items" }, ct: ct);

    public async Task<byte[]?> AuthorImageAsync(string authorId, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync("GET", $"api/authors/{authorId}/image",
                new Dictionary<string, string> { ["width"] = "400", ["format"] = "jpeg" }, ct: ct);
        }
        catch (ApiException e) when (e.Status == 404) { return null; }
    }

    public async Task<List<Playlist>> PlaylistsAsync(string libraryId, CancellationToken ct = default) =>
        (await GetAsync<PlaylistsPage>($"api/libraries/{libraryId}/playlists", ct: ct)).Results;

    public Task<Playlist> PlaylistAsync(string id, CancellationToken ct = default) =>
        GetAsync<Playlist>($"api/playlists/{id}", ct: ct);

    public async Task<List<BookCollection>> CollectionsAsync(string libraryId, CancellationToken ct = default) =>
        (await GetAsync<CollectionsPage>($"api/libraries/{libraryId}/collections", ct: ct)).Results;

    public Task<BookCollection> CollectionAsync(string id, CancellationToken ct = default) =>
        GetAsync<BookCollection>($"api/collections/{id}", ct: ct);

    public Task CreatePlaylistAsync(string libraryId, string name, PlaylistItemRef first, CancellationToken ct = default) =>
        SendAsync("POST", "api/playlists", body: new { libraryId, name, items = new[] { first } }, ct: ct);

    public Task AddToPlaylistAsync(string playlistId, PlaylistItemRef item, CancellationToken ct = default) =>
        SendAsync("POST", $"api/playlists/{playlistId}/item", body: item, ct: ct);

    public Task RemoveFromPlaylistAsync(string playlistId, PlaylistItemRef item, CancellationToken ct = default) =>
        SendAsync("DELETE", item.EpisodeId is null
            ? $"api/playlists/{playlistId}/item/{item.LibraryItemId}"
            : $"api/playlists/{playlistId}/item/{item.LibraryItemId}/{item.EpisodeId}", ct: ct);

    public Task RenamePlaylistAsync(string playlistId, string name, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/playlists/{playlistId}", body: new { name }, ct: ct);

    public Task ReorderPlaylistAsync(string playlistId, IReadOnlyList<PlaylistItemRef> items, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/playlists/{playlistId}", body: new { items }, ct: ct);

    public Task DeletePlaylistAsync(string playlistId, CancellationToken ct = default) =>
        SendAsync("DELETE", $"api/playlists/{playlistId}", ct: ct);

    public Task CreateCollectionAsync(string libraryId, string name, string firstBookId, CancellationToken ct = default) =>
        SendAsync("POST", "api/collections", body: new { libraryId, name, books = new[] { firstBookId } }, ct: ct);

    public Task AddToCollectionAsync(string collectionId, string bookId, CancellationToken ct = default) =>
        SendAsync("POST", $"api/collections/{collectionId}/book", body: new { id = bookId }, ct: ct);

    public Task RemoveFromCollectionAsync(string collectionId, string bookId, CancellationToken ct = default) =>
        SendAsync("DELETE", $"api/collections/{collectionId}/book/{bookId}", ct: ct);

    public Task UpdateCollectionAsync(string collectionId, string name, string description, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/collections/{collectionId}", body: new { name, description }, ct: ct);

    public Task ReorderCollectionAsync(string collectionId, IReadOnlyList<string> bookIds, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/collections/{collectionId}", body: new { books = bookIds }, ct: ct);

    public Task DeleteCollectionAsync(string collectionId, CancellationToken ct = default) =>
        SendAsync("DELETE", $"api/collections/{collectionId}", ct: ct);

    public Task UpdateItemAsync(string itemId, BookEdit edit, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/items/{itemId}/media", body: edit.ToBody(), ct: ct);

    public Task SetCoverAsync(string itemId, string url, CancellationToken ct = default) =>
        SendAsync("POST", $"api/items/{itemId}/cover", body: new { url }, ct: ct);

    public async Task<MatchProviders> MatchProvidersAsync(CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(await SendAsync("GET", "api/search/providers", ct: ct));
        return MatchProviders.From(doc.RootElement);
    }

    public async Task<List<BookMatch>> SearchBooksAsync(string title, string author, string provider, string itemId,
                                                        CancellationToken ct = default)
    {
        var query = new Dictionary<string, string> { ["title"] = title, ["author"] = author, ["provider"] = provider, ["id"] = itemId };
        using var doc = JsonDocument.Parse(await SendAsync("GET", "api/search/books", query, timeout: SearchTimeout, ct: ct));
        return BookMatch.ListFrom(doc.RootElement);
    }

    public async Task<List<string>> SearchCoversAsync(string title, string author, string provider, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string> { ["title"] = title, ["author"] = author, ["provider"] = provider };
        using var doc = JsonDocument.Parse(await SendAsync("GET", "api/search/covers", query, timeout: SearchTimeout, ct: ct));
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return [];
        return [.. results.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String)
            .Select(r => r.GetString()!.Trim()).Where(r => r.Length > 0).Distinct()];
    }

    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(45);

    public static readonly string[] SupportedMimeTypes =
        ["audio/flac", "audio/mpeg", "audio/mp4", "audio/aac", "audio/x-m4a", "audio/x-m4b", "audio/wav", "audio/x-wav"];

    public async Task<PlaybackSession> StartPlaybackAsync(string itemId, string? episodeId, DeviceInfo device, CancellationToken ct = default)
    {
        var path = episodeId is null ? $"api/items/{itemId}/play" : $"api/items/{itemId}/play/{episodeId}";
        var body = new
        {
            deviceInfo = device,
            forceDirectPlay = false,
            forceTranscode = false,
            mediaPlayer = "Windows MediaPlayer",
            supportedMimeTypes = SupportedMimeTypes,
        };
        var bytes = await SendAsync("POST", path, body: body, ct: ct);
        return System.Text.Json.JsonSerializer.Deserialize<PlaybackSession>(bytes, Json.Options)
               ?? throw new System.Text.Json.JsonException("Empty playback session");
    }

    public Task SyncSessionAsync(string sessionId, double currentTime, double timeListened, double duration, CancellationToken ct = default) =>
        SendAsync("POST", $"api/session/{sessionId}/sync", body: new { currentTime, timeListened, duration }, ct: ct);

    public Task CloseSessionAsync(string sessionId, double currentTime, double timeListened, double duration, CancellationToken ct = default) =>
        SendAsync("POST", $"api/session/{sessionId}/close", body: new { currentTime, timeListened, duration }, ct: ct);

    public Task CloseSessionWithoutProgressAsync(string sessionId, CancellationToken ct = default) =>
        SendAsync("POST", $"api/session/{sessionId}/close", ct: ct);

    public Task UpdateProgressAsync(string itemId, string? episodeId, double currentTime, double duration, CancellationToken ct = default) =>
        SendAsync("PATCH", episodeId is null ? $"api/me/progress/{itemId}" : $"api/me/progress/{itemId}/{episodeId}",
                  body: new { currentTime, duration, progress = duration > 0 ? Math.Min(1, currentTime / duration) : 0 }, ct: ct);

    public Task UpdateEbookProgressAsync(string itemId, string location, double progress, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/me/progress/{itemId}",
                  body: new { ebookLocation = location, ebookProgress = Math.Clamp(progress, 0, 1) }, ct: ct);

    public Task<LibraryItem> ItemAsync(string itemId, CancellationToken ct = default) =>
        GetAsync<LibraryItem>($"api/items/{itemId}", new Dictionary<string, string> { ["expanded"] = "1" }, ct: ct);

    public Task SetFinishedAsync(string itemId, string? episodeId, bool finished, CancellationToken ct = default) =>
        SendAsync("PATCH", episodeId is null ? $"api/me/progress/{itemId}" : $"api/me/progress/{itemId}/{episodeId}",
                  body: new Dictionary<string, bool> { ["isFinished"] = finished }, ct: ct);

    public async Task ChangePasswordAsync(string current, string newPassword, CancellationToken ct = default)
    {
        var headers = CurrentRefreshToken is { } refresh ? new Dictionary<string, string> { ["x-refresh-token"] = refresh } : null;
        var body = await SendAsync("PATCH", "api/me/password",
                                   body: new Dictionary<string, string> { ["password"] = current, ["newPassword"] = newPassword },
                                   headers: headers, ct: ct);
        TokensResponse? tokens = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.String)
                throw ApiException.Http(400, error.GetString());
            tokens = Deserialize<TokensResponse>(body);
        }
        catch (JsonException) { }
        if (tokens?.User?.AccessToken is { } access) Store(access, tokens.User.RefreshToken ?? CurrentRefreshToken);
        Log.Info("Password changed");
    }

    public Task CreateBookmarkAsync(string itemId, double time, string title, CancellationToken ct = default) =>
        SendAsync("POST", $"api/me/item/{itemId}/bookmark", body: new { time, title }, ct: ct);

    public Task RenameBookmarkAsync(string itemId, double time, string title, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/me/item/{itemId}/bookmark", body: new { time, title }, ct: ct);

    public Task DeleteBookmarkAsync(string itemId, string timeParameter, CancellationToken ct = default) =>
        SendAsync("DELETE", $"api/me/item/{itemId}/bookmark/{timeParameter}", ct: ct);

    public Task ScanLibraryAsync(string libraryId, bool force = false, CancellationToken ct = default) =>
        SendAsync("POST", $"api/libraries/{libraryId}/scan",
                  query: force ? new Dictionary<string, string> { ["force"] = "1" } : null, ct: ct);

    public async Task<List<AdminUser>> UsersAsync(CancellationToken ct = default) =>
        (await GetAsync<UsersResponse>("api/users", cached: false, ct: ct)).Users;

    public Task CreateUserAsync(string username, string password, string type, Dictionary<string, bool> permissions,
                                CancellationToken ct = default) =>
        SendAsync("POST", "api/users", body: new Dictionary<string, object>
        {
            ["username"] = username,
            ["password"] = password,
            ["type"] = type,
            ["isActive"] = true,
            ["permissions"] = permissions,
        }, ct: ct);

    public Task UpdateUserAsync(string userId, UserChanges changes, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/users/{userId}", body: changes.Body(), ct: ct);

    public Task DeleteUserAsync(string userId, CancellationToken ct = default) =>
        SendAsync("DELETE", $"api/users/{userId}", ct: ct);

    public Task<SessionsPage> ListeningSessionsAsync(int page, string? userId = null, int perPage = 50, CancellationToken ct = default)
    {
        var query = new Dictionary<string, string>
        {
            ["page"] = page.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["itemsPerPage"] = perPage.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["sort"] = "updatedAt",
            ["desc"] = "1",
        };
        if (userId is not null) query["user"] = userId;
        return GetAsync<SessionsPage>("api/sessions", query, cached: false, ct: ct);
    }

    public Task DeleteSessionsAsync(IReadOnlyList<string> sessionIds, CancellationToken ct = default) =>
        SendAsync("POST", "api/sessions/batch/delete", body: new Dictionary<string, object> { ["sessions"] = sessionIds }, ct: ct);

    public async Task<List<ServerBackup>> BackupsAsync(CancellationToken ct = default) =>
        (await GetAsync<BackupsResponse>("api/backups", cached: false, ct: ct)).Backups;

    public Task CreateBackupAsync(CancellationToken ct = default) =>
        SendAsync("POST", "api/backups", timeout: TimeSpan.FromMinutes(10), ct: ct);

    public Task DeleteBackupAsync(string backupId, CancellationToken ct = default) =>
        SendAsync("DELETE", $"api/backups/{backupId}", ct: ct);

    public Task SendBookmarkChangeAsync(Playback.BookmarkChange change, CancellationToken ct = default) => change.Kind switch
    {
        Playback.BookmarkChangeKind.Create => CreateBookmarkAsync(change.Bookmark.LibraryItemId, change.Bookmark.Time, change.Bookmark.Title, ct),
        Playback.BookmarkChangeKind.Rename => RenameBookmarkAsync(change.Bookmark.LibraryItemId, change.Bookmark.Time, change.Bookmark.Title, ct),
        _ => DeleteBookmarkAsync(change.Bookmark.LibraryItemId, change.Bookmark.TimeParameter, ct),
    };

    public Task HideFromContinueListeningAsync(string progressId, CancellationToken ct = default) =>
        SendAsync("GET", $"api/me/progress/{progressId}/remove-from-continue-listening", ct: ct);

    public Task DeleteProgressAsync(string progressId, CancellationToken ct = default) =>
        SendAsync("DELETE", $"api/me/progress/{progressId}", ct: ct);

    public async Task<byte[]?> CoverAsync(string itemId, int? width = 600, CancellationToken ct = default)
    {
        var query = width is { } w
            ? new Dictionary<string, string> { ["width"] = w.ToString(System.Globalization.CultureInfo.InvariantCulture), ["format"] = "jpeg" }
            : null;
        try { return await SendAsync("GET", $"api/items/{itemId}/cover", query, ct: ct); }
        catch (ApiException e) when (e.Status == 404) { return null; }
    }
}
