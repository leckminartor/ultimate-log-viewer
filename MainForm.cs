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

    private enum WatchBadge
    {
        Opening,
        Live,
        Paused,
        Waiting,
        Unavailable,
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
    private readonly ScanCache _scanCache;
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
    private RichTextBox _logTextBox = null!;
    private Label _logEmptyLabel = null!;
    private MessageBanner _banner = null!;

    private FlatButton _openFileButton = null!;
    private FlatButton _elevateButton = null!;
    private ToggleSwitch _hideCacheToggle = null!;
    private ToggleSwitch _groupToggle = null!;
    private LinkLabel _optionsLink = null!;
    private Panel _viewerToolbar = null!;
    private FlatButton _openFolderButton = null!;
    private FlatButton _openEditorButton = null!;
    private FlatButton _copyPathButton = null!;
    private FlatButton _pauseButton = null!;
    private FlatButton _topButton = null!;
    private FlatButton _bottomButton = null!;
    private SearchBox _logSearchBox = null!;
    private Label _logMatchLabel = null!;
    private FlatButton _logPrevButton = null!;
    private FlatButton _logNextButton = null!;
    private ContextMenuStrip _listMenu = null!;
    private ContextMenuStrip _textMenu = null!;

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
    private int _lastEntryRow = -1;
    private bool _hideCacheLogs = true;
    private bool _groupByApp = true;
    private ScanScope _scanScope = ScanScope.Default;
    private readonly List<LogFileEntry> _externalFiles = new();
    private readonly HashSet<string> _externalPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _initialFile;

    // Watch state
    private LogTailer? _tailer;
    private CancellationTokenSource? _watchCts;
    private int _watchId;
    private bool _pollBusy;
    private bool _metaKnown;
    private bool _showingTailOfLargeFile;
    private bool _pendingCarriageReturn;
    private bool _follow = true;
    private WatchBadge _watchBadge = WatchBadge.Opening;

    // Search inside the open log
    private const int MaxStoredMatches = 100_000;
    private const int MaxHighlightedMatches = 1500;
    private const int WmSetRedraw = 0x000B;
    private const int SbTop = 6;
    private static readonly Color MatchHighlightBack = Color.FromArgb(96, 74, 24);
    private string _logQuery = string.Empty;
    private readonly List<int> _logMatches = new();
    private bool _logMatchesTruncated;
    private int _logMatchIndex = -1;

    public MainForm(string? initialFile = null)
        : this(initialFile, cachePath: null)
    {
    }

    // The tests use this constructor to give the form a temporary cache file
    // and to start without a scan.
    internal MainForm(string? initialFile, string? cachePath)
    {
        _scanCache = cachePath is null ? new ScanCache() : new ScanCache(cachePath);
        _initialFile = initialFile;
        Text = "Ultimate Log Viewer";
        BackColor = Theme.Canvas;
        ForeColor = Theme.TextPrimary;
        AutoScaleMode = AutoScaleMode.None;
        // The window is centered on the primary screen in OnLoad.
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        DoubleBuffered = true;
        AllowDrop = true;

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
        _toolTip.SetToolTip(_scanButton, "Search the chosen drives for .log files again");

        _startupToggle = new ToggleSwitch
        {
            Text = "Scan on startup",
            BackColor = Theme.Canvas,
        };
        _toolTip.SetToolTip(
            _startupToggle,
            "Search the chosen drives when the app starts. Turn off to scan only when you press Scan again.");

        _fullFastScanToggle = new ToggleSwitch
        {
            Text = "Full fast scan",
            BackColor = Theme.Canvas,
            Enabled = _isAdministrator,
        };
        _toolTip.SetToolTip(
            _fullFastScanToggle,
            _isAdministrator
                ? "Use the NTFS file table for a full fast scan of the chosen drives. Turn off to use Windows Search and the folder scan."
                : "Full fast scan needs administrator rights. The app uses Windows Search and the folder scan instead.");

        _elevateButton = new FlatButton
        {
            Text = "Run as admin",
            Accent = false,
            BackColor = Theme.Canvas,
            Font = Theme.Ui(8.75f, FontStyle.Bold),
            Visible = !_isAdministrator,
        };
        _toolTip.SetToolTip(
            _elevateButton,
            "Restart Ultimate Log Viewer as administrator to use Full fast scan. Windows asks for permission first.");

        _headerPanel.Controls.AddRange(new Control[]
        {
            _brandMark,
            _titleLabel,
            _subtitleLabel,
            _elevateButton,
            _fullFastScanToggle,
            _startupToggle,
            _scanButton,
        });

        // Sidebar
        _listHeadingLabel = MakeLabel("LOG FILES", Theme.Ui(8.25f, FontStyle.Bold), Theme.TextMuted, Theme.Sidebar);
        _listHeadingLabel.TextAlign = ContentAlignment.MiddleLeft;

        _countBadge = new PillBadge { BackColor = Theme.Sidebar };
        _countBadge.SetBadge("0 found", false, Theme.TextMuted, Theme.TextSecondary, Theme.SurfaceRaised, Theme.BorderSoft);

        _searchBox = new SearchBox { Font = Theme.Ui(9f), BackColor = Theme.Sidebar };
        _toolTip.SetToolTip(_searchBox, "Filter the list by file name or folder (Ctrl+F)");

        _openFileButton = new FlatButton
        {
            Text = "Open…",
            Accent = false,
            BackColor = Theme.Sidebar,
            Font = Theme.Ui(9f, FontStyle.Bold),
        };
        _toolTip.SetToolTip(_openFileButton, "Open a log file directly (Ctrl+O). You can also drop a file on the window.");

        _hideCacheToggle = new ToggleSwitch
        {
            Text = "Hide cache logs",
            BackColor = Theme.Sidebar,
            Font = Theme.Ui(8.5f, FontStyle.Bold),
        };
        _toolTip.SetToolTip(
            _hideCacheToggle,
            "Hide cache logs from browsers, game launchers and web views. Turn off to show them.");

        _groupToggle = new ToggleSwitch
        {
            Text = "Group by app",
            BackColor = Theme.Sidebar,
            Font = Theme.Ui(8.5f, FontStyle.Bold),
        };
        _toolTip.SetToolTip(_groupToggle, "Group the list by app folder. Turn off to show one flat list.");

        _logList = new LogListBox();

        _listEmpty = new EmptyState { BackColor = Theme.Sidebar, Large = false };
        _listEmpty.SetContent(
            "Looking for log files",
            "Scanning the chosen drives. Files appear as they are found.",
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
        _toolTip.SetToolTip(_aboutLink, "About Ultimate Log Viewer, updates and donations");

        _optionsLink = new LinkLabel
        {
            Text = "Options",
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
            AccessibleName = "Scan options",
        };
        _toolTip.SetToolTip(_optionsLink, "Choose drives to scan, excluded folders and the Explorer Open with entry");

        _sidebarPanel.Controls.AddRange(new Control[]
        {
            _listHeadingLabel,
            _countBadge,
            _searchBox,
            _openFileButton,
            _hideCacheToggle,
            _groupToggle,
            _logList,
            _listEmpty,
            _pulseBar,
            _scanStatusLabel,
            _optionsLink,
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
        _logTextBox = new RichTextBox
        {
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = RichTextBoxScrollBars.Both,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.LogBackground,
            ForeColor = Theme.LogText,
            Font = Theme.Mono(9.5f),
            MaxLength = int.MaxValue,
            ShortcutsEnabled = true,
            HideSelection = false,
            DetectUrls = false,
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

        _viewerToolbar = new Panel { BackColor = Theme.Canvas };

        _openFolderButton = MakeToolButton("Folder", "Show the selected file in Explorer");
        _openEditorButton = MakeToolButton("Editor", "Open the selected file in its default editor");
        _copyPathButton = MakeToolButton("Copy path", "Copy the full file path");
        _pauseButton = MakeToolButton("Pause", "Pause automatic scrolling. New lines still load.");
        _topButton = MakeToolButton("Top", "Go to the top of the log and pause automatic scrolling");
        _bottomButton = MakeToolButton("Bottom", "Go to the newest lines and follow live updates");

        _logSearchBox = new SearchBox { Font = Theme.Ui(9f), BackColor = Theme.Canvas };
        _logSearchBox.SetPlaceholder("Find in log…", "Find in the open log");
        _toolTip.SetToolTip(_logSearchBox, "Find text in the open log (Ctrl+Shift+F). Enter = next, Shift+Enter = previous.");

        _logMatchLabel = MakeLabel(string.Empty, Theme.Ui(8.5f), Theme.TextMuted, Theme.Canvas);
        _logMatchLabel.TextAlign = ContentAlignment.MiddleRight;

        _logPrevButton = MakeToolButton("Prev", "Go to the previous match (Shift+F3)");
        _logNextButton = MakeToolButton("Next", "Go to the next match (F3)");

        _viewerToolbar.Controls.AddRange(new Control[]
        {
            _openFolderButton,
            _openEditorButton,
            _copyPathButton,
            _pauseButton,
            _topButton,
            _bottomButton,
            _logSearchBox,
            _logMatchLabel,
            _logPrevButton,
            _logNextButton,
        });

        _viewerPanel.Controls.AddRange(new Control[]
        {
            _fileTitleLabel,
            _filePathLabel,
            _fileMetaLabel,
            _liveBadge,
            _liveHintLabel,
            _viewerToolbar,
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

    private FlatButton MakeToolButton(string text, string tooltip)
    {
        var button = new FlatButton
        {
            Text = text,
            Accent = false,
            BackColor = Theme.Canvas,
            Font = Theme.Ui(8.75f, FontStyle.Bold),
        };
        _toolTip.SetToolTip(button, tooltip);
        return button;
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
        _elevateButton.Click += (_, _) => RestartAsAdministrator();
        _aboutLink.LinkClicked += (_, _) => ShowAboutDialog();
        _optionsLink.LinkClicked += (_, _) => ShowOptionsDialog();
        _searchBox.QueryChanged += (_, _) => OnFilterChanged();
        _openFileButton.Click += (_, _) => ShowOpenFileDialog();
        _hideCacheToggle.CheckedChanged += (_, _) => OnDisplayToggleChanged();
        _groupToggle.CheckedChanged += (_, _) => OnDisplayToggleChanged();
        _logList.SelectedIndexChanged += LogList_SelectedIndexChanged;
        _logList.MouseUp += LogList_MouseUp;

        _openFolderButton.Click += (_, _) => OpenSelectedInExplorer();
        _openEditorButton.Click += (_, _) => OpenSelectedInEditor();
        _copyPathButton.Click += (_, _) => CopySelectedPath();
        _pauseButton.Click += (_, _) =>
        {
            if (_follow)
            {
                SetFollow(false, scrollToBottom: false);
            }
            else
            {
                SetFollow(true, scrollToBottom: true);
            }
        };
        _topButton.Click += (_, _) =>
        {
            SetFollow(false, scrollToBottom: false);
            ScrollLogToTop();
        };
        _bottomButton.Click += (_, _) => SetFollow(true, scrollToBottom: true);
        _logSearchBox.QueryChanged += (_, _) => OnLogSearchChanged();
        _logSearchBox.SearchNextRequested += (_, _) => JumpToMatch(1);
        _logSearchBox.SearchPreviousRequested += (_, _) => JumpToMatch(-1);
        _logPrevButton.Click += (_, _) => JumpToMatch(-1);
        _logNextButton.Click += (_, _) => JumpToMatch(1);
        _logTextBox.MouseUp += LogText_MouseUp;

        BuildMenus();
        DragEnter += MainForm_DragEnter;
        DragDrop += MainForm_DragDrop;

        _queueTimer.Tick += QueueTimer_Tick;
        _pollTimer.Tick += PollTimer_Tick;
        _queueTimer.Start();
    }

    private void BuildMenus()
    {
        _listMenu = DarkMenu.Create();
        DarkMenu.Add(_listMenu, "Open in Explorer", OpenSelectedInExplorer);
        DarkMenu.Add(_listMenu, "Open in default editor", OpenSelectedInEditor);
        DarkMenu.Add(_listMenu, "Copy path", CopySelectedPath);

        _textMenu = DarkMenu.Create();
        DarkMenu.Add(_textMenu, "Copy", () =>
        {
            if (_logTextBox.SelectionLength > 0)
            {
                _logTextBox.Copy();
            }
        }, () => _logTextBox.SelectionLength > 0);
        DarkMenu.Add(_textMenu, "Select all", () =>
        {
            _logTextBox.Focus();
            _logTextBox.SelectAll();
        });
        DarkMenu.Add(_textMenu, "Find in log…", () => _logSearchBox.SelectAllInput());
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.O:
                ShowOpenFileDialog();
                return true;
            case Keys.Control | Keys.F:
                _searchBox.SelectAllInput();
                return true;
            case Keys.Control | Keys.Shift | Keys.F:
                if (_logSurface.Visible)
                {
                    _logSearchBox.SelectAllInput();
                }

                return true;
            case Keys.F5:
                OnScanButtonClick();
                return true;
            case Keys.F3:
                if (_logQuery.Length > 0)
                {
                    JumpToMatch(1);
                }

                return true;
            case Keys.Shift | Keys.F3:
                if (_logQuery.Length > 0)
                {
                    JumpToMatch(-1);
                }

                return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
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

        Rectangle workArea = PrimaryWorkArea();
        ApplyWindowMetrics(workArea);
        ClientSize = new Size(S(1280), S(800));
        // Always place the window in the middle of the first screen.
        Bounds = FitWindowToScreen(workArea, Size, MinimumSize, S(32));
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

        if (_initialFile is not null)
        {
            OpenFileFromDisk(_initialFile);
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
        ApplyWindowMetrics(Screen.FromControl(this).WorkingArea);
        _logList.RefreshMetrics();
        ApplyDarkScrollbars();
        _countBadge.RefreshMetrics();
        _liveBadge.RefreshMetrics();
        _searchBox.RefreshMetrics();
        _logSearchBox.RefreshMetrics();
        _hideCacheToggle.RefreshMetrics();
        _groupToggle.RefreshMetrics();
        _startupToggle.RefreshMetrics();
        _fullFastScanToggle.RefreshMetrics();
        LayoutAll();
        ApplyFilter(resetScroll: false);
    }

    private static Rectangle PrimaryWorkArea()
    {
        Screen? primary = Screen.PrimaryScreen;
        return primary?.WorkingArea ?? Screen.AllScreens[0].WorkingArea;
    }

    private void ApplyWindowMetrics(Rectangle workArea)
    {
        int minWidth = Math.Min(S(960), Math.Max(S(640), workArea.Width - S(24)));
        int minHeight = Math.Min(S(620), Math.Max(S(440), workArea.Height - S(24)));
        MinimumSize = new Size(Math.Min(minWidth, workArea.Width), Math.Min(minHeight, workArea.Height));
    }

    // Fits the window into the work area and centers it there. On small screens
    // the window shrinks to leave a margin, but never below its minimum size.
    internal static Rectangle FitWindowToScreen(Rectangle workArea, Size desiredOuterSize, Size minimumSize, int margin)
    {
        int maxWidth = Math.Max(minimumSize.Width, workArea.Width - margin);
        int maxHeight = Math.Max(minimumSize.Height, workArea.Height - margin);
        int width = Math.Min(desiredOuterSize.Width, maxWidth);
        int height = Math.Min(desiredOuterSize.Height, maxHeight);
        return new Rectangle(
            workArea.Left + Math.Max(0, (workArea.Width - width) / 2),
            workArea.Top + Math.Max(0, (workArea.Height - height) / 2),
            width,
            height);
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

        int controlsLeft = _fullFastScanToggle.Left;
        if (_elevateButton.Visible)
        {
            int elevateWidth = MeasureButtonWidth(_elevateButton, S(24));
            int elevateHeight = S(34);
            _elevateButton.SetBounds(
                controlsLeft - S(14) - elevateWidth,
                (headerHeight - elevateHeight) / 2,
                elevateWidth,
                elevateHeight);
            controlsLeft = _elevateButton.Left;
        }

        int titleLeft = S(74);
        int titleRight = controlsLeft - S(16);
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

        int openWidth = S(76);
        int openLeft = sidebarWidth - S(24) - openWidth;
        _searchBox.SetBounds(S(24), S(54), Math.Max(S(80), openLeft - S(8) - S(24)), S(40));
        _openFileButton.SetBounds(openLeft, S(57), openWidth, S(34));

        _hideCacheToggle.RefreshMetrics();
        _groupToggle.RefreshMetrics();
        int toggleTop = S(101);
        int toggleHeight = S(32);
        int available = Math.Max(S(80), sidebarWidth - S(48));
        bool sideBySide = _hideCacheToggle.Width + S(12) + _groupToggle.Width <= available;
        _hideCacheToggle.SetBounds(S(24), toggleTop, _hideCacheToggle.Width, toggleHeight);
        if (sideBySide)
        {
            _groupToggle.SetBounds(S(24) + _hideCacheToggle.Width + S(12), toggleTop, _groupToggle.Width, toggleHeight);
            toggleTop += toggleHeight;
        }
        else
        {
            _groupToggle.SetBounds(S(24), toggleTop + toggleHeight, _groupToggle.Width, toggleHeight);
            toggleTop += toggleHeight * 2;
        }

        int listTop = toggleTop + S(10);
        int footerHeight = S(50);
        int listHeight = Math.Max(S(60), height - listTop - footerHeight);
        _logList.SetBounds(0, listTop, sidebarWidth, listHeight);
        _listEmpty.SetBounds(S(8), listTop, Math.Max(S(40), sidebarWidth - S(16)), listHeight);
        _pulseBar.SetBounds(0, Math.Max(0, height - footerHeight), sidebarWidth, S(3));
        int footerTextTop = Math.Max(0, height - footerHeight + S(15));
        int footerRight = sidebarWidth - S(24);
        _aboutLink.SetBounds(Math.Max(S(120), footerRight - S(42)), footerTextTop, S(42), S(21));
        _optionsLink.SetBounds(Math.Max(S(60), _aboutLink.Left - S(8) - S(52)), footerTextTop, S(52), S(21));
        _scanStatusLabel.SetBounds(S(24), footerTextTop, Math.Max(S(40), _optionsLink.Left - S(8) - S(24)), S(21));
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

        int top = S(98) + LayoutViewerToolbar() + S(2);
        int padding = S(24);
        _logSurface.SetBounds(
            padding,
            top,
            Math.Max(S(100), width - padding * 2),
            Math.Max(S(80), height - top - padding));
        LayoutViewerHeader();
        LayoutLogSurface();
    }

    private static int MeasureTextWidth(string? text, Font font, int horizontalPadding)
    {
        Size textSize = TextRenderer.MeasureText(
            text ?? string.Empty,
            font,
            Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        return textSize.Width + horizontalPadding;
    }

    private int MeasureButtonWidth(FlatButton button, int horizontalPadding)
    {
        return MeasureTextWidth(button.Text, button.Font, horizontalPadding);
    }

    private int LayoutViewerToolbar()
    {
        int width = _viewerPanel.Width;
        int padding = S(24);
        int innerWidth = Math.Max(S(100), width - padding * 2);
        int rowHeight = S(30);
        int gap = S(6);
        int rowGap = S(8);

        FlatButton[] leftButtons = { _openFolderButton, _openEditorButton, _copyPathButton, _pauseButton, _topButton, _bottomButton };
        int[] widths = new int[leftButtons.Length];
        int leftWidth = 0;
        for (int i = 0; i < leftButtons.Length; i++)
        {
            FlatButton button = leftButtons[i];
            int buttonWidth = MeasureButtonWidth(button, S(22));
            if (button == _pauseButton)
            {
                buttonWidth = Math.Max(buttonWidth, MeasureTextWidth("Resume", button.Font, S(22)));
            }

            widths[i] = buttonWidth;
            leftWidth += buttonWidth + (i > 0 ? gap : 0);
        }

        int prevWidth = MeasureButtonWidth(_logPrevButton, S(16));
        int nextWidth = MeasureButtonWidth(_logNextButton, S(16));
        int labelWidth = S(84);
        int fixedRight = labelWidth + prevWidth + nextWidth + gap * 3;
        int searchWidth = S(190);
        int rightWidth = searchWidth + gap + fixedRight;
        bool oneRow = leftWidth + S(16) + rightWidth <= innerWidth;
        int toolbarHeight = oneRow ? rowHeight : rowHeight * 2 + rowGap;
        _viewerToolbar.SetBounds(padding, S(98), innerWidth, toolbarHeight);

        int x = 0;
        for (int i = 0; i < leftButtons.Length; i++)
        {
            leftButtons[i].SetBounds(x, 0, widths[i], rowHeight);
            x += widths[i] + gap;
        }

        int rightX = oneRow ? innerWidth - rightWidth : 0;
        int rightY = oneRow ? 0 : rowHeight + rowGap;
        int search = oneRow ? searchWidth : Math.Max(S(120), innerWidth - fixedRight - gap);
        _logSearchBox.SetBounds(rightX, rightY, search, rowHeight);
        int rx = rightX + search + gap;
        _logMatchLabel.SetBounds(rx, rightY, labelWidth, rowHeight);
        rx += labelWidth + gap;
        _logPrevButton.SetBounds(rx, rightY, prevWidth, rowHeight);
        rx += prevWidth + gap;
        _logNextButton.SetBounds(rx, rightY, nextWidth, rowHeight);

        // The toolbar height plus the gap below it, so the log surface can start after it.
        _viewerToolbar.Height = toolbarHeight;
        return toolbarHeight;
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
        _viewerToolbar.Visible = showFile;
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

    private void ShowOptionsDialog()
    {
        using var dialog = new OptionsDialog(_scanScope);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        ScanScope newScope = ScanScope.Create(dialog.IncludedDrives, dialog.ExcludedFolders);
        if (_scanScope.SameAs(newScope))
        {
            return;
        }

        _scanScope = newScope;
        // Drop saved files that the new scope no longer covers.
        _allLogs.RemoveAll(entry => !_scanScope.AllowsPath(entry.FullPath));
        RebuildKnownPaths();
        ApplyFilter(resetScroll: false);
        // Saved drive markers hold the old scope. Clear them so the next fast
        // scan reads every drive in full with the new scope.
        _volumeStates.Clear();
        PersistCache();
        StartScan();
    }

    private void OnDisplayToggleChanged()
    {
        _hideCacheLogs = _hideCacheToggle.Checked;
        _groupByApp = _groupToggle.Checked;
        ApplyFilter(resetScroll: true);
        if (_startupLoaded)
        {
            PersistCache();
        }
    }

    private void RestartAsAdministrator()
    {
        if (_isAdministrator)
        {
            return;
        }

        PersistCache();
        try
        {
            var startInfo = new ProcessStartInfo(Application.ExecutablePath)
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            if (!string.IsNullOrEmpty(_selectedPath) && File.Exists(_selectedPath))
            {
                startInfo.Arguments = "\"" + _selectedPath + "\"";
            }

            Process? process = Process.Start(startInfo);
            if (process is not null)
            {
                Close();
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // The user declined the administrator prompt. The app keeps running.
        }
        catch
        {
            // If the elevated copy cannot start, the app keeps running as before.
        }
    }

    private LogFileEntry? GetSelectedEntry()
    {
        if (_selectedPath is null)
        {
            return null;
        }

        foreach (LogFileEntry entry in BuildDisplayEntries())
        {
            if (string.Equals(entry.FullPath, _selectedPath, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return _logList.SelectedItem as LogFileEntry;
    }

    private void OpenSelectedInExplorer()
    {
        if (GetSelectedEntry() is { } entry)
        {
            ShellIntegration.RevealInExplorer(entry.FullPath);
        }
    }

    private void OpenSelectedInEditor()
    {
        if (GetSelectedEntry() is { } entry)
        {
            ShellIntegration.OpenInDefaultEditor(entry.FullPath);
        }
    }

    private void CopySelectedPath()
    {
        if (GetSelectedEntry() is { } entry)
        {
            try
            {
                Clipboard.SetText(entry.FullPath);
            }
            catch
            {
                // The clipboard can be busy for a moment. The path stays visible.
            }
        }
    }

    private void LogList_MouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right)
        {
            return;
        }

        int index = _logList.IndexFromPoint(e.Location);
        if (index < 0 || index >= _logList.Items.Count || _logList.Items[index] is not LogFileEntry)
        {
            return;
        }

        if (_logList.SelectedIndex != index)
        {
            _logList.SelectedIndex = index;
        }

        _listMenu.Show(_logList, e.Location);
    }

    private void LogText_MouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            _logTextBox.Focus();
            _textMenu.Show(_logTextBox, e.Location);
        }
    }

    private void ShowOpenFileDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Open a log file",
            Filter = "Log files (*.log)|*.log|Text files (*.txt)|*.txt|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            OpenFileFromDisk(dialog.FileName);
        }
    }

    private void OpenFileFromDisk(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch
        {
            return;
        }

        try
        {
            if (!File.Exists(full))
            {
                return;
            }

            var info = new FileInfo(full);
            var entry = new LogFileEntry(
                info.FullName,
                info.Name,
                info.DirectoryName ?? string.Empty,
                info.Length,
                info.LastWriteTimeUtc);

            LogFileEntry? existing = null;
            foreach (LogFileEntry candidate in BuildDisplayEntries())
            {
                if (string.Equals(candidate.FullPath, entry.FullPath, StringComparison.OrdinalIgnoreCase))
                {
                    existing = candidate;
                    break;
                }
            }

            if (existing is null)
            {
                _externalFiles.RemoveAll(item => string.Equals(item.FullPath, entry.FullPath, StringComparison.OrdinalIgnoreCase));
                _externalFiles.Add(entry);
                existing = entry;
            }

            // A file the user opens directly must stay visible, even if the
            // noise filter would hide it.
            _externalPaths.Add(existing.FullPath);
            _selectedPath = existing.FullPath;
            ApplyFilter(resetScroll: false);
            int row = FindRowForPath(existing.FullPath);
            if (row >= 0)
            {
                // ApplyFilter selects the row without events, so start the
                // viewer here. A click in the list starts it from the event.
                _suppressListEvents = true;
                try
                {
                    _logList.SelectedIndex = row;
                    _lastEntryRow = row;
                }
                finally
                {
                    _suppressListEvents = false;
                }
            }

            BeginWatch(existing);
        }
        catch
        {
            // A file that cannot be read is ignored. The current view stays.
        }
    }

    private void MainForm_DragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            e.Effect = DragDropEffects.Copy;
        }
    }

    private void MainForm_DragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            OpenFileFromDisk(files[0]);
        }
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
        ScanScope scope = _scanScope;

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

        _ = RunScanAsync(scanId, useNtfsFileTable, fastScanCache, scope, token);
    }

    private async Task RunScanAsync(
        int scanId,
        bool useNtfsFileTable,
        FastScanCache? fastScanCache,
        ScanScope scope,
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
                scope,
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
                        // While a grouped list is building, rows are added when the
                        // scan completes so group headers stay correct.
                        if (!_groupByApp && MatchesFilter(entry))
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
            _volumeStates.Clear();
            if (scanEvent.Volumes is not null)
            {
                foreach (KeyValuePair<string, VolumeScanKey> volume in scanEvent.Volumes)
                {
                    _volumeStates[volume.Key] = volume.Value;
                }
            }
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
            _hideCacheToggle.SetCheckedSilently(_hideCacheLogs);
            _groupToggle.SetCheckedSilently(_groupByApp);
            ApplyFullFastScanSetting();
            return;
        }

        _hasCache = true;
        _showingSavedList = true;
        _cacheSavedAtUtc = cache.SavedAtUtc;
        _scanOnStartup = cache.ScanOnStartup;
        _startupToggle.SetCheckedSilently(_scanOnStartup);
        _fullFastScan = cache.FullFastScan;
        _hideCacheLogs = cache.HideCacheLogs;
        _groupByApp = cache.GroupByApp;
        _hideCacheToggle.SetCheckedSilently(_hideCacheLogs);
        _groupToggle.SetCheckedSilently(_groupByApp);
        _scanScope = ScanScope.Create(cache.IncludedDrives, cache.ExcludedFolders);
        ApplyFullFastScanSetting();

        _allLogs.Clear();
        _knownPaths.Clear();
        foreach (LogFileEntry entry in cache.Entries)
        {
            if (_scanScope.AllowsPath(entry.FullPath) && _knownPaths.Add(entry.FullPath))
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
        DateTime? savedAt = _scanCache.Save(_allLogs, _scanOnStartup, _fullFastScan, _volumeStates, _hideCacheLogs, _groupByApp, _scanScope);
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
        if (_filter.Length > 0 &&
            !entry.FileName.Contains(_filter, StringComparison.OrdinalIgnoreCase) &&
            !entry.FolderPath.Contains(_filter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Files the user opened directly stay visible even if they look like cache logs.
        if (_hideCacheLogs && !_externalPaths.Contains(entry.FullPath) && LogNoise.IsNoise(entry))
        {
            return false;
        }

        return true;
    }

    private List<LogFileEntry> BuildDisplayEntries()
    {
        if (_externalFiles.Count == 0)
        {
            return _allLogs;
        }

        var merged = new List<LogFileEntry>(_allLogs.Count + _externalFiles.Count);
        merged.AddRange(_allLogs);
        foreach (LogFileEntry entry in _externalFiles)
        {
            if (!_knownPaths.Contains(entry.FullPath))
            {
                merged.Add(entry);
            }
        }

        ScanCache.Sort(merged);
        return merged;
    }

    private int FindRowForPath(string path)
    {
        for (int i = 0; i < _logList.Items.Count; i++)
        {
            if (_logList.Items[i] is LogFileEntry entry &&
                string.Equals(entry.FullPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void OnFilterChanged()
    {
        _filter = _searchBox.Query.Trim();
        ApplyFilter(resetScroll: true);
    }

    private void ApplyFilter(bool resetScroll)
    {
        int oldTop = resetScroll ? 0 : _logList.TopIndex;

        List<LogFileEntry> source = BuildDisplayEntries();
        _visibleLogs.Clear();
        _logList.BeginUpdate();
        _suppressListEvents = true;
        try
        {
            _logList.Items.Clear();
            _lastEntryRow = -1;

            var shown = new List<LogFileEntry>();
            foreach (LogFileEntry entry in source)
            {
                if (MatchesFilter(entry))
                {
                    shown.Add(entry);
                }
            }

            _visibleLogs.AddRange(shown);

            if (_groupByApp && shown.Count > 0)
            {
                // Groups follow the newest file of each app. Files inside a
                // group stay in newest-first order.
                var groups = new Dictionary<string, List<LogFileEntry>>(StringComparer.OrdinalIgnoreCase);
                var order = new List<string>();
                foreach (LogFileEntry entry in shown)
                {
                    string group = AppGroup.GetGroupName(entry.FolderPath);
                    if (!groups.TryGetValue(group, out List<LogFileEntry>? list))
                    {
                        list = new List<LogFileEntry>();
                        groups[group] = list;
                        order.Add(group);
                    }

                    list.Add(entry);
                }

                foreach (string group in order)
                {
                    List<LogFileEntry> list = groups[group];
                    _logList.Items.Add(new LogGroupHeader(group, list.Count));
                    foreach (LogFileEntry entry in list)
                    {
                        _logList.Items.Add(entry);
                    }
                }
            }
            else
            {
                foreach (LogFileEntry entry in shown)
                {
                    _logList.Items.Add(entry);
                }
            }

            int selectedIndex = _selectedPath is null ? -1 : FindRowForPath(_selectedPath);
            if (selectedIndex >= 0)
            {
                _logList.SelectedIndex = selectedIndex;
                _lastEntryRow = selectedIndex;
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

        int index = FindRowForPath(_selectedPath);
        if (index < 0 || _logList.SelectedIndex == index)
        {
            return;
        }

        _suppressListEvents = true;
        try
        {
            _logList.SelectedIndex = index;
            _lastEntryRow = index;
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
                    "Still scanning the chosen drives. Files that match the filter appear here.",
                    EmptyIcon.Search);
            }
            else
            {
                _listEmpty.SetContent(
                    "Looking for log files",
                    "Scanning the chosen drives. Files appear as they are found.",
                    EmptyIcon.Search);
            }
        }
        else if (BuildDisplayEntries().Count > 0 && _filter.Length > 0)
        {
            _listEmpty.SetContent(
                "No matching files",
                "Try a different file name or folder.",
                EmptyIcon.Search);
        }
        else if (BuildDisplayEntries().Count > 0 && _hideCacheLogs)
        {
            _listEmpty.SetContent(
                "Cache logs are hidden",
                "Your log files are cache logs from browsers, launchers or web views. Turn off Hide cache logs to show them.",
                EmptyIcon.LogFile,
                mutedIcon: true);
        }
        else if (!_hasCache)
        {
            _listEmpty.SetContent(
                "No scan yet",
                "Press Scan again to search the chosen drives for .log files.",
                EmptyIcon.Search);
        }
        else
        {
            _listEmpty.SetContent(
                "No log files found",
                "No .log files were found on the chosen drives.",
                EmptyIcon.LogFile,
                mutedIcon: true);
        }

        _listEmpty.Visible = true;
        _listEmpty.BringToFront();
    }

    private void UpdateCountBadge()
    {
        int total = BuildDisplayEntries().Count;
        int shown = _visibleLogs.Count;
        string text;
        if (_isScanning)
        {
            text = $"{FormatCount(_scanResults.Count)} found";
        }
        else if (_filter.Length > 0 || (_hideCacheLogs && shown != total))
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

        int index = _logList.SelectedIndex;
        if (index < 0 || index >= _logList.Items.Count)
        {
            return;
        }

        if (_logList.Items[index] is LogFileEntry entry)
        {
            _lastEntryRow = index;
            BeginWatch(entry);
            return;
        }

        if (_logList.Items[index] is not LogGroupHeader)
        {
            return;
        }

        // Arrow keys can land on a group header. Move on to the nearest file row.
        int step = index >= _lastEntryRow ? 1 : -1;
        int target = -1;
        for (int i = index + step; i >= 0 && i < _logList.Items.Count; i += step)
        {
            if (_logList.Items[i] is LogFileEntry)
            {
                target = i;
                break;
            }
        }

        if (target < 0)
        {
            for (int i = index - step; i >= 0 && i < _logList.Items.Count; i -= step)
            {
                if (_logList.Items[i] is LogFileEntry)
                {
                    target = i;
                    break;
                }
            }
        }

        if (target >= 0 && _logList.Items[target] is LogFileEntry next)
        {
            _suppressListEvents = true;
            try
            {
                _logList.SelectedIndex = target;
                _lastEntryRow = target;
            }
            finally
            {
                _suppressListEvents = false;
            }

            BeginWatch(next);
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
        _follow = true;
        UpdateFollowButton();
        _logMatches.Clear();
        _logMatchIndex = -1;
        _logMatchesTruncated = false;
        UpdateLogMatchLabel();

        HideBanner();
        _logTextBox.Text = string.Empty;
        _logTextBox.SelectAll();
        _logTextBox.SelectionColor = Theme.LogText;
        _logTextBox.SelectionBackColor = Theme.LogBackground;
        _logTextBox.Select(0, 0);
        _logEmptyLabel.Text = "Opening file…";
        _fileTitleLabel.Text = entry.FileName;
        _filePathLabel.Text = entry.FullPath;
        _fileMetaLabel.Text = "Opening file…";
        _toolTip.SetToolTip(_fileTitleLabel, entry.FullPath);
        _toolTip.SetToolTip(_filePathLabel, entry.FullPath);
        _toolTip.SetToolTip(_openFolderButton, "Show " + entry.FileName + " in Explorer");
        _toolTip.SetToolTip(_openEditorButton, "Open " + entry.FileName + " in its default editor");
        SetWatchBadge(WatchBadge.Opening);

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
                SetWatchBadge(WatchBadge.Live);
                break;

            case TailChangeKind.Appended:
                HideBanner();
                AppendLogText(change.Text);
                if (change.FileLength > 0 || _metaKnown)
                {
                    _metaKnown = true;
                    _fileMetaLabel.Text = BuildMeta(change.FileLength, change.LastWriteTimeUtc, _showingTailOfLargeFile);
                }

                SetWatchBadge(WatchBadge.Live);
                break;

            case TailChangeKind.Missing:
                ShowBanner(change.Message ?? "File not found or was moved. Waiting for it to come back…", isError: false);
                SetWatchBadge(WatchBadge.Waiting);
                if (!_metaKnown)
                {
                    _fileMetaLabel.Text = isInitialOpen ? "Waiting for the file to return…" : _fileMetaLabel.Text;
                }

                break;

            case TailChangeKind.Error:
                ShowBanner(change.Message ?? "Cannot read the file. Retrying every second…", isError: true);
                SetWatchBadge(WatchBadge.Unavailable);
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

        RefreshLogMatches(resetIndex: true);
        if (_logQuery.Length > 0 && _logMatches.Count > 0)
        {
            // A search is active: show the first match and pause following.
            SetFollow(false, scrollToBottom: false);
            FormatLogText();
            SelectActiveMatch();
        }
        else
        {
            FormatLogText();
            if (_follow)
            {
                ScrollLogToBottom();
            }
        }

        UpdateLogMatchLabel();
        UpdateEmptyLabelVisibility();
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
        bool stickToBottom = atBottom && _follow;
        int firstVisible = stickToBottom ? 0 : GetFirstVisibleLine();
        int oldLength = _logTextBox.TextLength;

        _logTextBox.AppendText(text);

        if (_logTextBox.TextLength > MaxTextChars)
        {
            TrimLogText(stickToBottom, firstVisible);
        }
        else
        {
            if (_logQuery.Length > 0)
            {
                RefreshLogMatches(resetIndex: false);
                UpdateLogMatchLabel();
            }

            StyleLogRange(oldLength, _logTextBox.TextLength);
            if (stickToBottom)
            {
                ScrollLogToBottom();
            }
            else
            {
                RestoreFirstVisibleLine(firstVisible);
            }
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

        bool scrollToBottom = atBottom && _follow;
        int target = Math.Max(0, firstVisibleBeforeTrim - removedLines);

        RefreshLogMatches(resetIndex: true);
        UpdateLogMatchLabel();
        FormatLogText();

        if (scrollToBottom)
        {
            ScrollLogToBottom();
        }
        else
        {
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

    private void SetWatchBadge(WatchBadge badge)
    {
        _watchBadge = badge;
        UpdateWatchBadge();
    }

    private void UpdateWatchBadge()
    {
        WatchBadge shown = _watchBadge == WatchBadge.Live && !_follow ? WatchBadge.Paused : _watchBadge;
        switch (shown)
        {
            case WatchBadge.Paused:
                SetBadge("PAUSED", Theme.Warning, Color.FromArgb(45, 38, 20), Color.FromArgb(74, 60, 27));
                _liveHintLabel.Text = "Automatic scrolling is off";
                break;
            case WatchBadge.Live:
                SetBadge("LIVE", Theme.Success, Color.FromArgb(15, 43, 36), Color.FromArgb(27, 74, 60));
                _liveHintLabel.Text = "Updates every second";
                break;
            case WatchBadge.Waiting:
                SetBadge("WAITING", Theme.Warning, Color.FromArgb(45, 38, 20), Color.FromArgb(74, 60, 27));
                _liveHintLabel.Text = "Updates every second";
                break;
            case WatchBadge.Unavailable:
                SetBadge("UNAVAILABLE", Theme.Danger, Color.FromArgb(45, 24, 26), Color.FromArgb(74, 38, 41));
                _liveHintLabel.Text = "Updates every second";
                break;
            default:
                SetBadge("OPENING", Theme.Accent, Color.FromArgb(15, 42, 59), Color.FromArgb(28, 71, 95));
                _liveHintLabel.Text = "Updates every second";
                break;
        }
    }

    private void SetFollow(bool follow, bool scrollToBottom)
    {
        if (_follow != follow)
        {
            _follow = follow;
            UpdateFollowButton();
            UpdateWatchBadge();
        }

        if (scrollToBottom)
        {
            ScrollLogToBottom();
        }
    }

    private void UpdateFollowButton()
    {
        string text = _follow ? "Pause" : "Resume";
        if (_pauseButton.Text != text)
        {
            _pauseButton.Text = text;
            _pauseButton.Invalidate();
        }

        _toolTip.SetToolTip(
            _pauseButton,
            _follow ? "Pause automatic scrolling. New lines still load." : "Follow the file again and show the newest lines.");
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
    // Log colors and search inside the open log
    // ---------------------------------------------------------------------

    private void OnLogSearchChanged()
    {
        string query = _logSearchBox.Query.Trim();
        if (string.Equals(query, _logQuery, StringComparison.Ordinal))
        {
            return;
        }

        _logQuery = query;
        RefreshLogMatches(resetIndex: true);
        if (_logQuery.Length > 0 && _logMatches.Count > 0)
        {
            // Jumping to a match pauses following so the match stays in view
            // while the file keeps growing.
            SetFollow(false, scrollToBottom: false);
            FormatLogText();
            SelectActiveMatch();
        }
        else
        {
            FormatLogText();
        }

        UpdateLogMatchLabel();
    }

    private void RefreshLogMatches(bool resetIndex)
    {
        _logMatches.Clear();
        _logMatchesTruncated = false;
        if (_logQuery.Length > 0 && _logTextBox.TextLength > 0)
        {
            (List<int> offsets, bool truncated) = LogFormat.FindMatches(_logTextBox.Text, _logQuery, MaxStoredMatches);
            _logMatches.AddRange(offsets);
            _logMatchesTruncated = truncated;
        }

        if (resetIndex)
        {
            _logMatchIndex = _logMatches.Count > 0 ? 0 : -1;
        }
        else if (_logMatches.Count == 0)
        {
            _logMatchIndex = -1;
        }
        else if (_logMatchIndex >= _logMatches.Count)
        {
            _logMatchIndex = _logMatches.Count - 1;
        }
    }

    private void UpdateLogMatchLabel()
    {
        string text;
        if (_logQuery.Length == 0)
        {
            text = string.Empty;
        }
        else if (_logMatches.Count == 0)
        {
            text = "No matches";
        }
        else
        {
            string total = _logMatches.Count.ToString("N0", CultureInfo.InvariantCulture) + (_logMatchesTruncated ? "+" : string.Empty);
            text = _logMatchIndex >= 0
                ? $"{(_logMatchIndex + 1).ToString("N0", CultureInfo.InvariantCulture)} / {total}"
                : total;
        }

        if (_logMatchLabel.Text != text)
        {
            _logMatchLabel.Text = text;
        }
    }

    private void JumpToMatch(int direction)
    {
        if (_logMatches.Count == 0 || _logQuery.Length == 0)
        {
            return;
        }

        int count = _logMatches.Count;
        int next = _logMatchIndex < 0
            ? (direction >= 0 ? 0 : count - 1)
            : ((_logMatchIndex + direction) % count + count) % count;
        int old = _logMatchIndex;
        _logMatchIndex = next;
        SetFollow(false, scrollToBottom: false);

        SetLogRedraw(false);
        try
        {
            if (old >= 0)
            {
                PaintMatch(old, active: false);
            }

            PaintMatch(next, active: true);
            SelectActiveMatch();
        }
        finally
        {
            SetLogRedraw(true);
        }

        UpdateLogMatchLabel();
    }

    private void SelectActiveMatch()
    {
        if (_logMatchIndex < 0 || _logMatchIndex >= _logMatches.Count || _logQuery.Length == 0)
        {
            return;
        }

        int offset = _logMatches[_logMatchIndex];
        if (offset < 0 || offset + _logQuery.Length > _logTextBox.TextLength)
        {
            return;
        }

        _logTextBox.Select(offset, _logQuery.Length);
        _logTextBox.ScrollToCaret();
    }

    private void SetLogRedraw(bool enabled)
    {
        if (_logTextBox.IsHandleCreated)
        {
            SendMessage(_logTextBox.Handle, WmSetRedraw, enabled ? new IntPtr(1) : IntPtr.Zero, IntPtr.Zero);
            if (enabled)
            {
                _logTextBox.Invalidate();
            }
        }
    }

    // Rewrites the colors of the whole log. Level colors and search highlights
    // are applied again. The view stays on the same line, or at the bottom when
    // it was at the bottom.
    private void FormatLogText()
    {
        int firstVisible = GetFirstVisibleLine();
        bool atBottom = IsLogAtBottom();
        SetLogRedraw(false);
        try
        {
            string text = _logTextBox.Text;
            _logTextBox.SelectAll();
            _logTextBox.SelectionColor = Theme.LogText;
            _logTextBox.SelectionBackColor = Theme.LogBackground;
            ApplyLineColors(text, 0, text.Length);
            ApplyMatchHighlights(0, text.Length);
            _logTextBox.Select(text.Length, 0);
        }
        finally
        {
            SetLogRedraw(true);
        }

        if (atBottom)
        {
            ScrollLogToBottom();
        }
        else
        {
            RestoreFirstVisibleLine(firstVisible);
        }
    }

    // Colors and highlights only the added text. The first line of the range is
    // colored as a whole, because a new chunk can continue a line.
    private void StyleLogRange(int rangeStart, int rangeEnd)
    {
        string text = _logTextBox.Text;
        int length = text.Length;
        int lineStart = Math.Clamp(rangeStart, 0, length);
        if (length == 0 || lineStart >= length)
        {
            return;
        }

        if (lineStart > 0)
        {
            int newline = text.LastIndexOf('\n', lineStart - 1);
            lineStart = newline + 1;
        }

        rangeEnd = Math.Min(rangeEnd, length);
        if (rangeEnd <= lineStart)
        {
            return;
        }

        bool atBottom = IsLogAtBottom();
        int firstVisible = atBottom ? 0 : GetFirstVisibleLine();

        SetLogRedraw(false);
        try
        {
            _logTextBox.Select(lineStart, rangeEnd - lineStart);
            _logTextBox.SelectionColor = Theme.LogText;
            _logTextBox.SelectionBackColor = Theme.LogBackground;
            ApplyLineColors(text, lineStart, rangeEnd);
            ApplyMatchHighlights(lineStart, rangeEnd);
            _logTextBox.Select(length, 0);
        }
        finally
        {
            SetLogRedraw(true);
        }

        if (atBottom)
        {
            ScrollLogToBottom();
        }
        else
        {
            RestoreFirstVisibleLine(firstVisible);
        }
    }

    private void ApplyLineColors(string text, int rangeStart, int rangeEnd)
    {
        int length = text.Length;
        rangeStart = Math.Clamp(rangeStart, 0, length);
        rangeEnd = Math.Clamp(rangeEnd, 0, length);
        int position = rangeStart;
        while (position < rangeEnd)
        {
            int lineEnd = text.IndexOf('\n', position);
            int contentEnd = lineEnd < 0 ? length : lineEnd;
            int next = lineEnd < 0 ? length : lineEnd + 1;
            int end = Math.Min(contentEnd, rangeEnd);
            if (end > position)
            {
                int contentLength = end - position;
                if (contentLength > 0 && text[end - 1] == '\r')
                {
                    contentLength--;
                }

                if (contentLength > 0)
                {
                    LogLineTone tone = LogFormat.ClassifyLine(text.AsSpan(position, contentLength));
                    if (tone != LogLineTone.Normal)
                    {
                        _logTextBox.Select(position, contentLength);
                        _logTextBox.SelectionColor = tone == LogLineTone.Error ? Theme.Danger : Theme.Warning;
                    }
                }
            }

            if (next <= position)
            {
                break;
            }

            position = next;
        }
    }

    private void ApplyMatchHighlights(int rangeStart, int rangeEnd)
    {
        if (_logMatches.Count == 0 || _logQuery.Length == 0)
        {
            return;
        }

        int highlightLimit = Math.Min(_logMatches.Count, MaxHighlightedMatches);
        for (int i = 0; i < highlightLimit; i++)
        {
            if (i != _logMatchIndex)
            {
                HighlightMatchInRange(i, rangeStart, rangeEnd);
            }
        }

        if (_logMatchIndex >= 0)
        {
            HighlightMatchInRange(_logMatchIndex, rangeStart, rangeEnd);
        }
    }

    private void HighlightMatchInRange(int index, int rangeStart, int rangeEnd)
    {
        if (index < 0 || index >= _logMatches.Count || _logQuery.Length == 0)
        {
            return;
        }

        int offset = _logMatches[index];
        int end = offset + _logQuery.Length;
        if (end <= rangeStart || offset >= rangeEnd || end > _logTextBox.TextLength)
        {
            return;
        }

        PaintMatch(index, active: index == _logMatchIndex);
    }

    private void PaintMatch(int index, bool active)
    {
        if (index < 0 || index >= _logMatches.Count || _logQuery.Length == 0)
        {
            return;
        }

        int offset = _logMatches[index];
        if (offset < 0 || offset + _logQuery.Length > _logTextBox.TextLength)
        {
            return;
        }

        bool highlighted = active || index < MaxHighlightedMatches;
        _logTextBox.Select(offset, _logQuery.Length);
        _logTextBox.SelectionBackColor = highlighted
            ? (active ? Theme.Warning : MatchHighlightBack)
            : Theme.LogBackground;
        _logTextBox.SelectionColor = active ? Color.FromArgb(8, 12, 17) : LineColorAt(offset);
    }

    // The normal text color for the line that holds the offset. An inactive
    // match must not erase the warning or error color of its line.
    private Color LineColorAt(int offset)
    {
        string text = _logTextBox.Text;
        if (text.Length == 0)
        {
            return Theme.LogText;
        }

        int lineStart = offset > 0 ? text.LastIndexOf('\n', Math.Min(offset - 1, text.Length - 1)) + 1 : 0;
        int lineEnd = text.IndexOf('\n', Math.Min(offset, text.Length - 1));
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        int length = lineEnd - lineStart;
        if (length > 0 && text[lineStart + length - 1] == '\r')
        {
            length--;
        }

        LogLineTone tone = length > 0
            ? LogFormat.ClassifyLine(text.AsSpan(lineStart, length))
            : LogLineTone.Normal;
        return tone switch
        {
            LogLineTone.Error => Theme.Danger,
            LogLineTone.Warning => Theme.Warning,
            _ => Theme.LogText,
        };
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

    private void ScrollLogToTop()
    {
        if (!_logTextBox.IsHandleCreated)
        {
            return;
        }

        SendMessage(_logTextBox.Handle, WmVerticalScroll, new IntPtr(SbTop), IntPtr.Zero);
    }
}
