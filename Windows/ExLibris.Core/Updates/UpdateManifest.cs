using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ExLibris.Core.Updates;

public sealed class UpdateManifest
{
    public required string Platform { get; init; }
    public required string Version { get; init; }
    public required string Url { get; init; }
    public required string Sha256 { get; init; }
    public required long Size { get; init; }
    public string Notes { get; init; } = "";
    public DateTimeOffset Published { get; init; }
    public string? Signature { get; set; }

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public byte[] SignedBytes() =>
        Encoding.UTF8.GetBytes($"ExLibris update v1\n{Platform}\n{Version}\n{Sha256.ToLowerInvariant()}\n{Size}\n{Notes}");

    public void Sign(ECDsa key) =>
        Signature = Convert.ToBase64String(key.SignData(SignedBytes(), HashAlgorithmName.SHA256));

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

    public static Version? ParseVersion(string? text) =>
        System.Version.TryParse(text?.Split('+', '-')[0], out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public static UpdateManifest FromJson(byte[] json) =>
        JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions) ?? throw new JsonException("Empty update file");
}
