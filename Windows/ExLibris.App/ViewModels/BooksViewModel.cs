using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Browse;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;

namespace ExLibris.App.ViewModels;

/// <summary>
/// Every book (or podcast) in the library: paged in as you scroll, searched on the server, or
/// filtered on this PC. Mirrors BooksGrid and LibraryView in LibraryView.swift.
/// </summary>
public sealed partial class BooksViewModel : ObservableObject
{
    private const int PageSize = 50;
    private AppState State => AppServices.State;

    private string? _libraryId;
    private readonly List<LibraryItem> _paged = [];
    private int _total = -1;
    private int _nextPage;
    private int _generation; // bumped on every reset, so answers for an old list are dropped
    private List<LibraryItem>? _searchResults;
    private CancellationTokenSource? _searchCancel;
    /// <summary>The whole library, for filtering and the genre and narrator lists.</summary>
    private List<LibraryItem> _all = [];
    private Task? _allLoading;

    public BooksViewModel()
    {
        Sort = BookSorts.Parse(AppServices.Settings.GetString(SettingKeys.LibrarySort));
    }

    /// <summary>What's on screen.</summary>
    public ObservableCollection<LibraryItem> Items { get; } = [];

    [ObservableProperty] public partial BookSort Sort { get; set; }
    [ObservableProperty] public partial string Query { get; set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsFiltering))]
    public partial BookFilter Filter { get; set; } = new();
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowSpinner))]
    public partial bool IsLoading { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(EmptyTitle), nameof(EmptyMessage))]
    public partial string? Error { get; private set; }
    [ObservableProperty] public partial string CountText { get; private set; } = "";

    public bool IsFiltering => Filter.IsActive;
    public bool IsSearching => !string.IsNullOrWhiteSpace(Query);
    public bool IsPodcastLibrary => State.SelectedLibrary?.IsPodcastLibrary == true;
    public string Title => State.SelectedLibrary?.Name ?? "Library";
    public string SearchPrompt => IsPodcastLibrary ? "Search podcasts" : "Search titles, authors, series";
    public string Noun => IsPodcastLibrary ? "podcast" : "book";

    public bool ShowSpinner => IsLoading && Items.Count == 0;
    public bool ShowEmpty => Items.Count == 0 && !IsLoading && State.SelectedLibrary is not null;
    public string EmptyTitle =>
        Error is not null ? "Couldn't load the library"
        : IsSearching ? "No results"
        : IsFiltering ? $"No matching {Noun}s"
        : $"No {Noun}s yet";
    public string EmptyMessage =>
        Error ?? (IsSearching ? $"Nothing matches “{Query.Trim()}”."
            : IsFiltering ? (_allLoading is { IsCompleted: false } ? "The library is still loading." : "Nothing in this library matches these filters.")
            : "This library is empty.");

    public IReadOnlyList<string> Genres => BookFilter.Options(_all, BookFilter.Genres);
    public IReadOnlyList<string> Narrators => BookFilter.Options(_all, BookFilter.Narrators);

    public void Attach()
    {
        State.PropertyChanged += OnStateChanged;
        State.LiveRefresh += OnLiveRefresh;
        if (State.SelectedLibrary?.Id != _libraryId) _ = ResetAsync();
        else if (_libraryVersion != State.LibraryVersion) _ = RefreshLibraryAsync();
    }

    public void Detach()
    {
        State.PropertyChanged -= OnStateChanged;
        State.LiveRefresh -= OnLiveRefresh;
    }

    /// <summary>The library's books as of this live-change count.</summary>
    private int _libraryVersion;

    private void OnLiveRefresh(LiveTargets targets)
    {
        if (targets.HasFlag(LiveTargets.Library) && _libraryId is not null) _ = RefreshLibraryAsync();
    }

    /// <summary>Books were added or removed on the server: load the list again, and the filter data.</summary>
    private async Task RefreshLibraryAsync()
    {
        _all = [];
        _allLoading = null;
        await ReloadAsync();
        if (!IsPodcastLibrary) _ = EnsureAllItemsAsync();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.SelectedLibrary) || State.SelectedLibrary?.Id == _libraryId) return;
        Query = "";
        Filter = new BookFilter();
        _ = ResetAsync();
    }

    partial void OnSortChanged(BookSort value)
    {
        AppServices.Settings.Set(SettingKeys.LibrarySort, value.ToString());
        if (_libraryId is not null) _ = ReloadAsync();
    }

    partial void OnFilterChanged(BookFilter value)
    {
        if (value.IsActive) _ = EnsureAllItemsAsync();
        Show();
    }

    partial void OnQueryChanged(string value) => _ = SearchAsync();

    /// <summary>A different library: forget everything about the last one.</summary>
    private async Task ResetAsync()
    {
        _libraryId = State.SelectedLibrary?.Id;
        _all = [];
        _allLoading = null;
        foreach (var name in new[] { nameof(Title), nameof(IsPodcastLibrary), nameof(SearchPrompt) }) OnPropertyChanged(name);
        await ReloadAsync();
        // Loaded in the background, so the filter menu has genres and narrators to offer.
        if (!IsPodcastLibrary) _ = EnsureAllItemsAsync();
    }

    [RelayCommand]
    public async Task ReloadAsync()
    {
        _generation++;
        _libraryVersion = State.LibraryVersion;
        _paged.Clear();
        _total = -1;
        _nextPage = 0;
        Error = null;
        Show();
        if (IsFiltering) { _allLoading = null; await EnsureAllItemsAsync(); }
        if (IsSearching) await SearchAsync();
        await LoadMoreAsync();
    }

    /// <summary>The next page of the library, when browsing and scrolled near the end.</summary>
    public async Task LoadMoreAsync()
    {
        if (_libraryId is not { } libraryId || IsLoading || (_total >= 0 && _paged.Count >= _total)) return;
        var generation = _generation;
        IsLoading = true;
        try
        {
            var page = await AppServices.Api.ItemsAsync(libraryId, _nextPage, PageSize, Sort.Key(), Sort.Descending());
            if (generation != _generation) return;
            _paged.AddRange(page.Results);
            _total = page.Results.Count == 0 ? _paged.Count : page.Total; // an empty page means the end
            _nextPage++;
            Error = null;
            if (!IsSearching && !IsFiltering)
                foreach (var item in page.Results) Items.Add(item);
        }
        catch (Exception e)
        {
            Log.Error("Couldn't load a page of the library", e);
            if (generation == _generation) Error = ApiException.Describe(e);
        }
        finally
        {
            IsLoading = false;
            if (generation != _generation) _ = LoadMoreAsync(); // the list was reset while this page loaded
            NotifyEmpty();
        }
    }

    private async Task SearchAsync()
    {
        _searchCancel?.Cancel();
        var q = Query.Trim();
        if (q.Length == 0 || _libraryId is not { } libraryId)
        {
            _searchResults = null;
            Show();
            return;
        }
        var cancel = _searchCancel = new CancellationTokenSource();
        try
        {
            await Task.Delay(350, cancel.Token); // wait until typing pauses
            var results = await AppServices.Api.SearchAsync(libraryId, q, cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _searchResults = results;
            Error = null;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Log.Error("Search failed", e);
            _searchResults = [];
            Error = ApiException.Describe(e);
        }
        Show();
    }

    private Task EnsureAllItemsAsync()
    {
        if (_libraryId is not { } libraryId || IsPodcastLibrary) return Task.CompletedTask;
        return _allLoading ??= LoadAllAsync(libraryId);
    }

    private async Task LoadAllAsync(string libraryId)
    {
        try
        {
            var all = await AppServices.Api.AllItemsAsync(libraryId);
            if (libraryId != _libraryId) return;
            _all = all;
            OnPropertyChanged(nameof(Genres));
            OnPropertyChanged(nameof(Narrators));
            if (IsFiltering) Show();
        }
        catch (Exception e)
        {
            Log.Error("Couldn't load the whole library for filtering", e);
            _allLoading = null; // try again next time
        }
    }

    /// <summary>Puts the right list on screen for the current search, filter and sort.</summary>
    private void Show()
    {
        IEnumerable<LibraryItem> shown;
        if (IsSearching) shown = _searchResults ?? [];
        else if (IsFiltering) shown = Sort.Sorted(_all);
        else shown = _paged;
        if (IsFiltering) shown = shown.Where(i => Filter.Matches(i, id => State.Progress(id)));

        Items.Clear();
        foreach (var item in shown) Items.Add(item);
        CountText = IsFiltering ? (Items.Count == 1 ? $"1 {Noun}" : $"{Items.Count} {Noun}s") : "";
        NotifyEmpty();
        // Browsing a short first page that doesn't fill the window: keep going.
        if (!IsSearching && !IsFiltering && _paged.Count == 0) _ = LoadMoreAsync();
    }

    private void NotifyEmpty()
    {
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowSpinner));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyMessage));
    }
}
