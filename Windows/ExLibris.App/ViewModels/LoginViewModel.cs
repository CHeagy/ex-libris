using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;

namespace ExLibris.App.ViewModels;

/// <summary>The sign-in page. The password lives only here, and only until signing in finishes.</summary>
public sealed partial class LoginViewModel : ObservableObject
{
    public LoginViewModel()
    {
        // The last server signed in to, offered again.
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

    /// <summary>Plain HTTP sends the password unencrypted: worth a warning.</summary>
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
