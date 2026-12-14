using System.Net;
using System.Security.Cryptography;
using System.Text;
using ExLibris.Core.Updates;

namespace ExLibris.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _publicKey;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"exlibris-updates-{Guid.NewGuid():N}");
    private static readonly byte[] Zip = Encoding.ASCII.GetBytes("pretend zip contents");
    private static readonly Uri Feed = new("https://updates.example.com/exlibris/ExLibris-Windows.json");

    public UpdateTests() => _publicKey = Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

    public void Dispose()
    {
        _key.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private UpdateManifest Manifest(string version = "0.2.0", byte[]? zip = null, ECDsa? signer = null, string platform = "windows-x64")
    {
        var data = zip ?? Zip;
        var manifest = new UpdateManifest
        {
            Platform = platform, Version = version, Url = $"ExLibris-Windows-{version}-x64.zip",
            Sha256 = Convert.ToHexString(SHA256.HashData(data)), Size = data.Length, Notes = "Bookmarks",
        };
        manifest.Sign(signer ?? _key);
        return manifest;
    }

    private UpdateChecker Checker(Func<FakeServer.Seen, HttpResponseMessage> answer, string current = "0.1.0") =>
        new(Feed, _publicKey, Version.Parse(current), "windows-x64", new FakeServer(answer));

    private static HttpResponseMessage Serve(FakeServer.Seen s, string manifestJson, byte[]? zip = null) =>
        s.Url.AbsolutePath.EndsWith(".json") ? FakeServer.Json(manifestJson)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip ?? Zip) };

    [Fact]
    public async Task A_newer_signed_version_is_offered()
    {
        var json = Manifest().ToJson();
        var offered = await Checker(s => Serve(s, json)).CheckAsync();
        Assert.Equal("0.2.0", offered?.Version);
        Assert.Equal("Bookmarks", offered?.Notes);
    }

    [Theory]
    [InlineData("0.1.0")]
    [InlineData("0.0.9")]
    public async Task The_same_or_an_older_version_is_not_offered(string version)
    {
        var json = Manifest(version).ToJson();
        Assert.Null(await Checker(s => Serve(s, json)).CheckAsync());
    }

    [Fact]
    public async Task An_update_signed_by_another_key_is_refused()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var json = Manifest(signer: other).ToJson();
        await Assert.ThrowsAsync<UpdateException>(() => Checker(s => Serve(s, json)).CheckAsync());
    }

    [Fact]
    public async Task A_changed_version_or_hash_breaks_the_signature()
    {
        var json = Manifest().ToJson().Replace("\"0.2.0\"", "\"9.0.0\"");
        await Assert.ThrowsAsync<UpdateException>(() => Checker(s => Serve(s, json)).CheckAsync());
        var tampered = Manifest().ToJson().Replace(Convert.ToHexString(SHA256.HashData(Zip)), new string('0', 64));
        await Assert.ThrowsAsync<UpdateException>(() => Checker(s => Serve(s, tampered)).CheckAsync());
    }

    [Fact]
    public async Task An_update_for_another_platform_is_refused()
    {
        var json = Manifest(platform: "windows-arm64").ToJson();
        var error = await Assert.ThrowsAsync<UpdateException>(() => Checker(s => Serve(s, json)).CheckAsync());
        Assert.Contains("windows-arm64", error.Message);
        // Relabelling a signed file breaks its signature.
        var relabelled = Manifest(platform: "mac").ToJson().Replace("\"mac\"", "\"windows-x64\"");
        await Assert.ThrowsAsync<UpdateException>(() => Checker(s => Serve(s, relabelled)).CheckAsync());
    }

    [Fact]
    public async Task An_unsigned_file_is_refused()
    {
        var manifest = Manifest();
        manifest.Signature = null;
        var json = manifest.ToJson();
        await Assert.ThrowsAsync<UpdateException>(() => Checker(s => Serve(s, json)).CheckAsync());
    }

    [Fact]
    public async Task The_download_is_checked_and_kept()
    {
        var manifest = Manifest();
        var checker = Checker(s => Serve(s, manifest.ToJson()));
        var file = await checker.DownloadAsync(manifest, _folder);
        Assert.Equal(Zip, await File.ReadAllBytesAsync(file));
        Assert.Equal(new Uri("https://updates.example.com/exlibris/ExLibris-Windows-0.2.0-x64.zip"), checker.ZipUrl(manifest));
    }

    [Fact]
    public async Task An_installer_is_kept_under_its_own_name_and_odd_names_are_refused()
    {
        var manifest = new UpdateManifest
        {
            Platform = "windows-x64", Version = "0.3.0", Url = "ExLibris-Setup-0.3.0-x64.exe",
            Sha256 = Convert.ToHexString(SHA256.HashData(Zip)), Size = Zip.Length,
        };
        var file = await Checker(s => Serve(s, "{}")).DownloadAsync(manifest, _folder);
        Assert.Equal("ExLibris-Setup-0.3.0-x64.exe", Path.GetFileName(file));

        var odd = new UpdateManifest { Platform = "windows-x64", Version = "0.3.0", Url = "script.ps1", Sha256 = manifest.Sha256, Size = Zip.Length };
        await Assert.ThrowsAsync<UpdateException>(() => Checker(s => Serve(s, "{}")).DownloadAsync(odd, _folder));
    }

    [Fact]
    public async Task A_different_zip_is_thrown_away()
    {
        var manifest = Manifest();
        var other = Encoding.ASCII.GetBytes("something else entirely");
        var checker = Checker(s => Serve(s, manifest.ToJson(), other));
        await Assert.ThrowsAsync<UpdateException>(() => checker.DownloadAsync(manifest, _folder));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Only_https_addresses_are_used_except_on_this_pc()
    {
        Assert.Throws<UpdateException>(() => new UpdateChecker(new Uri("http://updates.example.com/x.json"), _publicKey, new Version(0, 1, 0), "windows-x64"));
        _ = new UpdateChecker(new Uri("http://localhost:8080/x.json"), _publicKey, new Version(0, 1, 0), "windows-x64");
    }

    [Fact]
    public async Task A_missing_file_says_so_plainly()
    {
        var error = await Assert.ThrowsAsync<UpdateException>(() => Checker(_ => FakeServer.Status(HttpStatusCode.NotFound)).CheckAsync());
        Assert.Contains("no update information", error.Message);
    }
}
