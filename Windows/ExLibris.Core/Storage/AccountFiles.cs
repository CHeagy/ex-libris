using ExLibris.Core.Diagnostics;

namespace ExLibris.Core.Storage;

public static class AccountFiles
{
    /// <summary>Moves an account's files from one place to another, leaving any that are already there.</summary>
    public static void Move(AccountPaths from, AccountPaths to)
    {
        foreach (var (source, target) in from.All.Zip(to.All))
        {
            try
            {
                var isFolder = Directory.Exists(source);
                if (!isFolder && !File.Exists(source) || File.Exists(target) || Directory.Exists(target)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (isFolder) Directory.Move(source, target); else File.Move(source, target);
                Log.Info($"Moved {Path.GetFileName(source)} to the account's folder");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Couldn't move {source} to the account's folder", e);
            }
        }
    }

    /// <summary>Deletes an account's files except its downloads, which stay for when it's signed in to again.</summary>
    public static void DeleteAllButDownloads(AccountPaths paths)
    {
        foreach (var path in paths.All.Where(p => p != paths.DownloadsFolder))
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Couldn't delete {path}", e);
            }
        }
        DeleteIfEmpty(Path.Combine(paths.Folder, "Cache"));
        DeleteIfEmpty(paths.Folder);
    }

    private static void DeleteIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't delete {folder}", e);
        }
    }
}
