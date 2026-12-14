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

/// <summary>
/// Checks the update server (at launch, at most once a day, and from Settings) and installs a
/// newer version: downloads and checks the signed installer, saves your place, starts it quietly
/// and closes, so it can replace the app and reopen it. Only an installed copy installs updates.
/// </summary>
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

    /// <summary>
    /// The installed copy has its uninstaller next to it (Setup's, or the 0.2.0 zip installer's);
    /// a development build doesn't.
    /// </summary>
    public static bool IsInstalledCopy =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe")) || File.Exists(Path.Combine(AppContext.BaseDirectory, "Uninstall.ps1"));

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ActionLabel), nameof(Notes), nameof(HasNotes))]
    public partial UpdateManifest? Available { get; private set; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanAct), nameof(ActionLabel))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty] public partial string StatusText { get; private set; }
    [ObservableProperty] public partial bool IsDownloading { get; private set; }
    [ObservableProperty] public partial double DownloadPercent { get; private set; }
    /// <summary>The "update available" bar: an installable update you haven't put off with Later.</summary>
    [ObservableProperty] public partial bool ShowBanner { get; private set; }

    public string Notes => Available?.Notes ?? "";
    public bool HasNotes => Notes.Length > 0;
    public bool CanAct => IsConfigured && !IsBusy;
    public string ActionLabel => Available is not null && IsInstalledCopy ? $"Install Version {Available.Version}" : "Check for Updates";

    /// <summary>Checks at launch if a day has passed, and again each day the app stays open.</summary>
    public void Start(DispatcherQueue ui)
    {
        _ = ClearOldDownloadsAsync();
        if (_checker is null) return;
        _timer = ui.CreateTimer();
        _timer.Interval = TimeSpan.FromHours(1);
        _timer.Tick += (_, _) => { if (CheckIsDue()) _ = CheckAsync(manual: false); };
        _timer.Start();
        if (CheckIsDue()) _ = CheckAfterLaunchAsync();
    }

    private async Task CheckAfterLaunchAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(10)); // let the library load first
        await CheckAsync(manual: false);
    }

    private bool CheckIsDue() =>
        !DateTimeOffset.TryParse(_settings.GetString(SettingKeys.LastUpdateCheck), out var last) || DateTimeOffset.UtcNow - last >= CheckEvery;

    private string LastCheckedText() =>
        DateTimeOffset.TryParse(_settings.GetString(SettingKeys.LastUpdateCheck), out var last)
            ? $"Ex Libris is up to date. Last checked {last.ToLocalTime():d MMM, h:mm tt}." : "Not checked yet.";

    /// <summary>The Settings button: install what's on offer, or check.</summary>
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
                    : $"Version {offered.Version} is available. This is a development copy, so it can't install updates; run the installer instead.";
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

    /// <summary>Later, on the bar: don't show it again for this version (Settings still offers it).</summary>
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

            // Installs quietly over this copy (into its own folder, which also covers a copy the
            // 0.2.0 zip installed), closing it if it's still open, and reopens it (/UPDATE=1).
            // Its log goes with the app's.
            var log = Path.Combine(AppPaths.LogFolder, "update.log");
            var folder = AppContext.BaseDirectory.TrimEnd('\\');
            Log.Info($"Installing update {update.Version}; closing for the installer");
            Process.Start(new ProcessStartInfo(setup,
                $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /UPDATE=1 /DIR=\"{folder}\" /LOG=\"{log}\"") { UseShellExecute = false });
            StatusText = "Installing… Ex Libris will reopen in a moment.";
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

    /// <summary>Removes the installer of an earlier update, once it's done.</summary>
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
