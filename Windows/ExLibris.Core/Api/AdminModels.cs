using System.Text.Json.Serialization;

namespace ExLibris.Core.Api;

public sealed class AdminUser
{
    public required string Id { get; init; }
    public required string Username { get; init; }
    public string? Email { get; init; }
    public string Type { get; init; } = "user";
    public bool IsActive { get; init; } = true;
    public bool? IsLocked { get; init; }
    public double? LastSeen { get; init; }
    public double? CreatedAt { get; init; }
    public UserPermissions? Permissions { get; init; }

    [JsonIgnore] public bool IsRoot => Type == "root";
    [JsonIgnore] public DateTimeOffset? LastSeenDate => LastSeen is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null;

    public static string TypeLabel(string? type) => type switch
    {
        "root" => "Root",
        "admin" => "Admin",
        "guest" => "Guest",
        _ => "User",
    };
}

public sealed class UsersResponse
{
    [JsonConverter(typeof(LossyListConverter<AdminUser>))]
    public List<AdminUser> Users { get; init; } = [];
}

public sealed class ListeningSession
{
    public required string Id { get; init; }
    public SessionUser? User { get; init; }
    public string? DisplayTitle { get; init; }
    public string? DisplayAuthor { get; init; }
    public string? LibraryItemId { get; init; }
    public string? EpisodeId { get; init; }
    public double? TimeListening { get; init; }
    public double? StartTime { get; init; }
    public double? CurrentTime { get; init; }
    public double? Duration { get; init; }
    public double? StartedAt { get; init; }
    public double? UpdatedAt { get; init; }
    public SessionDevice? DeviceInfo { get; init; }

    [JsonIgnore]
    public DateTimeOffset? UpdatedDate => (UpdatedAt ?? StartedAt) is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null;

    [JsonIgnore]
    public string DeviceDescription
    {
        get
        {
            if (DeviceInfo is not { } d) return "";
            var device = d.DeviceName ?? string.Join(" ", new[] { d.Manufacturer, d.Model }.Where(s => !string.IsNullOrEmpty(s)));
            var browser = d.BrowserName is { } b ? $"{b} on {d.OsName}".Trim() : null;
            return string.Join(" · ", new[] { d.ClientName, string.IsNullOrEmpty(device) ? browser : device }
                .Where(s => !string.IsNullOrEmpty(s)));
        }
    }
}

public sealed class SessionUser
{
    public required string Id { get; init; }
    public string Username { get; init; } = "";
}

public sealed class SessionDevice
{
    public string? ClientName { get; init; }
    public string? DeviceName { get; init; }
    public string? OsName { get; init; }
    public string? Model { get; init; }
    public string? Manufacturer { get; init; }
    public string? BrowserName { get; init; }
}

public sealed class SessionsPage
{
    public int Total { get; init; }
    public int NumPages { get; init; }
    public int Page { get; init; }

    [JsonConverter(typeof(LossyListConverter<ListeningSession>))]
    public List<ListeningSession> Sessions { get; init; } = [];
}

public sealed class ServerBackup
{
    public required string Id { get; init; }
    public string? Filename { get; init; }
    public long? FileSize { get; init; }
    public double? CreatedAt { get; init; }
    public string? ServerVersion { get; init; }

    [JsonIgnore] public DateTimeOffset? CreatedDate => CreatedAt is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null;
}

public sealed class BackupsResponse
{
    [JsonConverter(typeof(LossyListConverter<ServerBackup>))]
    public List<ServerBackup> Backups { get; init; } = [];
}

public sealed record UserChanges
{
    public string? Username { get; init; }
    public string? Password { get; init; }
    public string? Type { get; init; }
    public bool? IsActive { get; init; }
    public Dictionary<string, bool>? Permissions { get; init; }

    public Dictionary<string, object> Body()
    {
        var body = new Dictionary<string, object>();
        if (Username is not null) body["username"] = Username;
        if (Password is not null) body["password"] = Password;
        if (Type is not null) body["type"] = Type;
        if (IsActive is { } active) body["isActive"] = active;
        if (Permissions is not null) body["permissions"] = Permissions;
        return body;
    }
}
