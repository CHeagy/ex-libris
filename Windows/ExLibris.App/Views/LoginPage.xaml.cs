using ExLibris.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ExLibris.App.Views;

public sealed partial class LoginPage : Page
{
    public LoginViewModel ViewModel { get; } = new();

    public LoginPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            // Start in the first empty box.
            Control first = string.IsNullOrEmpty(ViewModel.Server) ? ServerBox
                : string.IsNullOrEmpty(ViewModel.Username) ? UsernameBox : PasswordBox;
            first.Focus(FocusState.Programmatic);
        };
    }

    // Enter moves to the next box, and signs in from the password box.
    private void OnServerKeyDown(object sender, KeyRoutedEventArgs e) => MoveOnEnter(e, UsernameBox);
    private void OnUsernameKeyDown(object sender, KeyRoutedEventArgs e) => MoveOnEnter(e, PasswordBox);

    private void OnPasswordKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        if (ViewModel.SignInCommand.CanExecute(null)) ViewModel.SignInCommand.Execute(null);
    }

    private static void MoveOnEnter(KeyRoutedEventArgs e, Control next)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        next.Focus(FocusState.Keyboard);
    }
}
