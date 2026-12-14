using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace ExLibris.App.Services;

/// <summary>Signing out and changing the password, from the account menu or the Settings page.</summary>
public static class AccountActions
{
    private static AppState State => AppServices.State;

    /// <summary>Asks, then saves your place and signs out.</summary>
    public static async Task SignOutAsync(XamlRoot root)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = $"Sign out of {State.ServerDisplay}?",
            Content = "Downloaded titles stay on this PC.",
            PrimaryButtonText = "Sign Out",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            // Save your place before the sign-in goes.
            await AppServices.Player.StopAsync(wait: true);
            await State.FlushEbookPlacesAsync();
            await State.SignOutAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Sign-out failed", ex);
        }
    }

    /// <summary>
    /// The Change Password form: the current password, then the new one twice. Like
    /// ChangePasswordView in ExLibris/Views/AccountViews.swift. The passwords are only ever held in
    /// the form and sent to the server, never saved.
    /// </summary>
    public static async Task ChangePasswordAsync(XamlRoot root)
    {
        var current = new PasswordBox { Header = "Current password" };
        var fresh = new PasswordBox { Header = "New password" };
        var confirm = new PasswordBox { Header = "Confirm new password" };
        var note = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 0),
        };
        var normalNote = "Other devices signed in to this account will need to sign in again with the new password.";
        var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
        panel.Children.Add(new TextBlock
        {
            Text = $"Signed in as {State.Username} on {State.ServerDisplay}.",
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(current);
        panel.Children.Add(fresh);
        panel.Children.Add(confirm);
        panel.Children.Add(note);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Change Password",
            Content = panel,
            PrimaryButtonText = "Change",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };

        string? error = null;
        var working = false;
        var changed = false;
        void Update()
        {
            string? problem = null;
            if (fresh.Password.Length > 0 && confirm.Password.Length > 0)
            {
                if (fresh.Password != confirm.Password) problem = "The new passwords don't match.";
                else if (fresh.Password == current.Password) problem = "The new password is the same as the current one.";
            }
            var message = error ?? problem;
            note.Text = message ?? normalNote;
            note.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[
                message is null ? "TextFillColorSecondaryBrush" : "SystemFillColorCriticalBrush"];
            dialog.IsPrimaryButtonEnabled = !working && current.Password.Length > 0 && fresh.Password.Length > 0
                && fresh.Password == confirm.Password && fresh.Password != current.Password;
        }
        foreach (var box in new[] { current, fresh, confirm })
            box.PasswordChanged += (_, _) => { error = null; Update(); };
        // Enter in the last box changes it, as the Apple app's form does.
        confirm.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && dialog.IsPrimaryButtonEnabled)
            {
                e.Handled = true;
                _ = Submit();
            }
        };
        Update();

        async Task Submit()
        {
            if (working) return;
            working = true;
            Update();
            try
            {
                await AppServices.Api.ChangePasswordAsync(current.Password, fresh.Password);
                changed = true;
                dialog.Hide();
            }
            catch (ApiException e) when (e.Status == 400 && e.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
            {
                error = "The current password is wrong.";
            }
            catch (Exception e)
            {
                Log.Error("Couldn't change the password", e);
                error = ApiException.Describe(e);
            }
            finally
            {
                working = false;
                if (!changed) Update();
            }
        }
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            // Keep the form open while the server answers, and after a mistake.
            args.Cancel = true;
            var deferral = args.GetDeferral();
            await Submit();
            deferral.Complete();
        };

        await dialog.ShowAsync();
        current.Password = fresh.Password = confirm.Password = "";
        if (!changed) return;
        await new ContentDialog
        {
            XamlRoot = root,
            Title = "Password changed",
            Content = "Use your new password next time you sign in on another device.",
            CloseButtonText = "OK",
            DefaultButton = ContentDialogButton.Close,
        }.ShowAsync();
    }
}
