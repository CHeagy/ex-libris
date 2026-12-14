using System.Runtime.InteropServices;
using Windows.Security.Credentials;

namespace ExLibris.Core.Storage;

/// <summary>Keeps the sign-in tokens somewhere safe.</summary>
public interface ITokenStore
{
    string? Get(string name);
    /// <summary>Saves a token, or removes it when <paramref name="value"/> is null.</summary>
    void Set(string name, string? value);
}

/// <summary>
/// The Windows Credential Locker. Entries appear in Control Panel → Credential Manager →
/// Web Credentials as "ExLibris", and are encrypted for this Windows account.
/// </summary>
public sealed class PasswordVaultTokenStore : ITokenStore
{
    private const string Resource = "ExLibris";
    private readonly PasswordVault _vault = new();
    private readonly object _lock = new();

    public string? Get(string name)
    {
        lock (_lock)
        {
            try
            {
                var credential = _vault.Retrieve(Resource, name);
                credential.RetrievePassword();
                return string.IsNullOrEmpty(credential.Password) ? null : credential.Password;
            }
            catch (COMException) { return null; } // not there
        }
    }

    public void Set(string name, string? value)
    {
        lock (_lock)
        {
            try { _vault.Remove(_vault.Retrieve(Resource, name)); }
            catch (COMException) { } // nothing to remove
            if (!string.IsNullOrEmpty(value)) _vault.Add(new PasswordCredential(Resource, name, value));
        }
    }
}

/// <summary>Tokens held in memory only (tests).</summary>
public sealed class MemoryTokenStore : ITokenStore
{
    private readonly Dictionary<string, string> _values = [];
    public string? Get(string name) { lock (_values) return _values.GetValueOrDefault(name); }
    public void Set(string name, string? value)
    {
        lock (_values) { if (value is null) _values.Remove(name); else _values[name] = value; }
    }
}
