using ExLibris.App.Services;
using ExLibris.Core.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExLibris.App.Views;

/// <summary>The signed-in window: sidebar on the left, pages on the right.</summary>
public sealed partial class ShellPage : Page
{
    public AppState State => AppServices.State;

    public ShellPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Nav.SelectedItem = Nav.MenuItems[0];
            UpdateAccountInfo();
            State.PropertyChanged += OnStateChanged;
        };
        Unloaded += (_, _) => State.PropertyChanged -= OnStateChanged;
    }

    private void OnStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.AccountType) or nameof(AppState.ServerDisplay)) UpdateAccountInfo();
    }

    private void UpdateAccountInfo()
    {
        AccountInfoItem.Text = string.Join(" · ", new[] { State.AccountTypeLabel, State.ServerDisplay }
            .Where(s => !string.IsNullOrEmpty(s)));
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = ((args.SelectedItem as NavigationViewItem)?.Tag as string) switch
        {
            _ => typeof(HomePage),
        };
        if (ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page);
    }

    private async void OnSignOut(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"Sign out of {State.ServerDisplay}?",
            Content = "Downloaded titles stay on this PC.",
            PrimaryButtonText = "Sign Out",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            await State.SignOutAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Sign-out failed", ex);
        }
    }
}
