using UltimateLogViewer.Models;
using UltimateLogViewer.Services;
using Xunit;

namespace UltimateLogViewer.Tests;

public sealed class LogFormatTests
{
    [Theory]
    [InlineData("[2026-12-28 10:00:00] [ERROR] Disk full", LogLineTone.Error)]
    [InlineData("fatal: cannot start", LogLineTone.Error)]
    [InlineData("2026-12-28 warn: slow query", LogLineTone.Warning)]
    [InlineData("Unhandled exception in worker", LogLineTone.Error)]
    [InlineData("warn: failed request", LogLineTone.Error)]
    [InlineData("info: server started", LogLineTone.Normal)]
    [InlineData("", LogLineTone.Normal)]
    public void ClassifyLine_finds_the_level(string line, LogLineTone expected)
    {
        Assert.Equal(expected, LogFormat.ClassifyLine(line.AsSpan()));
    }

    [Fact]
    public void FindMatches_is_case_insensitive_and_non_overlapping()
    {
        (List<int> offsets, bool truncated) = LogFormat.FindMatches("Error error ERROR", "error", 100);

        Assert.Equal(new[] { 0, 6, 12 }, offsets);
        Assert.False(truncated);
    }

    [Fact]
    public void FindMatches_reports_when_the_cap_is_reached()
    {
        (List<int> offsets, bool truncated) = LogFormat.FindMatches("aaaaaa", "aa", 2);

        Assert.Equal(new[] { 0, 2 }, offsets);
        Assert.True(truncated);
    }

    [Fact]
    public void FindMatches_returns_nothing_for_an_empty_query()
    {
        (List<int> offsets, bool truncated) = LogFormat.FindMatches("some text", "", 100);

        Assert.Empty(offsets);
        Assert.False(truncated);
    }
}

public sealed class LogNoiseTests
{
    private static LogFileEntry Entry(string fullPath)
    {
        return new LogFileEntry(
            fullPath,
            Path.GetFileName(fullPath),
            Path.GetDirectoryName(fullPath) ?? string.Empty,
            10,
            DateTime.UtcNow);
    }

    [Theory]
    [InlineData(@"C:\Users\sam\AppData\Local\Google\Chrome\User Data\Default\Cache\data.log")]
    [InlineData(@"C:\Users\sam\AppData\Local\Temp\setup.log")]
    [InlineData(@"C:\Users\sam\AppData\Local\Google\Chrome\User Data\chrome_debug.log")]
    [InlineData(@"C:\Apps\SomeElectronApp\debug.log")]
    [InlineData(@"C:\Users\sam\AppData\Local\Vendor\EBWebView\GPUCache\f_00001.log")]
    public void Cache_and_webview_logs_are_noise(string path)
    {
        Assert.True(LogNoise.IsNoise(Entry(path)));
    }

    [Theory]
    [InlineData(@"L:\Workers\report-scheduler.log")]
    [InlineData(@"C:\Services\api\logs\gateway.log")]
    [InlineData(@"C:\Users\sam\AppData\Local\VendorApp\logs\service.log")]
    [InlineData(@"C:\logs\web.log")]
    public void Application_logs_are_not_noise(string path)
    {
        Assert.False(LogNoise.IsNoise(Entry(path)));
    }
}

public sealed class AppGroupTests
{
    [Theory]
    [InlineData(@"L:\Workers", "Workers")]
    [InlineData(@"L:\Services\logs", "Services")]
    [InlineData(@"C:\Program Files\SomeApp\logs", "SomeApp")]
    [InlineData(@"C:\Users\sam\AppData\Local\VendorApp\logs", "VendorApp")]
    [InlineData(@"C:\Users\sam\AppData\Roaming\OtherApp", "OtherApp")]
    [InlineData(@"C:\Users\sam\AppData\Local\Packages\Vendor.Pkg\LocalState\logs", "Vendor.Pkg")]
    [InlineData(@"C:\logs", "C:")]
    public void Group_name_uses_the_app_or_folder(string folder, string expected)
    {
        Assert.Equal(expected, AppGroup.GetGroupName(folder));
    }
}
