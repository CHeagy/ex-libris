using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Net;
using ExLibris.Core.Storage;

namespace ExLibris.Core.Api;

/// <summary>
/// Talks to the Audiobookshelf server and owns the sign-in tokens.
/// Mirrors ExLibris/API/APIClient.swift.
/// </summary>
public sealed class AbsClient
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    /// <summary>While the server is known to be out of reach, give up sooner.</summary>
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

    /// <summary>Raised when the refresh token is turned down and the user has to sign in again.</summary>
    public event Action? SignedOut;

    public AbsClient(Settings settings, ITokenStore tokens, ResponseCache cache, Connectivity connectivity,
                     HttpMessageHandler? handler = null)
    {
        _settings = settings;
        _tokens = tokens;
        _cache = cache;
        Connectivity = connectivity;
        // Redirects are followed by hand (see SendOnceAsync): HttpClient would drop the Authorization
        // header and turn a redirected POST into a GET.
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ExLibris-Windows", ClientVersion));

        if (settings.GetString(SettingKeys.ServerUrl) is { } saved && Uri.TryCreate(saved, UriKind.Absolute, out var url))
            ServerUrl = url;
        _accessToken = tokens.Get(AccessTokenName);
        _refreshToken = tokens.Get(RefreshTokenName);
        connectivity.Ping = PingAsync;
    }

    public static string ClientVersion { get; set; } = "1.0";

    public bool IsSignedIn => ServerUrl is not null && CurrentAccessToken is not null;
    public string? CurrentAccessToken { get { lock (_lock) return _accessToken; } }
    private string? CurrentRefreshToken { get { lock (_lock) return _refreshToken; } }

    /// <summary>This PC's id for the server's list of devices and sessions. Made once and kept.</summary>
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

    // ---- Server addresses ----

    /// <summary>The server address as typed, tidied up. With no http:// or https://, it's HTTPS.</summary>
    public static Uri? Normalize(string raw)
    {
        var s = raw.Trim();
        var hasScheme = HasScheme(s);
        // Some other scheme (ftp://...) isn't a server address.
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

    /// <summary>
    /// <paramref name="baseUrl"/> with https:// (and the port it redirected to), when a request to it
    /// over plain HTTP ended up at the same host over HTTPS. Null otherwise.
    /// </summary>
    public static Uri? Upgraded(Uri baseUrl, Uri? final)
    {
        if (final is null || baseUrl.Scheme != Uri.UriSchemeHttp || final.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(baseUrl.Host, final.Host, StringComparison.OrdinalIgnoreCase)) return null;
        var builder = new UriBuilder(baseUrl) { Scheme = Uri.UriSchemeHttps, Port = final.IsDefaultPort ? -1 : final.Port };
        return builder.Uri;
    }

    /// <summary>Text form of a server address as it's saved: no trailing slash.</summary>
    public static string Display(Uri url) => url.AbsoluteUri.TrimEnd('/');

    /// <summary>The address of <paramref name="path"/> (relative to the server, which may live under a path).</summary>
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

    // ---- Signing in and out ----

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
            // No scheme typed and HTTPS didn't answer: the server may only speak plain HTTP.
            Log.Info($"HTTPS sign-in to {url.Host} failed ({e.GetType().Name}); trying plain HTTP");
            url = Normalize("http://" + server.Trim()) ?? throw ApiException.BadUrl();
            reply = await SendOnceAsync(HttpMethod.Post, BuildUrl(url, "login"), headers, body, auth: false, DefaultTimeout, ct);
        }
        Check(reply);
        var login = Deserialize<LoginResponse>(reply.Body);

        // A server that redirected http:// to https:// is saved as https://.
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

    /// <summary>Tells the server this device is signing out, then forgets the tokens.</summary>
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
        _tokens.Set(AccessTokenName, access);
        _tokens.Set(RefreshTokenName, refresh);
    }

    /// <summary>
    /// Exchanges the refresh token for a new access token. Requests that hit an expired token at the
    /// same time share one refresh.
    /// </summary>
    public Task RefreshAsync()
    {
        lock (_lock) return _refreshTask ??= DoRefreshAsync();
    }

    private async Task DoRefreshAsync()
    {
        await Task.Yield(); // so _refreshTask is set before this can finish
        try
        {
            var server = ServerUrl;
            var token = CurrentRefreshToken;
            if (server is null || token is null) throw ApiException.Unauthorized();
            var headers = new Dictionary<string, string> { ["x-refresh-token"] = token };
            var reply = await SendOnceAsync(HttpMethod.Post, BuildUrl(server, "auth/refresh"), headers, null, auth: false,
                                            DefaultTimeout, CancellationToken.None);
            NoteRedirect(reply.FinalUrl);
            if (reply.Status == 401)
            {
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

    /// <summary>
    /// Debug aid: replaces the access token with one the server will refuse, so the next request
    /// has to refresh it.
    /// </summary>
    public void SpoilAccessTokenForTesting()
    {
        if (CurrentAccessToken is null) return;
        Store("expired-for-testing", CurrentRefreshToken);
        Log.Info("Access token spoiled for testing");
    }

    /// <summary>Switches to https:// for good once the server has redirected a request there.</summary>
    private void NoteRedirect(Uri? final)
    {
        if (ServerUrl is not { } server || Upgraded(server, final) is not { } https) return;
        Log.Info($"{server.Host} redirected to HTTPS; using it from now on");
        ServerUrl = https;
        _settings.Set(SettingKeys.ServerUrl, Display(https));
        // The sign-in page's remembered address, too.
        if (_settings.GetString(SettingKeys.LastServer) is { } last && Normalize(last) == server)
            _settings.Set(SettingKeys.LastServer, Display(https));
    }

    // ---- Requests ----

    /// <summary>
    /// Sends a request with the access token, refreshing it once if the server says it has expired.
    /// Returns the answer's body; throws <see cref="ApiException"/> for anything but 2xx.
    /// </summary>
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

    /// <summary>One attempt, noting whether the server could be reached.</summary>
    private async Task<Reply> LoadAsync(HttpMethod method, Uri url, IReadOnlyDictionary<string, string>? headers,
                                        byte[]? body, TimeSpan timeout, CancellationToken ct)
    {
        if (Connectivity.SimulateOffline) throw new HttpRequestException(HttpRequestError.ConnectionError, "Simulated offline");
        try
        {
            var reply = await SendOnceAsync(method, url, headers, body, auth: true, timeout, ct);
            // A proxy in front of the server answering 502-504 means the server itself is down.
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

    /// <summary>
    /// Saves a (possibly very large) file from the server to <paramref name="destination"/>, written
    /// to a ".part" file first so a cut-off transfer never looks finished. Refreshes the token once on
    /// a 401. <paramref name="progress"/> gets bytes so far and the total, when the server says.
    /// </summary>
    /// <returns>The file's size.</returns>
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
                        // A transfer that stalls for the length of a normal timeout has failed.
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

    /// <summary>A GET that returns as soon as the headers arrive, following redirects (the token only to the same host).</summary>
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

    /// <summary>
    /// One request, following redirects by hand: to the same host, the request is sent again
    /// unchanged (method, body, token); to another host, without the token or our headers.
    /// </summary>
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
                    // Moving to another host or being told "see other" is a plain GET, as browsers do.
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

    /// <summary>
    /// Reads from the server, keeping a copy on disk. When the server can't be reached, answers from
    /// that copy instead, so pages shown before still open offline. Pass cached: false for answers
    /// that must be current or carry tokens (the account).
    /// </summary>
    public async Task<T> GetAsync<T>(string path, IReadOnlyDictionary<string, string>? query = null, bool cached = true,
                                     CancellationToken ct = default) where T : class
    {
        var key = ResponseCache.Key(ServerUrl, path, query);
        // No network at all: don't wait for a request to fail.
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

    /// <summary>The saved copy of an answer, without asking the server.</summary>
    public T? CachedValue<T>(string path, IReadOnlyDictionary<string, string>? query = null) where T : class
    {
        if (_cache.Data(ResponseCache.Key(ServerUrl, path, query)) is not { } data) return null;
        try { return JsonSerializer.Deserialize<T>(data, Json.Options); }
        catch (JsonException) { return null; }
    }

    /// <summary>True when the server answers at all. Used to notice the connection coming back.</summary>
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

    // ---- Endpoints ----

    /// <summary>The account. Never cached: it carries the account's API token, and progress must be current.</summary>
    public Task<User> MeAsync(CancellationToken ct = default) => GetAsync<User>("api/me", cached: false, ct: ct);

    public async Task<List<Library>> LibrariesAsync(CancellationToken ct = default) =>
        (await GetAsync<LibrariesResponse>("api/libraries", ct: ct)).Libraries;

    public List<Library>? CachedLibraries() => CachedValue<LibrariesResponse>("api/libraries")?.Libraries;

    private static readonly Dictionary<string, string> PersonalizedQuery = new() { ["limit"] = "12" };

    /// <summary>Home's shelves for a library.</summary>
    public async Task<List<HomeShelf>> PersonalizedAsync(string libraryId, CancellationToken ct = default) =>
        await GetAsync<HomeShelfList>($"api/libraries/{libraryId}/personalized", PersonalizedQuery, ct: ct);

    public List<HomeShelf>? CachedPersonalized(string libraryId) =>
        CachedValue<HomeShelfList>($"api/libraries/{libraryId}/personalized", PersonalizedQuery);

    /// <summary>One page of a library's books (or podcasts), minified.</summary>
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

    /// <summary>Every book or podcast in the library in one request (minified), for filtering on this PC.</summary>
    public async Task<List<LibraryItem>> AllItemsAsync(string libraryId, CancellationToken ct = default) =>
        (await GetAsync<LibraryItemsResponse>($"api/libraries/{libraryId}/items", new Dictionary<string, string>
        {
            ["limit"] = "0", ["sort"] = "media.metadata.title", ["desc"] = "0", ["minified"] = "1",
        }, ct: ct)).Results;

    /// <summary>The server's search: titles, authors, series.</summary>
    public async Task<List<LibraryItem>> SearchAsync(string libraryId, string query, CancellationToken ct = default) =>
        (await GetAsync<SearchResponse>($"api/libraries/{libraryId}/search",
            new Dictionary<string, string> { ["q"] = query, ["limit"] = "25" }, ct: ct)).Items.ToList();

    /// <summary>Every series in the library, alphabetically, each with its books.</summary>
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

    /// <summary>A series' books in reading order. The server wants the series id in base64 in the filter.</summary>
    public async Task<List<LibraryItem>> SeriesBooksAsync(string libraryId, string seriesId, CancellationToken ct = default)
    {
        var encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(seriesId));
        return (await ItemsAsync(libraryId, 0, 200, "sequence", false, $"series.{encoded}", ct)).Results;
    }

    /// <summary>Every author in the library with at least one book, alphabetically.</summary>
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

    /// <summary>The author's photo as JPEG bytes, or null when there isn't one.</summary>
    public async Task<byte[]?> AuthorImageAsync(string authorId, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync("GET", $"api/authors/{authorId}/image",
                new Dictionary<string, string> { ["width"] = "400", ["format"] = "jpeg" }, ct: ct);
        }
        catch (ApiException e) when (e.Status == 404) { return null; }
    }

    /// <summary>Your own playlists in this library.</summary>
    public async Task<List<Playlist>> PlaylistsAsync(string libraryId, CancellationToken ct = default) =>
        (await GetAsync<PlaylistsPage>($"api/libraries/{libraryId}/playlists", ct: ct)).Results;

    public Task<Playlist> PlaylistAsync(string id, CancellationToken ct = default) =>
        GetAsync<Playlist>($"api/playlists/{id}", ct: ct);

    /// <summary>The collections shared in this library.</summary>
    public async Task<List<BookCollection>> CollectionsAsync(string libraryId, CancellationToken ct = default) =>
        (await GetAsync<CollectionsPage>($"api/libraries/{libraryId}/collections", ct: ct)).Results;

    public Task<BookCollection> CollectionAsync(string id, CancellationToken ct = default) =>
        GetAsync<BookCollection>($"api/collections/{id}", ct: ct);

    /// <summary>Audio formats Windows plays without help. Others the server converts for us.</summary>
    public static readonly string[] SupportedMimeTypes =
        ["audio/flac", "audio/mpeg", "audio/mp4", "audio/aac", "audio/x-m4a", "audio/x-m4b", "audio/wav", "audio/x-wav"];

    /// <summary>Opens a playback session for a book, or an episode when <paramref name="episodeId"/> is given.</summary>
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

    /// <summary>Saves your place and how long you listened since the last sync.</summary>
    public Task SyncSessionAsync(string sessionId, double currentTime, double timeListened, double duration, CancellationToken ct = default) =>
        SendAsync("POST", $"api/session/{sessionId}/sync", body: new { currentTime, timeListened, duration }, ct: ct);

    public Task CloseSessionAsync(string sessionId, double currentTime, double timeListened, double duration, CancellationToken ct = default) =>
        SendAsync("POST", $"api/session/{sessionId}/close", body: new { currentTime, timeListened, duration }, ct: ct);

    /// <summary>
    /// Closes a session without touching progress: for a device that didn't listen or move.
    /// The server only saves progress when the close carries a position.
    /// </summary>
    public Task CloseSessionWithoutProgressAsync(string sessionId, CancellationToken ct = default) =>
        SendAsync("POST", $"api/session/{sessionId}/close", ct: ct);

    /// <summary>Saves progress made with no session to send it to (listening while the server was away).</summary>
    public Task UpdateProgressAsync(string itemId, string? episodeId, double currentTime, double duration, CancellationToken ct = default) =>
        SendAsync("PATCH", episodeId is null ? $"api/me/progress/{itemId}" : $"api/me/progress/{itemId}/{episodeId}",
                  body: new { currentTime, duration, progress = duration > 0 ? Math.Min(1, currentTime / duration) : 0 }, ct: ct);

    /// <summary>
    /// Your place in a book's e-book: an EPUB CFI or a PDF page number, as the web reader saves it.
    /// Only these two fields change; the listening position is left alone.
    /// </summary>
    public Task UpdateEbookProgressAsync(string itemId, string location, double progress, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/me/progress/{itemId}",
                  body: new { ebookLocation = location, ebookProgress = Math.Clamp(progress, 0, 1) }, ct: ct);

    /// <summary>A whole book or podcast: chapters, tracks, authors and series with their ids, episodes.</summary>
    public Task<LibraryItem> ItemAsync(string itemId, CancellationToken ct = default) =>
        GetAsync<LibraryItem>($"api/items/{itemId}", new Dictionary<string, string> { ["expanded"] = "1" }, ct: ct);

    /// <summary>Marks a book (or an episode) finished or not finished.</summary>
    public Task SetFinishedAsync(string itemId, string? episodeId, bool finished, CancellationToken ct = default) =>
        SendAsync("PATCH", episodeId is null ? $"api/me/progress/{itemId}" : $"api/me/progress/{itemId}/{episodeId}",
                  body: new Dictionary<string, bool> { ["isFinished"] = finished }, ct: ct);

    /// <summary>
    /// Changes the signed-in account's password. The server signs out every other device on this
    /// account and, because this request carries the refresh token, gives this one fresh tokens.
    /// Throws <see cref="ApiException"/> with status 400 when the current password is wrong.
    /// </summary>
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
            // Older servers answer 200 with {"error": "..."} instead of an error status.
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.String)
                throw ApiException.Http(400, error.GetString());
            tokens = Deserialize<TokensResponse>(body);
        }
        catch (JsonException) { }
        if (tokens?.User?.AccessToken is { } access) Store(access, tokens.User.RefreshToken ?? CurrentRefreshToken);
        Log.Info("Password changed");
    }

    /// <summary>Takes a started book or episode off Continue Listening without touching its progress.</summary>
    // ---- Bookmarks (kept with your account; see Playback/Bookmarks.cs) ----

    public Task CreateBookmarkAsync(string itemId, double time, string title, CancellationToken ct = default) =>
        SendAsync("POST", $"api/me/item/{itemId}/bookmark", body: new { time, title }, ct: ct);

    public Task RenameBookmarkAsync(string itemId, double time, string title, CancellationToken ct = default) =>
        SendAsync("PATCH", $"api/me/item/{itemId}/bookmark", body: new { time, title }, ct: ct);

    public Task DeleteBookmarkAsync(string itemId, string timeParameter, CancellationToken ct = default) =>
        SendAsync("DELETE", $"api/me/item/{itemId}/bookmark/{timeParameter}", ct: ct);

    /// <summary>Sends one bookmark change made on this PC.</summary>
    public Task SendBookmarkChangeAsync(Playback.BookmarkChange change, CancellationToken ct = default) => change.Kind switch
    {
        Playback.BookmarkChangeKind.Create => CreateBookmarkAsync(change.Bookmark.LibraryItemId, change.Bookmark.Time, change.Bookmark.Title, ct),
        Playback.BookmarkChangeKind.Rename => RenameBookmarkAsync(change.Bookmark.LibraryItemId, change.Bookmark.Time, change.Bookmark.Title, ct),
        _ => DeleteBookmarkAsync(change.Bookmark.LibraryItemId, change.Bookmark.TimeParameter, ct),
    };

    public Task HideFromContinueListeningAsync(string progressId, CancellationToken ct = default) =>
        SendAsync("GET", $"api/me/progress/{progressId}/remove-from-continue-listening", ct: ct);

    /// <summary>Forgets a book's (or episode's) progress altogether.</summary>
    public Task DeleteProgressAsync(string progressId, CancellationToken ct = default) =>
        SendAsync("DELETE", $"api/me/progress/{progressId}", ct: ct);

    /// <summary>A cover (or other picture) as JPEG bytes, at most <paramref name="width"/> wide. Null if the book has none.</summary>
    public async Task<byte[]?> CoverAsync(string itemId, int? width = 600, CancellationToken ct = default)
    {
        var query = width is { } w
            ? new Dictionary<string, string> { ["width"] = w.ToString(System.Globalization.CultureInfo.InvariantCulture), ["format"] = "jpeg" }
            : null;
        try { return await SendAsync("GET", $"api/items/{itemId}/cover", query, ct: ct); }
        catch (ApiException e) when (e.Status == 404) { return null; }
    }
}
