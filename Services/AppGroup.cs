namespace UltimateLogViewer.Services;

/// <summary>
/// Finds the app or folder name that a log file belongs to. The list can group
/// files by this name so files of the same app stay together.
/// </summary>
public static class AppGroup
{
    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "logs",
        "log",
        "logfiles",
        "logfile",
        "log-files",
        "_logs",
        "logging",
    };

    public static string GetGroupName(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return "Other";
        }

        string full;
        try
        {
            full = Path.GetFullPath(folderPath);
        }
        catch
        {
            return "Other";
        }

        string[] parts = full.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return "Other";
        }

        if (parts.Length == 1)
        {
            return parts[0];
        }

        // Logs below AppData belong to the first folder after Local, Roaming or
        // LocalLow. For packaged apps the package folder name is used.
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (!parts[i].Equals("AppData", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int j = i + 1;
            if (j < parts.Length && (parts[j].Equals("Local", StringComparison.OrdinalIgnoreCase) ||
                parts[j].Equals("Roaming", StringComparison.OrdinalIgnoreCase) ||
                parts[j].Equals("LocalLow", StringComparison.OrdinalIgnoreCase)))
            {
                j++;
            }

            if (j < parts.Length && parts[j].Equals("Packages", StringComparison.OrdinalIgnoreCase))
            {
                j++;
            }

            for (int k = j; k < parts.Length; k++)
            {
                if (!GenericNames.Contains(parts[k]))
                {
                    return parts[k];
                }
            }

            return i > 0 ? parts[i - 1] : parts[i];
        }

        // Other paths use the folder that holds the logs. A generic folder name
        // like "logs" is skipped so the app folder above it is used.
        int end = parts.Length - 1;
        while (end > 0 && GenericNames.Contains(parts[end]))
        {
            end--;
        }

        return parts[end];
    }
}
