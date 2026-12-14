using System.Text.Json;
using ExLibris.Core.Api;

namespace ExLibris.Tests;

public class ModelTests
{
    [Fact]
    public void Login_answer_reads_tokens_permissions_and_progress()
    {
        var login = JsonSerializer.Deserialize<LoginResponse>(FakeServer.LoginJson(), Json.Options)!;
        Assert.Equal("claire", login.User.Username);
        Assert.Equal("access-1", login.User.AccessToken);
        Assert.Equal("refresh-1", login.User.RefreshToken);
        Assert.True(login.User.Permissions!.Update);
        Assert.Equal("lib1", login.UserDefaultLibraryId);
        Assert.Single(login.User.MediaProgress);
    }

    [Fact]
    public void Odd_entries_in_a_list_are_skipped_not_fatal()
    {
        const string json = """
            {"id":"u1","username":"claire","mediaProgress":[
              {"libraryItemId":"good","progress":0.1,"currentTime":5,"isFinished":false},
              {"progress":0.2},
              {"libraryItemId":null,"progress":0.3,"currentTime":1,"isFinished":false},
              "nonsense",
              {"libraryItemId":"ep","episodeId":"e1","progress":"0.4","currentTime":2,"isFinished":true}
            ]}
            """;
        var user = JsonSerializer.Deserialize<User>(json, Json.Options)!;
        Assert.Equal(["good", "ep-e1"], user.MediaProgress.Select(p => p.Key));
        Assert.Equal(0.4, user.MediaProgress[1].Progress);
    }

    [Fact]
    public void Missing_or_null_lists_read_as_empty()
    {
        var a = JsonSerializer.Deserialize<User>("""{"id":"u","username":"x"}""", Json.Options)!;
        var b = JsonSerializer.Deserialize<User>("""{"id":"u","username":"x","mediaProgress":null}""", Json.Options)!;
        Assert.Empty(a.MediaProgress);
        Assert.Empty(b.MediaProgress);
    }

    [Fact]
    public void A_user_without_a_username_is_refused()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<User>("""{"id":"u"}""", Json.Options));
    }

    [Theory]
    [InlineData(401, "", "Wrong username or password.")]
    [InlineData(401, "Invalid credentials", "Invalid credentials")]
    [InlineData(500, "<html><body>Bad gateway</body></html>", "Server error (500).")]
    [InlineData(404, null, "Server error (404).")]
    public void Http_errors_have_plain_messages(int status, string? body, string expected)
    {
        Assert.Equal(expected, ApiException.Http(status, body).Message);
    }
}
