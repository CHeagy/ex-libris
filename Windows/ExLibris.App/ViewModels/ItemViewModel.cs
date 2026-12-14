using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Text;

namespace ExLibris.App.ViewModels;

/// <summary>A row in the book page's details: "Publisher", "Tor".</summary>
public sealed record DetailLine(string Label, string Value);

/// <summary>A chapter as listed on the book page.</summary>
public sealed record ChapterRow(int Number, string Title, string Start, string Length, double Seconds);

/// <summary>An episode as listed on a podcast's page.</summary>
public sealed record EpisodeRow(string Id, string Date, string Title, string Status, bool Finished);

/// <summary>
/// One book (or podcast): everything ItemDetailView.swift shows. Opens at once with what the list
/// already knew, then fills in from the full copy (chapters, authors and series with links).
/// </summary>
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
    /// <summary>Set when the full copy couldn't be loaded; the page still shows what it has.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasActionError))]
    public partial string? ActionError { get; private set; }
    [ObservableProperty] public partial bool IsWorking { get; private set; }

    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string Subtitle { get; private set; } = "";
    [ObservableProperty] public partial string Narrators { get; private set; } = "";
    /// <summary>"12h 5m · 2020 · Unabridged".</summary>
    [ObservableProperty] public partial string Meta { get; private set; } = "";
    [ObservableProperty] public partial string Description { get; private set; } = "";
    [ObservableProperty] public partial bool IsPodcast { get; private set; }

    // How far you've got.
    [ObservableProperty] public partial bool IsFinished { get; private set; }
    [ObservableProperty] public partial double ProgressPercent { get; private set; }
    [ObservableProperty] public partial bool ShowProgress { get; private set; }
    [ObservableProperty] public partial string ProgressText { get; private set; } = "";

    public ObservableCollection<AuthorRef> Authors { get; } = [];
    /// <summary>The author's name when the server gave no ids to link to.</summary>
    [ObservableProperty] public partial string PlainAuthor { get; private set; } = "";
    public ObservableCollection<SeriesRef> Series { get; } = [];
    [ObservableProperty] public partial string PlainSeries { get; private set; } = "";
    public ObservableCollection<ChapterRow> Chapters { get; } = [];
    public ObservableCollection<EpisodeRow> Episodes { get; } = [];
    public ObservableCollection<DetailLine> Details { get; } = [];

    public bool HasError => Error is not null;
    public bool HasActionError => ActionError is not null;
    public string FinishLabel => IsFinished ? "Mark as Not Finished" : "Mark as Finished";
    public string ChaptersHeading => Chapters.Count == 0 ? "" : $"Chapters ({Chapters.Count})";
    public string EpisodesHeading => Episodes.Count == 0 ? "" : $"Episodes ({Episodes.Count})";

    public void Attach()
    {
        State.ProgressChanged += ShowProgressState;
        Player.PropertyChanged += OnPlayerChanged;
        ShowPlayState();
    }

    public void Detach()
    {
        State.ProgressChanged -= ShowProgressState;
        Player.PropertyChanged -= OnPlayerChanged;
    }

    // ---- Playing ----

    [ObservableProperty] public partial bool CanPlay { get; private set; }
    [ObservableProperty] public partial string PlayLabel { get; private set; } = "Play";
    [ObservableProperty] public partial string PlayGlyph { get; private set; } = "\uE768";
    /// <summary>A book is being opened in the player.</summary>
    [ObservableProperty] public partial bool IsStarting { get; private set; }

    private void OnPlayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Player.IsPlaying) or nameof(Player.Current) or nameof(Player.IsLoading)) ShowPlayState();
    }

    /// <summary>Play, Resume, or Pause when this book is the one playing.</summary>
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

    /// <summary>A chapter clicked: play from its start.</summary>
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
        CanPlay = item.Media.HasAudio && !item.IsPodcast;

        Chapters.Clear();
        var number = 0;
        foreach (var c in item.Media.Chapters.OrderBy(c => c.Start))
            Chapters.Add(new ChapterRow(++number, c.Title, TextFormat.Clock(c.Start), TextFormat.ShortDuration(c.Length), c.Start));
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

    /// <summary>The progress bar, time left and the Mark as Finished label.</summary>
    private void ShowProgressState()
    {
        ShowPlayState();
        var progress = State.Progress(ItemId);
        IsFinished = progress?.IsFinished == true;
        OnPropertyChanged(nameof(FinishLabel));
        var duration = Item.Media.Duration ?? 0;
        // A book you're reading rather than listening to shows how far you've read.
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
