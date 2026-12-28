using System.Data.OleDb;
using UltimateLogViewer.Models;

namespace UltimateLogViewer.Services;

/// <summary>
/// Gets .log files from the Windows Search index as a fast first pass.
/// The index can miss files in places it does not watch, so the folder scan
/// still runs after this pass and completes the list.
/// </summary>
public sealed class WindowsSearchFinder
{
    private const string ConnectionString =
        "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";

    private const string QueryText =
        "SELECT System.ItemUrl FROM SYSTEMINDEX " +
        "WHERE System.FileExtension = '.log' AND System.ItemType = '.log'";

    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(8);

    public async Task<IReadOnlyList<LogFileEntry>> FindAsync(CancellationToken cancellationToken)
    {
        Task<List<LogFileEntry>> query = Task.Run(() => Query(cancellationToken), cancellationToken);
        try
        {
            return await query.WaitAsync(QueryTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The index is busy. Let the folder scan do the work instead.
            _ = query.ContinueWith(
                static task => _ = task.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default);
            return Array.Empty<LogFileEntry>();
        }
    }

    private static List<LogFileEntry> Query(CancellationToken cancellationToken)
    {
        var results = new List<LogFileEntry>();
        string[] roots = GetFixedDriveRoots();
        if (roots.Length == 0)
        {
            return results;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var connection = new OleDbConnection(ConnectionString);
        connection.Open();

        using OleDbCommand command = connection.CreateCommand();
        command.CommandTimeout = 5;
        command.CommandText = QueryText;

        using OleDbDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.IsDBNull(0))
            {
                continue;
            }

            string? path = FromFileUrl(reader.GetValue(0) as string);
            if (path is null || !path.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? root = MatchRoot(path, roots);
            if (root is null || HasSkippedFolder(path, root))
            {
                continue;
            }

            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || (info.Attributes & FileAttributes.Directory) != 0)
                {
                    continue;
                }

                string fullPath = info.FullName;
                if (!seen.Add(fullPath))
                {
                    continue;
                }

                string folderPath = Path.GetDirectoryName(fullPath) ?? root;
                results.Add(new LogFileEntry(
                    fullPath,
                    info.Name,
                    folderPath,
                    info.Length,
                    info.LastWriteTimeUtc));
            }
            catch
            {
                // The index can hold stale or blocked entries. Skip them.
            }
        }

        return results;
    }

    /// <summary>
    /// System.ItemUrl is a canonical URL such as file:C:/Users/name/app.log.
    /// System.ItemPathDisplay must not be used here because it shows localized
    /// folder names (for example C:\Benutzer\...) that do not exist on disk.
    /// </summary>
    private static string? FromFileUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        string value = url.Trim();
        if (!value.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        value = value.Substring(5);
        if (value.StartsWith("//", StringComparison.Ordinal))
        {
            value = value.Substring(2);
        }

        if (value.Length >= 3 && value[0] == '/' && char.IsLetter(value[1]) && value[2] == ':')
        {
            value = value.Substring(1);
        }

        try
        {
            value = Uri.UnescapeDataString(value).Replace('/', '\\');
        }
        catch
        {
            return null;
        }

        return Path.IsPathFullyQualified(value) ? value : null;
    }

    private static string[] GetFixedDriveRoots()
    {
        var roots = new List<string>();
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (drive.IsReady && drive.DriveType == DriveType.Fixed)
                {
                    roots.Add(drive.RootDirectory.FullName);
                }
            }
        }
        catch
        {
            // A drive list problem just disables the fast first pass.
        }

        return roots.ToArray();
    }

    private static string? MatchRoot(string path, string[] roots)
    {
        foreach (string root in roots)
        {
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return root;
            }
        }

        return null;
    }

    private static bool HasSkippedFolder(string path, string root)
    {
        if (path.Length <= root.Length)
        {
            return false;
        }

        string relative = path.Substring(root.Length);
        int lastSeparator = relative.LastIndexOf('\\');
        if (lastSeparator <= 0)
        {
            return false;
        }

        foreach (string part in relative.Substring(0, lastSeparator).Split('\\'))
        {
            if (LogScanner.IsSkippedFolder(part))
            {
                return true;
            }
        }

        return false;
    }
}
