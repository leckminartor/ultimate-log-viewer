using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using UltimateLogViewer.Models;

namespace UltimateLogViewer.Services;

public sealed record NtfsFileTableScanResult(
    int Count,
    HashSet<string> CoveredRoots,
    IReadOnlyDictionary<string, VolumeScanKey> Volumes);

/// <summary>
/// Change marker of one volume. The volume serial number, the USN journal ID
/// and the next USN (where the next change is written) stay the same when
/// nothing on the volume was changed.
/// </summary>
public sealed record VolumeScanKey(string Root, uint SerialNumber, ulong JournalId, long NextUsn);

/// <summary>
/// Result data of the last full fast scan: the change marker of each volume
/// and the log files that were found on it. A volume whose marker is unchanged
/// gets its saved files back without reading its file table.
/// </summary>
public sealed record FastScanCache(
    IReadOnlyDictionary<string, VolumeScanKey> Volumes,
    IReadOnlyList<LogFileEntry> Entries);

/// <summary>
/// Full fast scan for NTFS drives. It reads the NTFS file table (MFT) directly
/// from each fixed NTFS volume. This needs administrator rights. If a volume
/// cannot be read, its root is not reported as covered, so the normal folder
/// scan covers it instead.
/// </summary>
public sealed class NtfsFileTableFinder
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint FileShareDelete = 0x00000004;
    private const uint OpenExisting = 3;
    private const uint FsctlQueryUsnJournal = 0x000900F4;

    private sealed record VolumeResult(string Root, List<LogFileEntry> Entries, VolumeScanKey? Key);

    public static bool IsAdministrator()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public NtfsFileTableScanResult Find(
        Action<LogFileEntry> onFound,
        Action<string, int> onProgress,
        CancellationToken cancellationToken,
        FastScanCache? previous = null,
        IReadOnlySet<string>? allowedRoots = null)
    {
        var coveredRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var volumes = new Dictionary<string, VolumeScanKey>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        string[] roots = GetFixedNtfsRoots(allowedRoots);
        if (roots.Length == 0)
        {
            return new NtfsFileTableScanResult(0, coveredRoots, volumes);
        }

        foreach (string root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            onProgress("NTFS file table  " + root, 0);
        }

        // Each volume is read on its own thread so the drives are scanned at the same time.
        var tasks = new Task<VolumeResult?>[roots.Length];
        for (int i = 0; i < roots.Length; i++)
        {
            string root = roots[i];
            tasks[i] = Task.Run(() => ScanVolume(root, previous, cancellationToken), CancellationToken.None);
        }

        // Report each drive as soon as its file table read is done. A slow drive
        // does not hold back the results of the other drives.
        var remaining = new List<Task<VolumeResult?>>(tasks);
        while (remaining.Count > 0)
        {
            Task<VolumeResult?> finished = Task.WhenAny(remaining).GetAwaiter().GetResult();
            remaining.Remove(finished);

            if (!finished.IsCompletedSuccessfully || finished.Result is not VolumeResult result)
            {
                // A failed volume is skipped. The folder scan covers it.
                continue;
            }

            coveredRoots.Add(result.Root);
            if (result.Key is not null)
            {
                volumes[result.Root] = result.Key;
            }

            foreach (LogFileEntry entry in result.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                count++;
                onFound(entry);
            }

            onProgress("NTFS file table  " + result.Root, count);
        }

        cancellationToken.ThrowIfCancellationRequested();
        onProgress("NTFS file table", count);
        return new NtfsFileTableScanResult(count, coveredRoots, volumes);
    }

    private static string[] GetFixedNtfsRoots(IReadOnlySet<string>? allowedRoots)
    {
        var roots = new List<string>();
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.IsReady &&
                        drive.DriveType == DriveType.Fixed &&
                        string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase) &&
                        (allowedRoots is null || allowedRoots.Contains(drive.RootDirectory.FullName)))
                    {
                        roots.Add(drive.RootDirectory.FullName);
                    }
                }
                catch
                {
                    // A drive that cannot be queried is left to the folder scan.
                }
            }
        }
        catch
        {
            // A drive list problem just disables the file table scan.
        }

        return roots.ToArray();
    }

    private static VolumeResult? ScanVolume(string root, FastScanCache? previous, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string volumePath = @"\\.\" + root.TrimEnd('\\');
            using SafeFileHandle handle = CreateFileW(
                volumePath,
                GenericRead,
                FileShareRead | FileShareWrite | FileShareDelete,
                IntPtr.Zero,
                OpenExisting,
                0,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                return null;
            }

            // When nothing on this volume was changed since the last full fast
            // scan, the saved entries of this volume are still correct, so the
            // file table does not need to be read again.
            VolumeScanKey? key = TryGetVolumeKey(root, handle);
            if (key is not null &&
                previous is not null &&
                previous.Entries is not null &&
                previous.Volumes.TryGetValue(root, out VolumeScanKey? saved) &&
                saved == key)
            {
                return new VolumeResult(root, GetEntriesForRoot(previous.Entries, root), key);
            }

            var boot = new byte[512];
            if (!NtfsMftReader.ReadExactly(handle, boot, 0, boot.Length) ||
                !NtfsMftReader.TryParseBoot(boot, out NtfsVolumeGeometry geometry))
            {
                return null;
            }

            var index = new NtfsFileTableIndex();
            if (!NtfsMftReader.ReadFileTable(handle, geometry, index, cancellationToken))
            {
                return null;
            }

            var entries = new List<LogFileEntry>();
            foreach (string path in index.EnumeratePaths(root))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists || (info.Attributes & FileAttributes.Directory) != 0)
                    {
                        continue;
                    }

                    string folderPath = Path.GetDirectoryName(info.FullName) ?? root;
                    entries.Add(new LogFileEntry(
                        info.FullName,
                        info.Name,
                        folderPath,
                        info.Length,
                        info.LastWriteTimeUtc));
                }
                catch
                {
                    // Stale or blocked entries are skipped.
                }
            }

            return new VolumeResult(root, entries, key);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static List<LogFileEntry> GetEntriesForRoot(IReadOnlyList<LogFileEntry> entries, string root)
    {
        string prefix = root.EndsWith('\\') ? root : root + '\\';
        var result = new List<LogFileEntry>();
        foreach (LogFileEntry entry in entries)
        {
            if (entry.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(entry);
            }
        }

        return result;
    }

    private static VolumeScanKey? TryGetVolumeKey(string root, SafeFileHandle handle)
    {
        // Without a volume serial number and an active USN journal the volume
        // has no usable change marker. Its file table is read in full.
        try
        {
            if (!GetVolumeInformationW(root, IntPtr.Zero, 0, out uint serial, out _, out _, IntPtr.Zero, 0))
            {
                return null;
            }

            var journal = new UsnJournalData();
            int bufferSize = Marshal.SizeOf<UsnJournalData>();
            if (!DeviceIoControl(
                handle,
                FsctlQueryUsnJournal,
                IntPtr.Zero,
                0,
                ref journal,
                bufferSize,
                out _,
                IntPtr.Zero))
            {
                return null;
            }

            if (journal.NextUsn < 0)
            {
                return null;
            }

            return new VolumeScanKey(root, serial, journal.UsnJournalId, journal.NextUsn);
        }
        catch
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UsnJournalData
    {
        public ulong UsnJournalId;
        public long FirstUsn;
        public long NextUsn;
        public long LowestValidUsn;
        public long MaxUsn;
        public ulong MaximumSize;
        public ulong AllocationDelta;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationW(
        string lpRootPathName,
        IntPtr lpVolumeNameBuffer,
        uint nVolumeNameSize,
        out uint lpVolumeSerialNumber,
        out uint lpMaximumComponentLength,
        out uint lpFileSystemFlags,
        IntPtr lpFileSystemNameBuffer,
        uint nFileSystemNameSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        ref UsnJournalData lpOutBuffer,
        int nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);
}

/// <summary>
/// Holds directory names and .log candidates from the file table records of one
/// volume, and builds full paths from the parent links.
/// </summary>
internal sealed class NtfsFileTableIndex
{
    internal const uint FileAttributeDirectory = 0x10;
    internal const uint FileAttributeReparsePoint = 0x400;
    internal const ulong RecordNumberMask = 0x0000FFFFFFFFFFFF;
    private const ulong RootRecordNumber = 5;
    private const int MaxPathDepth = 512;

    private readonly record struct DirectoryEntry(string Name, ulong Parent);
    private readonly record struct FileCandidate(string Name, ulong Parent);
    private readonly Dictionary<ulong, DirectoryEntry> _directories = new();
    private readonly List<FileCandidate> _candidates = new();

    public void AddRecord(ulong record, ulong parentRecord, string name, uint attributes)
    {
        if (record == 0 || parentRecord == 0 || name.Length == 0)
        {
            return;
        }

        if ((attributes & FileAttributeDirectory) != 0)
        {
            // Reparse points (junctions, symbolic links) and skipped folders are not
            // stored. Files below them then fail to resolve, just like the folder scan.
            if (record == RootRecordNumber ||
                (attributes & FileAttributeReparsePoint) != 0 ||
                LogScanner.IsSkippedFolder(name))
            {
                return;
            }

            _directories.TryAdd(record, new DirectoryEntry(name, parentRecord));
        }
        else if (name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
        {
            _candidates.Add(new FileCandidate(name, parentRecord));
        }
    }

    public IEnumerable<string> EnumeratePaths(string root)
    {
        string prefix = root.EndsWith('\\') ? root : root + '\\';
        foreach (FileCandidate candidate in _candidates)
        {
            string? path = TryBuildPath(prefix, candidate);
            if (path is not null)
            {
                yield return path;
            }
        }
    }

    private string? TryBuildPath(string root, FileCandidate candidate)
    {
        if (candidate.Parent == RootRecordNumber)
        {
            return root + candidate.Name;
        }

        var parts = new List<string>(16) { candidate.Name };
        ulong current = candidate.Parent;
        for (int depth = 0; depth < MaxPathDepth; depth++)
        {
            if (current == RootRecordNumber)
            {
                parts.Reverse();
                return root + string.Join('\\', parts);
            }

            if (!_directories.TryGetValue(current, out DirectoryEntry directory))
            {
                return null;
            }

            parts.Add(directory.Name);
            current = directory.Parent;
        }

        return null;
    }
}
