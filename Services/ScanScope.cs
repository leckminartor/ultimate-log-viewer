namespace UltimateLogViewer.Services;

/// <summary>
/// Limits what the scan covers. An empty drive list means all fixed drives.
/// Excluded folders and their subfolders are never scanned or listed.
/// </summary>
public sealed record ScanScope(IReadOnlyList<string> IncludedDrives, IReadOnlyList<string> ExcludedFolders)
{
    public static readonly ScanScope Default = new(Array.Empty<string>(), Array.Empty<string>());

    public static ScanScope Create(IEnumerable<string>? includedDrives, IEnumerable<string>? excludedFolders)
    {
        var drives = new List<string>();
        if (includedDrives is not null)
        {
            foreach (string drive in includedDrives)
            {
                string root = NormalizeDriveRoot(drive);
                if (root.Length > 0 && !drives.Contains(root, StringComparer.OrdinalIgnoreCase))
                {
                    drives.Add(root);
                }
            }
        }

        var folders = new List<string>();
        if (excludedFolders is not null)
        {
            foreach (string folder in excludedFolders)
            {
                string full = NormalizeFolder(folder);
                if (full.Length > 0 && !folders.Contains(full, StringComparer.OrdinalIgnoreCase))
                {
                    folders.Add(full);
                }
            }
        }

        drives.Sort(StringComparer.OrdinalIgnoreCase);
        folders.Sort(StringComparer.OrdinalIgnoreCase);
        return new ScanScope(drives.ToArray(), folders.ToArray());
    }

    public bool AllowsDrive(string? root)
    {
        if (IncludedDrives.Count == 0)
        {
            return true;
        }

        string normalized = NormalizeDriveRoot(root ?? string.Empty);
        if (normalized.Length == 0)
        {
            return false;
        }

        foreach (string drive in IncludedDrives)
        {
            if (string.Equals(NormalizeDriveRoot(drive), normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsExcluded(string? folderPath)
    {
        if (ExcludedFolders.Count == 0 || string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(folderPath);
        }
        catch
        {
            return false;
        }

        foreach (string excluded in ExcludedFolders)
        {
            if (IsSameOrUnder(full, excluded))
            {
                return true;
            }
        }

        return false;
    }

    public bool AllowsPath(string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        string root;
        string? folder;
        try
        {
            string full = Path.GetFullPath(fullPath);
            root = Path.GetPathRoot(full) ?? string.Empty;
            folder = Path.GetDirectoryName(full);
        }
        catch
        {
            return false;
        }

        return AllowsDrive(root) && !IsExcluded(folder);
    }

    public bool SameAs(ScanScope? other)
    {
        if (other is null)
        {
            return false;
        }

        return ListEquals(IncludedDrives, other.IncludedDrives) && ListEquals(ExcludedFolders, other.ExcludedFolders);
    }

    public static string NormalizeDriveRoot(string? root)
    {
        string text = (root ?? string.Empty).Trim();
        if (text.Length == 2 && text[1] == ':' && char.IsAsciiLetter(text[0]))
        {
            text += "\\";
        }

        if (text.Length == 3 && text[1] == ':' && text[2] == '\\' && char.IsAsciiLetter(text[0]))
        {
            return char.ToUpperInvariant(text[0]) + @":\";
        }

        return string.Empty;
    }

    public static string NormalizeFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return string.Empty;
        }

        try
        {
            string full = Path.GetFullPath(folder.Trim());
            if (full.Length <= 3)
            {
                return NormalizeDriveRoot(full);
            }

            return full.TrimEnd('\\', '/');
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool IsSameOrUnder(string path, string folder)
    {
        string p = path.TrimEnd('\\', '/');
        string f = folder.TrimEnd('\\', '/');
        if (p.Equals(f, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ListEquals(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        string[] leftSorted = left.ToArray();
        string[] rightSorted = right.ToArray();
        Array.Sort(leftSorted, StringComparer.OrdinalIgnoreCase);
        Array.Sort(rightSorted, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < leftSorted.Length; i++)
        {
            if (!string.Equals(leftSorted[i], rightSorted[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}
