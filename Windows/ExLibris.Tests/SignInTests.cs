using System.Net;
using System.Net.Http;
using ExLibris.Core.Api;
using ExLibris.Core.Storage;

namespace ExLibris.Tests;

public class SignInTests
{
    [Fact]
    public async Task Signing_in_saves_the_server_and_tokens_but_not_the_password()
    {
        var server = new FakeServer(_ => FakeServer.Json(FakeServer.LoginJson()));
        var t = new TestClient(server);

        var login = await t.Client.LoginAsync("abs.example.com", "claire", "secret");

        Assert.Equal("claire", login.User.Username);
        var request = Assert.Single(server.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("https://abs.example.com/login", request.Url.AbsoluteUri);
        Assert.Equal("true", request.Headers["x-return-tokens"]);
        Assert.Contains("\"password\":\"secret\"", request.Body);
        Assert.Null(request.Authorization);

        Assert.True(t.Client.IsSignedIn);
        Assert.Equal("https://abs.example.com", t.Settings.GetString(SettingKeys.ServerUrl));
        Assert.Equal("access-1", t.Tokens.Get("accessToken"));
        Assert.Equal("refresh-1", t.Tokens.Get("refreshToken"));
        var saved = File.ReadAllText(t.SettingsFile);
        Assert.DoesNotContain("secret", saved);
        Assert.DoesNotContain("access-1", saved);
        Assert.DoesNotContain("refresh-1", saved);
    }

    [Fact]
    public async Task With_no_scheme_typed_it_falls_back_to_http_when_https_does_not_answer()
    {
        var server = new FakeServer(s => s.Url.Scheme == "https"
            ? throw new HttpRequestException(HttpRequestError.SecureConnectionError, "no TLS here")
            : FakeServer.Json(FakeServer.LoginJson()));
        var t = new TestClient(server);

        await t.Client.LoginAsync("192.168.1.10:13378", "claire", "secret");

        Assert.Equal(["https://192.168.1.10:13378/login", "http://192.168.1.10:13378/login"],
                     server.Requests.Select(r => r.Url.AbsoluteUri));
        Assert.Equal("http://192.168.1.10:13378", t.Settings.GetString(SettingKeys.ServerUrl));
    }

    [Fact]
    public async Task A_typed_https_address_does_not_fall_back()
    {
        static HttpResponseMessage Refuse(FakeServer.Seen _) =>
            throw new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        var server = new FakeServer(Refuse);
        var t = new TestClient(server);

        await Assert.ThrowsAsync<HttpRequestException>(() => t.Client.LoginAsync("https://abs.example.com", "claire", "x"));
        Assert.Single(server.Requests);
        Assert.False(t.Client.IsSignedIn);
    }

    [Fact]
    public async Task Wrong_password_is_reported_plainly()
    {
        var t = new TestClient(new FakeServer(_ => FakeServer.Status(HttpStatusCode.Unauthorized)));
        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.LoginAsync("https://abs.example.com", "claire", "x"));
        Assert.Equal("Wrong username or password.", e.Message);
        Assert.False(t.Client.IsSignedIn);
    }

    [Fact]
    public async Task A_redirect_to_https_resends_the_sign_in_and_is_remembered()
    {
        var server = new FakeServer(s => s.Url.Scheme == "http"
            ? FakeServer.Redirect("https://abs.example.com/login")
            : FakeServer.Json(FakeServer.LoginJson()));
        var t = new TestClient(server);

        await t.Client.LoginAsync("http://abs.example.com", "claire", "secret");

        Assert.Equal(2, server.Requests.Count);
        Assert.Equal("POST", server.Requests[1].Method);
        Assert.Contains("secret", server.Requests[1].Body);
        Assert.Equal("https://abs.example.com", t.Settings.GetString(SettingKeys.ServerUrl));
    }

    [Fact]
    public async Task Redirects_keep_the_token_on_the_same_host_and_drop_it_elsewhere()
    {
        var server = new FakeServer(s => s.Url.AbsolutePath switch
        {
            "/login" => FakeServer.Json(FakeServer.LoginJson()),
            "/api/a" => FakeServer.Redirect("https://abs.example.com/api/b", HttpStatusCode.Found),
            "/api/b" => FakeServer.Redirect("https://cdn.example.net/c", HttpStatusCode.Found),
            _ => FakeServer.Json("{}"),
        });
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "secret");

        await t.Client.SendAsync("GET", "api/a");

        Assert.Equal("Bearer access-1", server.Requests[1].Authorization);
        Assert.Equal("Bearer access-1", server.Requests[2].Authorization);
        Assert.Null(server.Requests[3].Authorization);
    }

    [Fact]
    public async Task An_expired_token_is_refreshed_once_and_the_request_retried()
    {
        var refreshes = 0;
        var server = new FakeServer(async s =>
        {
            switch (s.Url.AbsolutePath)
            {
                case "/login": return FakeServer.Json(FakeServer.LoginJson());
                case "/auth/refresh":
                    Interlocked.Increment(ref refreshes);
                    Assert.Equal("refresh-1", s.Headers["x-refresh-token"]);
                    await Task.Delay(100);
                    return FakeServer.Json(FakeServer.LoginJson("access-2", "refresh-2"));
                default:
                    return s.Authorization == "Bearer access-2"
                        ? FakeServer.Json("""{"libraries":[{"id":"l1","name":"Books","mediaType":"book"}]}""")
                        : FakeServer.Status(HttpStatusCode.Unauthorized);
            }
        });
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "secret");

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => t.Client.LibrariesAsync()));

        Assert.All(results, libs => Assert.Equal("Books", Assert.Single(libs).Name));
        Assert.Equal(1, refreshes);
        Assert.Equal("access-2", t.Tokens.Get("accessToken"));
        Assert.Equal("refresh-2", t.Tokens.Get("refreshToken"));
    }

    [Fact]
    public async Task A_refused_refresh_signs_out()
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login"
            ? FakeServer.Json(FakeServer.LoginJson())
            : FakeServer.Status(HttpStatusCode.Unauthorized));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "secret");
        var signedOut = false;
        t.Client.SignedOut += () => signedOut = true;

        var e = await Assert.ThrowsAsync<ApiException>(() => t.Client.MeAsync());

        Assert.Equal(ApiErrorKind.Unauthorized, e.Kind);
        Assert.True(signedOut);
        Assert.False(t.Client.IsSignedIn);
        Assert.Null(t.Tokens.Get("accessToken"));
        Assert.Null(t.Tokens.Get("refreshToken"));
    }

    [Fact]
    public async Task A_sign_in_renewed_by_another_copy_is_picked_up_instead_of_signing_out()
    {
        // Two copies share the saved sign-in. The other copy renewed it, so the server now only accepts
        // refresh-2/access-2, and our in-memory refresh-1 is turned down.
        var server = new FakeServer(s => s.Url.AbsolutePath switch
        {
            "/login" => FakeServer.Json(FakeServer.LoginJson()),
            "/auth/refresh" => s.Headers["x-refresh-token"] == "refresh-2"
                ? FakeServer.Json(FakeServer.LoginJson("access-3", "refresh-3"))
                : FakeServer.Status(HttpStatusCode.Unauthorized),
            _ => s.Authorization == "Bearer access-2"
                ? FakeServer.Json("""{"libraries":[{"id":"l1","name":"Books","mediaType":"book"}]}""")
                : FakeServer.Status(HttpStatusCode.Unauthorized),
        });
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "secret");
        var signedOut = false;
        t.Client.SignedOut += () => signedOut = true;
        t.Tokens.Set("accessToken", "access-2");
        t.Tokens.Set("refreshToken", "refresh-2");

        var libraries = await t.Client.LibrariesAsync();

        Assert.Equal("Books", Assert.Single(libraries).Name);
        Assert.False(signedOut);
        Assert.True(t.Client.IsSignedIn);
        Assert.Equal("refresh-2", t.Tokens.Get("refreshToken"));
    }

    [Fact]
    public async Task Signing_out_tells_the_server_and_forgets_the_tokens()
    {
        var server = new FakeServer(_ => FakeServer.Json(FakeServer.LoginJson()));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "secret");

        await t.Client.LogoutAsync();

        var logout = server.Requests.Last();
        Assert.Equal("/logout", logout.Url.AbsolutePath);
        Assert.Equal("refresh-1", logout.Headers["x-refresh-token"]);
        Assert.False(t.Client.IsSignedIn);
        Assert.Null(t.Tokens.Get("accessToken"));
    }

    [Fact]
    public async Task Saved_answers_are_used_when_the_server_is_out_of_reach()
    {
        var down = false;
        var server = new FakeServer(s => s.Url.AbsolutePath switch
        {
            "/login" => FakeServer.Json(FakeServer.LoginJson()),
            _ when down => throw new HttpRequestException(HttpRequestError.ConnectionError, "down"),
            _ => FakeServer.Json("""{"libraries":[{"id":"l1","name":"Books","mediaType":"book"}]}"""),
        });
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "secret");
        await t.Client.LibrariesAsync();

        down = true;
        var libs = await t.Client.LibrariesAsync();

        Assert.Equal("Books", Assert.Single(libs).Name);
        Assert.False(t.Client.Connectivity.ServerReachable);
    }
}
