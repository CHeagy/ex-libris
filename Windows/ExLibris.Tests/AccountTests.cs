using ExLibris.Core.Api;
using ExLibris.Core.Net;
using ExLibris.Core.Storage;
using Xunit;

namespace ExLibris.Tests;

public class AccountTests
{
    private readonly string _folder = Path.Combine(AppPaths.Root, "accounts-" + Guid.NewGuid().ToString("N"));
    private string SettingsFile => Path.Combine(_folder, "settings.json");

    private void WriteSettings(string json)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(SettingsFile, json);
    }

    [Fact]
    public void A_single_saved_sign_in_becomes_the_first_account()
    {
        WriteSettings("""{"serverURL":"https://abs.example.com","username":"reader","selectedLibraryId":"lib1","volume":0.5}""");
        var settings = new Settings(SettingsFile);

        var id = Settings.AccountId("https://abs.example.com", "reader");
        Assert.Equal(id, settings.ActiveAccountId);
        Assert.Equal(id, settings.SingleAccountToMove);
        Assert.Equal([new AccountInfo(id, "https://abs.example.com", "reader")], settings.Accounts);
        Assert.Equal("lib1", settings.GetString(SettingKeys.SelectedLibraryId));
        Assert.Equal(0.5, settings.GetDouble(SettingKeys.Volume));

        settings.SingleAccountMoved();
        var reopened = new Settings(SettingsFile);
        Assert.Null(reopened.SingleAccountToMove);
        Assert.Equal("reader", reopened.GetString(SettingKeys.Username));
    }

    [Fact]
    public void Each_account_keeps_its_own_values_and_shares_the_rest()
    {
        var settings = new Settings(SettingsFile);
        settings.ActivateAccount("a");
        settings.Set(SettingKeys.Username, "first");
        settings.Set(SettingKeys.SelectedLibraryId, "lib-a");
        settings.Set(SettingKeys.Volume, 0.3);
        settings.ActivateAccount("b");
        Assert.Null(settings.GetString(SettingKeys.Username));
        settings.Set(SettingKeys.Username, "second");
        Assert.Equal(0.3, settings.GetDouble(SettingKeys.Volume));

        settings.ActivateAccount("a");
        Assert.Equal("first", settings.GetString(SettingKeys.Username));
        Assert.Equal("lib-a", settings.GetString(SettingKeys.SelectedLibraryId));
        Assert.Equal(["a", "b"], new Settings(SettingsFile).Accounts.Select(a => a.Id));
    }

    [Fact]
    public void Signing_in_again_merges_into_the_saved_account()
    {
        var settings = new Settings(SettingsFile);
        settings.ActivateAccount("a");
        settings.Set(SettingKeys.SelectedLibraryId, "lib-a");
        settings.Set(SettingKeys.AccountType, "user");
        settings.ActivateAccount(Settings.SigningIn);
        settings.Set(SettingKeys.AccountType, "admin");

        settings.RenameAccount(Settings.SigningIn, "a");

        Assert.Equal("a", settings.ActiveAccountId);
        Assert.Equal(["a"], settings.Accounts.Select(a => a.Id));
        Assert.Equal("admin", settings.GetString(SettingKeys.AccountType));
        Assert.Equal("lib-a", settings.GetString(SettingKeys.SelectedLibraryId));
    }

    [Fact]
    public void An_unfinished_sign_in_is_dropped_at_start()
    {
        var settings = new Settings(SettingsFile);
        settings.ActivateAccount("a");
        settings.ActivateAccount(Settings.SigningIn);

        var reopened = new Settings(SettingsFile);
        Assert.Null(reopened.ActiveAccountId);
        Assert.Equal(["a"], reopened.Accounts.Select(a => a.Id));
    }

    [Fact]
    public void Removing_the_active_account_leaves_none_active()
    {
        var settings = new Settings(SettingsFile);
        settings.ActivateAccount("a");
        settings.ActivateAccount("b");
        settings.RemoveAccount("b");
        Assert.Null(settings.ActiveAccountId);
        Assert.Equal(["a"], settings.Accounts.Select(a => a.Id));
    }

    [Fact]
    public void Account_ids_ignore_case_and_a_trailing_slash()
    {
        Assert.Equal(Settings.AccountId("https://abs.example.com/", "Reader"), Settings.AccountId("https://ABS.example.com", "reader"));
        Assert.NotEqual(Settings.AccountId("https://abs.example.com", "reader"), Settings.AccountId("https://abs.example.com", "other"));
    }

    [Fact]
    public void Each_account_keeps_its_own_tokens()
    {
        var settings = new Settings(SettingsFile);
        var tokens = new MemoryTokenStore();
        settings.ActivateAccount("a");
        settings.Set(SettingKeys.ServerUrl, "https://a.example.com");
        tokens.Set("a:accessToken", "access-a");
        tokens.Set("a:refreshToken", "refresh-a");
        settings.ActivateAccount("b");
        settings.Set(SettingKeys.ServerUrl, "https://b.example.com");

        var client = new AbsClient(settings, tokens, new ResponseCache(Path.Combine(_folder, "cache")), new Connectivity());
        Assert.False(client.IsSignedIn);
        Assert.Equal("b.example.com", client.ServerUrl?.Host);

        settings.ActivateAccount("a");
        client.UseAccount("a");
        Assert.True(client.IsSignedIn);
        Assert.Equal("access-a", client.CurrentAccessToken);
        Assert.Equal("a.example.com", client.ServerUrl?.Host);

        client.MoveSignIn("c");
        Assert.Null(tokens.Get("a:accessToken"));
        Assert.Equal("access-a", tokens.Get("c:accessToken"));
        Assert.Equal("refresh-a", tokens.Get("c:refreshToken"));
    }

    [Fact]
    public void A_single_saved_sign_in_moves_to_its_account()
    {
        var tokens = new MemoryTokenStore();
        tokens.Set("accessToken", "access");
        tokens.Set("refreshToken", "refresh");
        AbsClient.MoveSingleSignIn(tokens, "a");
        Assert.Null(tokens.Get("accessToken"));
        Assert.Equal("access", tokens.Get("a:accessToken"));
        Assert.Equal("refresh", tokens.Get("a:refreshToken"));
    }

    [Fact]
    public void A_single_accounts_files_move_into_its_folder()
    {
        var from = new AccountPaths(Path.Combine(_folder, "root"));
        var to = new AccountPaths(Path.Combine(_folder, "root", "Accounts", "a"));
        Directory.CreateDirectory(Path.Combine(from.DownloadsFolder, "book"));
        File.WriteAllText(Path.Combine(from.DownloadsFolder, "downloads.json"), "{}");
        File.WriteAllText(from.LocalProgressFile, "{}");
        Directory.CreateDirectory(from.ResponseCacheFolder);

        AccountFiles.Move(from, to);

        Assert.True(File.Exists(Path.Combine(to.DownloadsFolder, "downloads.json")));
        Assert.True(Directory.Exists(Path.Combine(to.DownloadsFolder, "book")));
        Assert.True(File.Exists(to.LocalProgressFile));
        Assert.True(Directory.Exists(to.ResponseCacheFolder));
        Assert.False(Directory.Exists(from.DownloadsFolder));
        Assert.False(File.Exists(from.LocalProgressFile));
    }

    [Fact]
    public void Signing_out_keeps_only_the_downloads()
    {
        var paths = new AccountPaths(Path.Combine(_folder, "a"));
        Directory.CreateDirectory(paths.DownloadsFolder);
        Directory.CreateDirectory(paths.EbooksFolder);
        Directory.CreateDirectory(paths.ResponseCacheFolder);
        File.WriteAllText(paths.BookmarksFile, "{}");

        AccountFiles.DeleteAllButDownloads(paths);

        Assert.True(Directory.Exists(paths.DownloadsFolder));
        Assert.False(Directory.Exists(paths.EbooksFolder));
        Assert.False(Directory.Exists(paths.ResponseCacheFolder));
        Assert.False(File.Exists(paths.BookmarksFile));
        Assert.False(Directory.Exists(Path.Combine(paths.Folder, "Cache")));
    }

    [Fact]
    public void Signing_out_without_downloads_removes_the_folder()
    {
        var paths = new AccountPaths(Path.Combine(_folder, "b"));
        Directory.CreateDirectory(paths.ResponseCacheFolder);
        File.WriteAllText(paths.BookmarksFile, "{}");

        AccountFiles.DeleteAllButDownloads(paths);

        Assert.False(Directory.Exists(paths.Folder));
    }
}
