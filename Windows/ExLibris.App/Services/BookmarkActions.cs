using ExLibris.Core.Diagnostics;
using ExLibris.Core.Playback;
using ExLibris.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Services;

/// <summary>
/// Adding, renaming and deleting bookmarks, from the player bar, a book's page or Ctrl+B. The
/// store shows a change at once; this sends it to the server as soon as it can.
/// The Windows counterpart of BookmarkStore's actions and BookmarkViews.swift.
/// </summary>
public static class BookmarkActions
{
    private static BookmarkStore Store => AppServices.Bookmarks;
    private static Player Player => AppServices.Player;

    /// <summary>Raised when a bookmark is added at the player's position, so the player bar can say so.</summary>
    public static event Action<Bookmark>? Added;

    /// <summary>Whether the player can bookmark what's loaded: books only, not podcast episodes.</summary>
    public static bool CanBookmarkCurrent => Player.Current is { EpisodeId: null };

    /// <summary>Bookmarks the player's position, named after the chapter.</summary>
    public static Bookmark? AddAtCurrentPosition()
    {
        if (!CanBookmarkCurrent || Player.Current is not { } current) return null;
        var bookmark = Store.Add(current.ItemId, Player.CurrentTime, Player.CurrentChapter?.Title is { Length: > 0 } t ? t : "Bookmark");
        Log.Info($"Bookmark at {bookmark.Time:F0}s in {current.ItemId}");
        Added?.Invoke(bookmark);
        _ = FlushAsync();
        return bookmark;
    }

    public static void Delete(Bookmark bookmark)
    {
        Store.Delete(bookmark);
        _ = FlushAsync();
    }

    /// <summary>Asks for a new name, then renames the bookmark.</summary>
    public static async Task RenameAsync(Bookmark bookmark, XamlRoot root)
    {
        var box = new TextBox
        {
            Text = bookmark.Title,
            PlaceholderText = "Name",
            AcceptsReturn = false,
            MinWidth = 320,
        };
        box.SelectAll();
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Rename Bookmark",
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = $"At {TextFormat.Clock(bookmark.Time)}" },
                    box,
                },
            },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && box.Text.Trim().Length > 0)
            {
                e.Handled = true;
                dialog.Hide();
                Rename(bookmark, box.Text);
            }
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) Rename(bookmark, box.Text);
    }

    private static void Rename(Bookmark bookmark, string title)
    {
        if (Store.Rename(bookmark, title)) _ = FlushAsync();
    }

    /// <summary>
    /// The right-click menu for a bookmark in a list: Rename… and Delete. <paramref name="before"/>
    /// runs first (to close the list it's in, say).
    /// </summary>
    public static MenuFlyout Menu(Bookmark bookmark, Func<XamlRoot?> root, Action? before = null)
    {
        var menu = new MenuFlyout();
        var rename = new MenuFlyoutItem { Text = "Rename…", Icon = new FontIcon { Glyph = "" } };
        rename.Click += (_, _) =>
        {
            before?.Invoke();
            if (root() is { } r) _ = RenameAsync(bookmark, r);
        };
        var delete = new MenuFlyoutItem { Text = "Delete", Icon = new FontIcon { Glyph = "" } };
        delete.Click += (_, _) => Delete(bookmark);
        menu.Items.Add(rename);
        menu.Items.Add(delete);
        return menu;
    }

    /// <summary>Shows <see cref="Menu"/> where it was asked for: at the pointer, or by the element from the keyboard.</summary>
    public static void ShowMenu(Bookmark bookmark, FrameworkElement element, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs e,
                                Func<XamlRoot?> root, Action? before = null)
    {
        var menu = Menu(bookmark, root, before);
        if (e.TryGetPosition(element, out var point)) menu.ShowAt(element, point);
        else menu.ShowAt(element);
    }

    /// <summary>Sends changes the server hasn't had yet. Safe to call any time.</summary>
    public static async Task FlushAsync()
    {
        if (!AppServices.State.IsSignedIn) return;
        try
        {
            await Store.FlushAsync(c => AppServices.Api.SendBookmarkChangeAsync(c));
        }
        catch (Exception e)
        {
            Log.Error("Couldn't send bookmark changes", e);
        }
    }
}
