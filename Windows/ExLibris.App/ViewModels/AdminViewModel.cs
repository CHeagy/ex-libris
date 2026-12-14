using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ExLibris.App.Helpers;
using ExLibris.App.Services;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;
using ExLibris.Core.Text;

namespace ExLibris.App.ViewModels;

public sealed partial class AdminLibraryRow : ObservableObject
{
    public required Library Library { get; init; }
    public string Name => Library.Name;
    public string Glyph => Library.IsPodcastLibrary ? "" : "";

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Status { get; set; } = "";

    public string AccessibleName => Accessible.Join(Name, Status);
}

public sealed record AdminUserRow(AdminUser User, bool IsSelf)
{
    public string Name => User.Username;
    public string Initials => TextFormat.Initials(User.Username);
    public string TypeLabel => AdminUser.TypeLabel(User.Type);
    public bool IsDisabled => !User.IsActive;
    public double Opacity => User.IsActive ? 1 : 0.45;
    public string LastSeen => "Last seen " + TextFormat.Relative(User.LastSeenDate, DateTimeOffset.Now);
    public string AccessibleName => Accessible.Join(Name, TypeLabel, IsDisabled ? "Disabled" : null, LastSeen);
}

public sealed record AdminSessionRow(ListeningSession Session)
{
    public string Id => Session.Id;
    public string? ItemId => Session.LibraryItemId;
    public string Title => Session.DisplayTitle ?? "Unknown title";
    public string Who => TextFormat.Dot(Session.User?.Username, Session.DeviceDescription);
    public string Range => Session is { StartTime: { } start, CurrentTime: { } end } ? $"{TextFormat.Clock(start)} → {TextFormat.Clock(end)}" : "";
    public string Listened => TextFormat.ShortDuration(Session.TimeListening ?? 0) is { Length: > 0 } d ? d : "0m";
    public string When => TextFormat.Relative(Session.UpdatedDate, DateTimeOffset.Now);
    public string Date => Session.UpdatedDate?.ToLocalTime().ToString("d MMM, h:mm tt", System.Globalization.CultureInfo.CurrentCulture) ?? "";
    public string AccessibleName => Accessible.Join(Title, Who, $"listened {Listened}", When);
}

public sealed record AdminBackupRow(ServerBackup Backup)
{
    public string Title => Backup.CreatedDate?.ToLocalTime().ToString("d MMM yyyy, h:mm tt", System.Globalization.CultureInfo.CurrentCulture)
                           ?? Backup.Filename ?? Backup.Id;
    public string Detail => TextFormat.Dot(Backup.FileSize is { } size ? TextFormat.FileSize(size) : null,
                                           Backup.ServerVersion is { } v ? $"Server {v}" : null);
    public string AccessibleName => Accessible.Join("Backup", Title, Detail);
}

public sealed record UserFilter(string? Id, string Name)
{
    public override string ToString() => Name;
}

public sealed partial class AdminViewModel : ObservableObject
{
    private static AbsClient Api => AppServices.Api;
    private static AppState State => AppServices.State;

    public ObservableCollection<AdminLibraryRow> Libraries { get; } = [];
    public ObservableCollection<AdminUserRow> Users { get; } = [];
    public ObservableCollection<AdminSessionRow> Sessions { get; } = [];
    public ObservableCollection<AdminBackupRow> Backups { get; } = [];
    public ObservableCollection<UserFilter> UserFilters { get; } = [new(null, "Everyone")];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }
    public bool HasError => Error is not null;

    [ObservableProperty] public partial bool IsLoadingUsers { get; private set; }
    [ObservableProperty] public partial bool IsLoadingSessions { get; private set; }
    [ObservableProperty] public partial bool IsLoadingBackups { get; private set; }
    [ObservableProperty] public partial bool IsBackingUp { get; private set; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SessionsSummary), nameof(CanLoadMoreSessions), nameof(NoSessions))]
    public partial int SessionsTotal { get; private set; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanLoadMoreSessions))]
    public partial int SessionPages { get; private set; }
    private int _sessionPage;
    private int _sessionsGeneration;
    private string? _sessionUser;

    public string SessionsSummary => SessionsTotal > 0 ? TextFormat.Count(SessionsTotal, "session") : "";
    public bool CanLoadMoreSessions => _sessionPage + 1 < SessionPages && !IsLoadingSessions;
    public bool NoSessions => SessionsTotal == 0 && !IsLoadingSessions && Sessions.Count == 0;
    public bool NoBackups => Backups.Count == 0 && !IsLoadingBackups;

    partial void OnIsLoadingSessionsChanged(bool value)
    {
        OnPropertyChanged(nameof(CanLoadMoreSessions));
        OnPropertyChanged(nameof(NoSessions));
    }

    partial void OnIsLoadingBackupsChanged(bool value) => OnPropertyChanged(nameof(NoBackups));

    public void ShowLibraries()
    {
        var scanning = Libraries.Where(r => r.Status.Length > 0).ToDictionary(r => r.Library.Id, r => r.Status);
        Libraries.Clear();
        foreach (var library in State.Libraries)
            Libraries.Add(new AdminLibraryRow { Library = library, Status = scanning.GetValueOrDefault(library.Id, "") });
    }

    public async Task ScanAsync(AdminLibraryRow row, bool force)
    {
        try
        {
            await Api.ScanLibraryAsync(row.Library.Id, force);
            Log.Info($"Admin: {(force ? "force re-scan" : "scan")} of {row.Library.Id}");
            row.Status = force ? "Re-scanning" : "Scanning";
            await Task.Delay(TimeSpan.FromSeconds(8));
            row.Status = "";
        }
        catch (Exception e)
        {
            Fail("Couldn't start the scan", e);
        }
    }

    public async Task LoadUsersAsync()
    {
        IsLoadingUsers = true;
        try
        {
            var users = await Api.UsersAsync();
            Users.Clear();
            foreach (var user in users.OrderBy(u => u.IsRoot ? 0 : 1).ThenBy(u => u.Username, StringComparer.CurrentCultureIgnoreCase))
                Users.Add(new AdminUserRow(user, user.Username == State.Username));
            var selected = _sessionUser;
            while (UserFilters.Count > 1) UserFilters.RemoveAt(1);
            foreach (var user in Users) UserFilters.Add(new UserFilter(user.User.Id, user.Name));
            _sessionUser = selected;
        }
        catch (Exception e)
        {
            Fail("Couldn't load the users", e);
        }
        finally
        {
            IsLoadingUsers = false;
        }
    }

    public async Task LoadSessionsAsync(string? userId, bool more = false)
    {
        if (more && (IsLoadingSessions || !CanLoadMoreSessions)) return;
        var generation = more ? _sessionsGeneration : ++_sessionsGeneration;
        _sessionUser = userId;
        var page = more ? _sessionPage + 1 : 0;
        IsLoadingSessions = true;
        try
        {
            var result = await Api.ListeningSessionsAsync(page, userId);
            if (generation != _sessionsGeneration) return;
            if (!more) Sessions.Clear();
            var known = Sessions.Select(s => s.Id).ToHashSet();
            foreach (var session in result.Sessions.Where(s => known.Add(s.Id))) Sessions.Add(new AdminSessionRow(session));
            _sessionPage = page;
            SessionPages = result.NumPages;
            SessionsTotal = result.Total;
        }
        catch (Exception e)
        {
            if (generation == _sessionsGeneration) Fail("Couldn't load the listening sessions", e);
        }
        finally
        {
            if (generation == _sessionsGeneration) IsLoadingSessions = false;
        }
    }

    public async Task DeleteSessionsAsync(IReadOnlyList<AdminSessionRow> rows)
    {
        try
        {
            await Api.DeleteSessionsAsync(rows.Select(r => r.Id).ToList());
            Log.Info($"Admin: deleted {rows.Count} listening session(s)");
            foreach (var row in rows) Sessions.Remove(row);
            SessionsTotal = Math.Max(0, SessionsTotal - rows.Count);
        }
        catch (Exception e)
        {
            Fail("Couldn't delete the listening sessions", e);
        }
    }

    public async Task LoadBackupsAsync()
    {
        IsLoadingBackups = true;
        try
        {
            var backups = await Api.BackupsAsync();
            Backups.Clear();
            foreach (var backup in backups.OrderByDescending(b => b.CreatedAt ?? 0)) Backups.Add(new AdminBackupRow(backup));
        }
        catch (Exception e)
        {
            Fail("Couldn't load the backups", e);
        }
        finally
        {
            IsLoadingBackups = false;
            OnPropertyChanged(nameof(NoBackups));
        }
    }

    public async Task BackUpAsync()
    {
        if (IsBackingUp) return;
        IsBackingUp = true;
        try
        {
            await Api.CreateBackupAsync();
            Log.Info("Admin: backup made");
            await LoadBackupsAsync();
        }
        catch (Exception e)
        {
            Fail("Couldn't make a backup", e);
        }
        finally
        {
            IsBackingUp = false;
        }
    }

    public async Task DeleteBackupAsync(AdminBackupRow row)
    {
        try
        {
            await Api.DeleteBackupAsync(row.Backup.Id);
            Log.Info($"Admin: deleted backup {row.Backup.Id}");
            Backups.Remove(row);
            OnPropertyChanged(nameof(NoBackups));
        }
        catch (Exception e)
        {
            Fail("Couldn't delete the backup", e);
        }
    }

    private void Fail(string what, Exception e)
    {
        Log.Error(what, e);
        Error = $"{what}: {ApiException.Describe(e)}";
    }
}
