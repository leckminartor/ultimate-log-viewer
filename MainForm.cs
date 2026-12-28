using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using UltimateLogViewer.Controls;
using UltimateLogViewer.Models;
using UltimateLogViewer.Services;

namespace UltimateLogViewer;

public sealed class MainForm : Form
{
    private const int PollIntervalMs = 1000;
    private const int QueueDrainIntervalMs = 100;
    private const int MaxEventsPerDrain = 2000;
    private const int MaxTextChars = 1_000_000;
    private const int TrimTargetChars = 750_000;

    private enum ScanEventKind
    {
        Found,
        Completed,
    }

    private enum ScanDoneReason
    {
        Completed,
        Stopped,
        Failed,
    }

    private sealed record ScanEvent(
        int ScanId,
        ScanEventKind Kind,
        LogFileEntry? Entry = null,
        ScanDoneReason DoneReason = ScanDoneReason.Completed,
        string? Error = null,
        IReadOnlyDictionary<string, VolumeScanKey>? Volumes = null);

    private readonly Panel _headerPanel = new();
    private readonly Panel _sidebarPanel = new();
    private readonly Panel _viewerPanel = new();
    private readonly Panel _headerBorder = new();
    private readonly Panel _sidebarBorder = new();

    private readonly List<LogFileEntry> _allLogs = new();
    private readonly List<LogFileEntry> _visibleLogs = new();
    private readonly HashSet<string> _knownPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<LogFileEntry> _scanResults = new();
    private readonly HashSet<string> _scanResultPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<ScanEvent> _scanEvents = new();
    private readonly LogScanner _scanner = new();
    private readonly ScanCache _scanCache = new();
    private readonly System.Windows.Forms.Timer _queueTimer = new() { Interval = QueueDrainIntervalMs };
    private readonly System.Windows.Forms.Timer _pollTimer = new() { Interval = PollIntervalMs };
    private readonly ToolTip _toolTip = new() { InitialDelay = 350, ReshowDelay = 100, AutoPopDelay = 12000 };

    private BrandMark _brandMark = null!;
    private Label _titleLabel = null!;
    private Label _subtitleLabel = null!;
    private FlatButton _scanButton = null!;
    private ToggleSwitch _startupToggle = null!;
    private ToggleSwitch _fullFastScanToggle = null!;

    private Label _listHeadingLabel = null!;
    private PillBadge _countBadge = null!;
    private SearchBox _searchBox = null!;
    private LogListBox _logList = null!;
    private EmptyState _listEmpty = null!;
    private PulseBar _pulseBar = null!;
    private Label _scanStatusLabel = null!;
    private LinkLabel _aboutLink = null!;

    private EmptyState _viewerEmpty = null!;
    private Label _fileTitleLabel = null!;
    private Label _filePathLabel = null!;
    private Label _fileMetaLabel = null!;
    private PillBadge _liveBadge = null!;
    private Label _liveHintLabel = null!;
    private LogSurface _logSurface = null!;
    private TextBox _logTextBox = null!;
    private Label _logEmptyLabel = null!;
    private MessageBanner _banner = null!;

    private bool _layoutReady;
    private bool _closing;

    // Scan state
    private CancellationTokenSource? _scanCts;
    private int _currentScanId;
    private bool _isScanning;
    private bool _scanStopping;
    private bool _keepExistingListDuringScan;
    private Stopwatch? _scanStopwatch;
    private ScanDoneReason? _lastScanReason;
    private string? _lastScanError;
    private string _scanDirectorySnapshot = string.Empty;
    private int _scanFoundSnapshot;
    private bool _scanOnStartup = true;
    private bool _fullFastScan = true;
    private readonly bool _isAdministrator = NtfsFileTableFinder.IsAdministrator();
    private Dictionary<string, VolumeScanKey> _volumeStates = new(StringComparer.OrdinalIgnoreCase);
    private bool _hasCache;
    private bool _showingSavedList;
    private DateTime _cacheSavedAtUtc;
    private bool _startupLoaded;

    // Filter and selection state
    private string _filter = string.Empty;
    private string? _selectedPath;
    private bool _suppressListEvents;

    // Watch state
    private LogTailer? _tailer;
    private CancellationTokenSource? _watchCts;
    private int _watchId;
    private bool _pollBusy;
    private bool _metaKnown;
    private bool _showingTailOfLargeFile;
    private bool _pendingCarriageReturn;

    public MainForm()
    {
        Text = "Ultimate Log Viewer";
        BackColor = Theme.Canvas;
        ForeColor = Theme.TextPrimary;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        DoubleBuffered = true;

        BuildUi();
        WireEvents();
        _layoutReady = true;
        LayoutAll();
        ShowViewer(false);
    }

    private int S(float pixels)
    {
        return (int)Math.Round(pixels * DeviceDpi / 96f);
    }

    private float SF(float pixels)
    {
        return pixels * DeviceDpi / 96f;
    }

    private void BuildUi()
    {
        _headerPanel.BackColor = Theme.Canvas;
        _sidebarPanel.BackColor = Theme.Sidebar;
        _viewerPanel.BackColor = Theme.Canvas;
        _headerBorder.BackColor = Theme.BorderSoft;
        _sidebarBorder.BackColor = Theme.BorderSoft;

        // Header
        _brandMark = new BrandMark { BackColor = Theme.Canvas };

        _titleLabel = MakeLabel("Ultimate Log Viewer", Theme.Ui(14f, FontStyle.Bold), Theme.TextPrimary, Theme.Canvas);
        _titleLabel.TextAlign = ContentAlignment.MiddleLeft;
        _subtitleLabel = MakeLabel("Follow log files live", Theme.Ui(9f), Theme.TextMuted, Theme.Canvas);
        _subtitleLabel.TextAlign = ContentAlignment.MiddleLeft;

        _scanButton = new FlatButton
        {
            Text = "Scan again",
            Icon = ButtonIcon.Refresh,
            Accent = true,
            BackColor = Theme.Canvas,
        };
        _toolTip.SetToolTip(_scanButton, "Search all local drives for .log files again");

        _startupToggle = new ToggleSwitch
        {
            Text = "Scan on startup",
            BackColor = Theme.Canvas,
        };
        _toolTip.SetToolTip(
            _startupToggle,
            "Search all local drives when the app starts. Turn off to scan only when you press Scan again.");

        _fullFastScanToggle = new ToggleSwitch
        {
            Text = "Full fast scan",
            BackColor = Theme.Canvas,
            Enabled = _isAdministrator,
        };
        _toolTip.SetToolTip(
            _fullFastScanToggle,
            _isAdministrator
                ? "Use the NTFS file table for a full fast scan of all local drives. Turn off to use Windows Search and the folder scan."
                : "Full fast scan needs administrator rights. The app uses Windows Search and the folder scan instead.");

        _headerPanel.Controls.AddRange(new Control[]
        {
            _brandMark,
            _titleLabel,
            _subtitleLabel,
            _fullFastScanToggle,
            _startupToggle,
            _scanButton,
        });

        // Sidebar
        _listHeadingLabel = MakeLabel("LOG FILES", Theme.Ui(8.25f, FontStyle.Bold), Theme.TextMuted, Theme.Sidebar);
        _listHeadingLabel.TextAlign = ContentAlignment.MiddleLeft;

        _countBadge = new PillBadge { BackColor = Theme.Sidebar };
        _countBadge.SetBadge("0 found", false, Theme.TextMuted, Theme.TextSecondary, Theme.SurfaceRaised, Theme.BorderSoft);

        _searchBox = new SearchBox { Font = Theme.Ui(9.5f), BackColor = Theme.Sidebar };
        _toolTip.SetToolTip(_searchBox, "Filter the list by file name or folder");

        _logList = new LogListBox();

        _listEmpty = new EmptyState { BackColor = Theme.Sidebar, Large = false };
        _listEmpty.SetContent(
            "Looking for log files",
            "Scanning your local drives. Files appear as they are found.",
            EmptyIcon.Search);

        _pulseBar = new PulseBar { BackColor = Theme.Sidebar };

        _scanStatusLabel = MakeLabel(string.Empty, Theme.Ui(8.5f), Theme.TextMuted, Theme.Sidebar);
        _scanStatusLabel.TextAlign = ContentAlignment.MiddleLeft;

        _aboutLink = new LinkLabel
        {
            Text = "About",
            Font = Theme.Ui(8.5f),
            BackColor = Theme.Sidebar,
            LinkColor = Theme.TextSecondary,
            ActiveLinkColor = Theme.AccentLight,
            VisitedLinkColor = Theme.TextSecondary,
            DisabledLinkColor = Theme.TextMuted,
            LinkBehavior = LinkBehavior.HoverUnderline,
            AutoSize = false,
            AutoEllipsis = true,
            UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleRight,
            TabStop = true,
            AccessibleName = "About Ultimate Log Viewer",
        };
        _toolTip.SetToolTip(_aboutLink, "About Ultimate Log Viewer and donations");

        _sidebarPanel.Controls.AddRange(new Control[]
        {
            _listHeadingLabel,
            _countBadge,
            _searchBox,
            _logList,
            _listEmpty,
            _pulseBar,
            _scanStatusLabel,
            _aboutLink,
        });

        // Viewer header
        _fileTitleLabel = MakeLabel(string.Empty, Theme.Ui(14f, FontStyle.Bold), Theme.TextPrimary, Theme.Canvas);
        _filePathLabel = MakeLabel(string.Empty, Theme.Ui(9f), Theme.TextSecondary, Theme.Canvas);
        _fileMetaLabel = MakeLabel(string.Empty, Theme.Ui(8.5f), Theme.TextMuted, Theme.Canvas);
        _fileTitleLabel.TextAlign = ContentAlignment.MiddleLeft;
        _filePathLabel.TextAlign = ContentAlignment.MiddleLeft;
        _fileMetaLabel.TextAlign = ContentAlignment.MiddleLeft;

        _liveBadge = new PillBadge { BackColor = Theme.Canvas };
        _liveBadge.SetBadge("LIVE", true, Theme.Success, Theme.Success, Color.FromArgb(15, 43, 36), Color.FromArgb(27, 74, 60));

        _liveHintLabel = MakeLabel("Updates every second", Theme.Ui(8.5f), Theme.TextMuted, Theme.Canvas);
        _liveHintLabel.TextAlign = ContentAlignment.MiddleRight;

        _logSurface = new LogSurface();
        _logTextBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.LogBackground,
            ForeColor = Theme.LogText,
            Font = Theme.Mono(9.5f),
            MaxLength = 0,
            ShortcutsEnabled = true,
            HideSelection = false,
            TabStop = true,
            AccessibleName = "Log content",
            AccessibleRole = AccessibleRole.Text,
        };

        _logEmptyLabel = new Label
        {
            BackColor = Theme.LogBackground,
            ForeColor = Theme.TextMuted,
            Font = Theme.Ui(9.75f),
            TextAlign = ContentAlignment.MiddleCenter,
            UseMnemonic = false,
            TabStop = false,
            Text = "This log file is empty.\r\nNew lines will appear here as they are written.",
            AccessibleName = "This log file is empty",
        };

        _banner = new MessageBanner();

        _logSurface.Controls.Add(_logTextBox);
        _logSurface.Controls.Add(_logEmptyLabel);
        _logSurface.Controls.Add(_banner);

        _viewerEmpty = new EmptyState
        {
            BackColor = Theme.Canvas,
            Large = true,
        };
        _viewerEmpty.SetContent(
            "Select a log file",
            "Choose a file on the left to follow it here. New lines appear automatically every second.",
            EmptyIcon.LogFile);

        _viewerPanel.Controls.AddRange(new Control[]
        {
            _fileTitleLabel,
            _filePathLabel,
            _fileMetaLabel,
            _liveBadge,
            _liveHintLabel,
            _logSurface,
            _viewerEmpty,
        });

        Controls.AddRange(new Control[]
        {
            _headerPanel,
            _sidebarPanel,
            _viewerPanel,
            _headerBorder,
            _sidebarBorder,
        });

        _headerBorder.BringToFront();
        _sidebarBorder.BringToFront();
    }

    private static Label MakeLabel(string text, Font font, Color foreground, Color background)
    {
        return new Label
        {
            Text = text,
            Font = font,
            ForeColor = foreground,
            BackColor = background,
            AutoSize = false,
            AutoEllipsis = true,
            UseMnemonic = false,
            TabStop = false,
        };
    }

    private void WireEvents()
    {
        _scanButton.Click += (_, _) => OnScanButtonClick();
        _startupToggle.CheckedChanged += (_, _) => OnStartupToggleChanged();
        _fullFastScanToggle.CheckedChanged += (_, _) => OnFullFastScanToggleChanged();
        _aboutLink.LinkClicked += (_, _) => ShowAboutDialog();
        _searchBox.QueryChanged += (_, _) => OnFilterChanged();
        _logList.SelectedIndexChanged += LogList_SelectedIndexChanged;
        _queueTimer.Tick += QueueTimer_Tick;
        _pollTimer.Tick += PollTimer_Tick;
        _queueTimer.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDarkTitleBar();
        ApplyDarkScrollbars();
    }

    private void ApplyDarkScrollbars()
    {
        try
        {
            if (_logTextBox.IsHandleCreated)
            {
                SetWindowTheme(_logTextBox.Handle, "DarkMode_Explorer", null);
            }
        }
        catch
        {
            // Older Windows versions keep the default scrollbar theme.
        }
    }

    private void ApplyDarkTitleBar()
    {
        try
        {
            int enabled = 1;
            if (DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
            }

            int captionColor = 0x0016100B; // COLORREF for the header color #0B1016
            DwmSetWindowAttribute(Handle, 35, ref captionColor, sizeof(int));
            int captionText = 0x00F3EDE6; // COLORREF for #E6EDF3
            DwmSetWindowAttribute(Handle, 36, ref captionText, sizeof(int));
        }
        catch
        {
            // Older Windows versions keep the standard title bar.
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            // The default window icon is fine if extraction fails.
        }

        ApplyWindowMetrics();
        Rectangle workArea = Screen.FromControl(this).WorkingArea;
        int maxWidth = Math.Max(S(640), workArea.Width - S(32));
        int maxHeight = Math.Max(S(440), workArea.Height - S(32));
        ClientSize = new Size(Math.Min(S(1280), maxWidth), Math.Min(S(800), maxHeight));
        LayoutAll();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        LoadSavedList();
        if (_scanOnStartup)
        {
            StartScan();
        }
        else
        {
            UpdateScanButton();
            UpdateScanStatus();
            UpdateCountBadge();
            UpdateListEmptyState();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _closing = true;
        _scanCts?.Cancel();
        _watchCts?.Cancel();
        _pollTimer.Stop();
        _queueTimer.Stop();
        if (_startupLoaded)
        {
            PersistCache();
        }

        base.OnFormClosing(e);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyWindowMetrics();
        _logList.RefreshMetrics();
        ApplyDarkScrollbars();
        _countBadge.RefreshMetrics();
        _liveBadge.RefreshMetrics();
        _searchBox.RefreshMetrics();
        _startupToggle.RefreshMetrics();
        _fullFastScanToggle.RefreshMetrics();
        LayoutAll();
    }

    private void ApplyWindowMetrics()
    {
        Rectangle workArea = Screen.FromControl(this).WorkingArea;
        int minWidth = Math.Min(S(960), Math.Max(S(640), workArea.Width - S(24)));
        int minHeight = Math.Min(S(620), Math.Max(S(440), workArea.Height - S(24)));
        MinimumSize = new Size(minWidth, minHeight);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_layoutReady)
        {
            LayoutAll();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing = true;
            _scanCts?.Cancel();
            _watchCts?.Cancel();
            _queueTimer.Dispose();
            _pollTimer.Dispose();
            _toolTip.Dispose();
            _tailer?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void LayoutAll()
    {
        if (!_layoutReady)
        {
            return;
        }

        int width = ClientSize.Width;
        int height = ClientSize.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int headerHeight = S(72);
        int sidebarWidth = Math.Min(S(404), Math.Max(S(300), width - S(560)));
        int bodyHeight = Math.Max(0, height - headerHeight);

        _headerPanel.SetBounds(0, 0, width, headerHeight);
        _headerBorder.SetBounds(0, Math.Max(0, headerHeight - 1), width, 1);
        _sidebarPanel.SetBounds(0, headerHeight, sidebarWidth, bodyHeight);
        _sidebarBorder.SetBounds(sidebarWidth, headerHeight, 1, bodyHeight);
        _viewerPanel.SetBounds(sidebarWidth + 1, headerHeight, Math.Max(0, width - sidebarWidth - 1), bodyHeight);

        LayoutHeader(width, headerHeight);
        LayoutSidebar(sidebarWidth);
        LayoutViewer();
    }

    private void LayoutHeader(int width, int headerHeight)
    {
        _brandMark.SetBounds(S(24), S(17), S(38), S(38));

        int buttonWidth = S(150);
        int buttonHeight = S(40);
        _scanButton.SetBounds(width - S(24) - buttonWidth, (headerHeight - buttonHeight) / 2, buttonWidth, buttonHeight);

        _startupToggle.RefreshMetrics();
        int toggleHeight = S(34);
        _startupToggle.SetBounds(
            _scanButton.Left - S(18) - _startupToggle.Width,
            (headerHeight - toggleHeight) / 2,
            _startupToggle.Width,
            toggleHeight);

        _fullFastScanToggle.RefreshMetrics();
        _fullFastScanToggle.SetBounds(
            _startupToggle.Left - S(14) - _fullFastScanToggle.Width,
            (headerHeight - toggleHeight) / 2,
            _fullFastScanToggle.Width,
            toggleHeight);

        int titleLeft = S(74);
        int titleRight = _fullFastScanToggle.Left - S(16);
        int titleWidth = Math.Max(S(80), titleRight - titleLeft);
        _titleLabel.SetBounds(titleLeft, S(12), titleWidth, S(28));
        _subtitleLabel.SetBounds(titleLeft + 1, S(40), titleWidth, S(20));
    }

    private void LayoutSidebar(int sidebarWidth)
    {
        int height = _sidebarPanel.Height;
        _listHeadingLabel.SetBounds(S(24), S(18), S(150), S(22));

        _countBadge.RefreshMetrics();
        _countBadge.Location = new Point(Math.Max(S(120), sidebarWidth - S(24) - _countBadge.Width), S(15));

        _searchBox.SetBounds(S(24), S(54), Math.Max(S(100), sidebarWidth - S(48)), S(40));

        int listTop = S(110);
        int footerHeight = S(50);
        int listHeight = Math.Max(S(60), height - listTop - footerHeight);
        _logList.SetBounds(0, listTop, sidebarWidth, listHeight);
        _listEmpty.SetBounds(S(8), listTop, Math.Max(S(40), sidebarWidth - S(16)), listHeight);
        _pulseBar.SetBounds(0, Math.Max(0, height - footerHeight), sidebarWidth, S(3));
        int footerTextTop = Math.Max(0, height - footerHeight + S(15));
        int aboutWidth = S(48);
        _aboutLink.SetBounds(Math.Max(S(120), sidebarWidth - S(24) - aboutWidth), footerTextTop, aboutWidth, S(21));
        _scanStatusLabel.SetBounds(S(24), footerTextTop, Math.Max(S(80), _aboutLink.Left - S(8) - S(24)), S(21));
    }

    private void LayoutViewer()
    {
        int width = _viewerPanel.Width;
        int height = _viewerPanel.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        _viewerEmpty.SetBounds(0, 0, width, height);

        int top = S(100);
        int padding = S(24);
        _logSurface.SetBounds(
            padding,
            top,
            Math.Max(S(100), width - padding * 2),
            Math.Max(S(80), height - top - padding));
        LayoutViewerHeader();
        LayoutLogSurface();
    }

    private void LayoutViewerHeader()
    {
        int width = _viewerPanel.Width;
        if (width <= 0)
        {
            return;
        }

        int right = width - S(28);
        _liveBadge.RefreshMetrics();
        int badgeX = Math.Max(S(160), right - _liveBadge.Width);
        _liveBadge.Location = new Point(badgeX, S(20));

        int hintWidth = Math.Max(S(150), _liveBadge.Width);
        int hintX = Math.Max(S(120), right - hintWidth);
        _liveHintLabel.SetBounds(hintX, S(53), hintWidth, S(20));

        int textX = S(28);
        int titleWidth = Math.Max(S(60), badgeX - textX - S(14));
        int lowerWidth = Math.Max(S(60), hintX - textX - S(14));
        _fileTitleLabel.SetBounds(textX, S(15), titleWidth, S(32));
        _filePathLabel.SetBounds(textX + 1, S(49), lowerWidth, S(20));
        _fileMetaLabel.SetBounds(textX + 1, S(72), lowerWidth, S(20));
    }

    private void LayoutLogSurface()
    {
        int width = _logSurface.ClientSize.Width;
        int height = _logSurface.ClientSize.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int bannerTop = S(10);
        int bannerHeight = S(36);
        bool hasBanner = _banner.Visible;
        if (hasBanner)
        {
            _banner.SetBounds(S(10), bannerTop, Math.Max(S(40), width - S(20)), bannerHeight);
        }

        int textLeft = S(16);
        int textTop = hasBanner ? bannerTop + bannerHeight + S(8) : S(10);
        int textWidth = Math.Max(S(40), width - textLeft - S(14));
        int textHeight = Math.Max(S(20), height - textTop - S(10));
        _logTextBox.SetBounds(textLeft, textTop, textWidth, textHeight);
        _logEmptyLabel.SetBounds(textLeft, textTop, textWidth, textHeight);
        if (hasBanner)
        {
            _banner.BringToFront();
        }
    }

    private void ShowViewer(bool showFile)
    {
        _viewerEmpty.Visible = !showFile;
        _fileTitleLabel.Visible = showFile;
        _filePathLabel.Visible = showFile;
        _fileMetaLabel.Visible = showFile;
        _liveBadge.Visible = showFile;
        _liveHintLabel.Visible = showFile;
        _logSurface.Visible = showFile;
        if (!showFile)
        {
            _viewerEmpty.BringToFront();
        }
    }

    private void ShowAboutDialog()
    {
        using var dialog = new AboutDialog();
        dialog.ShowDialog(this);
    }

    // ---------------------------------------------------------------------
    // Scanning
    // ---------------------------------------------------------------------

    private void OnScanButtonClick()
    {
        if (_isScanning)
        {
            StopScan();
        }
        else
        {
            StartScan();
        }
    }

    private void StartScan()
    {
        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        int scanId = ++_currentScanId;

        while (_scanEvents.TryDequeue(out _))
        {
        }

        _scanStopping = false;
        _isScanning = true;
        _lastScanReason = null;
        _lastScanError = null;
        _showingSavedList = false;
        _scanStopwatch = Stopwatch.StartNew();
        _scanResults.Clear();
        _scanResultPaths.Clear();
        _keepExistingListDuringScan = _allLogs.Count > 0;
        Volatile.Write(ref _scanDirectorySnapshot, string.Empty);
        Volatile.Write(ref _scanFoundSnapshot, 0);

        _scanButton.Enabled = true;
        _pulseBar.Active = true;
        UpdateScanButton();
        UpdateCountBadge();
        UpdateScanStatus();
        UpdateListEmptyState();

        CancellationToken token = _scanCts.Token;
        bool useNtfsFileTable = _fullFastScan && _isAdministrator;

        // Data of the last full fast scan lets the scanner skip drives that were
        // not changed since. The lists are copied so the running scan works on a
        // fixed snapshot.
        FastScanCache? fastScanCache = null;
        if (useNtfsFileTable && _volumeStates.Count > 0)
        {
            fastScanCache = new FastScanCache(
                new Dictionary<string, VolumeScanKey>(_volumeStates, StringComparer.OrdinalIgnoreCase),
                _allLogs.ToArray());
        }

        _ = RunScanAsync(scanId, useNtfsFileTable, fastScanCache, token);
    }

    private async Task RunScanAsync(
        int scanId,
        bool useNtfsFileTable,
        FastScanCache? fastScanCache,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyDictionary<string, VolumeScanKey> volumes = await _scanner.ScanAsync(
                entry => _scanEvents.Enqueue(new ScanEvent(scanId, ScanEventKind.Found, entry)),
                (directory, found) =>
                {
                    if (Volatile.Read(ref _currentScanId) == scanId)
                    {
                        if (!string.IsNullOrEmpty(directory))
                        {
                            Volatile.Write(ref _scanDirectorySnapshot, directory);
                        }

                        Volatile.Write(ref _scanFoundSnapshot, found);
                    }
                },
                useNtfsFileTable,
                fastScanCache,
                cancellationToken).ConfigureAwait(false);

            _scanEvents.Enqueue(new ScanEvent(
                scanId,
                ScanEventKind.Completed,
                DoneReason: ScanDoneReason.Completed,
                Volumes: volumes));
        }
        catch (OperationCanceledException)
        {
            _scanEvents.Enqueue(new ScanEvent(scanId, ScanEventKind.Completed, DoneReason: ScanDoneReason.Stopped));
        }
        catch (Exception ex)
        {
            _scanEvents.Enqueue(new ScanEvent(scanId, ScanEventKind.Completed, DoneReason: ScanDoneReason.Failed, Error: ex.Message));
        }
    }

    private void StopScan()
    {
        if (!_isScanning || _scanStopping)
        {
            return;
        }

        _scanStopping = true;
        _scanButton.Enabled = false;
        _scanCts?.Cancel();
        UpdateScanStatus();
    }

    private void QueueTimer_Tick(object? sender, EventArgs e)
    {
        if (_scanEvents.IsEmpty)
        {
            if (_isScanning)
            {
                UpdateScanProgressUi();
            }

            return;
        }

        ScanEvent? completed = null;
        bool countDirty = false;
        bool listDirty = false;
        bool newRow = false;

        bool updatingList = false;
        try
        {
            int processed = 0;
            while (processed < MaxEventsPerDrain && _scanEvents.TryDequeue(out ScanEvent? scanEvent))
            {
                processed++;
                if (scanEvent is null || scanEvent.ScanId != _currentScanId || !_isScanning)
                {
                    continue;
                }

                if (scanEvent.Kind == ScanEventKind.Found && scanEvent.Entry is not null)
                {
                    LogFileEntry entry = scanEvent.Entry;
                    if (!_scanResultPaths.Add(entry.FullPath))
                    {
                        continue;
                    }

                    _scanResults.Add(entry);
                    countDirty = true;

                    // Keep an existing list fully static while a scan runs. The verified
                    // results replace it when the scan completes. Only a first scan with
                    // an empty list adds rows live.
                    if (!_keepExistingListDuringScan && _knownPaths.Add(entry.FullPath))
                    {
                        _allLogs.Add(entry);
                        newRow = true;
                        if (MatchesFilter(entry))
                        {
                            if (!updatingList)
                            {
                                _logList.BeginUpdate();
                                updatingList = true;
                            }

                            _visibleLogs.Add(entry);
                            _logList.Items.Add(entry);
                            listDirty = true;
                        }
                    }
                }
                else if (scanEvent.Kind == ScanEventKind.Completed)
                {
                    completed = scanEvent;
                    break;
                }
            }
        }
        finally
        {
            if (updatingList)
            {
                _logList.EndUpdate();
            }
        }

        if (listDirty || newRow)
        {
            RestoreSelectionInList();
            UpdateListEmptyState();
            if (listDirty)
            {
                _logList.Invalidate();
            }
        }

        if (countDirty)
        {
            UpdateCountBadge();
        }

        if (_isScanning)
        {
            UpdateScanProgressUi();
        }

        if (completed is not null)
        {
            HandleScanCompleted(completed);
        }
    }

    private void HandleScanCompleted(ScanEvent scanEvent)
    {
        if (scanEvent.ScanId != _currentScanId || !_isScanning)
        {
            return;
        }

        _isScanning = false;
        _scanStopping = false;
        _scanButton.Enabled = true;
        _pulseBar.Active = false;
        _scanStopwatch?.Stop();
        _scanCts?.Dispose();
        _scanCts = null;
        _lastScanReason = scanEvent.DoneReason;
        _lastScanError = scanEvent.Error;

        if (scanEvent.DoneReason == ScanDoneReason.Completed)
        {
            // The verified scan result replaces the saved list, so deleted or moved files go away.
            ScanCache.Sort(_scanResults);
            _allLogs.Clear();
            _allLogs.AddRange(_scanResults);
        }
        else
        {
            // A stopped or failed scan cannot tell which drives are unchanged.
            _volumeStates.Clear();
            if (!_keepExistingListDuringScan)
            {
                // A stopped or failed first scan keeps what was found so far.
                ScanCache.Sort(_allLogs);
            }
        }

        if (scanEvent.DoneReason == ScanDoneReason.Completed)
        {
            _volumeStates.Clear();
            if (scanEvent.Volumes is not null)
            {
                foreach (KeyValuePair<string, VolumeScanKey> volume in scanEvent.Volumes)
                {
                    _volumeStates[volume.Key] = volume.Value;
                }
            }
        }

        RebuildKnownPaths();
        ApplyFilter(resetScroll: false);
        PersistCache();
        UpdateScanButton();
        UpdateScanStatus();
    }

    private void LoadSavedList()
    {
        _startupLoaded = true;
        _volumeStates.Clear();
        ScanCacheLoadResult? cache = _scanCache.Load();
        if (cache is null)
        {
            _startupToggle.SetCheckedSilently(_scanOnStartup);
            ApplyFullFastScanSetting();
            return;
        }

        _hasCache = true;
        _showingSavedList = true;
        _cacheSavedAtUtc = cache.SavedAtUtc;
        _scanOnStartup = cache.ScanOnStartup;
        _startupToggle.SetCheckedSilently(_scanOnStartup);
        _fullFastScan = cache.FullFastScan;
        ApplyFullFastScanSetting();

        _allLogs.Clear();
        _knownPaths.Clear();
        foreach (LogFileEntry entry in cache.Entries)
        {
            if (_knownPaths.Add(entry.FullPath))
            {
                _allLogs.Add(entry);
            }
        }

        foreach (KeyValuePair<string, VolumeScanKey> volume in cache.Volumes)
        {
            _volumeStates[volume.Key] = volume.Value;
        }

        ApplyFilter(resetScroll: true);
    }

    private void OnStartupToggleChanged()
    {
        _scanOnStartup = _startupToggle.Checked;
        PersistCache();
        if (!_isScanning && _showingSavedList)
        {
            UpdateScanStatus();
        }
    }

    private void ApplyFullFastScanSetting()
    {
        // Without administrator rights the file table scan cannot run, so the
        // toggle stays off and disabled and the normal scan is used.
        _fullFastScanToggle.SetCheckedSilently(_isAdministrator && _fullFastScan);
    }

    private void OnFullFastScanToggleChanged()
    {
        if (!_isAdministrator)
        {
            return;
        }

        _fullFastScan = _fullFastScanToggle.Checked;
        PersistCache();
    }

    private void PersistCache()
    {
        DateTime? savedAt = _scanCache.Save(_allLogs, _scanOnStartup, _fullFastScan, _volumeStates);
        if (savedAt.HasValue)
        {
            _cacheSavedAtUtc = savedAt.Value;
            _hasCache = true;
        }
    }

    private void RebuildKnownPaths()
    {
        _knownPaths.Clear();
        foreach (LogFileEntry entry in _allLogs)
        {
            _knownPaths.Add(entry.FullPath);
        }
    }

    private void UpdateScanButton()
    {
        if (_isScanning)
        {
            _scanButton.Text = "Stop scan";
            _scanButton.Icon = ButtonIcon.Stop;
            _scanButton.Accent = false;
        }
        else
        {
            _scanButton.Text = "Scan again";
            _scanButton.Icon = ButtonIcon.Refresh;
            _scanButton.Accent = true;
        }
    }

    private void UpdateScanProgressUi()
    {
        if (!_isScanning)
        {
            return;
        }

        if (_scanStopping)
        {
            SetScanStatusText("Stopping scan…");
            return;
        }

        string directory = Volatile.Read(ref _scanDirectorySnapshot) ?? string.Empty;
        SetScanStatusText(string.IsNullOrEmpty(directory) ? "Starting scan…" : "Searching  " + directory);
    }

    private void UpdateScanStatus()
    {
        if (_isScanning)
        {
            UpdateScanProgressUi();
            return;
        }

        int count = _allLogs.Count;
        string files = count == 1 ? "file" : "files";

        if (_lastScanReason is null)
        {
            if (_showingSavedList)
            {
                SetScanStatusText($"Saved list  ·  {FormatCount(count)} {files}  ·  saved {FormatSavedTime(_cacheSavedAtUtc)}");
            }
            else
            {
                SetScanStatusText("No scan yet  ·  press Scan again");
            }

            return;
        }

        switch (_lastScanReason)
        {
            case null:
                break;
            case ScanDoneReason.Stopped:
                SetScanStatusText($"Scan stopped  ·  {FormatCount(count)} {files}");
                break;
            case ScanDoneReason.Failed:
                SetScanStatusText("Scan failed  ·  " + (_lastScanError ?? "Unknown error"));
                break;
            default:
                TimeSpan elapsed = _scanStopwatch?.Elapsed ?? TimeSpan.Zero;
                SetScanStatusText($"Scan complete  ·  {FormatCount(count)} {files}  ·  {FormatDuration(elapsed)}");
                break;
        }
    }

    private void SetScanStatusText(string text)
    {
        if (_scanStatusLabel.Text != text)
        {
            _scanStatusLabel.Text = text;
        }
    }

    private static string FormatCount(int value)
    {
        return value.ToString("N0", CultureInfo.InvariantCulture);
    }

    private static string FormatSavedTime(DateTime savedAtUtc)
    {
        if (savedAtUtc == default)
        {
            return "earlier";
        }

        DateTime local = savedAtUtc.ToLocalTime();
        DateTime now = DateTime.Now;
        if (local.Date == now.Date)
        {
            return "today " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        if (local.Date == now.Date.AddDays(-1))
        {
            return "yesterday " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        return local.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
    }

    private static string FormatDuration(TimeSpan elapsed)
    {
        if (elapsed.TotalSeconds < 60)
        {
            return elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)elapsed.TotalMinutes} min {elapsed.Seconds} s");
    }

    // ---------------------------------------------------------------------
    // List, filter, and selection
    // ---------------------------------------------------------------------

    private bool MatchesFilter(LogFileEntry entry)
    {
        if (_filter.Length == 0)
        {
            return true;
        }

        return entry.FileName.Contains(_filter, StringComparison.OrdinalIgnoreCase)
            || entry.FolderPath.Contains(_filter, StringComparison.OrdinalIgnoreCase);
    }

    private void OnFilterChanged()
    {
        _filter = _searchBox.Query.Trim();
        ApplyFilter(resetScroll: true);
    }

    private void ApplyFilter(bool resetScroll)
    {
        int oldTop = resetScroll ? 0 : _logList.TopIndex;

        _visibleLogs.Clear();
        _logList.BeginUpdate();
        _suppressListEvents = true;
        try
        {
            _logList.Items.Clear();
            foreach (LogFileEntry entry in _allLogs)
            {
                if (MatchesFilter(entry))
                {
                    _visibleLogs.Add(entry);
                    _logList.Items.Add(entry);
                }
            }

            int selectedIndex = -1;
            if (_selectedPath is not null)
            {
                for (int i = 0; i < _visibleLogs.Count; i++)
                {
                    if (string.Equals(_visibleLogs[i].FullPath, _selectedPath, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIndex = i;
                        break;
                    }
                }
            }

            if (selectedIndex >= 0)
            {
                _logList.SelectedIndex = selectedIndex;
            }

            if (_logList.Items.Count > 0)
            {
                _logList.TopIndex = Math.Clamp(oldTop, 0, _logList.Items.Count - 1);
            }
        }
        finally
        {
            _suppressListEvents = false;
            _logList.EndUpdate();
        }

        // Force a full repaint so rows removed by the filter cannot stay visible.
        _logList.Invalidate();
        UpdateListEmptyState();
        UpdateCountBadge();
    }

    private void RestoreSelectionInList()
    {
        if (_selectedPath is null)
        {
            return;
        }

        int index = -1;
        for (int i = 0; i < _visibleLogs.Count; i++)
        {
            if (string.Equals(_visibleLogs[i].FullPath, _selectedPath, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        if (index < 0 || _logList.SelectedIndex == index)
        {
            return;
        }

        _suppressListEvents = true;
        try
        {
            _logList.SelectedIndex = index;
        }
        finally
        {
            _suppressListEvents = false;
        }
    }

    private void UpdateListEmptyState()
    {
        if (_visibleLogs.Count > 0)
        {
            _listEmpty.Visible = false;
            return;
        }

        if (_isScanning)
        {
            if (_filter.Length > 0)
            {
                _listEmpty.SetContent(
                    "No matching files yet",
                    "Still scanning your local drives. Files that match the filter appear here.",
                    EmptyIcon.Search);
            }
            else
            {
                _listEmpty.SetContent(
                    "Looking for log files",
                    "Scanning your local drives. Files appear as they are found.",
                    EmptyIcon.Search);
            }
        }
        else if (_allLogs.Count > 0 && _filter.Length > 0)
        {
            _listEmpty.SetContent(
                "No matching files",
                "Try a different file name or folder.",
                EmptyIcon.Search);
        }
        else if (!_hasCache)
        {
            _listEmpty.SetContent(
                "No scan yet",
                "Press Scan again to search your local drives for .log files.",
                EmptyIcon.Search);
        }
        else
        {
            _listEmpty.SetContent(
                "No log files found",
                "No .log files were found on your local drives.",
                EmptyIcon.LogFile,
                mutedIcon: true);
        }

        _listEmpty.Visible = true;
        _listEmpty.BringToFront();
    }

    private void UpdateCountBadge()
    {
        int total = _allLogs.Count;
        int shown = _visibleLogs.Count;
        string text;
        if (_isScanning)
        {
            text = $"{FormatCount(_scanResults.Count)} found";
        }
        else if (_filter.Length > 0)
        {
            text = $"{FormatCount(shown)} of {FormatCount(total)}";
        }
        else
        {
            text = total == 1 ? "1 file" : $"{FormatCount(total)} files";
        }

        _countBadge.SetBadge(text, false, Theme.TextMuted, Theme.TextSecondary, Theme.SurfaceRaised, Theme.BorderSoft);
        _countBadge.Location = new Point(Math.Max(S(120), _sidebarPanel.Width - S(24) - _countBadge.Width), S(15));
    }

    private void LogList_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_suppressListEvents)
        {
            return;
        }

        if (_logList.SelectedItem is LogFileEntry entry)
        {
            BeginWatch(entry);
        }
    }

    // ---------------------------------------------------------------------
    // Live viewer
    // ---------------------------------------------------------------------

    private async void BeginWatch(LogFileEntry entry)
    {
        _selectedPath = entry.FullPath;
        int watchId = ++_watchId;

        _watchCts?.Cancel();
        _watchCts = new CancellationTokenSource();
        CancellationToken cancellationToken = _watchCts.Token;

        _tailer?.Dispose();
        var tailer = new LogTailer(entry.FullPath);
        _tailer = tailer;

        _pollTimer.Stop();
        _metaKnown = false;
        _showingTailOfLargeFile = false;
        _pendingCarriageReturn = false;

        HideBanner();
        _logTextBox.Text = string.Empty;
        _logTextBox.SelectionLength = 0;
        _logEmptyLabel.Text = "Opening file…";
        _fileTitleLabel.Text = entry.FileName;
        _filePathLabel.Text = entry.FullPath;
        _fileMetaLabel.Text = "Opening file…";
        _toolTip.SetToolTip(_fileTitleLabel, entry.FullPath);
        _toolTip.SetToolTip(_filePathLabel, entry.FullPath);
        SetBadge("OPENING", Theme.Accent, Color.FromArgb(15, 42, 59), Color.FromArgb(28, 71, 95));

        ShowViewer(true);
        LayoutAll();
        ApplyDarkScrollbars();
        UpdateEmptyLabelVisibility();

        try
        {
            TailChange change = await tailer.LoadAsync(cancellationToken);
            if (_closing || IsDisposed || watchId != _watchId)
            {
                return;
            }

            ApplyTailChange(change, isInitialOpen: true);
            _pollTimer.Start();
        }
        catch (OperationCanceledException)
        {
            // A different file was selected.
        }
        catch (Exception ex)
        {
            if (_closing || IsDisposed || watchId != _watchId)
            {
                return;
            }

            ApplyTailChange(
                new TailChange(TailChangeKind.Error, string.Empty, 0, DateTime.MinValue, Message: ex.Message),
                isInitialOpen: true);
            _pollTimer.Start();
        }
    }

    private async void PollTimer_Tick(object? sender, EventArgs e)
    {
        if (_pollBusy || _tailer is null || _watchCts is null || _closing)
        {
            return;
        }

        _pollBusy = true;
        int watchId = _watchId;
        LogTailer tailer = _tailer;
        CancellationToken cancellationToken = _watchCts.Token;

        try
        {
            TailChange change = await tailer.PollAsync(cancellationToken);
            if (_closing || IsDisposed || watchId != _watchId)
            {
                return;
            }

            ApplyTailChange(change, isInitialOpen: false);
        }
        catch (OperationCanceledException)
        {
            // A different file was selected.
        }
        catch (Exception ex)
        {
            if (!_closing && !IsDisposed && watchId == _watchId)
            {
                ApplyTailChange(
                    new TailChange(TailChangeKind.Error, string.Empty, 0, DateTime.MinValue, Message: ex.Message),
                    isInitialOpen: false);
            }
        }
        finally
        {
            _pollBusy = false;
        }
    }

    private void ApplyTailChange(TailChange change, bool isInitialOpen)
    {
        switch (change.Kind)
        {
            case TailChangeKind.Initial:
            case TailChangeKind.Reloaded:
                HideBanner();
                ResetLogText(change.Text, change.StartsMidFile, change.FileLength, change.LastWriteTimeUtc);
                SetLiveBadge();
                break;

            case TailChangeKind.Appended:
                HideBanner();
                AppendLogText(change.Text);
                if (change.FileLength > 0 || _metaKnown)
                {
                    _metaKnown = true;
                    _fileMetaLabel.Text = BuildMeta(change.FileLength, change.LastWriteTimeUtc, _showingTailOfLargeFile);
                }

                SetLiveBadge();
                break;

            case TailChangeKind.Missing:
                ShowBanner(change.Message ?? "File not found or was moved. Waiting for it to come back…", isError: false);
                SetWaitingBadge();
                if (!_metaKnown)
                {
                    _fileMetaLabel.Text = isInitialOpen ? "Waiting for the file to return…" : _fileMetaLabel.Text;
                }

                break;

            case TailChangeKind.Error:
                ShowBanner(change.Message ?? "Cannot read the file. Retrying every second…", isError: true);
                SetUnavailableBadge();
                if (!_metaKnown)
                {
                    _fileMetaLabel.Text = isInitialOpen ? "Cannot read the file. Retrying…" : _fileMetaLabel.Text;
                }

                break;

            case TailChangeKind.None:
                break;
        }
    }

    private void ResetLogText(string raw, bool startsMidFile, long fileLength, DateTime lastWriteUtc)
    {
        _pendingCarriageReturn = false;
        string text = NormalizeNewlines(raw, ref _pendingCarriageReturn);
        if (text.Length > MaxTextChars)
        {
            int remove = text.Length - TrimTargetChars;
            int cut = text.IndexOf('\n', remove);
            text = cut >= 0 ? text.Substring(cut + 1) : text.Substring(remove);
        }

        _logTextBox.Text = text;
        _logTextBox.SelectionLength = 0;
        _showingTailOfLargeFile = startsMidFile;
        _metaKnown = true;
        _fileMetaLabel.Text = BuildMeta(fileLength, lastWriteUtc, startsMidFile);
        _logEmptyLabel.Text = "This log file is empty.\r\nNew lines will appear here as they are written.";
        UpdateEmptyLabelVisibility();
        ScrollLogToBottom();
    }

    private void AppendLogText(string raw)
    {
        if (raw.Length == 0)
        {
            return;
        }

        string text = NormalizeNewlines(raw, ref _pendingCarriageReturn);
        if (text.Length == 0)
        {
            return;
        }

        bool atBottom = IsLogAtBottom();
        int firstVisible = atBottom ? 0 : GetFirstVisibleLine();

        _logTextBox.AppendText(text);

        if (_logTextBox.TextLength > MaxTextChars)
        {
            TrimLogText(atBottom, firstVisible);
        }
        else if (atBottom)
        {
            ScrollLogToBottom();
        }
        else
        {
            RestoreFirstVisibleLine(firstVisible);
        }

        UpdateEmptyLabelVisibility();
    }

    private void TrimLogText(bool atBottom, int firstVisibleBeforeTrim)
    {
        string text = _logTextBox.Text;
        int remove = text.Length - TrimTargetChars;
        if (remove <= 0)
        {
            return;
        }

        int cut = text.IndexOf('\n', remove);
        cut = cut >= 0 ? cut + 1 : remove;

        int removedLines = 0;
        for (int i = 0; i < cut; i++)
        {
            if (text[i] == '\n')
            {
                removedLines++;
            }
        }

        _logTextBox.Text = text.Substring(cut);
        _logTextBox.SelectionLength = 0;

        if (atBottom)
        {
            ScrollLogToBottom();
        }
        else
        {
            int target = Math.Max(0, firstVisibleBeforeTrim - removedLines);
            RestoreFirstVisibleLine(target);
        }
    }

    private static string NormalizeNewlines(string raw, ref bool pendingCarriageReturn)
    {
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(raw.Length + 16);
        int i = 0;

        if (pendingCarriageReturn)
        {
            if (raw[0] == '\n')
            {
                i = 1;
            }

            builder.Append("\r\n");
            pendingCarriageReturn = false;
        }

        for (; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '\r')
            {
                if (i + 1 < raw.Length)
                {
                    if (raw[i + 1] == '\n')
                    {
                        i++;
                    }

                    builder.Append("\r\n");
                }
                else
                {
                    pendingCarriageReturn = true;
                }
            }
            else if (c == '\n')
            {
                builder.Append("\r\n");
            }
            else if (c != '\0')
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private void ShowBanner(string message, bool isError)
    {
        bool wasVisible = _banner.Visible;
        if (wasVisible && _banner.Message == message && _banner.Tag as string == (isError ? "error" : "warning"))
        {
            return;
        }

        _banner.Tag = isError ? "error" : "warning";
        _banner.ShowMessage(message, isError);
        if (!wasVisible)
        {
            LayoutLogSurface();
        }

        UpdateEmptyLabelVisibility();
    }

    private void HideBanner()
    {
        if (!_banner.Visible)
        {
            return;
        }

        _banner.Visible = false;
        LayoutLogSurface();
        UpdateEmptyLabelVisibility();
    }

    private void UpdateEmptyLabelVisibility()
    {
        _logEmptyLabel.Visible = _logSurface.Visible && _logTextBox.TextLength == 0 && !_banner.Visible;
    }

    private void SetLiveBadge()
    {
        SetBadge("LIVE", Theme.Success, Color.FromArgb(15, 43, 36), Color.FromArgb(27, 74, 60));
    }

    private void SetWaitingBadge()
    {
        SetBadge("WAITING", Theme.Warning, Color.FromArgb(45, 38, 20), Color.FromArgb(74, 60, 27));
    }

    private void SetUnavailableBadge()
    {
        SetBadge("UNAVAILABLE", Theme.Danger, Color.FromArgb(45, 24, 26), Color.FromArgb(74, 38, 41));
    }

    private void SetBadge(string text, Color color, Color fill, Color border)
    {
        _liveBadge.SetBadge(text, true, color, color, fill, border);
        LayoutViewerHeader();
    }

    private string BuildMeta(long fileLength, DateTime lastWriteUtc, bool showingTailOfLargeFile)
    {
        string modified;
        if (lastWriteUtc == DateTime.MinValue)
        {
            modified = "unknown";
        }
        else
        {
            DateTime local = lastWriteUtc.ToLocalTime();
            DateTime now = DateTime.Now;
            if (local.Date == now.Date)
            {
                modified = "today " + local.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            }
            else if (local.Date == now.Date.AddDays(-1))
            {
                modified = "yesterday " + local.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            }
            else
            {
                modified = local.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
            }
        }

        string text = $"{FormatSize(fileLength)}  ·  Modified {modified}";
        if (showingTailOfLargeFile)
        {
            text += "  ·  showing latest 1 MB";
        }

        return text;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double value = bytes / 1024.0;
        if (value < 1024)
        {
            return $"{value:0.#} KB";
        }

        value /= 1024.0;
        if (value < 1024)
        {
            return $"{value:0.#} MB";
        }

        value /= 1024.0;
        return $"{value:0.##} GB";
    }

    // ---------------------------------------------------------------------
    // Scrolling helpers for the read-only log box
    // ---------------------------------------------------------------------

    private const int WmVerticalScroll = 0x0115;
    private const int EmGetFirstVisibleLine = 0x00CE;
    private const int EmLineScroll = 0x00B6;
    private const int SbVertical = 1;
    private const int SbBottom = 7;
    private const uint SifAll = 0x17;

    [StructLayout(LayoutKind.Sequential)]
    private struct ScrollInfo
    {
        public uint Size;
        public uint Mask;
        public int Min;
        public int Max;
        public uint Page;
        public int Position;
        public int TrackPosition;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetScrollInfo(IntPtr window, int bar, ref ScrollInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string subAppName, string? subIdList);

    private bool IsLogAtBottom()
    {
        if (!_logTextBox.IsHandleCreated)
        {
            return true;
        }

        var info = new ScrollInfo
        {
            Size = (uint)Marshal.SizeOf<ScrollInfo>(),
            Mask = SifAll,
        };

        if (!GetScrollInfo(_logTextBox.Handle, SbVertical, ref info))
        {
            return true;
        }

        int bottomPosition = info.Max - (int)info.Page + 1;
        return info.Position >= bottomPosition - 1;
    }

    private int GetFirstVisibleLine()
    {
        if (!_logTextBox.IsHandleCreated)
        {
            return 0;
        }

        return (int)SendMessage(_logTextBox.Handle, EmGetFirstVisibleLine, IntPtr.Zero, IntPtr.Zero);
    }

    private void RestoreFirstVisibleLine(int line)
    {
        if (!_logTextBox.IsHandleCreated)
        {
            return;
        }

        int current = GetFirstVisibleLine();
        int delta = line - current;
        if (delta != 0)
        {
            SendMessage(_logTextBox.Handle, EmLineScroll, IntPtr.Zero, new IntPtr(delta));
        }
    }

    private void ScrollLogToBottom()
    {
        if (!_logTextBox.IsHandleCreated)
        {
            return;
        }

        SendMessage(_logTextBox.Handle, WmVerticalScroll, new IntPtr(SbBottom), IntPtr.Zero);
    }
}
