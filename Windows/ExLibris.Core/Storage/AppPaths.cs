namespace ExLibris.Core.Storage;

public static class AppPaths
{
    public static string Root { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ExLibris");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string ResponseCacheFolder => Path.Combine(Root, "Cache", "responses");
    public static string CoverCacheFolder => Path.Combine(Root, "Cache", "covers");
    public static string LogFolder => Path.Combine(Root, "Logs");
    public static string LocalProgressFile => Path.Combine(Root, "local-progress.json");
    public static string BookmarksFile => Path.Combine(Root, "bookmarks.json");
    public static string DownloadsFolder => Path.Combine(Root, "Downloads");
    public static string EbooksFolder => Path.Combine(Root, "Ebooks");
    public static string EbookPositionsFile => Path.Combine(Root, "ebook-positions.json");
    public static string EpubLocationsFolder => Path.Combine(Root, "Cache", "epub-locations");
    public static string WebViewFolder => Path.Combine(Root, "WebView2");
    public static string UpdatesFolder => Path.Combine(Root, "Updates");
}
