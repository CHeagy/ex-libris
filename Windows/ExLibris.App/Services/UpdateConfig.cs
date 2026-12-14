namespace ExLibris.App.Services;

/// <summary>Where Ex Libris looks for updates, and the key their signatures are checked with.</summary>
public static class UpdateConfig
{
    /// <summary>
    /// The update server's folder for Ex Libris. Each platform has its own folder in it: Windows
    /// builds read windows/setup-x64.json (or setup-arm64.json), with the installers beside it;
    /// mac/ is left for the Mac app. (windows/latest-x64.json is the older zip-based file, read by
    /// copies installed from the 0.2.0 zip.) Empty: no update checking in this build.
    /// </summary>
    public const string BaseUrl = "https://lyfa.in/updates/exlibris/";

    /// <summary>This build's platform, as update files name it: "windows-x64" or "windows-arm64".</summary>
    public static string Platform => "windows-" + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    /// <summary>
    /// The public half of the release signing key (Tools/ReleaseSigner keygen). The private half is
    /// kept encrypted on the PC that builds releases, never in the repository.
    /// </summary>
    public const string PublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEGqh+8X9R+ezuW6ZRNevJ/9cjm+hQtZyZ6WTDd0m9RI8XGjC1paOqVxUWsRIV7jtSSYVUleqvimgSiqMf6w1/3w==";

    /// <summary>
    /// The address of this platform's update file. The EXLIBRIS_UPDATE_FEED environment variable
    /// replaces it, for testing; updates must still be signed by the key above.
    /// </summary>
    public static string? Feed =>
        Environment.GetEnvironmentVariable("EXLIBRIS_UPDATE_FEED") is { Length: > 0 } test ? test
            : BaseUrl.Length > 0 ? $"{BaseUrl.TrimEnd('/')}/windows/setup-{Platform["windows-".Length..]}.json" : null;
}
