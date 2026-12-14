using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using ExLibris.Core.Api;
using ExLibris.Core.Net;
using ExLibris.Core.Storage;

namespace ExLibris.Tests;

internal static class TestSetup
{
    /// <summary>Keeps the tests' log and files out of the real %LOCALAPPDATA%\ExLibris.</summary>
    [ModuleInitializer]
    internal static void Init()
    {
        AppPaths.Root = Path.Combine(Path.GetTempPath(), "ExLibrisTests-" + Environment.ProcessId);
    }
}

/// <summary>A pretend server: answers each request with the function given, and records what it saw.</summary>
internal sealed class FakeServer : HttpMessageHandler
{
    public sealed record Seen(string Method, Uri Url, string? Authorization, string? Body, Dictionary<string, string> Headers);

    private readonly Func<Seen, Task<HttpResponseMessage>> _answer;
    public List<Seen> Requests { get; } = [];

    public FakeServer(Func<Seen, HttpResponseMessage> answer) : this(s => Task.FromResult(answer(s))) { }
    public FakeServer(Func<Seen, Task<HttpResponseMessage>> answer) { _answer = answer; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        var headers = request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value));
        var seen = new Seen(request.Method.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body, headers);
        lock (Requests) Requests.Add(seen);
        return await _answer(seen);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(HttpStatusCode status, string? text = null) =>
        new(status) { Content = new StringContent(text ?? "") };

    public static HttpResponseMessage Redirect(string location, HttpStatusCode status = HttpStatusCode.PermanentRedirect)
    {
        var r = new HttpResponseMessage(status);
        r.Headers.Location = new Uri(location);
        return r;
    }

    public static string LoginJson(string access = "access-1", string refresh = "refresh-1") => $$"""
        {"user":{"id":"u1","username":"claire","type":"admin","accessToken":"{{access}}","refreshToken":"{{refresh}}",
          "permissions":{"update":true,"upload":false,"delete":true,"download":true},
          "mediaProgress":[{"id":"p1","libraryItemId":"li1","progress":0.5,"currentTime":100,"isFinished":false,"lastUpdate":1700000000000}]},
         "userDefaultLibraryId":"lib1"}
        """;
}

internal sealed class TestClient
{
    public Settings Settings { get; }
    public MemoryTokenStore Tokens { get; } = new();
    public AbsClient Client { get; }

    public string SettingsFile { get; }

    public TestClient(FakeServer server)
    {
        var folder = Path.Combine(AppPaths.Root, Guid.NewGuid().ToString("N"));
        SettingsFile = Path.Combine(folder, "settings.json");
        Settings = new Settings(SettingsFile);
        Client = new AbsClient(Settings, Tokens, new ResponseCache(Path.Combine(folder, "cache")), new Connectivity(), server);
    }
}
