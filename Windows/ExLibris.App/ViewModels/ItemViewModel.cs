using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Downloads;
using ExLibris.Core.Playback;
using ExLibris.Core.Text;

namespace ExLibris.App.ViewModels;

public sealed record DetailLine(string Label, string Value);

public sealed record ChapterRow(int Number, string Title, string Times, string AccessibleName, double Seconds)
{
}

public sealed record BookmarkRow(Bookmark Bookmark, string Title, string Time)
{
    public string AccessibleName => $"Bookmark: {Title}, at {Time}";
}

public sealed record EpisodeRow(string Id, string Date, string Title, string Status, bool Finished)
{
    public string AccessibleName => Helpers.Accessible.Join(Title, Date, Status);
}

public sealed partial class ItemViewModel : ObservableObject
{
    private AppState State => AppServices.State;
    private Player Player => AppServices.Player;

    public ItemViewModel(LibraryItem shown)
    {
        ItemId = shown.Id;
        Show(shown);
    }

    public string ItemId { get; }

    [ObservableProperty] public partial LibraryItem Item { get; private set; } = null!;
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasActionError))]
    public partial string? ActionError { get; private set; }
    [ObservableProperty] public partial bool IsWorking { get; private set; }

    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string Subtitle { get; private set; } = "";
    [ObservableProperty] public partial string Narrators { get; private set; } = "";
    [ObservableProperty] public partial string Meta { get; private set; } = "";
    [ObservableProperty] public partial string Description { get; private set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsPodcast { get; private set; }

    [ObservableProperty] public partial bool IsFinished { get; private set; }
    [ObservableProperty] public partial double ProgressPercent { get; private set; }
    [ObservableProperty] public partial bool ShowProgress { get; private set; }
    [ObservableProperty] public partial string ProgressText { get; private set; } = "";

    public ObservableCollection<AuthorRef> Authors { get; } = [];
    [ObservableProperty] public partial string PlainAuthor { get; private set; } = "";
    public ObservableCollection<SeriesRef> Series { get; } = [];
    [ObservableProperty] public partial string PlainSeries { get; private set; } = "";
    public ObservableCollection<BookmarkRow> Bookmarks { get; } = [];
    public ObservableCollection<ChapterRow> Chapters { get; } = [];
    public ObservableCollection<EpisodeRow> Episodes { get; } = [];
    public ObservableCollection<DetailLine> Details { get; } = [];

    public bool HasError => Error is not null;
    public bool CanEdit => !IsPodcast && State.MayUpdate;
    public bool HasActionError => ActionError is not null;
    public string FinishLabel => IsFinished ? "Mark as Not Finished" : "Mark as Finished";
    public string ChaptersHeading => Chapters.Count == 0 ? "" : $"Chapters ({Chapters.Count})";
    public string BookmarksHeading => Bookmarks.Count == 0 ? "" : $"Bookmarks ({Bookmarks.Count})";
    public string EpisodesHeading => Episodes.Count == 0 ? "" : $"Episodes ({Episodes.Count})";

    public void Attach()
    {
        State.ProgressChanged += ShowProgressState;
        State.ItemChanged += OnItemChanged;
        Player.PropertyChanged += OnPlayerChanged;
        AppServices.Downloads.Changed += ShowDownloadState;
        AppServices.Ebooks.Changed += ShowDownloadState;
        AppServices.Bookmarks.Changed += ShowBookmarks;
        ShowPlayState();
        ShowBookmarks();
        ShowDownloadState();
    }

    public void Detach()
    {
        State.ProgressChanged -= ShowProgressState;
        State.ItemChanged -= OnItemChanged;
        Player.PropertyChanged -= OnPlayerChanged;
        AppServices.Downloads.Changed -= ShowDownloadState;
        AppServices.Ebooks.Changed -= ShowDownloadState;
        AppServices.Bookmarks.Changed -= ShowBookmarks;
    }

    private void ShowBookmarks()
    {
        Bookmarks.Clear();
        if (!IsPodcast)
            foreach (var b in AppServices.Bookmarks.ForItem(ItemId))
                Bookmarks.Add(new BookmarkRow(b, b.DisplayTitle, TextFormat.Clock(b.Time)));
        OnPropertyChanged(nameof(BookmarksHeading));
    }

    private void OnItemChanged(string itemId)
    {
        if (itemId == ItemId && !IsLoading) _ = LoadAsync();
    }

    [ObservableProperty] public partial bool CanDownload { get; private set; }
    [ObservableProperty] public partial bool IsDownloaded { get; private set; }
    [ObservableProperty] public partial bool IsDownloading { get; private set; }
    [ObservableProperty] public partial double DownloadPercent { get; private set; }
    [ObservableProperty] public partial string DownloadLabel { get; private set; } = "Download";
    [ObservableProperty] public partial string DownloadGlyph { get; private set; } = "\uE896";
    [ObservableProperty] public partial string DownloadToolTip { get; private set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDownloadError))]
    public partial string? DownloadError { get; private set; }
    public bool HasDownloadError => DownloadError is not null;
    [ObservableProperty] public partial string RemoveLabel { get; private set; } = "Remove Download";

    private bool DownloadsEbook => Item.Media.Tracks.Count == 0 && !Item.Media.HasAudio && EbookFiles.CanRead(Item);

    private void ShowDownloadState()
    {
        var downloads = AppServices.Downloads;
        var ebooks = AppServices.Ebooks;
        var record = downloads.Record(ItemId);
        CanDownload = State.MayDownload && !IsPodcast && (Item.Media.HasAudio || EbookFiles.CanRead(Item) || record is not null);
        long bytes;
        if (DownloadsEbook && record is null)
        {
            IsDownloaded = ebooks.IsSaved(ItemId);
            IsDownloading = ebooks.IsSaving(ItemId);
            DownloadPercent = 0;
            bytes = ebooks.Saved.FirstOrDefault(e => e.ItemId == ItemId)?.Bytes ?? 0;
            DownloadError = null;
        }
        else
        {
            IsDownloaded = record?.IsComplete == true;
            IsDownloading = record?.State == DownloadState.Downloading;
            DownloadPercent = (downloads.Progress(ItemId) ?? 0) * 100;
            bytes = record?.Bytes ?? 0;
            DownloadError = record?.State == DownloadState.Failed ? record.ErrorMessage ?? "The download failed." : null;
        }
        var failed = DownloadError is not null;
        DownloadLabel = IsDownloaded ? "Downloaded"
            : IsDownloading ? (downloads.IsWaiting(ItemId) ? (Preferences.DownloadsHeld ? "Waiting for unmetered connection" : "Waiting for server") : DownloadPercent > 0 ? $"Downloading {DownloadPercent:0}%" : "Downloading…")
            : failed ? "Retry Download"
            : "Download";
        DownloadGlyph = IsDownloaded ? "\uE73E" : IsDownloading ? "\uE711" : failed ? "\uE72C" : "\uE896";
        DownloadToolTip = IsDownloaded ? "Downloaded"
            : IsDownloading ? "Cancel Download"
            : DownloadsEbook ? "Download the e-book"
            : "Download";
        RemoveLabel = bytes > 0 ? $"Remove Download ({TextFormat.FileSize(bytes)})" : "Remove Download";
    }

    [RelayCommand]
    private async Task DownloadAsync()
    {
        try
        {
            if (IsDownloading) await DownloadActions.RemoveAsync(ItemId);
            else if (AppServices.Downloads.Record(ItemId) is { State: DownloadState.Failed }) AppServices.Downloads.Retry(ItemId);
            else if (!IsDownloaded)
            {
                IsDownloading = true;
                DownloadLabel = "Downloading…";
                await DownloadActions.StartAsync(ItemId);
            }
        }
        catch (Exception e)
        {
            Log.Error("Couldn't download", e);
            DownloadError = ApiException.Describe(e);
        }
        finally
        {
            ShowDownloadState();
        }
    }

    public async Task RemoveDownloadAsync()
    {
        try
        {
            await DownloadActions.RemoveAsync(ItemId);
        }
        catch (Exception e)
        {
            Log.Error("Couldn't remove the download", e);
        }
        ShowDownloadState();
    }

    [ObservableProperty] public partial bool CanPlay { get; private set; }

    [ObservableProperty] public partial bool CanRead { get; private set; }
    [ObservableProperty] public partial string ReadLabel { get; private set; } = "Read";
    public bool ReadIsMain => CanRead && !CanPlay;
    public bool ReadIsSecondary => CanRead && CanPlay;

    private void ShowReadState()
    {
        var read = State.EbookStart(ItemId)?.Progress ?? State.Progress(ItemId)?.EbookProgress ?? 0;
        ReadLabel = read > 0 ? $"Continue Reading · {read:P0}" : $"Read {Item.Media.EbookKind?.ToUpperInvariant()}";
        OnPropertyChanged(nameof(ReadIsMain));
        OnPropertyChanged(nameof(ReadIsSecondary));
    }

    [RelayCommand]
    private void Read() => Navigation.OpenReader(Item);
    [ObservableProperty] public partial string PlayLabel { get; private set; } = "Play";
    [ObservableProperty] public partial string PlayGlyph { get; private set; } = "\uE768";
    [ObservableProperty] public partial bool IsStarting { get; private set; }

    private void OnPlayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Player.IsPlaying) or nameof(Player.Current) or nameof(Player.IsLoading)) ShowPlayState();
    }

    private void ShowPlayState()
    {
        var isThis = Player.IsCurrent(ItemId);
        var progress = State.Progress(ItemId);
        PlayLabel = isThis && Player.IsPlaying ? "Pause"
            : isThis || progress is { CurrentTime: > 0, IsFinished: false } ? "Resume"
            : "Play";
        PlayGlyph = isThis && Player.IsPlaying ? "\uE769" : "\uE768";
        IsStarting = Player.IsLoading;
    }

    [RelayCommand]
    private async Task PlayAsync()
    {
        if (Player.IsCurrent(ItemId) && Player.IsPlaying) Player.Pause();
        else await Player.PlayAsync(ItemId);
    }

    public Task PlayFromAsync(double seconds) => Player.PlayAsync(ItemId, null, seconds);

    public Task PlayEpisodeAsync(string episodeId) => Player.PlayAsync(ItemId, episodeId);

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Show(await AppServices.Api.ItemAsync(ItemId));
            Error = null;
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't load item {ItemId}", e);
            Error = ApiException.Describe(e);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task ToggleFinishedAsync()
    {
        IsWorking = true;
        ActionError = null;
        try
        {
            await State.SetFinishedAsync(ItemId, null, !IsFinished);
        }
        catch (Exception e)
        {
            Log.Error("Couldn't change finished", e);
            ActionError = ApiException.Describe(e);
        }
        finally
        {
            IsWorking = false;
        }
    }

    private void Show(LibraryItem item)
    {
        Item = item;
        var meta = item.Media.Metadata;
        IsPodcast = item.IsPodcast;
        Title = item.Title;
        Subtitle = meta.Subtitle ?? "";

        Authors.Clear();
        foreach (var author in meta.Authors) Authors.Add(author);
        PlainAuthor = meta.Authors.Count == 0 ? item.Author ?? "" : "";

        var narrators = meta.Narrators.Count > 0 ? string.Join(", ", meta.Narrators) : meta.NarratorName;
        Narrators = string.IsNullOrWhiteSpace(narrators) ? "" : $"Narrated by {narrators}";

        Series.Clear();
        foreach (var s in meta.Series) Series.Add(s);
        PlainSeries = meta.Series.Count == 0 ? meta.SeriesName ?? "" : "";

        Meta = TextFormat.Dot(
            TextFormat.ShortDuration(item.Media.Duration ?? 0),
            meta.PublishedYear,
            item.Media.EbookKind is { } ebook ? (item.Media.HasAudio ? $"Audiobook + {ebook.ToUpperInvariant()}" : ebook.ToUpperInvariant()) : null,
            meta.Abridged == true ? "Abridged" : null,
            meta.Explicit == true ? "Explicit" : null);
        Description = TextFormat.StripHtml(meta.Description);
        CanPlay = (item.Media.HasAudio || AppServices.Downloads.IsDownloaded(item.Id)) && !item.IsPodcast;
        CanRead = EbookFiles.CanRead(item) && !item.IsPodcast;
        if (AppServices.Downloads is not null) ShowDownloadState();

        ShowBookmarks();
        Chapters.Clear();
        var number = 0;
        foreach (var c in item.Media.Chapters.OrderBy(c => c.Start))
            Chapters.Add(new ChapterRow(++number, c.Title, TextFormat.StartAndLength(c.Start, c.Length),
                $"Chapter {number}: {c.Title}, starts at {TextFormat.Spoken(c.Start)}, length {TextFormat.Spoken(c.Length)}", c.Start));
        OnPropertyChanged(nameof(ChaptersHeading));

        Episodes.Clear();
        foreach (var e in item.Media.Episodes.OrderByDescending(e => e.PublishedAt ?? 0))
            Episodes.Add(EpisodeRowFor(item, e));
        OnPropertyChanged(nameof(EpisodesHeading));

        Details.Clear();
        void Add(string label, string? value) { if (!string.IsNullOrWhiteSpace(value)) Details.Add(new DetailLine(label, value)); }
        Add("Genres", string.Join(", ", meta.Genres));
        Add("Published", meta.PublishedYear);
        Add("Publisher", meta.Publisher);
        Add("Language", meta.Language);
        Add("ISBN", meta.Isbn);
        Add("ASIN", meta.Asin);
        if (item.Media.Tags.Count > 0) Add("Tags", string.Join(", ", item.Media.Tags));

        ShowProgressState();
    }

    private EpisodeRow EpisodeRowFor(LibraryItem item, PodcastEpisode e)
    {
        var progress = State.Progress(item.Id, e.Id);
        var date = e.PublishedAt is { } ms
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms).LocalDateTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture)
            : "";
        var status = progress?.IsFinished == true ? "Played"
            : progress is { CurrentTime: > 0 } && e.TotalDuration is { } d ? $"{TextFormat.ShortDuration(Math.Max(0, d - progress.CurrentTime))} left"
            : TextFormat.ShortDuration(e.TotalDuration ?? 0);
        return new EpisodeRow(e.Id, date, e.DisplayTitle, status, progress?.IsFinished == true);
    }

    private void ShowProgressState()
    {
        ShowPlayState();
        if (CanRead) ShowReadState();
        var progress = State.Progress(ItemId);
        IsFinished = progress?.IsFinished == true;
        OnPropertyChanged(nameof(FinishLabel));
        var duration = Item.Media.Duration ?? 0;
        var fraction = Math.Max(progress?.Progress ?? 0, progress?.EbookProgress ?? 0);
        ShowProgress = !IsFinished && fraction > 0;
        ProgressPercent = Math.Clamp(fraction, 0, 1) * 100;
        ProgressText = IsFinished
            ? "Finished"
            : progress is { CurrentTime: > 0 } && duration > 0
                ? $"{TextFormat.ShortDuration(Math.Max(0, duration - progress.CurrentTime))} left · {fraction:P0}"
                : fraction > 0 ? $"{fraction:P0} read" : "";
        if (IsPodcast && Item.Media.Episodes.Count > 0)
        {
            var rows = Item.Media.Episodes.OrderByDescending(e => e.PublishedAt ?? 0).Select(e => EpisodeRowFor(Item, e)).ToList();
            Episodes.Clear();
            foreach (var row in rows) Episodes.Add(row);
        }
    }
}
