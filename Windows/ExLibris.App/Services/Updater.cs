using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Storage;
using ExLibris.Core.Text;
using ExLibris.Core.Updates;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace ExLibris.App.Services;

public sealed partial class Updater : ObservableObject
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(24);
    private readonly Settings _settings;
    private readonly UpdateChecker? _checker;
    private DispatcherQueueTimer? _timer;

    public Updater(Settings settings)
    {
        _settings = settings;
        try
        {
            if (UpdateConfig.Feed is { } feed && UpdateManifest.ParseVersion(AbsClient.ClientVersion) is { } current)
                _checker = new UpdateChecker(new Uri(feed), UpdateConfig.PublicKey, current, UpdateConfig.Platform);
        }
        catch (Exception e) when (e is UriFormatException or UpdateException)
        {
            Log.Error("The update address isn't usable", e);
        }
        StatusText = _checker is null ? "Update checking isn't set up in this version." : LastCheckedText();
    }

    public bool IsConfigured => _checker is not null;

    public static bool IsInstalledCopy =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe")) || File.Exists(Path.Combine(AppContext.BaseDirectory, "Uninstall.ps1"));

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ActionLabel), nameof(ChangesUrl), nameof(HasChanges), nameof(ChangesLabel))]
    public partial UpdateManifest? Available { get; private set; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanAct), nameof(ActionLabel))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty] public partial string StatusText { get; private set; }
    [ObservableProperty] public partial bool IsDownloading { get; private set; }
    [ObservableProperty] public partial double DownloadPercent { get; private set; }
    [ObservableProperty] public partial bool ShowBanner { get; private set; }

    public Uri? ChangesUrl => Available is { } update ? UpdateConfig.Changes(update.Version) : null;
    public bool HasChanges => Available is not null;
    public string ChangesLabel => Available is { } update ? $"What's new in version {update.Version}" : "";
    public bool CanAct => IsConfigured && !IsBusy;
    public string ActionLabel => Available is not null && IsInstalledCopy ? $"Install Version {Available.Version}" : "Check for Updates";

    public void Start(DispatcherQueue ui)
    {
        _ = ClearOldDownloadsAsync();
        if (_checker is null) return;
        _timer = ui.CreateTimer();
        _timer.Interval = TimeSpan.FromHours(1);
        _timer.Tick += (_, _) => { if (CheckIsDue()) _ = CheckAsync(manual: false); };
        _timer.Start();
        _ = CheckAfterLaunchAsync();
    }

    private async Task CheckAfterLaunchAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        await CheckAsync(manual: false);
    }

    private bool CheckIsDue() =>
        !DateTimeOffset.TryParse(_settings.GetString(SettingKeys.LastUpdateCheck), out var last) || DateTimeOffset.UtcNow - last >= CheckEvery;

    private string LastCheckedText() =>
        DateTimeOffset.TryParse(_settings.GetString(SettingKeys.LastUpdateCheck), out var last)
            ? $"Ex Libris is up to date. Last checked {last.ToLocalTime():d MMM, h:mm tt}." : "Not checked yet.";

    public Task ActAsync() => Available is not null && IsInstalledCopy ? InstallAsync() : CheckAsync(manual: true);

    public async Task CheckAsync(bool manual)
    {
        if (_checker is null || IsBusy) return;
        IsBusy = true;
        StatusText = "Checking for updates…";
        try
        {
            var offered = await _checker.CheckAsync();
            _settings.Set(SettingKeys.LastUpdateCheck, DateTimeOffset.UtcNow.ToString("o"));
            Available = offered;
            if (offered is null)
            {
                StatusText = LastCheckedText();
                if (manual) Log.Info("Update check: up to date");
            }
            else
            {
                Log.Info($"Update check: version {offered.Version} is available");
                StatusText = IsInstalledCopy ? $"Version {offered.Version} is available."
                    : $"Version {offered.Version} is available. Development copies can't install updates.";
            }
            ShowBanner = offered is not null && IsInstalledCopy && _settings.GetString(SettingKeys.DismissedUpdate) != offered.Version;
        }
        catch (UpdateException e)
        {
            Log.Error("Update check failed", e);
            StatusText = e.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Dismiss()
    {
        if (Available is not null) _settings.Set(SettingKeys.DismissedUpdate, Available.Version);
        ShowBanner = false;
    }

    public async Task InstallAsync()
    {
        if (_checker is null || Available is not { } update || IsBusy || !IsInstalledCopy) return;
        IsBusy = true;
        ShowBanner = false;
        try
        {
            IsDownloading = true;
            StatusText = $"Downloading version {update.Version}…";
            var progress = new Progress<double>(p =>
            {
                DownloadPercent = p * 100;
                StatusText = $"Downloading version {update.Version}… {p * 100:0}% of {TextFormat.FileSize(update.Size)}";
            });
            var setup = await _checker.DownloadAsync(update, AppPaths.UpdatesFolder, progress);
            IsDownloading = false;
            if (!setup.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new UpdateException("The update isn't an installer.");

            StatusText = "Saving your place…";
            await Task.WhenAny(Task.WhenAll(AppServices.Player.StopAsync(wait: true), AppServices.State.FlushEbookPlacesAsync()),
                               Task.Delay(TimeSpan.FromSeconds(8)));

            var log = Path.Combine(AppPaths.LogFolder, "update.log");
            var folder = AppContext.BaseDirectory.TrimEnd('\\');
            Log.Info($"Installing update {update.Version}; closing for the installer");
            Process.Start(new ProcessStartInfo(setup,
                $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /UPDATE=1 /DIR=\"{folder}\" /LOG=\"{log}\"") { UseShellExecute = false });
            StatusText = "Installing…";
            App.PrepareToQuit();
            Application.Current.Exit();
        }
        catch (Exception e)
        {
            Log.Error("Update failed", e);
            StatusText = e is UpdateException ? e.Message : $"The update couldn't be installed: {e.Message}";
            IsDownloading = false;
            IsBusy = false;
        }
    }

    private static async Task ClearOldDownloadsAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(30));
        try
        {
            if (Directory.Exists(AppPaths.UpdatesFolder)) Directory.Delete(AppPaths.UpdatesFolder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Info($"Couldn't clear old updates yet: {e.Message}");
        }
    }
}
