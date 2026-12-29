using UltimateLogViewer.Services;
using Xunit;

namespace UltimateLogViewer.Tests;

public sealed class ScanScopeTests
{
    [Fact]
    public void Default_scope_allows_every_local_path()
    {
        Assert.True(ScanScope.Default.AllowsPath(@"L:\Workers\app.log"));
        Assert.False(ScanScope.Default.IsExcluded(@"C:\Logs"));
    }

    [Fact]
    public void Drive_limit_allows_only_checked_drives()
    {
        ScanScope scope = ScanScope.Create(new[] { "l:", @"C:\" }, Array.Empty<string>());

        Assert.True(scope.AllowsPath(@"L:\Workers\app.log"));
        Assert.True(scope.AllowsPath(@"C:\Logs\app.log"));
        Assert.False(scope.AllowsPath(@"D:\Logs\app.log"));
    }

    [Fact]
    public void Excluded_folder_hides_its_subfolders_but_not_similar_names()
    {
        ScanScope scope = ScanScope.Create(Array.Empty<string>(), new[] { @"C:\Logs\" });

        Assert.False(scope.AllowsPath(@"C:\Logs\app.log"));
        Assert.False(scope.AllowsPath(@"C:\Logs\Sub\Deep\app.log"));
        Assert.True(scope.AllowsPath(@"C:\Logs2\app.log"));
        Assert.True(scope.AllowsPath(@"C:\Other\Logs\app.log"));
    }

    [Fact]
    public void Create_sorts_and_removes_duplicates_case_insensitively()
    {
        ScanScope scope = ScanScope.Create(new[] { "d:", @"D:\", @"C:\" }, new[] { @"C:\Temp\", @"C:\Temp", @"C:\Logs" });

        Assert.Equal(new[] { @"C:\", @"D:\" }, scope.IncludedDrives);
        Assert.Equal(new[] { @"C:\Logs", @"C:\Temp" }, scope.ExcludedFolders);
    }

    [Fact]
    public void Invalid_drive_text_is_ignored()
    {
        Assert.Equal(string.Empty, ScanScope.NormalizeDriveRoot("not a drive"));
        Assert.Equal(string.Empty, ScanScope.NormalizeDriveRoot(""));
        Assert.Equal(@"C:\", ScanScope.NormalizeDriveRoot("c:"));
    }

    [Fact]
    public void SameAs_compares_both_lists_ignoring_case_and_order()
    {
        ScanScope first = new(new[] { "C:", "D:" }, new[] { @"C:\Temp", @"C:\Logs" });
        ScanScope second = new(new[] { "d:", "c:" }, new[] { @"c:\logs", @"c:\temp" });
        ScanScope third = new(new[] { "C:" }, new[] { @"C:\Temp", @"C:\Logs" });

        Assert.True(first.SameAs(second));
        Assert.False(first.SameAs(third));
        Assert.False(first.SameAs(null));
    }
}
