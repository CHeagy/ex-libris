using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Browse;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Text;

namespace ExLibris.App.ViewModels;

/// <summary>One row on a series, collection or playlist page.</summary>
public sealed class RowItem
{
    public PlaylistEntry Entry { get; init; } = null!;
    /// <summary>Place in the list, or 0 for none.</summary>
    public int Number { get; init; }
    /// <summary>A line above the title, such as "Book 2".</summary>
    public string? Label { get; init; }
}

/// <summary>What every detail page has: loading, an error, a name, a line of counts and some rows.</summary>
public abstract partial class DetailViewModel : ObservableObject
{
    private bool _loaded;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowSpinner), nameof(ShowError))]
    public partial bool IsLoading { get; protected set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowError))]
    public partial string? Error { get; protected set; }
    [ObservableProperty] public partial string Name { get; protected set; } = "";
    [ObservableProperty] public partial string Meta { get; protected set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDescription))]
    public partial string Description { get; protected set; } = "";
    [ObservableProperty] public partial IEnumerable<string> ArtIds { get; protected set; } = [];

    public ObservableCollection<RowItem> Rows { get; } = [];
    public bool HasDescription => Description.Length > 0;
    public bool ShowSpinner => IsLoading && !_loaded;
    public bool ShowError => Error is not null && !_loaded;

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            await FetchAsync();
            _loaded = true;
            Error = null;
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't load {GetType().Name}", e);
            Error = ApiException.Describe(e);
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(ShowSpinner));
            OnPropertyChanged(nameof(ShowError));
        }
    }

    protected abstract Task FetchAsync();

    /// <summary>Which live changes make this page out of date.</summary>
    protected virtual LiveTargets ReloadOn => LiveTargets.Library;

    public void Attach() => AppServices.State.LiveRefresh += OnLiveRefresh;
    public void Detach() => AppServices.State.LiveRefresh -= OnLiveRefresh;

    private void OnLiveRefresh(LiveTargets targets)
    {
        if ((targets & ReloadOn) != 0 && !IsLoading) _ = LoadAsync();
    }

    protected void SetRows(IEnumerable<RowItem> rows)
    {
        Rows.Clear();
        foreach (var row in rows) Rows.Add(row);
    }
}

/// <summary>The books of a series, in reading order. Like SeriesView.swift.</summary>
public sealed class SeriesDetailViewModel(SeriesTarget target) : DetailViewModel
{
    protected override async Task FetchAsync()
    {
        Name = target.Name;
        var books = await AppServices.Api.SeriesBooksAsync(target.LibraryId, target.Id);
        if (books.SelectMany(b => b.Media.Metadata.Series).FirstOrDefault(s => s.Id == target.Id) is { } series)
            Name = series.Name;
        ArtIds = books.Select(b => b.Id).ToList();
        var finished = books.Count(b => AppServices.State.Progress(b.Id)?.IsFinished == true);
        Meta = TextFormat.Dot(TextFormat.Count(books.Count, "book"),
                              finished > 0 ? $"{finished} finished" : null,
                              TextFormat.ShortDuration(books.Sum(b => b.Media.Duration ?? 0)));
        SetRows(books.Select(b =>
        {
            var sequence = b.Media.Metadata.Series.FirstOrDefault(s => s.Id == target.Id)?.Sequence;
            return new RowItem { Entry = PlaylistEntry.For(b), Label = string.IsNullOrEmpty(sequence) ? null : $"Book {sequence}" };
        }));
    }
}

/// <summary>A collection or a playlist: its items in order. Like CollectionView and PlaylistView.</summary>
public sealed class ListDetailViewModel(ListTarget target) : DetailViewModel
{
    protected override LiveTargets ReloadOn => LiveTargets.Lists;

    public bool IsPlaylist => target.IsPlaylist;

    protected override async Task FetchAsync()
    {
        Name = target.Name;
        if (target.IsPlaylist)
        {
            var playlist = await AppServices.Api.PlaylistAsync(target.Id);
            Show(playlist.Name, playlist.Description, playlist.Items, "item", playlist.TotalDuration);
        }
        else
        {
            var collection = await AppServices.Api.CollectionAsync(target.Id);
            Show(collection.Name, collection.Description, collection.Books.Select(PlaylistEntry.For).ToList(), "book", collection.TotalDuration);
        }
    }

    private void Show(string name, string? description, List<PlaylistEntry> entries, string noun, double duration)
    {
        Name = name;
        Description = TextFormat.StripHtml(description);
        ArtIds = entries.Select(e => e.LibraryItemId).ToList();
        Meta = TextFormat.Dot(IsPlaylist ? "Playlist" : "Collection", TextFormat.Count(entries.Count, noun), TextFormat.ShortDuration(duration));
        SetRows(entries.Select((e, i) => new RowItem { Entry = e, Number = i + 1 }));
    }
}

/// <summary>An author: photo, bio and books. Like AuthorView.swift.</summary>
public sealed partial class AuthorDetailViewModel(string authorId) : DetailViewModel
{
    public string AuthorId => authorId;
    [ObservableProperty] public partial bool HasImage { get; private set; }
    public ObservableCollection<LibraryItem> Books { get; } = [];

    protected override async Task FetchAsync()
    {
        var author = await AppServices.Api.AuthorAsync(authorId);
        Name = author.Name;
        HasImage = !string.IsNullOrEmpty(author.ImagePath);
        Description = TextFormat.StripHtml(author.Description);
        var library = AppServices.State.SelectedLibrary?.Id;
        // Only this library's books, when the server says which library each is in.
        var books = author.LibraryItems.Where(b => library is null || b.LibraryId is null || b.LibraryId == library);
        var sorted = BookSort.Title.Sorted(books).ToList();
        Meta = TextFormat.Count(sorted.Count, "book");
        Books.Clear();
        foreach (var book in sorted) Books.Add(book);
    }
}
