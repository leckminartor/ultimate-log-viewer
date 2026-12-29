using System.Text.Json;
using UltimateLogViewer.Models;

namespace UltimateLogViewer.Services;

public sealed class ScanCacheData
{
    public int Version { get; set; } = ScanCache.CurrentVersion;
    public DateTime SavedAtUtc { get; set; }
    public bool ScanOnStartup { get; set; } = true;
    public bool FullFastScan { get; set; } = true;
    public bool HideCacheLogs { get; set; } = true;
    public bool GroupByApp { get; set; } = true;
    public List<string> IncludedDrives { get; set; } = new();
    public List<string> ExcludedFolders { get; set; } = new();
    public List<CachedLogFile> Files { get; set; } = new();
    public List<CachedVolume> Volumes { get; set; } = new();
}

public sealed class CachedVolume
{
    public string Root { get; set; } = string.Empty;
    public uint SerialNumber { get; set; }
    public ulong JournalId { get; set; }
    public long NextUsn { get; set; }
}

public sealed class CachedLogFile
{
    public string FullPath { get; set; } = string.Empty;
    public long Length { get; set; }
    public DateTime LastWriteTimeUtc { get; set; }
}

public sealed record ScanCacheLoadResult(
    DateTime SavedAtUtc,
    bool ScanOnStartup,
    bool FullFastScan,
    bool HideCacheLogs,
    bool GroupByApp,
    IReadOnlyList<string> IncludedDrives,
    IReadOnlyList<string> ExcludedFolders,
    List<LogFileEntry> Entries,
    IReadOnlyDictionary<string, VolumeScanKey> Volumes);

/// <summary>
/// Saves the found log files and the startup setting to a small JSON file in
/// the user's local app data folder. The file is replaced atomically so a
/// crash or power loss cannot leave a half-written cache.
/// </summary>
public sealed class ScanCache
{
    // Version 2 added the optional volume markers. Version 1 files load without
    // them, so a saved list from an older app version is still shown at startup.
    public const int CurrentVersion = 1;
    private const long MaxCacheBytes = 64L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public ScanCache(string? cachePath = null)
    {
        CachePath = cachePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UltimateLogViewer",
            "scan-cache.json");
    }

    public string CachePath { get; }

    public ScanCacheLoadResult? Load()
    {
        try
        {
            var file = new FileInfo(CachePath);
            if (!file.Exists || file.Length == 0 || file.Length > MaxCacheBytes)
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(CachePath);
            ScanCacheData? data = JsonSerializer.Deserialize<ScanCacheData>(bytes, JsonOptions);
            if (data is null || data.Version != CurrentVersion)
            {
                return null;
            }

            var entries = new List<LogFileEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (data.Files is not null)
            {
                foreach (CachedLogFile? cached in data.Files)
                {
                    if (cached is null || string.IsNullOrWhiteSpace(cached.FullPath))
                    {
                        continue;
                    }

                    string fullPath;
                    try
                    {
                        fullPath = Path.GetFullPath(cached.FullPath);
                    }
                    catch
                    {
                        continue;
                    }

                    if (!fullPath.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || !seen.Add(fullPath))
                    {
                        continue;
                    }

                    string fileName = Path.GetFileName(fullPath);
                    string folderPath = Path.GetDirectoryName(fullPath) ?? string.Empty;
                    entries.Add(new LogFileEntry(
                        fullPath,
                        fileName,
                        folderPath,
                        Math.Max(0, cached.Length),
                        cached.LastWriteTimeUtc));
                }
            }

            Sort(entries);

            // Saved volume markers are only used when they have an exact drive
            // root format. Anything else is ignored and the drive is read in full.
            var volumes = new Dictionary<string, VolumeScanKey>(StringComparer.OrdinalIgnoreCase);
            if (data.Volumes is not null)
            {
                foreach (CachedVolume? volume in data.Volumes)
                {
                    if (volume is null || !IsDriveRoot(volume.Root) || volume.NextUsn < 0)
                    {
                        continue;
                    }

                    volumes[volume.Root] = new VolumeScanKey(
                        volume.Root,
                        volume.SerialNumber,
                        volume.JournalId,
                        volume.NextUsn);
                }
            }

            // Options added in later versions are optional in old cache files.
            // Without them the app uses the defaults: all drives, no excluded folders.
            var includedDrives = new List<string>();
            if (data.IncludedDrives is not null)
            {
                foreach (string? drive in data.IncludedDrives)
                {
                    string root = ScanScope.NormalizeDriveRoot(drive);
                    if (root.Length > 0 && !includedDrives.Contains(root, StringComparer.OrdinalIgnoreCase))
                    {
                        includedDrives.Add(root);
                    }
                }
            }

            var excludedFolders = new List<string>();
            if (data.ExcludedFolders is not null)
            {
                foreach (string? folder in data.ExcludedFolders)
                {
                    string full = ScanScope.NormalizeFolder(folder);
                    if (full.Length > 0 && !excludedFolders.Contains(full, StringComparer.OrdinalIgnoreCase))
                    {
                        excludedFolders.Add(full);
                    }
                }
            }

            DateTime savedAt = data.SavedAtUtc.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(data.SavedAtUtc, DateTimeKind.Utc)
                : data.SavedAtUtc.ToUniversalTime();
            return new ScanCacheLoadResult(
                savedAt,
                data.ScanOnStartup,
                data.FullFastScan,
                data.HideCacheLogs,
                data.GroupByApp,
                includedDrives,
                excludedFolders,
                entries,
                volumes);
        }
        catch
        {
            // A damaged or unreadable cache must never stop the app from starting.
            return null;
        }
    }

    public DateTime? Save(
        IReadOnlyList<LogFileEntry> entries,
        bool scanOnStartup,
        bool fullFastScan,
        IReadOnlyDictionary<string, VolumeScanKey>? volumes = null,
        bool hideCacheLogs = true,
        bool groupByApp = true,
        ScanScope? scope = null)
    {
        try
        {
            DateTime savedAtUtc = DateTime.UtcNow;
            var data = new ScanCacheData
            {
                Version = CurrentVersion,
                SavedAtUtc = savedAtUtc,
                ScanOnStartup = scanOnStartup,
                FullFastScan = fullFastScan,
                HideCacheLogs = hideCacheLogs,
                GroupByApp = groupByApp,
                Files = new List<CachedLogFile>(entries.Count),
            };

            if (scope is not null)
            {
                data.IncludedDrives = new List<string>(scope.IncludedDrives);
                data.ExcludedFolders = new List<string>(scope.ExcludedFolders);
            }

            if (volumes is not null)
            {
                data.Volumes = new List<CachedVolume>(volumes.Count);
                foreach (VolumeScanKey volume in volumes.Values)
                {
                    if (!IsDriveRoot(volume.Root) || volume.NextUsn < 0)
                    {
                        continue;
                    }

                    data.Volumes.Add(new CachedVolume
                    {
                        Root = volume.Root,
                        SerialNumber = volume.SerialNumber,
                        JournalId = volume.JournalId,
                        NextUsn = volume.NextUsn,
                    });
                }
            }

            foreach (LogFileEntry entry in entries)
            {
                data.Files.Add(new CachedLogFile
                {
                    FullPath = entry.FullPath,
                    Length = entry.Length,
                    LastWriteTimeUtc = entry.LastWriteTimeUtc,
                });
            }

            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonOptions);
            string? directory = Path.GetDirectoryName(CachePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = CachePath + ".tmp";
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, CachePath, overwrite: true);
            return savedAtUtc;
        }
        catch
        {
            // The app keeps working in memory if the cache cannot be written.
            return null;
        }
    }

    private static bool IsDriveRoot(string? root)
    {
        return root is not null &&
            root.Length == 3 &&
            char.IsAsciiLetter(root[0]) &&
            root[1] == ':' &&
            root[2] == '\\';
    }

    public static void Sort(List<LogFileEntry> entries)
    {
        entries.Sort(static (a, b) =>
        {
            int result = b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
            if (result != 0)
            {
                return result;
            }

            result = StringComparer.OrdinalIgnoreCase.Compare(a.FileName, b.FileName);
            if (result != 0)
            {
                return result;
            }

            return StringComparer.OrdinalIgnoreCase.Compare(a.FullPath, b.FullPath);
        });
    }
}
