using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using UltimateLogViewer.Controls;
using UltimateLogViewer.Models;
using UltimateLogViewer.Services;
using Xunit;

namespace UltimateLogViewer.Tests;

public sealed class UiTests : IDisposable
{
    private const int WmMouseMove = 0x0200;
    private const int WmLButtonDown = 0x0201;
    private const int WmLButtonUp = 0x0202;
    private const int MkLButton = 0x0001;

    private readonly string _directory;

    public UiTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "ulv-ui-tests-" + Guid.NewGuid().ToString("N"));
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

    [Theory]
    [InlineData(1920, 1080, 1296, 839, 960, 620, 32, 312, 120, 1296, 839)]
    [InlineData(1366, 768, 1296, 839, 960, 620, 32, 35, 16, 1296, 736)]
    [InlineData(1280, 720, 1296, 839, 960, 620, 32, 16, 16, 1248, 688)]
    [InlineData(1024, 768, 1296, 839, 960, 620, 32, 16, 16, 992, 736)]
    [InlineData(800, 600, 1296, 839, 776, 576, 32, 12, 12, 776, 576)]
    [InlineData(640, 480, 1296, 839, 640, 456, 32, 0, 12, 640, 456)]
    [InlineData(1920, 1080, 1936, 1239, 1440, 930, 48, 24, 24, 1872, 1032)]
    [InlineData(500, 400, 1296, 839, 500, 400, 32, 0, 0, 500, 400)]
    public void Startup_window_fits_and_centers_on_the_primary_screen(
        int screenWidth,
        int screenHeight,
        int desiredWidth,
        int desiredHeight,
        int minWidth,
        int minHeight,
        int margin,
        int expectedX,
        int expectedY,
        int expectedWidth,
        int expectedHeight)
    {
        Rectangle workArea = new(0, 0, screenWidth, screenHeight);

        Rectangle bounds = MainForm.FitWindowToScreen(
            workArea,
            new Size(desiredWidth, desiredHeight),
            new Size(minWidth, minHeight),
            margin);

        Assert.Equal(new Rectangle(expectedX, expectedY, expectedWidth, expectedHeight), bounds);
    }

    [Fact]
    public void One_mouse_click_on_a_flat_button_raises_click_once()
    {
        RunOnStaThread(() =>
        {
            // Keep the form visible and opaque: a layered window with
            // Opacity = 0 does not get the same mouse messages as a real one.
            using var form = new Form
            {
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(0, 0),
                Size = new Size(240, 120),
            };
            var button = new FlatButton { Text = "Test button" };
            button.SetBounds(20, 20, 160, 40);
            form.Controls.Add(button);
            form.Show();
            try
            {
                int clickCount = 0;
                button.Click += (_, _) => clickCount++;

                // Send the messages one after the other without a message pump
                // in between, like a real click on the button.
                SendMessage(button.Handle, WmMouseMove, IntPtr.Zero, MakeLParam(60, 20));
                SendMessage(button.Handle, WmLButtonDown, (IntPtr)MkLButton, MakeLParam(60, 20));
                SendMessage(button.Handle, WmLButtonUp, IntPtr.Zero, MakeLParam(60, 20));

                Assert.Equal(1, clickCount);
            }
            finally
            {
                form.Close();
            }
        });
    }

    [Fact]
    public void Main_form_with_initial_file_starts_the_viewer()
    {
        string logPath = Path.Combine(_directory, "direct-open.log");
        File.WriteAllText(logPath, "2026-01-01 10:00:00 INFO direct open marker ZETA-4711\n");
        string cachePath = Path.Combine(_directory, "scan-cache.json");
        var cache = new ScanCache(cachePath);
        cache.Save(
            Array.Empty<LogFileEntry>(),
            scanOnStartup: false,
            fullFastScan: false,
            volumes: new Dictionary<string, VolumeScanKey>(StringComparer.OrdinalIgnoreCase));

        RunOnStaThread(() =>
        {
            using var form = new MainForm(logPath, cachePath);
            form.ShowInTaskbar = false;
            form.Opacity = 0;
            form.Show();
            try
            {
                RichTextBox logText = (RichTextBox)GetField(form, "_logTextBox");
                Label fileTitle = (Label)GetField(form, "_fileTitleLabel");
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && !logText.Text.Contains("ZETA-4711", StringComparison.Ordinal))
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }

                Assert.Equal("direct-open.log", fileTitle.Text);
                Assert.Contains("ZETA-4711", logText.Text);
            }
            finally
            {
                form.Close();
            }
        });
    }

    [Fact]
    public void Main_form_hides_saved_files_outside_the_scan_scope()
    {
        string keptDir = Path.Combine(_directory, "kept");
        string excludedDir = Path.Combine(_directory, "excluded");
        string keepPath = Path.Combine(keptDir, "keep.log");
        string skipPath = Path.Combine(excludedDir, "skip.log");
        Directory.CreateDirectory(keptDir);
        Directory.CreateDirectory(excludedDir);
        File.WriteAllText(keepPath, "keep\n");
        File.WriteAllText(skipPath, "skip\n");
        string cachePath = Path.Combine(_directory, "scan-cache.json");
        var entries = new List<LogFileEntry>
        {
            new(skipPath, "skip.log", excludedDir, 5, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
            new(keepPath, "keep.log", keptDir, 5, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
        };
        var cache = new ScanCache(cachePath);
        cache.Save(
            entries,
            scanOnStartup: false,
            fullFastScan: false,
            volumes: new Dictionary<string, VolumeScanKey>(StringComparer.OrdinalIgnoreCase),
            hideCacheLogs: false,
            groupByApp: false,
            scope: ScanScope.Create(Array.Empty<string>(), new[] { excludedDir }));

        RunOnStaThread(() =>
        {
            using var form = new MainForm(null, cachePath);
            form.ShowInTaskbar = false;
            form.Opacity = 0;
            form.Show();
            try
            {
                ListBox list = (ListBox)GetField(form, "_logList");
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && list.Items.Count == 0)
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }

                List<string> names = list.Items
                    .OfType<LogFileEntry>()
                    .Select(entry => entry.FileName)
                    .ToList();
                Assert.Equal(new[] { "keep.log" }, names);
            }
            finally
            {
                form.Close();
            }
        });
    }

    [Fact]
    public void Main_form_shows_a_directly_opened_noise_file_that_is_in_the_saved_list()
    {
        string appDir = Path.Combine(_directory, "app");
        Directory.CreateDirectory(appDir);
        string noisePath = Path.Combine(appDir, "debug.log");
        File.WriteAllText(noisePath, "2026-01-01 10:00:00 INFO noise file marker KAPPA-8899\n");
        string cachePath = Path.Combine(_directory, "scan-cache.json");
        var entries = new List<LogFileEntry>
        {
            new(noisePath, "debug.log", appDir, 52, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
        };
        var cache = new ScanCache(cachePath);
        cache.Save(
            entries,
            scanOnStartup: false,
            fullFastScan: false,
            volumes: new Dictionary<string, VolumeScanKey>(StringComparer.OrdinalIgnoreCase),
            hideCacheLogs: true,
            groupByApp: false);

        RunOnStaThread(() =>
        {
            using var form = new MainForm(noisePath, cachePath);
            form.ShowInTaskbar = false;
            form.Opacity = 0;
            form.Show();
            try
            {
                RichTextBox logText = (RichTextBox)GetField(form, "_logTextBox");
                ListBox list = (ListBox)GetField(form, "_logList");
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && !logText.Text.Contains("KAPPA-8899", StringComparison.Ordinal))
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }

                Application.DoEvents();
                Assert.Contains("KAPPA-8899", logText.Text);
                List<string> names = list.Items
                    .OfType<LogFileEntry>()
                    .Select(entry => entry.FileName)
                    .ToList();
                Assert.Equal(new[] { "debug.log" }, names);
            }
            finally
            {
                form.Close();
            }
        });
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    private static object GetField(object target, string name)
    {
        return target.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(target)!;
    }

    private static IntPtr MakeLParam(int x, int y)
    {
        return (IntPtr)((y << 16) | (x & 0xFFFF));
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
