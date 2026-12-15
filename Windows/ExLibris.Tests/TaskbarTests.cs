using ExLibris.Core.Storage;

namespace ExLibris.Tests;

public sealed class TaskbarTests
{
    [Fact]
    public void Recent_puts_the_newest_first_without_repeats()
    {
        var recent = new RecentlyPlayed();
        Assert.True(recent.Add(new("a", null, "A")));
        recent.Add(new("b", null, "B"));
        recent.Add(new("p", "e1", "Episode 1"));
        recent.Add(new("p", "e2", "Episode 2"));
        Assert.True(recent.Add(new("a", null, "A")));
        Assert.False(recent.Add(new("a", null, "A")));
        Assert.Equal(["a", "p:e2", "p:e1", "b"], recent.Entries.Select(e => e.EpisodeId is null ? e.ItemId : $"{e.ItemId}:{e.EpisodeId}"));

        for (var i = 0; i < 20; i++) recent.Add(new($"x{i}", null, $"X{i}"));
        Assert.Equal(RecentlyPlayed.Limit, recent.Entries.Count);
        Assert.Equal("x19", recent.Entries[0].ItemId);

        Assert.True(recent.Remove("x19", null));
        Assert.False(recent.Remove("x19", null));
    }

    [Fact]
    public void Recent_survives_saving()
    {
        var recent = new RecentlyPlayed();
        recent.Add(new("a", null, "A \"quoted\" title"));
        recent.Add(new("p", "e1", "Episode"));
        var again = RecentlyPlayed.FromJson(recent.ToJson());
        Assert.Equal(recent.Entries, again.Entries);
        Assert.Empty(RecentlyPlayed.FromJson(null).Entries);
        Assert.Empty(RecentlyPlayed.FromJson("not json").Entries);
        Assert.Single(RecentlyPlayed.FromJson("""[{"ItemId":"","Title":"x"},{"ItemId":"b","Title":"B"}]""").Entries);
    }

    [Fact]
    public void Launch_actions_are_read_from_the_command_line()
    {
        Assert.Null(LaunchAction.Parse([]));
        Assert.Null(LaunchAction.Parse([@"C:\Apps\ExLibris.exe"]));
        Assert.Equal(new LaunchAction.Resume(), LaunchAction.Parse(["ExLibris.exe", "--resume"]));
        Assert.Equal(new LaunchAction.Play("li1", null), LaunchAction.Parse(["ExLibris.exe", "--listen", "li1"]));
        Assert.Equal(new LaunchAction.Play("p", "e1"), LaunchAction.Parse(LaunchAction.PlayArguments("p", "e1")));
        Assert.Null(LaunchAction.Parse(["--listen"]));
    }

    [Fact]
    public void Command_lines_are_quoted_safely()
    {
        Assert.Equal("--listen li1", LaunchAction.Join(LaunchAction.PlayArguments("li1", null)));
        Assert.Equal("--listen \"a b\" --episode \"\"", LaunchAction.Join(["--listen", "a b", "--episode", ""]));
        Assert.Equal("\"say \\\"hi\\\"\"", LaunchAction.Join(["say \"hi\""]));
        Assert.Equal("\"c:\\dir \\\\\"", LaunchAction.Join(["c:\\dir \\"]));
    }
}
