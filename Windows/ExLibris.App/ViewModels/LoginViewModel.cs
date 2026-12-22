using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;

namespace ExLibris.App.ViewModels;

public sealed partial class LoginViewModel : ObservableObject
{
    public LoginViewModel()
    {
        Server = AppServices.Settings.GetString(SettingKeys.LastServer) ?? "";
        Username = AppServices.Settings.GetString(SettingKeys.Username) ?? "";
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlainHttp))]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    public partial string Server { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    public partial string Username { get; set; }

    [ObservableProperty] public partial string Password { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    public partial bool IsWorking { get; set; }

    public bool HasError => Error is not null;

    /// <summary>Another saved account to go back to instead of signing in.</summary>
    public bool CanCancel { get; } = AppServices.State.SignInCancelTarget is not null;

    [RelayCommand]
    private async Task CancelAsync()
    {
        try { await AppServices.State.CancelSignInAsync(); }
        catch (Exception e) { Log.Error("Going back to the saved account failed", e); }
    }

    public bool IsPlainHttp => Server.Trim().StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    private bool CanSignIn() => !IsWorking && !string.IsNullOrWhiteSpace(Server) && !string.IsNullOrWhiteSpace(Username);

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        IsWorking = true;
        Error = null;
        try
        {
            await AppServices.State.SignInAsync(Server, Username.Trim(), Password);
            AppServices.Settings.Set(SettingKeys.LastServer, AppServices.Api.ServerUrl is { } url ? AbsClient.Display(url) : Server.Trim());
            Password = "";
        }
        catch (Exception e)
        {
            Log.Error("Sign-in failed", e);
            Error = ApiException.Describe(e);
        }
        finally
        {
            IsWorking = false;
        }
    }
}
