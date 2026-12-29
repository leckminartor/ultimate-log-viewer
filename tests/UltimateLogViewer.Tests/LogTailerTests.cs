using System.Text;
using UltimateLogViewer.Services;
using Xunit;

namespace UltimateLogViewer.Tests;

public sealed class LogTailerTests : IDisposable
{
    private readonly string _directory;

    public LogTailerTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "ulv-tests-" + Guid.NewGuid().ToString("N"));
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
    public async Task Load_then_poll_returns_only_new_bytes()
    {
        string path = Path.Combine(_directory, "app.log");
        await File.WriteAllTextAsync(path, "line1\nline2\n", new UTF8Encoding(false));
        using var tailer = new LogTailer(path);

        TailChange initial = await tailer.LoadAsync(CancellationToken.None);
        Assert.Equal(TailChangeKind.Initial, initial.Kind);
        Assert.Equal("line1\nline2\n", initial.Text);

        TailChange none = await tailer.PollAsync(CancellationToken.None);
        Assert.Equal(TailChangeKind.None, none.Kind);

        await File.AppendAllTextAsync(path, "line3\n");
        TailChange appended = await tailer.PollAsync(CancellationToken.None);
        Assert.Equal(TailChangeKind.Appended, appended.Kind);
        Assert.Equal("line3\n", appended.Text);
    }

    [Fact]
    public async Task Truncated_file_is_reloaded()
    {
        string path = Path.Combine(_directory, "truncated.log");
        await File.WriteAllTextAsync(path, "first line\nsecond line\n");
        using var tailer = new LogTailer(path);
        await tailer.LoadAsync(CancellationToken.None);

        await File.WriteAllTextAsync(path, "new\n");
        TailChange change = await tailer.PollAsync(CancellationToken.None);

        Assert.Equal(TailChangeKind.Reloaded, change.Kind);
        Assert.Equal("new\n", change.Text);
    }

    [Fact]
    public async Task Missing_file_waits_and_reloads_when_it_returns()
    {
        string path = Path.Combine(_directory, "gone.log");
        await File.WriteAllTextAsync(path, "one\n");
        using var tailer = new LogTailer(path);
        await tailer.LoadAsync(CancellationToken.None);

        File.Delete(path);
        TailChange missing = await tailer.PollAsync(CancellationToken.None);
        Assert.Equal(TailChangeKind.Missing, missing.Kind);

        await File.WriteAllTextAsync(path, "back\n");
        TailChange back = await tailer.PollAsync(CancellationToken.None);
        Assert.Equal(TailChangeKind.Reloaded, back.Kind);
        Assert.Equal("back\n", back.Text);
    }

    [Fact]
    public async Task Utf16_file_with_byte_order_mark_is_decoded()
    {
        string path = Path.Combine(_directory, "utf16.log");
        var encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        await File.WriteAllTextAsync(path, "hallo welt\n", encoding);
        using var tailer = new LogTailer(path);

        TailChange change = await tailer.LoadAsync(CancellationToken.None);

        Assert.Equal(TailChangeKind.Initial, change.Kind);
        Assert.Equal("hallo welt\n", change.Text);
    }

    [Fact]
    public async Task Large_file_loads_the_last_part_only()
    {
        string path = Path.Combine(_directory, "large.log");
        var builder = new StringBuilder();
        for (int i = 0; i < 150000; i++)
        {
            builder.Append("line ").Append(i).Append('\n');
        }

        await File.WriteAllTextAsync(path, builder.ToString(), new UTF8Encoding(false));
        using var tailer = new LogTailer(path);

        TailChange change = await tailer.LoadAsync(CancellationToken.None);

        Assert.Equal(TailChangeKind.Initial, change.Kind);
        Assert.True(change.StartsMidFile);
        Assert.True(change.Text.Length < builder.Length);
        Assert.Contains("line 149999", change.Text);
        Assert.DoesNotContain("line 0\n", change.Text);
    }

    [Fact]
    public async Task Open_in_shared_mode_reads_a_file_written_by_another_writer()
    {
        string path = Path.Combine(_directory, "shared.log");
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        byte[] bytes = Encoding.UTF8.GetBytes("hello\n");
        writer.Write(bytes);
        writer.Flush();

        using var tailer = new LogTailer(path);
        TailChange change = await tailer.LoadAsync(CancellationToken.None);

        Assert.Equal("hello\n", change.Text);
    }
}
