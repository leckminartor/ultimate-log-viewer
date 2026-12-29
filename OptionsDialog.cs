using UltimateLogViewer.Controls;
using UltimateLogViewer.Services;

namespace UltimateLogViewer;

/// <summary>
/// Lets the user choose the drives to scan, add excluded folders and add the
/// app to the Explorer "Open with" list for .log files.
/// </summary>
internal sealed class OptionsDialog : Form
{
    private readonly Label _titleLabel = new();
    private readonly Label _drivesLabel = new();
    private readonly Label _drivesHint = new();
    private readonly List<(string Root, CheckBox Box)> _drives = new();
    private readonly Label _excludedLabel = new();
    private readonly ListBox _excludedList = new();
    private readonly FlatButton _addFolderButton = new();
    private readonly FlatButton _removeFolderButton = new();
    private readonly Label _openWithLabel = new();
    private readonly Label _openWithStatus = new();
    private readonly Label _openWithHint = new();
    private readonly FlatButton _openWithButton = new();
    private readonly Label _errorLabel = new();
    private readonly FlatButton _saveButton = new();
    private readonly FlatButton _cancelButton = new();

    private readonly List<string> _excludedFolders;
    private bool _openWithRegistered;

    public OptionsDialog(ScanScope scope)
    {
        Text = "Options";
        BackColor = Theme.Canvas;
        ForeColor = Theme.TextPrimary;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        KeyPreview = true;
        DoubleBuffered = true;

        _excludedFolders = new List<string>(scope.ExcludedFolders);
        _openWithRegistered = ShellIntegration.IsOpenWithRegistered();

        _titleLabel.Text = "Scan options";
        _titleLabel.Font = Theme.Ui(13f, FontStyle.Bold);
        _titleLabel.ForeColor = Theme.TextPrimary;
        _titleLabel.BackColor = Theme.Canvas;
        _titleLabel.TextAlign = ContentAlignment.MiddleLeft;
        _titleLabel.AutoSize = false;
        _titleLabel.AutoEllipsis = true;
        _titleLabel.UseMnemonic = false;
        _titleLabel.TabStop = false;

        _drivesLabel.Text = "DRIVES TO SCAN";
        SetupSectionLabel(_drivesLabel);

        _drivesHint.Text = "If no drive is checked, all fixed drives are scanned.";
        _drivesHint.Font = Theme.Ui(8.75f);
        _drivesHint.ForeColor = Theme.TextMuted;
        _drivesHint.BackColor = Theme.Canvas;
        _drivesHint.AutoSize = false;
        _drivesHint.UseMnemonic = false;
        _drivesHint.TabStop = false;

        foreach (DriveInfo drive in GetFixedDrives())
        {
            string root = drive.RootDirectory.FullName;
            string label = drive.VolumeLabel;
            string text = string.IsNullOrWhiteSpace(label) ? root : $"{root}  ({label})";
            var box = new CheckBox
            {
                Text = text,
                AutoSize = true,
                BackColor = Theme.Canvas,
                ForeColor = Theme.TextPrimary,
                FlatStyle = FlatStyle.Flat,
                UseMnemonic = false,
                Checked = scope.IncludedDrives.Count == 0 ||
                    scope.IncludedDrives.Contains(root, StringComparer.OrdinalIgnoreCase),
                AccessibleName = "Scan drive " + root,
            };
            _drives.Add((root, box));
        }

        _excludedLabel.Text = "EXCLUDED FOLDERS";
        SetupSectionLabel(_excludedLabel);

        _excludedList.BackColor = Theme.Surface;
        _excludedList.ForeColor = Theme.TextPrimary;
        _excludedList.BorderStyle = BorderStyle.FixedSingle;
        _excludedList.IntegralHeight = false;
        _excludedList.HorizontalScrollbar = true;
        _excludedList.Font = Theme.Ui(9.25f);
        _excludedList.AccessibleName = "Excluded folders";
        _excludedList.SelectedIndexChanged += (_, _) => UpdateButtons();
        _excludedList.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                RemoveSelectedFolder();
                e.Handled = true;
            }
        };

        SetupDialogButton(_addFolderButton, "Add folder…", accent: false);
        _addFolderButton.Click += (_, _) => AddFolder();
        SetupDialogButton(_removeFolderButton, "Remove", accent: false);
        _removeFolderButton.Click += (_, _) => RemoveSelectedFolder();

        _openWithLabel.Text = "EXPLORER";
        SetupSectionLabel(_openWithLabel);

        _openWithStatus.Font = Theme.Ui(9.25f);
        _openWithStatus.ForeColor = Theme.TextSecondary;
        _openWithStatus.BackColor = Theme.Canvas;
        _openWithStatus.AutoSize = false;
        _openWithStatus.AutoEllipsis = true;
        _openWithStatus.UseMnemonic = false;
        _openWithStatus.TabStop = false;

        _openWithHint.Text = "Changes apply at once. Save and Cancel do not undo this switch.";
        _openWithHint.Font = Theme.Ui(8.75f);
        _openWithHint.ForeColor = Theme.TextMuted;
        _openWithHint.BackColor = Theme.Canvas;
        _openWithHint.AutoSize = false;
        _openWithHint.UseMnemonic = false;
        _openWithHint.TabStop = false;

        SetupDialogButton(_openWithButton, "Add to Open with", accent: false);
        _openWithButton.Click += (_, _) => ApplyOpenWithChange();

        _errorLabel.Font = Theme.Ui(8.75f);
        _errorLabel.ForeColor = Theme.Danger;
        _errorLabel.BackColor = Theme.Canvas;
        _errorLabel.AutoSize = false;
        _errorLabel.AutoEllipsis = true;
        _errorLabel.UseMnemonic = false;
        _errorLabel.TabStop = false;
        _errorLabel.Visible = false;

        SetupDialogButton(_saveButton, "Save", accent: true);
        _saveButton.Click += (_, _) => SaveOptions();
        SetupDialogButton(_cancelButton, "Cancel", accent: false);
        _cancelButton.Click += (_, _) => DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[]
        {
            _titleLabel,
            _drivesLabel,
            _drivesHint,
            _excludedLabel,
            _excludedList,
            _addFolderButton,
            _removeFolderButton,
            _openWithLabel,
            _openWithStatus,
            _openWithHint,
            _openWithButton,
            _errorLabel,
            _saveButton,
            _cancelButton,
        });

        foreach ((_, CheckBox box) in _drives)
        {
            Controls.Add(box);
        }

        RefreshExcludedList();
        UpdateOpenWithUi();
    }

    public IReadOnlyList<string> IncludedDrives { get; private set; } = Array.Empty<string>();

    public IReadOnlyList<string> ExcludedFolders => _excludedFolders;

    private static IEnumerable<DriveInfo> GetFixedDrives()
    {
        var result = new List<DriveInfo>();
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.IsReady && drive.DriveType == DriveType.Fixed)
                    {
                        result.Add(drive);
                    }
                }
                catch
                {
                    // A drive that cannot be queried is skipped.
                }
            }
        }
        catch
        {
            // An empty drive list is fine.
        }

        return result;
    }

    private static void SetupSectionLabel(Label label)
    {
        label.Font = Theme.Ui(8.25f, FontStyle.Bold);
        label.ForeColor = Theme.TextMuted;
        label.BackColor = Theme.Canvas;
        label.TextAlign = ContentAlignment.MiddleLeft;
        label.AutoSize = false;
        label.UseMnemonic = false;
        label.TabStop = false;
    }

    private static void SetupDialogButton(FlatButton button, string text, bool accent)
    {
        button.Text = text;
        button.Accent = accent;
        button.BackColor = Theme.Canvas;
        button.Font = Theme.Ui(9f, FontStyle.Bold);
        button.Height = 34;
    }

    private int S(float pixels)
    {
        return (int)Math.Round(pixels * DeviceDpi / 96f);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ClientSize = new Size(S(560), S(506 + _drives.Count * 26));
        LayoutContent();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        LayoutContent();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private void LayoutContent()
    {
        int width = ClientSize.Width;
        int height = ClientSize.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int padding = S(24);
        int innerWidth = Math.Max(S(100), width - padding * 2);
        int y = padding;

        _titleLabel.SetBounds(padding, y, innerWidth, S(28));
        y += S(42);

        _drivesLabel.SetBounds(padding, y, innerWidth, S(18));
        y += S(21);
        _drivesHint.SetBounds(padding, y, innerWidth, S(18));
        y += S(24);

        foreach ((_, CheckBox box) in _drives)
        {
            box.Location = new Point(padding, y + S(3));
            y += S(26);
        }

        y += S(10);
        _excludedLabel.SetBounds(padding, y, innerWidth, S(18));
        y += S(24);
        int listHeight = S(96);
        _excludedList.SetBounds(padding, y, innerWidth, listHeight);
        y += listHeight + S(8);

        int addWidth = S(116);
        int removeWidth = S(88);
        _addFolderButton.SetBounds(padding, y, addWidth, S(34));
        _removeFolderButton.SetBounds(padding + addWidth + S(8), y, removeWidth, S(34));
        y += S(46);

        _openWithLabel.SetBounds(padding, y, innerWidth, S(18));
        y += S(22);
        _openWithStatus.SetBounds(padding, y, innerWidth, S(20));
        y += S(24);
        _openWithButton.SetBounds(padding, y, S(180), S(34));
        y += S(38);
        _openWithHint.SetBounds(padding, y, innerWidth, S(18));
        y += S(20);

        _errorLabel.Visible = _errorLabel.Text.Length > 0;
        _errorLabel.SetBounds(padding, y, innerWidth, S(20));
        y += S(28);

        int buttonWidth = S(104);
        _cancelButton.SetBounds(width - padding - buttonWidth, height - S(20) - S(34), buttonWidth, S(34));
        _saveButton.SetBounds(_cancelButton.Left - S(8) - buttonWidth, _cancelButton.Top, buttonWidth, S(34));
    }

    private void RefreshExcludedList()
    {
        _excludedList.BeginUpdate();
        try
        {
            _excludedList.Items.Clear();
            foreach (string folder in _excludedFolders)
            {
                _excludedList.Items.Add(folder);
            }
        }
        finally
        {
            _excludedList.EndUpdate();
        }

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _removeFolderButton.Enabled = _excludedList.SelectedIndex >= 0;
        _removeFolderButton.Invalidate();
    }

    private void UpdateOpenWithUi()
    {
        _openWithStatus.Text = _openWithRegistered
            ? "Ultimate Log Viewer is in the \"Open with\" list for .log files."
            : "Ultimate Log Viewer is not in the \"Open with\" list for .log files.";
        _openWithButton.Text = _openWithRegistered ? "Remove from Open with" : "Add to Open with";
        _openWithButton.Invalidate();
    }

    private void ApplyOpenWithChange()
    {
        bool target = !_openWithRegistered;
        try
        {
            if (target)
            {
                ShellIntegration.RegisterOpenWith();
            }
            else
            {
                ShellIntegration.UnregisterOpenWith();
            }

            if (ShellIntegration.IsOpenWithRegistered() != target)
            {
                throw new InvalidOperationException("Windows did not keep the entry.");
            }

            _openWithRegistered = target;
            _errorLabel.Text = string.Empty;
        }
        catch (Exception ex)
        {
            // Show the real state if the registry change failed.
            _openWithRegistered = ShellIntegration.IsOpenWithRegistered();
            _errorLabel.Text = "Could not change the Open with list: " + ex.Message;
        }

        UpdateOpenWithUi();
        LayoutContent();
    }

    private void AddFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose a folder to exclude from scans. Its subfolders are excluded too.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        string full = ScanScope.NormalizeFolder(dialog.SelectedPath);
        if (full.Length == 0)
        {
            return;
        }

        // A folder inside an excluded folder is already excluded. A new
        // parent folder replaces all excluded child folders.
        foreach (string existing in _excludedFolders)
        {
            if (full.StartsWith(existing + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        _excludedFolders.RemoveAll(folder =>
            string.Equals(folder, full, StringComparison.OrdinalIgnoreCase) ||
            folder.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase));
        _excludedFolders.Add(full);
        _excludedFolders.Sort(StringComparer.OrdinalIgnoreCase);
        RefreshExcludedList();
    }

    private void RemoveSelectedFolder()
    {
        int index = _excludedList.SelectedIndex;
        if (index < 0 || index >= _excludedFolders.Count)
        {
            return;
        }

        _excludedFolders.RemoveAt(index);
        RefreshExcludedList();
        if (_excludedList.Items.Count > 0)
        {
            _excludedList.SelectedIndex = Math.Min(index, _excludedList.Items.Count - 1);
        }
    }

    private void SaveOptions()
    {
        var drives = new List<string>();
        foreach ((string root, CheckBox box) in _drives)
        {
            if (box.Checked)
            {
                drives.Add(root);
            }
        }

        IncludedDrives = ScanScope.Create(drives, _excludedFolders).IncludedDrives;
        DialogResult = DialogResult.OK;
    }

}
