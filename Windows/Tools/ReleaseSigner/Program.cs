using System.Security.Cryptography;
using ExLibris.Core.Updates;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;

// The release signing key: an ECDSA P-256 key kept in %USERPROFILE%\.exlibris-release, encrypted
// to this Windows account (it can't be read signed in as anyone else, or on another PC). Never
// put it in the repository. The app carries the public half and installs only updates it signed.
//
//   ReleaseSigner keygen                 make the key (once); prints the public key for UpdateConfig.cs
//   ReleaseSigner pubkey                 print the public key again
//   ReleaseSigner sign <zip> <platform> <version> <manifest.json> [notes]
//                                        write the signed update file for <zip>; platform is
//                                        windows-x64 or windows-arm64

var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".exlibris-release");
var keyFile = Path.Combine(folder, "update-signing-key.dat");

try
{
    switch (args.FirstOrDefault())
    {
        case "keygen":
            if (File.Exists(keyFile)) return Fail($"There's already a key at {keyFile}. Making a new one would stop installed copies from accepting updates.");
            using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
            {
                Directory.CreateDirectory(folder);
                await File.WriteAllBytesAsync(keyFile, await ProtectAsync(key.ExportPkcs8PrivateKey()));
                Console.WriteLine($"Key saved (encrypted to this Windows account) to {keyFile}");
                Console.WriteLine($"Public key: {Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())}");
            }
            return 0;

        case "pubkey":
            using (var key = await LoadAsync()) Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
            return 0;

        case "sign" when args.Length is 5 or 6:
            var zip = args[1];
            byte[] hash;
            await using (var stream = File.OpenRead(zip)) hash = await SHA256.HashDataAsync(stream);
            var manifest = new UpdateManifest
            {
                Platform = args[2],
                Version = args[3],
                Url = Path.GetFileName(zip),
                Sha256 = Convert.ToHexString(hash).ToLowerInvariant(),
                Size = new FileInfo(zip).Length,
                Notes = args.Length == 6 ? args[5] : "",
                Published = DateTimeOffset.UtcNow,
            };
            using (var key = await LoadAsync()) manifest.Sign(key);
            await File.WriteAllTextAsync(args[4], manifest.ToJson());
            Console.WriteLine($"Signed {Path.GetFileName(zip)} as {manifest.Platform} version {manifest.Version}: {args[4]}");
            return 0;

        default:
            return Fail("Use: ReleaseSigner keygen | pubkey | sign <zip> <platform> <version> <manifest.json> [notes]");
    }
}
catch (Exception e)
{
    return Fail(e.Message);
}

async Task<ECDsa> LoadAsync()
{
    if (!File.Exists(keyFile)) throw new InvalidOperationException($"No signing key at {keyFile}. Run: ReleaseSigner keygen");
    var key = ECDsa.Create();
    key.ImportPkcs8PrivateKey(await UnprotectAsync(await File.ReadAllBytesAsync(keyFile)), out _);
    return key;
}

static async Task<byte[]> ProtectAsync(byte[] data)
{
    var buffer = await new DataProtectionProvider("LOCAL=user").ProtectAsync(CryptographicBuffer.CreateFromByteArray(data));
    CryptographicBuffer.CopyToByteArray(buffer, out var result);
    return result;
}

static async Task<byte[]> UnprotectAsync(byte[] data)
{
    var buffer = await new DataProtectionProvider().UnprotectAsync(CryptographicBuffer.CreateFromByteArray(data));
    CryptographicBuffer.CopyToByteArray(buffer, out var result);
    return result;
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
