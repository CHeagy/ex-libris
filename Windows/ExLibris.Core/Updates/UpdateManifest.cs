using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ExLibris.Core.Updates;

/// <summary>
/// The small file on the update server that says what the latest version is for one platform, such
/// as windows/latest-x64.json. <see cref="Signature"/> is an ECDSA P-256 signature, by the release
/// signing key, over the platform, version, the zip's SHA-256 and size, and the notes, so a changed
/// file or zip is refused, and so is one made for another platform.
/// </summary>
public sealed class UpdateManifest
{
    /// <summary>What it's for: "windows-x64", "windows-arm64" (a Mac build would have its own).</summary>
    public required string Platform { get; init; }
    public required string Version { get; init; }
    /// <summary>Where the zip is: a full https:// address, or a name next to the manifest.</summary>
    public required string Url { get; init; }
    /// <summary>The zip's SHA-256, as hex.</summary>
    public required string Sha256 { get; init; }
    public required long Size { get; init; }
    /// <summary>What's new, in a sentence or two.</summary>
    public string Notes { get; init; } = "";
    public DateTimeOffset Published { get; init; }
    public string? Signature { get; set; }

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>What the signature covers.</summary>
    public byte[] SignedBytes() =>
        Encoding.UTF8.GetBytes($"ExLibris update v1\n{Platform}\n{Version}\n{Sha256.ToLowerInvariant()}\n{Size}\n{Notes}");

    public void Sign(ECDsa key) =>
        Signature = Convert.ToBase64String(key.SignData(SignedBytes(), HashAlgorithmName.SHA256));

    /// <summary>Whether <see cref="Signature"/> was made by the private half of <paramref name="publicKey"/> (base64 SubjectPublicKeyInfo).</summary>
    public bool HasValidSignature(string publicKey)
    {
        if (string.IsNullOrEmpty(Signature) || string.IsNullOrEmpty(publicKey)) return false;
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return key.VerifyData(SignedBytes(), Convert.FromBase64String(Signature), HashAlgorithmName.SHA256);
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return false;
        }
    }

    /// <summary>"0.2.0" as a comparable version; null if it isn't one.</summary>
    public static Version? ParseVersion(string? text) =>
        System.Version.TryParse(text?.Split('+', '-')[0], out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public static UpdateManifest FromJson(byte[] json) =>
        JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions) ?? throw new JsonException("Empty update file");
}
