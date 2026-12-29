using UltimateLogViewer.Models;
using UltimateLogViewer.Services;
using Xunit;

namespace UltimateLogViewer.Tests;

public sealed class ScanCacheTests : IDisposable
{
    private readonly string _directory;

    public ScanCacheTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "ulv-cache-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch
        {
            // A failed cleanup must not fail the test run.
        }
    }

    [Fact]
    public void Save_and_load_keeps_entries_settings_scope_and_volumes()
    {
        string cachePath = Path.Combine(_directory, "scan-cache.json");
        var cache = new ScanCache(cachePath);
        var entries = new List<LogFileEntry>
        {
            new(@"L:\Workers\old.log", "old.log", @"L:\Workers", 10, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
            new(@"L:\Workers\new.log", "new.log", @"L:\Workers", 20, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
        };
        var volumes = new Dictionary<string, VolumeScanKey>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\"] = new VolumeScanKey(@"C:\", 1234, 5678, 9000),
        };
        ScanScope scope = ScanScope.Create(new[] { "c:", "d:" }, new[] { @"C:\Users\sam\AppData\Local\Temp" });

        DateTime? savedAt = cache.Save(entries, scanOnStartup: false, fullFastScan: false, volumes, hideCacheLogs: false, groupByApp: false, scope);

        Assert.NotNull(savedAt);
        ScanCacheLoadResult? loaded = cache.Load();
        Assert.NotNull(loaded);
        Assert.Equal(savedAt!.Value, loaded!.SavedAtUtc);
        Assert.False(loaded.ScanOnStartup);
        Assert.False(loaded.FullFastScan);
        Assert.False(loaded.HideCacheLogs);
        Assert.False(loaded.GroupByApp);
        Assert.Equal(new[] { @"C:\", @"D:\" }, loaded.IncludedDrives);
        Assert.Equal(new[] { @"C:\Users\sam\AppData\Local\Temp" }, loaded.ExcludedFolders);
        Assert.Equal(new[] { "new.log", "old.log" }, loaded.Entries.Select(e => e.FileName));
        Assert.Equal(new VolumeScanKey(@"C:\", 1234, 5678, 9000), loaded.Volumes[@"C:\"]);
    }

    [Fact]
    public void Old_cache_without_new_options_loads_with_defaults()
    {
        string cachePath = Path.Combine(_directory, "old-cache.json");
        File.WriteAllText(cachePath, """
            {"Version":1,"SavedAtUtc":"2026-01-02T03:04:05Z","ScanOnStartup":false,"FullFastScan":false,
             "Files":[{"FullPath":"L:\\Workers\\app.log","Length":12,"LastWriteTimeUtc":"2026-01-01T00:00:00Z"}],
             "Volumes":[]}
            """);
        var cache = new ScanCache(cachePath);

        ScanCacheLoadResult? loaded = cache.Load();

        Assert.NotNull(loaded);
        Assert.True(loaded!.HideCacheLogs);
        Assert.True(loaded.GroupByApp);
        Assert.Empty(loaded.IncludedDrives);
        Assert.Empty(loaded.ExcludedFolders);
        Assert.Single(loaded.Entries);
    }

    [Fact]
    public void Damaged_cache_file_returns_null()
    {
        string cachePath = Path.Combine(_directory, "damaged.json");
        File.WriteAllText(cachePath, "{ this is not json");
        var cache = new ScanCache(cachePath);

        Assert.Null(cache.Load());
    }
}
