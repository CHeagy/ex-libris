using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Text;

namespace ExLibris.App.ViewModels;

/// <summary>
/// A whole list for the chosen library (series, authors, or collections and playlists), with the
/// loading, empty, offline and error states every browse page needs, and a name filter.
/// Mirrors BrowseState and BrowseCache in BrowseViews.swift.
/// </summary>
public abstract partial class BrowseListViewModel<T> : ObservableObject where T : class
{
    /// <summary>The last list loaded for each library, shown at once while a fresh copy loads. Memory only.</summary>
    private static readonly Dictionary<string, List<T>> Saved = [];

    protected AppState State => AppServices.State;
    private List<T> _all = [];
    private string? _libraryId;
    private int _loadNumber;

    /// <summary>What's on screen: everything whose name matches the search.</summary>
    public ObservableCollection<T> Items { get; } = [];

    [ObservableProperty] public partial string Query { get; set; } = "";
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool Loaded { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }

    public abstract string Title { get; }
    public abstract string SearchPrompt { get; }
    protected abstract string EmptyTitleText { get; }
    protected abstract string EmptyMessageText { get; }
    protected abstract string NameOf(T item);
    protected abstract Task<List<T>> FetchAsync(string libraryId);

    public bool ShowSpinner => Items.Count == 0 && IsLoading;
    public bool ShowEmpty => Items.Count == 0 && !IsLoading && (Loaded || Error is not null);
    public string EmptyTitle =>
        Error is not null ? "Couldn't load" : Query.Trim().Length > 0 ? "No results" : EmptyTitleText;
    public string EmptyMessage =>
        Error ?? (Query.Trim().Length > 0 ? $"Nothing matches “{Query.Trim()}”." : EmptyMessageText);

    public void Attach()
    {
        State.PropertyChanged += OnStateChanged;
        State.ConnectionRestored += OnConnectionRestored;
        State.LiveRefresh += OnLiveRefresh;
        if (State.SelectedLibrary?.Id != _libraryId || !Loaded || _version != State.VersionOf(ReloadOn)) _ = LoadAsync();
    }

    /// <summary>Which live changes make this list out of date.</summary>
    protected virtual LiveTargets ReloadOn => LiveTargets.Library;
    private int _version;

    private void OnLiveRefresh(LiveTargets targets)
    {
        if ((targets & ReloadOn) != 0) _ = LoadAsync();
    }

    public void Detach()
    {
        State.PropertyChanged -= OnStateChanged;
        State.ConnectionRestored -= OnConnectionRestored;
        State.LiveRefresh -= OnLiveRefresh;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.SelectedLibrary) || State.SelectedLibrary?.Id == _libraryId) return;
        Query = "";
        _ = LoadAsync();
    }

    private void OnConnectionRestored() => _ = LoadAsync();

    partial void OnQueryChanged(string value) => Show();

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (State.SelectedLibrary is not { } library) return;
        var number = ++_loadNumber;
        _version = State.VersionOf(ReloadOn);
        if (library.Id != _libraryId)
        {
            _libraryId = library.Id;
            _all = Saved.GetValueOrDefault(library.Id) ?? [];
            Loaded = _all.Count > 0;
            Error = null;
            Show();
        }
        IsLoading = true;
        try
        {
            var fresh = await FetchAsync(library.Id);
            if (number != _loadNumber) return;
            _all = fresh;
            Saved[library.Id] = fresh;
            Error = null;
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't load {Title}", e);
            if (number == _loadNumber && _all.Count == 0) Error = ApiException.Describe(e);
        }
        finally
        {
            if (number == _loadNumber)
            {
                IsLoading = false;
                Loaded = true;
                Show();
            }
        }
    }

    private void Show()
    {
        var q = Query.Trim();
        Items.Clear();
        foreach (var item in _all)
            if (q.Length == 0 || CultureInfo.CurrentCulture.CompareInfo.IndexOf(NameOf(item), q, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
                Items.Add(item);
        Shown();
        foreach (var name in new[] { nameof(ShowSpinner), nameof(ShowEmpty), nameof(EmptyTitle), nameof(EmptyMessage) })
            OnPropertyChanged(name);
    }

    /// <summary>After <see cref="Items"/> changes, for pages that show it in more than one way.</summary>
    protected virtual void Shown() { }
}

public sealed class SeriesListViewModel : BrowseListViewModel<SeriesSummary>
{
    public override string Title => "Series";
    public override string SearchPrompt => "Search series";
    protected override string EmptyTitleText => "No series";
    protected override string EmptyMessageText => "Books with series information in Audiobookshelf show up here.";
    protected override string NameOf(SeriesSummary item) => item.Name;
    protected override Task<List<SeriesSummary>> FetchAsync(string libraryId) => AppServices.Api.AllSeriesAsync(libraryId);
}

public sealed class AuthorsListViewModel : BrowseListViewModel<AuthorSummary>
{
    public override string Title => "Authors";
    public override string SearchPrompt => "Search authors";
    protected override string EmptyTitleText => "No authors";
    protected override string EmptyMessageText => "Authors appear here once the library has books.";
    protected override string NameOf(AuthorSummary item) => item.Name;
    protected override Task<List<AuthorSummary>> FetchAsync(string libraryId) => AppServices.Api.AllAuthorsAsync(libraryId);
}

/// <summary>A collection or a playlist, as a card on the Lists page.</summary>
public sealed class ListCard
{
    public string Name { get; init; } = "";
    public IReadOnlyList<string> ItemIds { get; init; } = [];
    public string CountText { get; init; } = "";
    public BookCollection? Collection { get; init; }
    public Playlist? Playlist { get; init; }

    public void Open()
    {
        if (Collection is not null) Navigation.OpenCollection(Collection);
        else if (Playlist is not null) Navigation.OpenPlaylist(Playlist);
    }
}

/// <summary>Collections (shared, made by an admin) and your own playlists.</summary>
public sealed partial class ListsViewModel : BrowseListViewModel<ListCard>
{
    public ObservableCollection<ListCard> Collections { get; } = [];
    public ObservableCollection<ListCard> Playlists { get; } = [];

    /// <summary>Headings only when there are both kinds.</summary>
    [ObservableProperty] public partial bool ShowHeadings { get; private set; }

    public override string Title => "Lists";
    protected override LiveTargets ReloadOn => LiveTargets.Lists;
    public override string SearchPrompt => "Search collections and playlists";
    protected override string EmptyTitleText => "No lists";
    protected override string EmptyMessageText => State.SelectedLibrary?.IsPodcastLibrary == true
        ? "Playlists of episodes you make in Audiobookshelf show up here."
        : "Your playlists, and collections shared with you, show up here.";
    protected override string NameOf(ListCard item) => item.Name;

    protected override async Task<List<ListCard>> FetchAsync(string libraryId)
    {
        // Podcast libraries have no collections.
        var collections = State.SelectedLibrary?.IsPodcastLibrary == true
            ? Task.FromResult(new List<BookCollection>())
            : AppServices.Api.CollectionsAsync(libraryId);
        var playlists = AppServices.Api.PlaylistsAsync(libraryId);
        await Task.WhenAll(collections, playlists);
        return
        [
            .. collections.Result.Select(c => new ListCard
            {
                Name = c.Name, Collection = c, ItemIds = c.Books.Select(b => b.Id).ToList(),
                CountText = TextFormat.Count(c.Books.Count, "book"),
            }),
            .. playlists.Result.Select(p => new ListCard
            {
                Name = p.Name, Playlist = p, ItemIds = p.Items.Select(e => e.LibraryItemId).ToList(),
                CountText = TextFormat.Count(p.Items.Count, "item"),
            }),
        ];
    }

    protected override void Shown()
    {
        Collections.Clear();
        Playlists.Clear();
        foreach (var card in Items) (card.Collection is not null ? Collections : Playlists).Add(card);
        ShowHeadings = Collections.Count > 0 && Playlists.Count > 0;
    }
}
