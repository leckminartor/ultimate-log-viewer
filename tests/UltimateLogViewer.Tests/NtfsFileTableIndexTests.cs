using UltimateLogViewer.Services;
using Xunit;

namespace UltimateLogViewer.Tests;

public sealed class NtfsFileTableIndexTests
{
    [Fact]
    public void Builds_paths_from_parent_links_and_skips_unknown_records()
    {
        var index = new NtfsFileTableIndex();
        index.AddRecord(10, 5, "Logs", 0x10);
        index.AddRecord(20, 5, "root.log", 0x80);
        index.AddRecord(21, 10, "app.log", 0x80);
        index.AddRecord(23, 99, "orphan.log", 0x80);
        index.AddRecord(24, 10, "notes.txt", 0x80);

        string[] paths = index.EnumeratePaths(@"C:\").OrderBy(p => p).ToArray();

        Assert.Equal(new[] { @"C:\Logs\app.log", @"C:\root.log" }, paths);
    }

    [Fact]
    public void Skipped_and_reparse_folders_hide_their_files()
    {
        var index = new NtfsFileTableIndex();
        index.AddRecord(11, 5, "Cache", 0x10);
        index.AddRecord(12, 5, "Link", 0x10 | 0x400);
        index.AddRecord(13, 5, "Program", 0x10);
        index.AddRecord(22, 11, "cached.log", 0x80);
        index.AddRecord(23, 12, "linked.log", 0x80);
        index.AddRecord(24, 13, "real.log", 0x80);

        string[] paths = index.EnumeratePaths(@"C:\").ToArray();

        Assert.Equal(new[] { @"C:\Program\real.log" }, paths);
    }

    [Fact]
    public void Directory_with_an_unknown_parent_hides_its_files()
    {
        var index = new NtfsFileTableIndex();
        index.AddRecord(30, 77, "Lost", 0x10);
        index.AddRecord(31, 30, "inside.log", 0x80);

        Assert.Empty(index.EnumeratePaths(@"C:\"));
    }
}
