using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;

namespace ExLibris.App.ViewModels;

public sealed record StatTile(string Title, string Value)
{
    public string Spoken => $"{Title}: {Value}";
}

public sealed record StatsBookRow(string Id, string Title, string? Author, string Time)
{
    public string Spoken => Helpers.Accessible.Join(Title, Author, Time + " listened");
}

public sealed partial class StatsViewModel : ObservableObject
{
    private static ListeningStats? _saved;
    private int _loadNumber;

    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<StatsBookRow> Books { get; } = [];

    [ObservableProperty] public partial List<StatsDay> Days { get; private set; } = [];
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool HasStats { get; private set; }
    [ObservableProperty] public partial string? Error { get; private set; }
    [ObservableProperty] public partial string? OpenError { get; private set; }

    public bool ShowSpinner => IsLoading && !HasStats;
    public bool ShowError => Error is not null && !HasStats;
    public bool HasBooks => Books.Count > 0;

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowSpinner));
    partial void OnHasStatsChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowSpinner));
        OnPropertyChanged(nameof(ShowError));
    }
    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(ShowError));

    public void Attach()
    {
        AppServices.State.ConnectionRestored += OnConnectionRestored;
        if (_saved is { } saved && !HasStats) Show(saved);
        _ = LoadAsync();
    }

    public void Detach() => AppServices.State.ConnectionRestored -= OnConnectionRestored;

    private void OnConnectionRestored() => _ = LoadAsync();

    [RelayCommand]
    public async Task LoadAsync()
    {
        var number = ++_loadNumber;
        IsLoading = true;
        try
        {
            var stats = await AppServices.Api.ListeningStatsAsync();
            if (number != _loadNumber) return;
            _saved = stats;
            Error = null;
            Show(stats);
        }
        catch (Exception e)
        {
            Log.Error("Couldn't load listening stats", e);
            if (number == _loadNumber) Error = ApiException.Describe(e);
        }
        finally
        {
            if (number == _loadNumber) IsLoading = false;
        }
    }

    private void Show(ListeningStats stats)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var streak = stats.Streak(today);
        Tiles.Clear();
        Tiles.Add(new("Today", ListeningStats.Duration(stats.Today)));
        Tiles.Add(new("Last 7 Days", ListeningStats.Duration(stats.LastDays(today, 7).Sum(d => d.Seconds))));
        Tiles.Add(new("All Time", ListeningStats.Duration(stats.TotalTime)));
        Tiles.Add(new("Streak", streak == 1 ? "1 day" : $"{streak} days"));

        Days = stats.LastDays(today, 30);

        Books.Clear();
        foreach (var book in stats.MostListened())
            Books.Add(new(book.Id, book.Title, book.Author, ListeningStats.Duration(book.TimeListening)));
        OnPropertyChanged(nameof(HasBooks));
        HasStats = true;
    }

    public async Task OpenAsync(StatsBookRow row)
    {
        OpenError = null;
        try
        {
            Navigation.OpenItem(await AppServices.Api.ItemAsync(row.Id));
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't open {row.Id} from the stats", e);
            if (AppServices.Downloads.Record(row.Id) is { } record) Navigation.OpenItem(DownloadActions.ToItem(record));
            else OpenError = $"Couldn't open “{row.Title}”: {ApiException.Describe(e)}";
        }
    }
}
