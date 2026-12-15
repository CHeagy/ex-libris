using ExLibris.Core.Diagnostics;
using ExLibris.Core.Playback;
using ExLibris.Core.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Services;

public static class BookmarkActions
{
    private static BookmarkStore Store => AppServices.Bookmarks;
    private static Player Player => AppServices.Player;

    public static event Action<Bookmark>? Added;

    public static bool CanBookmarkCurrent => Player.Current is { EpisodeId: null };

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

    public static async Task RenameAsync(Bookmark bookmark, XamlRoot root)
    {
        var box = new TextBox
        {
            Text = bookmark.Title,
            PlaceholderText = "Name",
            AcceptsReturn = false,
            MinWidth = 320,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, "Bookmark name");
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

    public static void ShowMenu(Bookmark bookmark, FrameworkElement element, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs e,
                                Func<XamlRoot?> root, Action? before = null)
    {
        var menu = Menu(bookmark, root, before);
        if (e.TryGetPosition(element, out var point)) menu.ShowAt(element, point);
        else menu.ShowAt(element);
    }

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
