using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;

namespace ExLibris.App.ViewModels;

/// <summary>Home: the server's shelves for the chosen library. Mirrors HomeView.swift.</summary>
public sealed partial class HomeViewModel : ObservableObject
{
    private AppState State => AppServices.State;
    private int _loadNumber;
    private string? _libraryId;

    public ObservableCollection<HomeShelf> Shelves { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowSpinner), nameof(ShowEmpty))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(EmptyTitle), nameof(EmptyMessage))]
    public partial string? Error { get; private set; }

    public string Title => State.SelectedLibrary?.Name ?? "Home";

    /// <summary>Still connecting with nothing to show yet.</summary>
    public bool ShowSpinner => Shelves.Count == 0 && IsLoading;
    public bool ShowEmpty => Shelves.Count == 0 && !IsLoading && State.SelectedLibrary is not null;
    public string EmptyTitle => Error is null ? "Nothing here yet" : "Couldn't load your library";
    public string EmptyMessage => Error ?? "Start listening to something from your library.";

    public void Attach()
    {
        State.PropertyChanged += OnStateChanged;
        State.ConnectionRestored += OnConnectionRestored;
        _ = LoadAsync();
    }

    public void Detach()
    {
        State.PropertyChanged -= OnStateChanged;
        State.ConnectionRestored -= OnConnectionRestored;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.SelectedLibrary)) return;
        OnPropertyChanged(nameof(Title));
        if (State.SelectedLibrary?.Id == _libraryId) return;
        Shelves.Clear();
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
        if (Shelves.Count == 0 && AppServices.Api.CachedPersonalized(library.Id) is { } saved) SetShelves(saved);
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
            if (number == _loadNumber && Shelves.Count == 0) Error = ApiException.Describe(e);
        }
        finally
        {
            if (number == _loadNumber) IsLoading = false;
        }
    }

    private void SetShelves(IEnumerable<HomeShelf> shelves)
    {
        Shelves.Clear();
        foreach (var shelf in shelves.Where(s => s.Items.Count > 0)) Shelves.Add(shelf);
        OnPropertyChanged(nameof(ShowSpinner));
        OnPropertyChanged(nameof(ShowEmpty));
    }
}
