using ExLibris.Core.Storage;

namespace ExLibris.Tests;

public class ShortcutLinkTests
{
    [Theory]
    [InlineData("exlibris://play")]
    [InlineData("exlibris://resume")]
    [InlineData("EXLIBRIS://PLAY/")]
    [InlineData("exlibris:play")]
    public void Play_on_its_own_resumes(string link) => Assert.Equal(new LaunchAction.Resume(), LaunchAction.ParseLink(link));

    [Fact]
    public void Playing_a_book_or_episode_keeps_the_ids_exactly()
    {
        Assert.Equal(new LaunchAction.Play("1858e810-8e5a-4787", null), LaunchAction.ParseLink("exlibris://play/1858e810-8e5a-4787"));
        Assert.Equal(new LaunchAction.Play("li_AbC", "ep_9"), LaunchAction.ParseLink("exlibris://play/li_AbC/ep_9"));
        Assert.Equal(new LaunchAction.ShowItem("li_AbC"), LaunchAction.ParseLink("exlibris://book/li_AbC"));
    }

    [Fact]
    public void The_play_link_for_a_book_reads_back()
    {
        Assert.Equal("exlibris://play/li1", LaunchAction.PlayLink("li1", null));
        Assert.Equal(new LaunchAction.Play("p1", "e1"), LaunchAction.ParseLink(LaunchAction.PlayLink("p1", "e1")));
    }

    [Fact]
    public void Playback_commands()
    {
        Assert.Equal(new LaunchAction.Pause(), LaunchAction.ParseLink("exlibris://pause"));
        Assert.Equal(new LaunchAction.PlayPause(), LaunchAction.ParseLink("exlibris://play-pause"));
        Assert.Equal(new LaunchAction.Skip(-1, null), LaunchAction.ParseLink("exlibris://back"));
        Assert.Equal(new LaunchAction.Skip(1, 90), LaunchAction.ParseLink("exlibris://forward/90"));
        Assert.Equal(new LaunchAction.Chapter(1), LaunchAction.ParseLink("exlibris://next-chapter"));
        Assert.Equal(new LaunchAction.Chapter(-1), LaunchAction.ParseLink("exlibris://previous-chapter"));
        Assert.Equal(new LaunchAction.Sleep(30, false), LaunchAction.ParseLink("exlibris://sleep/30"));
        Assert.Equal(new LaunchAction.Sleep(null, true), LaunchAction.ParseLink("exlibris://sleep/end-of-chapter"));
        Assert.Equal(new LaunchAction.Sleep(null, false), LaunchAction.ParseLink("exlibris://sleep/off"));
        Assert.Equal(new LaunchAction.Speed(1.5, 0), LaunchAction.ParseLink("exlibris://speed/1.5"));
        Assert.Equal(new LaunchAction.Speed(null, -1), LaunchAction.ParseLink("exlibris://speed/slower"));
        Assert.Equal(new LaunchAction.Volume(0.5, 0), LaunchAction.ParseLink("exlibris://volume/50"));
        Assert.Equal(new LaunchAction.Volume(null, 1), LaunchAction.ParseLink("exlibris://volume/up"));
        Assert.Equal(new LaunchAction.Mute(), LaunchAction.ParseLink("exlibris://mute"));
        Assert.Equal(new LaunchAction.MiniPlayer(), LaunchAction.ParseLink("exlibris://mini-player"));
    }

    [Fact]
    public void Only_opening_the_window_or_a_book_shows_the_window()
    {
        Assert.True(LaunchAction.ShowsWindow(LaunchAction.ParseLink("exlibris://open")));
        Assert.True(LaunchAction.ShowsWindow(LaunchAction.ParseLink("exlibris://book/li1")));
        Assert.False(LaunchAction.ShowsWindow(LaunchAction.ParseLink("exlibris://pause")));
        Assert.False(LaunchAction.ShowsWindow(LaunchAction.ParseLink("exlibris://play/li1")));
        Assert.False(LaunchAction.ShowsWindow(LaunchAction.ParseLink("exlibris://delete/everything")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://play")]
    [InlineData("exlibris://")]
    [InlineData("exlibris://quit")]
    [InlineData("exlibris://delete/li1")]
    [InlineData("exlibris://pause/now")]
    [InlineData("exlibris://sleep")]
    [InlineData("exlibris://sleep/0")]
    [InlineData("exlibris://sleep/721")]
    [InlineData("exlibris://sleep/2.5")]
    [InlineData("exlibris://sleep/-5")]
    [InlineData("exlibris://speed/10")]
    [InlineData("exlibris://speed/1,5")]
    [InlineData("exlibris://volume/101")]
    [InlineData("exlibris://back/1e3")]
    [InlineData("exlibris://play/..%2Fsettings")]
    [InlineData("exlibris://play/a%20b")]
    [InlineData("exlibris://play/a/b/c")]
    [InlineData("exlibris://book")]
    public void Anything_else_is_ignored(string link) => Assert.Null(LaunchAction.ParseLink(link));

    [Fact]
    public void A_link_on_the_command_line_wins_and_quit_is_command_line_only()
    {
        string[] args = [@"C:\Apps\ExLibris.exe", "exlibris://sleep/15"];
        Assert.True(LaunchAction.HasLink(args));
        Assert.Equal(new LaunchAction.Sleep(15, false), LaunchAction.Parse(args));
        Assert.Equal(new LaunchAction.Quit(), LaunchAction.Parse(["ExLibris.exe", "--quit"]));
        Assert.False(LaunchAction.HasLink(["ExLibris.exe", "--resume"]));
    }

    [Fact]
    public void Every_link_on_the_shortcut_links_page_works()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "site", "exlibris", "docs", "shortcut-links.html"))) folder = folder.Parent;
        Assert.NotNull(folder);
        var page = File.ReadAllText(Path.Combine(folder.FullName, "site", "exlibris", "docs", "shortcut-links.html"));
        var links = System.Text.RegularExpressions.Regex.Matches(page, @"exlibris://[A-Za-z0-9_./-]*").Select(m => m.Value).Distinct().ToList();
        Assert.True(links.Count >= 20, $"only {links.Count} links found");
        foreach (var link in links.Where(l => l != "exlibris://"))
            Assert.True(LaunchAction.ParseLink(link) is not null, link);
    }
}
