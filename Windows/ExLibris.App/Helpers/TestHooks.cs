namespace ExLibris.App.Helpers;

public static class TestHooks
{
#if DEBUG
    public static bool Enabled { get; } = true;
#else
    public static bool Enabled { get; } = Environment.GetEnvironmentVariable("EXLIBRIS_TEST_HOOKS") == "1";
#endif

    private static readonly string[] Args = Enabled ? Environment.GetCommandLineArgs() : [];

    public static bool Has(string flag) => Args.Contains(flag);

    public static string? Value(string name) =>
        Args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];
}
