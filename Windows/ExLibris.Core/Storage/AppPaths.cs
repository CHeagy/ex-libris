namespace ExLibris.Core.Storage;

public static class AppPaths
{
    public static string Root { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ExLibris");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string CoverCacheFolder => Path.Combine(Root, "Cache", "covers");
    public static string LogFolder => Path.Combine(Root, "Logs");
    public static string WebViewFolder => Path.Combine(Root, "WebView2");
    public static string UpdatesFolder => Path.Combine(Root, "Updates");

    /// <summary>Where a saved account keeps its own files.</summary>
    public static AccountPaths Account(string? id) =>
        new(id is null ? Path.Combine(Root, "Accounts", "none") : Path.Combine(Root, "Accounts", id));

    /// <summary>Where the files were kept before multiple accounts.</summary>
    public static AccountPaths SingleAccount => new(Root);
}

/// <summary>An account's own files, inside <paramref name="Folder"/>.</summary>
public sealed record AccountPaths(string Folder)
{
    public string LocalProgressFile => Path.Combine(Folder, "local-progress.json");
    public string BookmarksFile => Path.Combine(Folder, "bookmarks.json");
    public string DownloadsFolder => Path.Combine(Folder, "Downloads");
    public string EbooksFolder => Path.Combine(Folder, "Ebooks");
    public string EbookPositionsFile => Path.Combine(Folder, "ebook-positions.json");
    public string ResponseCacheFolder => Path.Combine(Folder, "Cache", "responses");
    public string EpubLocationsFolder => Path.Combine(Folder, "Cache", "epub-locations");

    /// <summary>Every file and folder above, for moving or deleting them together.</summary>
    public IReadOnlyList<string> All =>
        [LocalProgressFile, BookmarksFile, DownloadsFolder, EbooksFolder, EbookPositionsFile, ResponseCacheFolder, EpubLocationsFolder];
}
