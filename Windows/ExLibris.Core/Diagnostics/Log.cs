namespace ExLibris.Core.Diagnostics;

/// <summary>
/// A plain text log in %LOCALAPPDATA%\ExLibris\Logs, for working out what went wrong.
/// Never pass it passwords, tokens or whole server answers.
/// </summary>
public static class Log
{
    private static readonly object Lock = new();
    private const long MaxBytes = 1_000_000;

    public static void Info(string message) => Write("INFO ", message, null);
    public static void Error(string message, Exception? error = null, bool withStack = false) => Write("ERROR", message, error, withStack);

    private static void Write(string level, string message, Exception? error, bool withStack = false)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}";
        if (error is not null) line += withStack ? $" | {error}" : $" | {error.GetType().Name}: {error.Message}";
        System.Diagnostics.Debug.WriteLine(line);
        try
        {
            lock (Lock)
            {
                var folder = Storage.AppPaths.LogFolder;
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, "exlibris.log");
                // Keep one older file, so the log never grows without limit.
                if (File.Exists(file) && new FileInfo(file).Length > MaxBytes)
                    File.Move(file, Path.Combine(folder, "exlibris.old.log"), overwrite: true);
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
