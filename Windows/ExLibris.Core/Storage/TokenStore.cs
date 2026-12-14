using System.Runtime.InteropServices;
using Windows.Security.Credentials;

namespace ExLibris.Core.Storage;

public interface ITokenStore
{
    string? Get(string name);
    void Set(string name, string? value);
}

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
            catch (COMException) { return null; }
        }
    }

    public void Set(string name, string? value)
    {
        lock (_lock)
        {
            try { _vault.Remove(_vault.Retrieve(Resource, name)); }
            catch (COMException) { }
            if (!string.IsNullOrEmpty(value)) _vault.Add(new PasswordCredential(Resource, name, value));
        }
    }
}

public sealed class MemoryTokenStore : ITokenStore
{
    private readonly Dictionary<string, string> _values = [];
    public string? Get(string name) { lock (_values) return _values.GetValueOrDefault(name); }
    public void Set(string name, string? value)
    {
        lock (_values) { if (value is null) _values.Remove(name); else _values[name] = value; }
    }
}
