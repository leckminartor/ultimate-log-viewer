using UltimateLogViewer.Models;

namespace UltimateLogViewer.Services;

/// <summary>
/// Finds cache log files that browsers, game launchers and web view apps write
/// in large numbers. These files are hidden from the list by default.
/// </summary>
public static class LogNoise
{
    private static readonly HashSet<string> NoiseFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache",
        "Code Cache",
        "GPUCache",
        "DawnCache",
        "ShaderCache",
        "CacheStorage",
        "Service Worker",
        "IndexedDB",
        "Local Storage",
        "Session Storage",
        "Crashpad",
        "Crash Reports",
        "Temp",
        "INetCache",
        "WebCache",
        "Temporary Internet Files",
        "Package Cache",
    };

    private static readonly HashSet<string> NoiseFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome_debug.log",
        "debug.log",
        "d3d11.log",
        "dxgi.log",
        "mojo.log",
        "tsan.log",
    };

    public static bool IsNoise(LogFileEntry entry)
    {
        if (NoiseFiles.Contains(entry.FileName))
        {
            return true;
        }

        return IsNoiseFolder(entry.FolderPath);
    }

    public static bool IsNoiseFolder(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath))
        {
            return false;
        }

        foreach (string segment in folderPath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (NoiseFolders.Contains(segment))
            {
                return true;
            }
        }

        return false;
    }
}
