namespace ExLibris.App.Services;

public static class UpdateConfig
{
    public const string BaseUrl = "https://lyfa.in/updates/exlibris/";

    public static Uri Changes(string version) => new($"https://lyfa.in/exlibris/changelog.html#windows-{version}");

    public static string Platform => "windows-" + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    public const string PublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEGqh+8X9R+ezuW6ZRNevJ/9cjm+hQtZyZ6WTDd0m9RI8XGjC1paOqVxUWsRIV7jtSSYVUleqvimgSiqMf6w1/3w==";

    public static string? Feed =>
        Environment.GetEnvironmentVariable("EXLIBRIS_UPDATE_FEED") is { Length: > 0 } test ? test
            : BaseUrl.Length > 0 ? $"{BaseUrl.TrimEnd('/')}/windows/setup-{Platform["windows-".Length..]}.json" : null;
}
