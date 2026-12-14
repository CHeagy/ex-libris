using ExLibris.Core.Api;
using ExLibris.Core.Storage;

namespace ExLibris.Tests;

public class AddressTests
{
    [Theory]
    [InlineData("abs.example.com", "https://abs.example.com/")]
    [InlineData("  abs.example.com/  ", "https://abs.example.com/")]
    [InlineData("http://192.168.1.10:13378", "http://192.168.1.10:13378/")]
    [InlineData("HTTPS://Abs.Example.com/abs/", "https://abs.example.com/abs")]
    [InlineData("abs.example.com:8443/books", "https://abs.example.com:8443/books")]
    public void Normalize_tidies_addresses(string typed, string expected)
    {
        Assert.Equal(expected, AbsClient.Normalize(typed)!.AbsoluteUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://abs.example.com")]
    [InlineData("http://")]
    public void Normalize_rejects_nonsense(string typed)
    {
        Assert.Null(AbsClient.Normalize(typed));
    }

    [Fact]
    public void BuildUrl_keeps_a_server_path_and_encodes_the_query()
    {
        var url = AbsClient.BuildUrl(new Uri("https://host/abs"), "api/libraries/x/items",
            new Dictionary<string, string> { ["filter"] = "series.a+b=", ["page"] = "0" });
        Assert.Equal("https://host/abs/api/libraries/x/items?filter=series.a%2Bb%3D&page=0", url.AbsoluteUri);
        Assert.Equal("https://host/login", AbsClient.BuildUrl(new Uri("https://host/"), "login").AbsoluteUri);
    }

    [Fact]
    public void Upgraded_moves_to_https_only_for_the_same_host()
    {
        var http = new Uri("http://host:13378/abs");
        Assert.Equal("https://host/abs", AbsClient.Upgraded(http, new Uri("https://host/abs/login"))!.AbsoluteUri);
        Assert.Equal("https://host:8443/abs", AbsClient.Upgraded(http, new Uri("https://HOST:8443/abs/login"))!.AbsoluteUri);
        Assert.Null(AbsClient.Upgraded(http, new Uri("https://other/abs/login")));
        Assert.Null(AbsClient.Upgraded(new Uri("https://host"), new Uri("https://host/login")));
        Assert.Null(AbsClient.Upgraded(http, null));
    }

    [Fact]
    public void Cache_keys_ignore_query_order_and_trailing_slashes()
    {
        var a = ResponseCache.Key(new Uri("https://host/abs/"), "api/x", new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" });
        var b = ResponseCache.Key(new Uri("https://host/abs"), "api/x", new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" });
        Assert.Equal(a, b);
        Assert.NotEqual(a, ResponseCache.Key(new Uri("https://host/other"), "api/x", null));
    }
}
