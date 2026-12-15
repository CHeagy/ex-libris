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

public sealed class RowItem
{
    public PlaylistEntry Entry { get; init; } = null!;
    public int Number { get; init; }
    public string? Label { get; init; }
    public ListRowActions? Actions { get; init; }
    public bool Draggable { get; init; }
}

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

public sealed partial class ListDetailViewModel(ListTarget target) : DetailViewModel
{
    private static Lists Lists => AppServices.Lists;
    private List<PlaylistEntry> _entries = [];

    protected override LiveTargets ReloadOn => LiveTargets.Lists;

    public bool IsPlaylist => target.IsPlaylist;
    public bool CanEdit => IsPlaylist || AppServices.State.MayUpdate;
    public bool CanDelete => IsPlaylist || AppServices.State.MayDelete;
    public bool CanReorder => CanEdit && Rows.Count > 1;
    public string EditLabel => IsPlaylist ? "Rename" : "Edit Details";
    public string EditAccessibleName => IsPlaylist ? "Rename playlist" : "Edit collection details";
    public string DeleteAccessibleName => IsPlaylist ? "Delete playlist" : "Delete collection";
    public string RawDescription { get; private set; } = "";

    [ObservableProperty] public partial bool HasList { get; private set; }

    public event Action<int>? Moved;
    public event Action? Gone;

    protected override async Task FetchAsync()
    {
        if (!HasList) Name = target.Name;
        string? description;
        List<PlaylistEntry> entries;
        if (target.IsPlaylist)
        {
            var playlist = await AppServices.Api.PlaylistAsync(target.Id);
            Name = playlist.Name;
            description = playlist.Description;
            entries = playlist.Items;
        }
        else
        {
            var collection = await AppServices.Api.CollectionAsync(target.Id);
            Name = collection.Name;
            description = collection.Description;
            entries = collection.Books.Select(PlaylistEntry.For).ToList();
        }
        RawDescription = description ?? "";
        Description = TextFormat.StripHtml(description);
        var same = HasList && entries.Select(e => e.Key).SequenceEqual(_entries.Select(e => e.Key));
        _entries = entries;
        if (!same) ShowRows();
        HasList = true;
    }

    private void ShowRows()
    {
        ArtIds = _entries.Select(e => e.LibraryItemId).ToList();
        Meta = TextFormat.Dot(IsPlaylist ? "Playlist" : "Collection", TextFormat.Count(_entries.Count, IsPlaylist ? "item" : "book"),
                              TextFormat.ShortDuration(_entries.Sum(e => e.Duration ?? 0)));
        var draggable = CanEdit && _entries.Count > 1;
        SetRows(_entries.Select((e, i) => new RowItem
        {
            Entry = e, Number = i + 1, Actions = CanEdit ? ActionsFor(e, i) : null, Draggable = draggable,
        }));
        OnPropertyChanged(nameof(CanReorder));
    }

    private ListRowActions ActionsFor(PlaylistEntry entry, int index) => new(
        IsPlaylist ? "Remove from Playlist" : "Remove from Collection",
        () => _ = RemoveAsync(entry),
        index > 0 ? () => _ = MoveAsync(index, index - 1) : null,
        index < _entries.Count - 1 ? () => _ = MoveAsync(index, index + 1) : null);

    public async Task MoveAsync(int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= _entries.Count || to >= _entries.Count) return;
        var entry = _entries[from];
        _entries.RemoveAt(from);
        _entries.Insert(to, entry);
        ShowRows();
        Moved?.Invoke(to);
        await SaveOrderAsync();
    }

    public async Task OrderChangedAsync()
    {
        var order = Rows.Select(r => r.Entry).ToList();
        if (order.Select(e => e.Key).SequenceEqual(_entries.Select(e => e.Key))) return;
        _entries = order;
        ShowRows();
        await SaveOrderAsync();
    }

    private Task<bool> SaveOrderAsync() => IsPlaylist
        ? Lists.ReorderPlaylistAsync(target.Id, _entries.Select(e => e.Ref).ToList())
        : Lists.ReorderCollectionAsync(target.Id, _entries.Select(e => e.LibraryItemId).ToList());

    public async Task RemoveAsync(PlaylistEntry entry)
    {
        if (_entries.RemoveAll(e => e.Key == entry.Key) == 0) return;
        var playlistEnds = IsPlaylist && _entries.Count == 0;
        ShowRows();
        if (playlistEnds) Detach();
        var removed = IsPlaylist
            ? await Lists.RemoveFromPlaylistAsync(target.Id, entry.Ref)
            : await Lists.RemoveFromCollectionAsync(target.Id, entry.LibraryItemId);
        if (!playlistEnds) return;
        if (removed) Gone?.Invoke();
        else Attach();
    }

    public async Task<bool> RenameAsync(string name)
    {
        if (!await Lists.RenamePlaylistAsync(target.Id, name)) return false;
        Name = name.Trim();
        return true;
    }

    public async Task<bool> UpdateDetailsAsync(string name, string description)
    {
        if (!await Lists.UpdateCollectionAsync(target.Id, name, description)) return false;
        Name = name.Trim();
        RawDescription = description.Trim();
        Description = TextFormat.StripHtml(RawDescription);
        return true;
    }

    public async Task<bool> DeleteAsync()
    {
        Detach();
        var deleted = IsPlaylist ? await Lists.DeletePlaylistAsync(target.Id) : await Lists.DeleteCollectionAsync(target.Id);
        if (!deleted) Attach();
        return deleted;
    }
}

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
        var books = author.LibraryItems.Where(b => library is null || b.LibraryId is null || b.LibraryId == library);
        var sorted = BookSort.Title.Sorted(books).ToList();
        Meta = TextFormat.Count(sorted.Count, "book");
        Books.Clear();
        foreach (var book in sorted) Books.Add(book);
    }
}
