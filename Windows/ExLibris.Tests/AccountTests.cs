using System.Net;
using System.Text.Json;
using ExLibris.Core.Api;

namespace ExLibris.Tests;

public sealed class AccountTests
{
    private static async Task<(TestClient Test, FakeServer Server)> SignedIn(Func<FakeServer.Seen, HttpResponseMessage> answer)
    {
        var server = new FakeServer(s => s.Url.AbsolutePath == "/login" ? FakeServer.Json(FakeServer.LoginJson()) : answer(s));
        var t = new TestClient(server);
        await t.Client.LoginAsync("https://abs.example.com", "claire", "secret");
        server.Requests.Clear();
        return (t, server);
    }

    [Fact]
    public async Task Changing_the_password_sends_both_and_keeps_the_new_tokens()
    {
        var (t, server) = await SignedIn(_ => FakeServer.Json("""{"user":{"accessToken":"access-2","refreshToken":"refresh-2"}}"""));
        await t.Client.ChangePasswordAsync("old-pw", "new-pw");

        var seen = Assert.Single(server.Requests);
        Assert.Equal("PATCH", seen.Method);
        Assert.Equal("/api/me/password", seen.Url.AbsolutePath);
        Assert.Equal("refresh-1", seen.Headers["x-refresh-token"]);
        using var body = JsonDocument.Parse(seen.Body!);
        Assert.Equal("old-pw", body.RootElement.GetProperty("password").GetString());
        Assert.Equal("new-pw", body.RootElement.GetProperty("newPassword").GetString());
        Assert.Equal("access-2", t.Tokens.Get("accessToken"));
        Assert.Equal("refresh-2", t.Tokens.Get("refreshToken"));
    }

    [Fact]
    public async Task A_plain_success_keeps_the_tokens_it_had()
    {
        var (t, _) = await SignedIn(_ => FakeServer.Json("""{"success":true}"""));
        await t.Client.ChangePasswordAsync("old-pw", "new-pw");
        Assert.Equal("access-1", t.Tokens.Get("accessToken"));
        Assert.Equal("refresh-1", t.Tokens.Get("refreshToken"));
    }

    [Fact]
    public async Task A_wrong_current_password_is_an_error_with_status_400()
    {
        var (t, _) = await SignedIn(_ => FakeServer.Status(HttpStatusCode.BadRequest, "Invalid password"));
        var error = await Assert.ThrowsAsync<ApiException>(() => t.Client.ChangePasswordAsync("wrong", "new-pw"));
        Assert.Equal(400, error.Status);
        Assert.Equal("Invalid password", error.Message);
        Assert.Equal("access-1", t.Tokens.Get("accessToken"));
    }

    [Fact]
    public async Task An_older_servers_error_answer_is_an_error_too()
    {
        var (t, _) = await SignedIn(_ => FakeServer.Json("""{"error":"Invalid password"}"""));
        var error = await Assert.ThrowsAsync<ApiException>(() => t.Client.ChangePasswordAsync("wrong", "new-pw"));
        Assert.Equal(400, error.Status);
        Assert.Equal("Invalid password", error.Message);
    }
}
