using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;

namespace ExLibris.App.ViewModels;

/// <summary>
/// Home: the server's shelves for the chosen library, with a Downloaded row first whenever the server
/// can't be reached or has nothing to show. Mirrors HomeView.swift.
/// </summary>
public sealed partial class HomeViewModel : ObservableObject
{
    private AppState State => AppServices.State;
    private int _loadNumber;
    private string? _libraryId;
    /// <summary>The server's shelves; <see cref="Shelves"/> may add the Downloaded row in front.</summary>
    private List<HomeShelf> _serverShelves = [];
    private string _downloadedSignature = "";

    public ObservableCollection<HomeShelf> Shelves { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowSpinner), nameof(ShowEmpty))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(EmptyTitle), nameof(EmptyMessage))]
    public partial string? Error { get; private set; }

    public string Title => State.SelectedLibrary?.Name ?? "Home";

    /// <summary>Still connecting with nothing to show yet.</summary>
    public bool ShowSpinner => Shelves.Count == 0 && IsLoading;
    public bool ShowEmpty => Shelves.Count == 0 && !IsLoading && State.SelectedLibrary is not null && State.IsOnline;
    public string EmptyTitle => Error is null ? "Nothing here yet" : "Couldn't load your library";
    public string EmptyMessage => Error ?? "Start listening to something from your library.";

    public void Attach()
    {
        State.PropertyChanged += OnStateChanged;
        State.ConnectionRestored += OnConnectionRestored;
        State.LiveRefresh += OnLiveRefresh;
        AppServices.Downloads.Changed += OnDownloadsChanged;
        AppServices.Ebooks.Changed += OnDownloadsChanged;
        ShowShelves();
        _ = LoadAsync();
    }

    public void Detach()
    {
        State.PropertyChanged -= OnStateChanged;
        State.ConnectionRestored -= OnConnectionRestored;
        State.LiveRefresh -= OnLiveRefresh;
        AppServices.Downloads.Changed -= OnDownloadsChanged;
        AppServices.Ebooks.Changed -= OnDownloadsChanged;
    }

    /// <summary>Progress or books changed on the server: Continue Listening and the rest may differ.</summary>
    private void OnLiveRefresh(LiveTargets targets)
    {
        if ((targets & (LiveTargets.Home | LiveTargets.Library)) != 0) _ = LoadAsync();
    }

    /// <summary>Only a download finishing or going matters here, not one moving along.</summary>
    private void OnDownloadsChanged()
    {
        if (DownloadedSignature() != _downloadedSignature) ShowShelves();
    }

    private static string DownloadedSignature() =>
        string.Join(",", AppServices.Downloads.Completed.Select(r => r.Key).Concat(AppServices.Ebooks.Saved.Select(e => e.ItemId)));

    /// <summary>Downloaded books and saved e-books (a book saved both ways shows once).</summary>
    private static List<LibraryItem> DownloadedItems()
    {
        var downloads = AppServices.Downloads;
        var items = downloads.Completed.Where(r => r.EpisodeId is null).Select(DownloadActions.ToItem).ToList();
        items.AddRange(AppServices.Ebooks.Saved.Where(e => !downloads.HasAnyDownload(e.ItemId)).Select(DownloadActions.ToItem));
        return items;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.IsOnline))
        {
            ShowShelves();
            OnPropertyChanged(nameof(ShowEmpty));
        }
        if (e.PropertyName != nameof(AppState.SelectedLibrary)) return;
        OnPropertyChanged(nameof(Title));
        if (State.SelectedLibrary?.Id == _libraryId) return;
        _serverShelves = [];
        ShowShelves();
        _ = LoadAsync();
    }

    private void OnConnectionRestored() => _ = LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (State.SelectedLibrary is not { } library) return;
        var number = ++_loadNumber;
        _libraryId = library.Id;
        // Show the shelves from last time straight away; the server's answer replaces them.
        if (_serverShelves.Count == 0 && AppServices.Api.CachedPersonalized(library.Id) is { } saved) SetShelves(saved);
        IsLoading = true;
        try
        {
            var shelves = await AppServices.Api.PersonalizedAsync(library.Id);
            if (number != _loadNumber) return; // a newer load (another library) took over
            SetShelves(shelves);
            Error = null;
        }
        catch (Exception e)
        {
            Log.Error("Couldn't load Home", e);
            if (number == _loadNumber && _serverShelves.Count == 0) Error = ApiException.Describe(e);
        }
        finally
        {
            if (number == _loadNumber) IsLoading = false;
        }
    }

    private void SetShelves(IEnumerable<HomeShelf> shelves)
    {
        _serverShelves = [.. shelves.Where(s => s.Items.Count > 0)];
        ShowShelves();
    }

    private void ShowShelves()
    {
        _downloadedSignature = DownloadedSignature();
        Shelves.Clear();
        // Downloads come first whenever the server's shelves aren't here: offline, still
        // connecting, or the server failing. They always play.
        if (!State.IsOnline || _serverShelves.Count == 0)
        {
            var downloaded = DownloadedItems();
            if (downloaded.Count > 0) Shelves.Add(new HomeShelf { Id = "downloaded", Label = "Downloaded", Type = "book", Items = downloaded });
        }
        foreach (var shelf in _serverShelves) Shelves.Add(shelf);
        OnPropertyChanged(nameof(ShowSpinner));
        OnPropertyChanged(nameof(ShowEmpty));
    }
}
