using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Services;

public static class UserEditor
{
    private static readonly (string Tag, string Label)[] Types = [("user", "User"), ("admin", "Admin"), ("guest", "Guest")];

    public static async Task<bool> ShowAsync(XamlRoot root, AdminUser? user)
    {
        var isNew = user is null;
        var isRoot = user?.IsRoot == true;
        var isSelf = user is not null && user.Username == AppServices.State.Username;

        var username = new TextBox { Header = "Username", Text = user?.Username ?? "", IsSpellCheckEnabled = false };
        var type = new ComboBox { Header = "Account type", MinWidth = 200 };
        foreach (var (tag, label) in Types) type.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
        type.SelectedIndex = Math.Max(0, Array.FindIndex(Types, t => t.Tag == (user?.Type ?? "user")));
        var enabled = new ToggleSwitch { Header = "Account enabled", IsOn = user?.IsActive ?? true };
        var password = new PasswordBox { Header = isNew ? "Password" : "New password", PlaceholderText = isNew ? "" : "Unchanged" };

        var download = Check("Can download");
        var update = Check("Can edit books");
        var delete = Check("Can delete books");
        var upload = Check("Can upload");
        var explicitContent = Check("Can see explicit content");
        void Defaults(string forType)
        {
            var admin = forType == "admin";
            download.IsChecked = true;
            update.IsChecked = admin;
            delete.IsChecked = false;
            upload.IsChecked = admin;
            explicitContent.IsChecked = admin;
        }
        if (user?.Permissions is { } p)
        {
            download.IsChecked = p.Download ?? true;
            update.IsChecked = p.Update ?? false;
            delete.IsChecked = p.Delete ?? false;
            upload.IsChecked = p.Upload ?? false;
            explicitContent.IsChecked = p.AccessExplicitContent ?? false;
        }
        else Defaults(user?.Type ?? "user");
        if (isNew) type.SelectionChanged += (_, _) => Defaults(SelectedType());

        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            Visibility = Visibility.Collapsed,
        };

        var panel = new StackPanel { Spacing = 12, MinWidth = 380 };
        panel.Children.Add(username);
        if (isRoot) panel.Children.Add(new TextBlock { Text = "Account type: Root" });
        else panel.Children.Add(type);
        if (!isRoot && !isSelf) panel.Children.Add(enabled);
        panel.Children.Add(password);
        if (!isRoot)
        {
            var permissions = new StackPanel { Spacing = 0 };
            permissions.Children.Add(new TextBlock
            {
                Text = "Permissions",
                Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
                Margin = new Thickness(0, 4, 0, 2),
            });
            foreach (var box in new[] { download, update, delete, upload, explicitContent }) permissions.Children.Add(box);
            panel.Children.Add(permissions);
        }
        panel.Children.Add(error);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = isNew ? "New User" : user!.Username,
            Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            PrimaryButtonText = isNew ? "Create" : "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (!isNew && !isRoot && !isSelf) dialog.SecondaryButtonText = "Delete User…";

        void UpdateButton() => dialog.IsPrimaryButtonEnabled =
            username.Text.Trim().Length > 0 && (!isNew || password.Password.Length > 0);
        username.TextChanged += (_, _) => UpdateButton();
        password.PasswordChanged += (_, _) => UpdateButton();
        UpdateButton();

        string SelectedType() => (string)((ComboBoxItem)type.SelectedItem).Tag;
        Dictionary<string, bool> Permissions() => new()
        {
            ["download"] = download.IsChecked == true,
            ["update"] = update.IsChecked == true,
            ["delete"] = delete.IsChecked == true,
            ["upload"] = upload.IsChecked == true,
            ["accessExplicitContent"] = explicitContent.IsChecked == true,
        };

        var saved = false;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            dialog.IsPrimaryButtonEnabled = false;
            error.Visibility = Visibility.Collapsed;
            var name = username.Text.Trim();
            try
            {
                if (user is null)
                {
                    await AppServices.Api.CreateUserAsync(name, password.Password, SelectedType(), Permissions());
                    Log.Info("Admin: user created");
                }
                else
                {
                    var changes = new UserChanges
                    {
                        Username = name != user.Username ? name : null,
                        Password = password.Password.Length > 0 ? password.Password : null,
                        Type = !isRoot && SelectedType() != user.Type ? SelectedType() : null,
                        IsActive = !isRoot && !isSelf && enabled.IsOn != user.IsActive ? enabled.IsOn : null,
                        Permissions = isRoot ? null : Permissions(),
                    };
                    await AppServices.Api.UpdateUserAsync(user.Id, changes);
                    Log.Info($"Admin: user {user.Id} saved");
                }
                saved = true;
            }
            catch (Exception e)
            {
                Log.Error("Couldn't save the user", e);
                error.Text = ApiException.Describe(e);
                error.Visibility = Visibility.Visible;
                args.Cancel = true;
                UpdateButton();
            }
            finally
            {
                deferral.Complete();
            }
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Secondary && user is not null) return await DeleteAsync(root, user);
        return saved;
    }

    public static async Task<bool> DeleteAsync(XamlRoot root, AdminUser user)
    {
        var confirm = new ContentDialog
        {
            XamlRoot = root,
            Title = $"Delete {user.Username}?",
            Content = "Their progress, bookmarks and playlists are deleted too. This can't be undone.",
            PrimaryButtonText = "Delete User",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return false;
        try
        {
            await AppServices.Api.DeleteUserAsync(user.Id);
            Log.Info($"Admin: user {user.Id} deleted");
            return true;
        }
        catch (Exception e)
        {
            Log.Error("Couldn't delete the user", e);
            await new ContentDialog
            {
                XamlRoot = root,
                Title = "Couldn't delete the user",
                Content = ApiException.Describe(e),
                CloseButtonText = "OK",
            }.ShowAsync();
            return false;
        }
    }

    private static CheckBox Check(string label)
    {
        var box = new CheckBox { Content = label };
        AutomationProperties.SetName(box, label);
        return box;
    }
}
