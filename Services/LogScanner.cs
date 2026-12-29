using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Security;
using UltimateLogViewer.Models;

namespace UltimateLogViewer.Services;

/// <summary>
/// Searches all fixed drives for *.log files. With the full fast scan option and
/// administrator rights, it reads the NTFS file table of each fixed NTFS drive
/// in one pass. Otherwise, or for the drives the file table did not cover,
/// Windows Search index results are used as a fast first pass, then several
/// workers scan the folders in parallel to find files that are not indexed.
/// Folders that hold system data, package caches, or dependency trees are skipped.
/// </summary>
public sealed class LogScanner
{
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin",
        "System Volume Information",
        "WinSxS",
        "Windows.old",
        "node_modules",
        "bower_components",
        ".git",
        ".vs",
        ".venv",
        "venv",
        "site-packages",
        "__pycache__",
        ".pytest_cache",
        ".mypy_cache",
        ".gradle",
        ".nuget",
        "Cache",
        "Code Cache",
        "GPUCache",
        "DawnCache",
        "ShaderCache",
    };

    private readonly record struct FsEntry(
        string FullPath,
        string Name,
        bool IsDirectory,
        FileAttributes Attributes,
        long Length,
        DateTime LastWriteTimeUtc);

    internal static bool IsSkippedFolder(string name)
    {
        return SkippedFolders.Contains(name);
    }

    public async Task<IReadOnlyDictionary<string, VolumeScanKey>> ScanAsync(
        Action<LogFileEntry> onFound,
        Action<string, int> onProgress,
        bool useNtfsFileTable,
        FastScanCache? fastScanCache,
        ScanScope? scope,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ScanScope activeScope = scope ?? ScanScope.Default;

        // Every finder reports through this callback, so the drive limit and the
        // excluded folders apply to file table results, index results and the
        // folder walk alike.
        Func<LogFileEntry, bool> emit = entry =>
        {
            if (!activeScope.AllowsPath(entry.FullPath))
            {
                return false;
            }

            onFound(entry);
            return true;
        };

        // Optional full fast scan: read the NTFS file table directly. This needs
        // administrator rights; without them, the normal scan below runs.
        var coveredRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyDictionary<string, VolumeScanKey> volumeKeys =
            new Dictionary<string, VolumeScanKey>(StringComparer.OrdinalIgnoreCase);
        int offsetCount = 0;
        if (useNtfsFileTable && NtfsFileTableFinder.IsAdministrator())
        {
            try
            {
                onProgress("NTFS file table", 0);
                IReadOnlySet<string>? allowedRoots = activeScope.IncludedDrives.Count == 0
                    ? null
                    : new HashSet<string>(activeScope.IncludedDrives, StringComparer.OrdinalIgnoreCase);
                NtfsFileTableScanResult fast = await Task.Run(
                    () => new NtfsFileTableFinder().Find(entry => emit(entry), onProgress, cancellationToken, fastScanCache, allowedRoots),
                    cancellationToken).ConfigureAwait(false);
                offsetCount = fast.Count;
                coveredRoots = fast.CoveredRoots;
                volumeKeys = fast.Volumes;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Without file table access, the normal scan below covers every drive.
                coveredRoots.Clear();
                volumeKeys = new Dictionary<string, VolumeScanKey>(StringComparer.OrdinalIgnoreCase);
            }
        }

        if (coveredRoots.Count == 0)
        {
            // Fast first pass: show files that the Windows Search index already knows.
            onProgress("Windows Search index", offsetCount);
            try
            {
                IReadOnlyList<LogFileEntry> quick = await new WindowsSearchFinder()
                    .FindAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (LogFileEntry entry in quick)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (emit(entry))
                    {
                        offsetCount++;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Windows Search can be off or have no index. Keep going with the folder scan.
            }
        }

        var state = new ScanState(entry => emit(entry), onProgress, cancellationToken, offsetCount, coveredRoots, activeScope);

        // Start where users usually keep logs, then cover every fixed drive.
        state.EnqueueRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        state.EnqueueRoot(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        state.EnqueueRoot(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        state.EnqueueRoot(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (drive.IsReady && drive.DriveType == DriveType.Fixed)
                {
                    state.EnqueueRoot(drive.RootDirectory.FullName);
                }
            }
        }
        catch
        {
            // A drive list problem must not stop the scan of the other roots.
        }

        string passName = coveredRoots.Count > 0
            ? "NTFS file table"
            : offsetCount > 0 ? "Windows Search index" : string.Empty;
        onProgress(passName, offsetCount);
        state.StartProgressClock();

        int workerCount = Math.Clamp(Environment.ProcessorCount, 3, 8);
        var workers = new Task[workerCount];
        for (int i = 0; i < workerCount; i++)
        {
            workers[i] = Task.Run(state.RunWorker, cancellationToken);
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
        onProgress(string.Empty, offsetCount + state.FoundCount);
        return volumeKeys;
    }

    private sealed class ScanState
    {
        private readonly Action<LogFileEntry> _onFound;
        private readonly Action<string, int> _onProgress;
        private readonly CancellationToken _cancellationToken;
        private readonly ConcurrentDictionary<string, byte> _visited = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentQueue<string> _queue = new();
        private readonly int _foundOffset;
        private readonly HashSet<string> _coveredRoots;
        private readonly ScanScope _scope;
        private int _pending;
        private int _found;
        private long _lastProgressTicks;

        public ScanState(
            Action<LogFileEntry> onFound,
            Action<string, int> onProgress,
            CancellationToken cancellationToken,
            int foundOffset,
            HashSet<string> coveredRoots,
            ScanScope scope)
        {
            _onFound = onFound;
            _onProgress = onProgress;
            _cancellationToken = cancellationToken;
            _foundOffset = foundOffset;
            _coveredRoots = coveredRoots;
            _scope = scope;
        }

        public int FoundCount => Volatile.Read(ref _found);

        public void StartProgressClock()
        {
            Volatile.Write(ref _lastProgressTicks, Environment.TickCount64);
        }

        public void EnqueueRoot(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            string full;
            try
            {
                full = NormalizeDirectory(path);
            }
            catch
            {
                return;
            }

            if (Directory.Exists(full) &&
                _scope.AllowsDrive(Path.GetPathRoot(full)) &&
                !_scope.IsExcluded(full) &&
                !IsCoveredByFileTable(full) &&
                _visited.TryAdd(full, 0))
            {
                Interlocked.Increment(ref _pending);
                _queue.Enqueue(full);
            }
        }

        private bool IsCoveredByFileTable(string path)
        {
            if (_coveredRoots.Count == 0)
            {
                return false;
            }

            foreach (string root in _coveredRoots)
            {
                if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public void RunWorker()
        {
            while (true)
            {
                _cancellationToken.ThrowIfCancellationRequested();

                if (_queue.TryDequeue(out string? directory))
                {
                    try
                    {
                        ScanDirectory(directory);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref _pending);
                    }
                }
                else if (Volatile.Read(ref _pending) == 0)
                {
                    return;
                }
                else
                {
                    Thread.Sleep(1);
                }
            }
        }

        private void ScanDirectory(string current)
        {
            ReportProgress(current);

            IEnumerable<FsEntry> entries;
            try
            {
                var options = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = false,
                    ReturnSpecialDirectories = false,
                    AttributesToSkip = 0,
                };
                entries = new FileSystemEnumerable<FsEntry>(
                    current,
                    (ref FileSystemEntry entry) => new FsEntry(
                        entry.ToFullPath(),
                        entry.FileName.ToString(),
                        entry.IsDirectory,
                        entry.Attributes,
                        entry.IsDirectory ? 0 : entry.Length,
                        entry.LastWriteTimeUtc.UtcDateTime),
                    options);
            }
            catch (Exception ex) when (IsEnumerationFailure(ex))
            {
                return;
            }

            try
            {
                foreach (FsEntry entry in entries)
                {
                    _cancellationToken.ThrowIfCancellationRequested();

                    if (entry.IsDirectory)
                    {
                        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 ||
                            SkippedFolders.Contains(entry.Name))
                        {
                            continue;
                        }

                        string child;
                        try
                        {
                            child = NormalizeDirectory(entry.FullPath);
                        }
                        catch
                        {
                            continue;
                        }

                        if (_scope.IsExcluded(child))
                        {
                            continue;
                        }

                        if (_visited.TryAdd(child, 0))
                        {
                            Interlocked.Increment(ref _pending);
                            _queue.Enqueue(child);
                        }
                    }
                    else if (entry.Name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                    {
                        Interlocked.Increment(ref _found);
                        _onFound(new LogFileEntry(
                            entry.FullPath,
                            entry.Name,
                            current,
                            entry.Length,
                            entry.LastWriteTimeUtc));
                    }
                }
            }
            catch (Exception ex) when (IsEnumerationFailure(ex))
            {
                // Access can be denied in the middle of a folder. Continue with the next one.
            }
        }

        private void ReportProgress(string directory)
        {
            long now = Environment.TickCount64;
            long last = Volatile.Read(ref _lastProgressTicks);
            if (now - last >= 120 && Interlocked.CompareExchange(ref _lastProgressTicks, now, last) == last)
            {
                _onProgress(directory, _foundOffset + Volatile.Read(ref _found));
            }
        }
    }

    private static string NormalizeDirectory(string path)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static bool IsEnumerationFailure(Exception ex)
    {
        return ex is UnauthorizedAccessException
            or IOException
            or SecurityException
            or PathTooLongException
            or DirectoryNotFoundException;
    }
}
