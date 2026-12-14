using System.Text.Json;
using System.Text.Json.Nodes;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using ExLibris.Core.Storage;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Web.WebView2.Core;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI;

namespace ExLibris.App.Views;

/// <summary>A line of the EPUB's table of contents.</summary>
public sealed record TocEntry(string Label, string Href, int Depth)
{
    public Thickness Indent => new(Depth * 16, 0, 0, 0);
}

/// <summary>
/// Reads a book's EPUB or PDF. Opens where you left off (here, on another device, or in the
/// Audiobookshelf web reader) and saves your place as you go. EPUBs use the same reader page as the
/// Apple apps (ExLibris/Reader/Web) in WebView2; PDFs are drawn page by page with Windows' own PDF
/// support. Turn pages with the arrow keys, Page Up/Down or the space bar, or click the page's edges.
/// The Windows counterpart of EbookReaderView.swift.
/// </summary>
public sealed partial class ReaderPage : Page
{
    /// <summary>
    /// The address the reader page and the book are served at. Every request to it is answered from
    /// this PC (".invalid" names never exist on the internet), so nothing is fetched from the network.
    /// </summary>
    private const string Origin = "https://reader.exlibris.invalid";
    private static readonly string WebFolder = Path.Combine(AppContext.BaseDirectory, "Reader", "Web");
    private static readonly string[] Themes = ["auto", "light", "sepia", "dark"];

    /// <summary>Debug aid: "--reader-file=PATH" reads that file instead of a book from the server.</summary>
    public static string? TestFile { get; } =
        Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--reader-file=", StringComparison.Ordinal))?["--reader-file=".Length..];

    private static AppState State => AppServices.State;
    private static Settings Settings => AppServices.Settings;

    private LibraryItem? _item;
    private string? _file;
    private bool _isPdf;
    private bool _closed;
    private CoreWebView2Environment? _environment;
    private string? _chapter;

    // PDF
    private PdfDocument? _pdf;
    private readonly List<Grid> _pdfSlots = [];
    private readonly SemaphoreSlim _renderLock = new(1);
    private int _pdfPage = 1;
    private int _pdfStartPage = 1;

    public ReaderPage()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => ApplyTheme();
        PdfScroller.SizeChanged += (_, _) => LayOutPdfPages();
        PdfScroller.PreviewKeyDown += OnPdfKey;
    }

    private string ThemeSetting => Settings.GetString(SettingKeys.ReaderTheme) is { } t && Themes.Contains(t) ? t : "auto";
    private int TextSize => (int)Math.Clamp(Settings.GetDouble(SettingKeys.ReaderFontSize) ?? 100, 70, 200);

    /// <summary>"auto" follows Windows' light or dark mode.</summary>
    private string ResolvedTheme => ThemeSetting == "auto" ? (ActualTheme == ElementTheme.Dark ? "dark" : "light") : ThemeSetting;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not LibraryItem item) return;
        _item = item;
        TitleText.Text = item.Title;
        AuthorText.Text = item.Author ?? "";
        ThemeChoice.SelectedIndex = Array.IndexOf(Themes, ThemeSetting);
        FontSizeText.Text = $"{TextSize}%";
        ApplyTheme();

        try
        {
            _file = await LoadFileAsync(item);
            if (_closed) return;
            _isPdf = string.Equals(Path.GetExtension(_file), ".pdf", StringComparison.OrdinalIgnoreCase);
            AppearanceButton.Visibility = ContentsButton.Visibility = _isPdf ? Visibility.Collapsed : Visibility.Visible;
            if (State.EbookStart(item.Id) is { } start) PercentText.Text = $"{start.Progress:P0}";
            if (_isPdf) await OpenPdfAsync(_file);
            else await OpenEpubAsync();
        }
        catch (Exception ex)
        {
            Log.Error($"Couldn't open the e-book of {item.Id}", ex);
            ShowError(ApiException.Describe(ex));
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _closed = true;
        try { Web.Close(); } catch (Exception ex) { Log.Info($"Closing the reader view: {ex.Message}"); }
        _pdf = null;
        _ = SendPlaceAsync();
    }

    /// <summary>Sends your place now, and reloads progress so the book's page and Home show how far you read.</summary>
    private static async Task SendPlaceAsync()
    {
        await State.FlushEbookPlacesAsync();
        await State.RefreshProgressAsync();
    }

    /// <summary>The saved copy, or the server's (saved for next time). Offline, a saved copy opens at once.</summary>
    private static async Task<string> LoadFileAsync(LibraryItem item)
    {
        if (item.Id == "reader-test" && TestFile is not null) return TestFile;
        var ebooks = AppServices.Ebooks;
        if (!AppServices.Api.Connectivity.IsOnline && ebooks.SavedFile(item.Id) is { } offline) return offline;
        try
        {
            var full = item.Media.EbookFile is null ? await AppServices.Api.ItemAsync(item.Id) : item;
            return await ebooks.FileAsync(full);
        }
        catch when (ebooks.SavedFile(item.Id) is { } saved)
        {
            return saved; // an older copy is better than nothing
        }
    }

    private void ShowError(string message)
    {
        Opening.IsActive = false;
        Web.Visibility = PdfScroller.Visibility = Visibility.Collapsed;
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
    }

    private void Ready()
    {
        Opening.IsActive = false;
        Opening.Visibility = Visibility.Collapsed;
    }

    // ---- Look ----

    private static Color PageColor(string theme) => theme switch
    {
        "dark" => Color.FromArgb(255, 0x12, 0x12, 0x12),
        "sepia" => Color.FromArgb(255, 0xf4, 0xec, 0xd8),
        _ => Color.FromArgb(255, 0xff, 0xfe, 0xfa),
    };

    private void ApplyTheme()
    {
        if (_isPdf)
        {
            PageArea.Background = new SolidColorBrush(ActualTheme == ElementTheme.Dark ? Color.FromArgb(255, 0x1f, 0x1f, 0x1f) : Color.FromArgb(255, 0xed, 0xed, 0xed));
            return;
        }
        var color = PageColor(ResolvedTheme);
        PageArea.Background = new SolidColorBrush(color);
        Web.DefaultBackgroundColor = color;
        Run($"window.reader && window.reader.setTheme('{ResolvedTheme}')");
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeChoice.SelectedIndex < 0) return;
        Settings.Set(SettingKeys.ReaderTheme, Themes[ThemeChoice.SelectedIndex]);
        ApplyTheme();
    }

    private void OnSmaller(object sender, RoutedEventArgs e) => SetFontSize(TextSize - 10);
    private void OnLarger(object sender, RoutedEventArgs e) => SetFontSize(TextSize + 10);

    private void SetFontSize(int percent)
    {
        Settings.Set(SettingKeys.ReaderFontSize, Math.Clamp(percent, 70, 200));
        FontSizeText.Text = $"{TextSize}%";
        SmallerButton.IsEnabled = TextSize > 70;
        LargerButton.IsEnabled = TextSize < 200;
        Run($"window.reader && window.reader.setFontSize({TextSize})");
    }

    private void OnDone(object sender, RoutedEventArgs e) => Close();

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Close();
    }

    private void Close()
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }

    // ---- EPUB ----

    private async Task OpenEpubAsync()
    {
        Directory.CreateDirectory(AppPaths.WebViewFolder);
        _environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, AppPaths.WebViewFolder, new CoreWebView2EnvironmentOptions());
        await Web.EnsureCoreWebView2Async(_environment);
        if (_closed) return;
        var core = Web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;

        // The page talks to the Apple apps through window.webkit.messageHandlers.reader; this passes
        // the same messages to WebView2, so the page itself stays exactly as it is.
        await core.AddScriptToExecuteOnDocumentCreatedAsync(
            "window.webkit = { messageHandlers: { reader: { postMessage: function (m) { window.chrome.webview.postMessage(m); } } } };");
        core.AddWebResourceRequestedFilter(Origin + "/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnWebResourceRequested;
        core.WebMessageReceived += OnWebMessage;
        core.NavigationStarting += (_, args) => { if (!IsAllowed(args.Uri)) args.Cancel = true; };
        core.FrameNavigationStarting += (_, args) => { if (!IsAllowed(args.Uri)) args.Cancel = true; };
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.ProcessFailed += (_, args) => DispatcherQueue.TryEnqueue(() => ShowError($"The reader stopped ({args.ProcessFailedKind})."));

        Web.Visibility = Visibility.Visible;
        core.Navigate(Origin + "/reader.html");
    }

    /// <summary>The page and the book's own frames stay inside the app; anything else is refused.</summary>
    private static bool IsAllowed(string uri) =>
        uri.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase)
        || uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
        || uri.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
        || uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Serves the reader page, its two libraries and the book from this PC.</summary>
    private void OnWebResourceRequested(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (_environment is null) return;
        var path = new Uri(args.Request.Uri).AbsolutePath;
        var (file, type) = path switch
        {
            "/reader.html" => (Path.Combine(WebFolder, "reader.html"), "text/html; charset=utf-8"),
            "/epub.min.js" => (Path.Combine(WebFolder, "epub.min.js"), "text/javascript"),
            "/jszip.min.js" => (Path.Combine(WebFolder, "jszip.min.js"), "text/javascript"),
            "/book.epub" => (_file, "application/epub+zip"),
            _ => (null, ""),
        };
        if (file is null || !File.Exists(file))
        {
            args.Response = _environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }
        var stream = File.OpenRead(file).AsRandomAccessStream();
        args.Response = _environment.CreateWebResourceResponse(stream, 200, "OK", $"Content-Type: {type}\r\nCache-Control: no-store");
    }

    private void Run(string script)
    {
        if (Web.CoreWebView2 is { } core && !_closed) _ = core.ExecuteScriptAsync(script);
    }

    private void OnWebMessage(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        JsonNode? message;
        try { message = JsonNode.Parse(args.WebMessageAsJson); }
        catch (JsonException) { return; }
        if (_item is null || message is null) return;

        switch ((string?)message["type"])
        {
            case "loaded":
                OpenBookInPage();
                break;
            case "ready":
                Ready();
                Web.Focus(FocusState.Programmatic);
                // Debug aid: --reader-turn=N turns N pages once the book is open.
                if (Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--reader-turn=", StringComparison.Ordinal)) is { } turn
                    && int.TryParse(turn["--reader-turn=".Length..], out var pages))
                    Run($"(function t(n){{ if (n > 0) {{ window.reader.next(); setTimeout(function () {{ t(n - 1); }}, 300); }} }})({pages})");
                // Debug aid: --reader-shot=PATH saves what the reader shows (window snapshots can't see inside WebView2).
                if (Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--reader-shot=", StringComparison.Ordinal)) is { } shot)
                    _ = SaveReaderShotAsync(shot["--reader-shot=".Length..]);
                break;
            case "relocated":
                _chapter = (string?)message["chapter"];
                WhereText.Text = _chapter ?? "";
                double? progress = message["progress"] is JsonValue p && p.TryGetValue(out double d) ? d : null;
                if (progress is { } fraction) PercentText.Text = $"{fraction:P0}";
                if ((string?)message["cfi"] is { Length: > 0 } cfi)
                    State.SaveEbookPlace(_item.Id, cfi, progress ?? State.EbookStart(_item.Id)?.Progress ?? 0);
                break;
            case "toc":
                var entries = (message["items"] as JsonArray ?? [])
                    .Select(i => new TocEntry(((string?)i?["label"]) is { Length: > 0 } l ? l : "Untitled",
                                              (string?)i?["href"] ?? "", (int?)i?["depth"] ?? 0))
                    .Where(t => t.Href.Length > 0)
                    .ToList();
                TocList.ItemsSource = entries;
                ContentsButton.IsEnabled = entries.Count > 0;
                break;
            case "locations":
                if ((string?)message["data"] is { } data) AppServices.EbookPositions.SaveLocations(_item.Id, data);
                break;
            case "openLink":
                if ((string?)message["href"] is { } href && Uri.TryCreate(href, UriKind.Absolute, out var link)
                    && link.Scheme is "http" or "https" or "mailto")
                    _ = Windows.System.Launcher.LaunchUriAsync(link);
                break;
            case "error":
                ShowError((string?)message["message"] ?? "The file may be damaged.");
                break;
        }
    }

    private async Task SaveReaderShotAsync(string path)
    {
        await Task.Delay(TimeSpan.FromSeconds(4));
        if (Web.CoreWebView2 is not { } core || _closed) return;
        using var file = File.Create(path);
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file.AsRandomAccessStream());
        Log.Info($"Reader shot saved to {path}");
    }

    /// <summary>Hands the page the book, where to start, and how it should look.</summary>
    private void OpenBookInPage()
    {
        if (_item is null) return;
        var options = new JsonObject
        {
            ["url"] = Origin + "/book.epub",
            ["theme"] = ResolvedTheme,
            ["fontSize"] = TextSize,
            ["spread"] = true, // two pages side by side when the window is wide enough
        };
        // A page number saved by a PDF reader isn't a place in an EPUB.
        if (State.EbookStart(_item.Id) is { } start && start.Location.StartsWith("epubcfi", StringComparison.Ordinal))
            options["location"] = start.Location;
        if (AppServices.EbookPositions.Locations(_item.Id) is { } locations) options["locations"] = locations;
        Run($"window.reader.open({options.ToJsonString()})");
    }

    private void OnContentsOpened(object? sender, object e)
    {
        if (TocList.ItemsSource is not List<TocEntry> entries) return;
        var current = entries.FirstOrDefault(t => t.Label == _chapter);
        TocList.SelectedItem = current;
        if (current is not null) TocList.ScrollIntoView(current, ScrollIntoViewAlignment.Leading);
    }

    private void OnTocClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not TocEntry entry) return;
        ContentsFlyout.Hide();
        Run($"window.reader.goTo({JsonSerializer.Serialize(entry.Href)})");
        Web.Focus(FocusState.Programmatic);
    }

    // ---- PDF ----

    private async Task OpenPdfAsync(string path)
    {
        try
        {
            _pdf = await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(path));
        }
        catch (Exception e)
        {
            Log.Error("Couldn't open the PDF", e);
            ShowError("The PDF couldn't be opened. The file may be damaged.");
            return;
        }
        if (_closed) return;
        ApplyTheme();
        _pdfStartPage = State.EbookStart(_item!.Id) is { } start && int.TryParse(start.Location, out var page) ? page : 1;
        _pdfStartPage = Math.Clamp(_pdfStartPage, 1, (int)_pdf.PageCount);

        PdfPages.Children.Clear();
        _pdfSlots.Clear();
        for (var i = 0; i < _pdf.PageCount; i++)
        {
            var slot = new Grid { Background = new SolidColorBrush(Colors.White), Tag = i };
            slot.Children.Add(new Image { Stretch = Stretch.Uniform });
            _pdfSlots.Add(slot);
            PdfPages.Children.Add(slot);
        }
        PdfScroller.Visibility = Visibility.Visible;
        LayOutPdfPages();
        Ready();
        PdfScroller.UpdateLayout();
        PdfScroller.ChangeView(null, PageTop(_pdfStartPage - 1), null, disableAnimation: true);
        ShowPdfPage(_pdfStartPage, save: false);
        PdfScroller.Focus(FocusState.Programmatic);
        await RenderVisiblePagesAsync();
    }

    /// <summary>Each page fitted to the window's width (up to a comfortable reading size).</summary>
    private void LayOutPdfPages()
    {
        if (_pdf is null || _pdfSlots.Count == 0 || PdfScroller.ActualWidth <= 0) return;
        var width = Math.Min(PdfScroller.ActualWidth - 48, 1000);
        for (var i = 0; i < _pdfSlots.Count; i++)
        {
            using var page = _pdf.GetPage((uint)i);
            var size = page.Size;
            _pdfSlots[i].Width = width;
            _pdfSlots[i].Height = size.Width > 0 ? width * size.Height / size.Width : width * 1.3;
        }
    }

    private double PageTop(int index)
    {
        double top = PdfPages.Padding.Top;
        for (var i = 0; i < index && i < _pdfSlots.Count; i++) top += _pdfSlots[i].Height + PdfPages.Spacing;
        return top * PdfScroller.ZoomFactor;
    }

    private async void OnPdfScrolled(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_pdf is null || _pdfSlots.Count == 0) return;
        // The page under the top third of the window is the one you're reading.
        var mark = (PdfScroller.VerticalOffset + PdfScroller.ViewportHeight / 3) / PdfScroller.ZoomFactor;
        double top = PdfPages.Padding.Top;
        var current = _pdfSlots.Count;
        for (var i = 0; i < _pdfSlots.Count; i++)
        {
            top += _pdfSlots[i].Height + PdfPages.Spacing;
            if (top > mark) { current = i + 1; break; }
        }
        if (!e.IsIntermediate && current != _pdfPage) ShowPdfPage(current, save: true);
        await RenderVisiblePagesAsync();
    }

    /// <summary>Left and Right go a whole page back or forward (the other keys scroll as usual).</summary>
    private void OnPdfKey(object sender, KeyRoutedEventArgs e)
    {
        if (_pdf is null || e.Key is not (Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right)) return;
        if (PdfScroller.ZoomFactor > 1.05f) return; // zoomed in: Left and Right pan
        e.Handled = true;
        var target = Math.Clamp(_pdfPage + (e.Key == Windows.System.VirtualKey.Right ? 1 : -1), 1, (int)_pdf.PageCount);
        PdfScroller.ChangeView(null, PageTop(target - 1), null, disableAnimation: true);
    }

    private void ShowPdfPage(int page, bool save)
    {
        if (_pdf is null || _item is null) return;
        _pdfPage = page;
        var count = (int)_pdf.PageCount;
        var fraction = count > 1 ? (page - 1) / (double)count : 0;
        WhereText.Text = $"Page {page} of {count}";
        PercentText.Text = $"{fraction:P0}";
        if (save) State.SaveEbookPlace(_item.Id, page.ToString(), fraction);
    }

    /// <summary>Draws the pages in view and either side of it; lets go of those far away.</summary>
    private async Task RenderVisiblePagesAsync()
    {
        if (_pdf is not { } pdf) return;
        var zoom = PdfScroller.ZoomFactor;
        var from = (PdfScroller.VerticalOffset - PdfScroller.ViewportHeight) / zoom;
        var to = (PdfScroller.VerticalOffset + 2 * PdfScroller.ViewportHeight) / zoom;
        double top = PdfPages.Padding.Top;
        for (var i = 0; i < _pdfSlots.Count; i++)
        {
            var slot = _pdfSlots[i];
            var bottom = top + slot.Height;
            var image = (Image)slot.Children[0];
            if (bottom >= from && top <= to)
            {
                if (image.Source is null) await RenderPageAsync(pdf, i, image);
            }
            else if (image.Source is not null && (bottom < from - 4000 || top > to + 4000))
            {
                image.Source = null;
            }
            top = bottom + PdfPages.Spacing;
            if (_closed || !ReferenceEquals(pdf, _pdf)) return;
        }
    }

    private async Task RenderPageAsync(PdfDocument pdf, int index, Image image)
    {
        await _renderLock.WaitAsync();
        try
        {
            if (image.Source is not null || _closed) return;
            using var page = pdf.GetPage((uint)index);
            using var stream = new InMemoryRandomAccessStream();
            // Sharp at the fitted width on a high-resolution screen, and when zoomed in a little.
            await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = 1600 });
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            image.Source = bitmap;
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't draw PDF page {index + 1}", e);
        }
        finally
        {
            _renderLock.Release();
        }
    }
}
