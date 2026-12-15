using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Services;

public sealed record ListRowActions(string RemoveLabel, Action Remove, Action? MoveUp, Action? MoveDown);

public sealed class Lists
{
    private readonly AppState _state;
    private readonly AbsClient _api;
    private string? _libraryId;
    private Task? _loading;

    public Lists(AbsClient api, AppState state)
    {
        _api = api;
        _state = state;
        _state.LiveRefresh += targets =>
        {
            if (targets.HasFlag(LiveTargets.Lists)) _libraryId = null;
        };
        _state.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AppState.IsSignedIn)) return;
            _libraryId = null;
            Playlists = [];
            Collections = [];
        };
    }

    public IReadOnlyList<Playlist> Playlists { get; private set; } = [];
    public IReadOnlyList<BookCollection> Collections { get; private set; } = [];

    public bool IsReady => _libraryId is not null && _libraryId == _state.SelectedLibrary?.Id;

    public bool CanAddToCollections => _state.MayUpdate && _state.SelectedLibrary is { IsPodcastLibrary: false };

    public PlaylistItemRef? PlaylistRef(LibraryItem item, string? episodeId)
    {
        if (_state.SelectedLibrary is not { } library || (item.LibraryId is { } own && own != library.Id)) return null;
        if (library.IsPodcastLibrary) return item.IsPodcast && episodeId is not null ? new(item.Id, episodeId) : null;
        return item.IsPodcast ? null : new(item.Id);
    }

    public bool CanAddToCollection(LibraryItem item) =>
        CanAddToCollections && !item.IsPodcast && (item.LibraryId is null || item.LibraryId == _state.SelectedLibrary?.Id);

    public Task EnsureLoadedAsync() => IsReady ? Task.CompletedTask : _loading ??= LoadAsync();

    private async Task LoadAsync()
    {
        try
        {
            if (_state.SelectedLibrary is not { } library) return;
            var collections = library.IsPodcastLibrary ? Task.FromResult(new List<BookCollection>()) : _api.CollectionsAsync(library.Id);
            var playlists = _api.PlaylistsAsync(library.Id);
            await Task.WhenAll(collections, playlists);
            if (library.Id != _state.SelectedLibrary?.Id) return;
            Collections = collections.Result;
            Playlists = playlists.Result;
            _libraryId = library.Id;
        }
        catch (Exception e)
        {
            Log.Error("Couldn't load playlists and collections", e);
        }
        finally
        {
            _loading = null;
        }
    }

    public Task<bool> TogglePlaylistAsync(Playlist playlist, PlaylistItemRef item) =>
        playlist.Contains(item)
            ? ChangeAsync("change the playlist", () => _api.RemoveFromPlaylistAsync(playlist.Id, item))
            : ChangeAsync("change the playlist", () => _api.AddToPlaylistAsync(playlist.Id, item));

    public Task<bool> ToggleCollectionAsync(BookCollection collection, string bookId) =>
        collection.Contains(bookId)
            ? ChangeAsync("change the collection", () => _api.RemoveFromCollectionAsync(collection.Id, bookId))
            : ChangeAsync("change the collection", () => _api.AddToCollectionAsync(collection.Id, bookId));

    public Task<bool> CreatePlaylistAsync(string name, PlaylistItemRef first) =>
        _state.SelectedLibrary is { } library
            ? ChangeAsync("make the playlist", () => _api.CreatePlaylistAsync(library.Id, name.Trim(), first))
            : Task.FromResult(false);

    public Task<bool> CreateCollectionAsync(string name, string firstBookId) =>
        _state.SelectedLibrary is { } library
            ? ChangeAsync("make the collection", () => _api.CreateCollectionAsync(library.Id, name.Trim(), firstBookId))
            : Task.FromResult(false);

    public Task<bool> RemoveFromPlaylistAsync(string playlistId, PlaylistItemRef item) =>
        ChangeAsync("change the playlist", () => _api.RemoveFromPlaylistAsync(playlistId, item));

    public Task<bool> RemoveFromCollectionAsync(string collectionId, string bookId) =>
        ChangeAsync("change the collection", () => _api.RemoveFromCollectionAsync(collectionId, bookId));

    public Task<bool> RenamePlaylistAsync(string playlistId, string name) =>
        ChangeAsync("rename the playlist", () => _api.RenamePlaylistAsync(playlistId, name.Trim()));

    public Task<bool> UpdateCollectionAsync(string collectionId, string name, string description) =>
        ChangeAsync("change the collection", () => _api.UpdateCollectionAsync(collectionId, name.Trim(), description.Trim()));

    public Task<bool> ReorderPlaylistAsync(string playlistId, IReadOnlyList<PlaylistItemRef> items) =>
        ChangeAsync("reorder the playlist", () => _api.ReorderPlaylistAsync(playlistId, items));

    public Task<bool> ReorderCollectionAsync(string collectionId, IReadOnlyList<string> bookIds) =>
        ChangeAsync("reorder the collection", () => _api.ReorderCollectionAsync(collectionId, bookIds));

    public Task<bool> DeletePlaylistAsync(string playlistId) =>
        ChangeAsync("delete the playlist", () => _api.DeletePlaylistAsync(playlistId));

    public Task<bool> DeleteCollectionAsync(string collectionId) =>
        ChangeAsync("delete the collection", () => _api.DeleteCollectionAsync(collectionId));

    private async Task<bool> ChangeAsync(string what, Func<Task> change)
    {
        try
        {
            await change();
            Log.Info($"Lists: did {what}");
            return true;
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't {what}", e);
            AppServices.Player.ErrorMessage = $"Couldn't {what}: {ApiException.Describe(e)}";
            return false;
        }
        finally
        {
            _state.RaiseLiveRefresh(LiveTargets.Lists);
        }
    }
}

public static class ListDialogs
{
    public static async Task<string?> AskNameAsync(XamlRoot root, string title, string? note, string name, string action)
    {
        var box = new TextBox { Text = name, PlaceholderText = "Name", MinWidth = 340 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, "Name");
        box.SelectAll();
        var panel = new StackPanel { Spacing = 10 };
        if (note is not null) panel.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = panel,
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = name.Trim().Length > 0,
        };
        var done = false;
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter || box.Text.Trim().Length == 0) return;
            e.Handled = true;
            done = true;
            dialog.Hide();
        };
        var result = await dialog.ShowAsync();
        return done || result == ContentDialogResult.Primary ? box.Text.Trim() : null;
    }

    public static async Task<(string Name, string Description)?> EditCollectionAsync(XamlRoot root, string name, string description)
    {
        var nameBox = new TextBox { Header = "Name", Text = name, MinWidth = 420 };
        var descriptionBox = new TextBox
        {
            Header = "Description",
            Text = description,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 120,
            MaxHeight = 260,
        };
        ScrollViewer.SetVerticalScrollBarVisibility(descriptionBox, ScrollBarVisibility.Auto);
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Edit Collection",
            Content = new StackPanel { Spacing = 14, Children = { nameBox, descriptionBox } },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = name.Trim().Length > 0,
        };
        nameBox.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = nameBox.Text.Trim().Length > 0;
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? (nameBox.Text.Trim(), descriptionBox.Text.Trim()) : null;
    }

    public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message, string action)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task NewPlaylistAsync(XamlRoot? root, PlaylistItemRef first)
    {
        if (root is null) return;
        if (await AskNameAsync(root, "New Playlist", "Only you can see your playlists.", "", "Create") is { } name)
            await AppServices.Lists.CreatePlaylistAsync(name, first);
    }

    public static async Task NewCollectionAsync(XamlRoot? root, string firstBookId)
    {
        if (root is null) return;
        if (await AskNameAsync(root, "New Collection", "Everyone who can see this library will see the collection.", "", "Create") is { } name)
            await AppServices.Lists.CreateCollectionAsync(name, firstBookId);
    }
}
