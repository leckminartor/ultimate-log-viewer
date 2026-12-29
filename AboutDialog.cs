using System.Diagnostics;
using UltimateLogViewer.Controls;
using UltimateLogViewer.Services;

namespace UltimateLogViewer;

internal sealed class AboutDialog : Form
{
    public const string AuthorName = "Klaus Perner";
    public const string DonationUrl = "https://paypal.me/klausminator";

    private readonly BrandMark _brandMark = new();
    private readonly Label _titleLabel = new();
    private readonly Label _authorLabel = new();
    private readonly Label _versionLabel = new();
    private readonly Panel _divider = new();
    private readonly Label _donationLabel = new();
    private readonly LinkLabel _donationLink = new();
    private readonly Label _repositoryLabel = new();
    private readonly LinkLabel _repositoryLink = new();
    private readonly Label _updateLabel = new();
    private readonly LinkLabel _updateActionLink = new();
    private readonly Label _updateStatusLabel = new();
    private readonly LinkLabel _releaseLink = new();
    private readonly FlatButton _closeButton = new();

    private CancellationTokenSource? _updateCts;
    private bool _checkingUpdates;

    public AboutDialog()
    {
        Text = "About Ultimate Log Viewer";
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

        _brandMark.BackColor = Theme.Canvas;
        _brandMark.AccessibleName = "Ultimate Log Viewer";

        _titleLabel.Text = "Ultimate Log Viewer";
        _titleLabel.Font = Theme.Ui(13f, FontStyle.Bold);
        _titleLabel.ForeColor = Theme.TextPrimary;
        _titleLabel.BackColor = Theme.Canvas;
        _titleLabel.TextAlign = ContentAlignment.MiddleLeft;
        _titleLabel.AutoSize = false;
        _titleLabel.AutoEllipsis = true;
        _titleLabel.UseMnemonic = false;
        _titleLabel.TabStop = false;

        _authorLabel.Text = "by " + AuthorName;
        _authorLabel.Font = Theme.Ui(9.75f);
        _authorLabel.ForeColor = Theme.TextSecondary;
        _authorLabel.BackColor = Theme.Canvas;
        _authorLabel.TextAlign = ContentAlignment.MiddleLeft;
        _authorLabel.AutoSize = false;
        _authorLabel.AutoEllipsis = true;
        _authorLabel.UseMnemonic = false;
        _authorLabel.TabStop = false;

        _versionLabel.Text = "Version " + GetAppVersion();
        _versionLabel.Font = Theme.Ui(9f);
        _versionLabel.ForeColor = Theme.TextMuted;
        _versionLabel.BackColor = Theme.Canvas;
        _versionLabel.TextAlign = ContentAlignment.MiddleRight;
        _versionLabel.AutoSize = false;
        _versionLabel.AutoEllipsis = true;
        _versionLabel.UseMnemonic = false;
        _versionLabel.TabStop = false;
        _versionLabel.AccessibleName = "Version " + GetAppVersion();

        _divider.BackColor = Theme.BorderSoft;

        _donationLabel.Text = "Donations :";
        SetupRowLabel(_donationLabel);
        SetupRowLink(_donationLink, DonationUrl, "Donations : " + DonationUrl);

        _repositoryLabel.Text = "GitHub :";
        SetupRowLabel(_repositoryLabel);
        SetupRowLink(_repositoryLink, UpdateChecker.RepositoryUrl, "GitHub repository : " + UpdateChecker.RepositoryUrl);

        _updateLabel.Text = "Updates :";
        SetupRowLabel(_updateLabel);
        SetupActionLink(_updateActionLink, "Check for updates", "Check for updates", CheckForUpdates);

        _updateStatusLabel.Font = Theme.Ui(9f);
        _updateStatusLabel.ForeColor = Theme.TextSecondary;
        _updateStatusLabel.BackColor = Theme.Canvas;
        _updateStatusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _updateStatusLabel.AutoSize = false;
        _updateStatusLabel.AutoEllipsis = true;
        _updateStatusLabel.UseMnemonic = false;
        _updateStatusLabel.TabStop = false;
        _updateStatusLabel.AccessibleName = "Update check result";

        SetupActionLink(_releaseLink, "Open the release page", "Open the release page", () =>
        {
            if (_releaseLink.Tag is string url)
            {
                OpenUrl(url);
            }
        });
        _releaseLink.Visible = false;

        _closeButton.Text = "Close";
        _closeButton.Accent = true;
        _closeButton.BackColor = Theme.Canvas;
        _closeButton.Click += (_, _) => Close();

        Controls.AddRange(new Control[]
        {
            _brandMark,
            _titleLabel,
            _authorLabel,
            _versionLabel,
            _divider,
            _donationLabel,
            _donationLink,
            _repositoryLabel,
            _repositoryLink,
            _updateLabel,
            _updateActionLink,
            _updateStatusLabel,
            _releaseLink,
            _closeButton,
        });
    }

    public static string GetAppVersion()
    {
        Version? version = typeof(AboutDialog).Assembly.GetName().Version;
        if (version == null)
        {
            return "0.0.0";
        }

        if (version.Revision == 0)
        {
            return version.Build >= 0 ? $"{version.Major}.{version.Minor}.{version.Build}" : $"{version.Major}.{version.Minor}";
        }

        return $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}";
    }

    private static void SetupRowLabel(Label label)
    {
        label.Font = Theme.Ui(9.75f);
        label.ForeColor = Theme.TextSecondary;
        label.BackColor = Theme.Canvas;
        label.TextAlign = ContentAlignment.MiddleLeft;
        label.AutoSize = false;
        label.UseMnemonic = false;
        label.TabStop = false;
    }

    private static void SetupRowLink(LinkLabel link, string url, string accessibleName)
    {
        link.Text = url;
        link.Font = Theme.Ui(9.75f);
        link.BackColor = Theme.Canvas;
        link.LinkColor = Theme.Accent;
        link.ActiveLinkColor = Theme.AccentLight;
        link.VisitedLinkColor = Theme.Accent;
        link.DisabledLinkColor = Theme.TextMuted;
        link.LinkBehavior = LinkBehavior.HoverUnderline;
        link.TextAlign = ContentAlignment.MiddleLeft;
        link.AutoSize = false;
        link.UseMnemonic = false;
        link.TabStop = true;
        link.AccessibleName = accessibleName;
        link.LinkClicked += (_, _) => OpenUrl(url);
        link.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Space)
            {
                OpenUrl(url);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
    }

    private static void SetupActionLink(LinkLabel link, string text, string accessibleName, Action onClick)
    {
        link.Text = text;
        link.Font = Theme.Ui(9.75f);
        link.BackColor = Theme.Canvas;
        link.LinkColor = Theme.Accent;
        link.ActiveLinkColor = Theme.AccentLight;
        link.VisitedLinkColor = Theme.Accent;
        link.DisabledLinkColor = Theme.TextMuted;
        link.LinkBehavior = LinkBehavior.HoverUnderline;
        link.TextAlign = ContentAlignment.MiddleLeft;
        link.AutoSize = false;
        link.UseMnemonic = false;
        link.TabStop = true;
        link.AccessibleName = accessibleName;
        link.LinkClicked += (_, _) => onClick();
        link.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Space)
            {
                onClick();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
    }

    private async void CheckForUpdates()
    {
        if (_checkingUpdates)
        {
            return;
        }

        _checkingUpdates = true;
        _updateActionLink.Enabled = false;
        _updateActionLink.LinkColor = Theme.TextMuted;
        _releaseLink.Visible = false;
        _updateStatusLabel.Text = "Checking for updates…";
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        try
        {
            UpdateCheckResult result = await UpdateChecker.CheckAsync(GetAppVersion(), _updateCts.Token);
            if (IsDisposed)
            {
                return;
            }

            if (result.UpdateAvailable)
            {
                _updateStatusLabel.Text = $"Version {result.LatestVersion} is available. You have {result.CurrentVersion}.";
                _releaseLink.Tag = result.ReleaseUrl;
                _releaseLink.Visible = true;
                LayoutContent();
            }
            else
            {
                _updateStatusLabel.Text = $"You have the latest version ({result.CurrentVersion}).";
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                _updateStatusLabel.Text = "The update check took too long. Try again later.";
            }
        }
        catch
        {
            if (!IsDisposed)
            {
                _updateStatusLabel.Text = "Could not check for updates. Check your internet connection.";
            }
        }
        finally
        {
            _checkingUpdates = false;
            if (!IsDisposed)
            {
                _updateActionLink.Enabled = true;
                _updateActionLink.LinkColor = Theme.Accent;
                _updateActionLink.Text = "Check again";
                _updateActionLink.Invalidate();
            }
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = null;
        base.OnFormClosed(e);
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
        ClientSize = new Size(S(480), S(312));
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
            Close();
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
        _brandMark.SetBounds(padding, padding, S(40), S(40));
        int textLeft = padding + S(40) + S(16);
        int versionWidth = S(116);
        int versionLeft = width - padding - versionWidth;
        int textWidth = Math.Max(S(60), versionLeft - S(8) - textLeft);
        _titleLabel.SetBounds(textLeft, S(19), textWidth, S(28));
        int authorWidth = Math.Max(S(60), versionLeft - S(8) - (textLeft + 1));
        _authorLabel.SetBounds(textLeft + 1, S(47), authorWidth, S(22));
        _versionLabel.SetBounds(versionLeft, S(47), versionWidth, S(22));

        _divider.SetBounds(padding, S(88), Math.Max(S(40), width - padding * 2), 1);

        int rowHeight = S(24);
        int linkLeft = padding + S(84) + S(4);
        int linkWidth = Math.Max(S(80), width - linkLeft - padding);

        int donationTop = S(102);
        _donationLabel.SetBounds(padding, donationTop, S(84), rowHeight);
        _donationLink.SetBounds(linkLeft, donationTop, linkWidth, rowHeight);

        int repositoryTop = S(130);
        _repositoryLabel.SetBounds(padding, repositoryTop, S(84), rowHeight);
        _repositoryLink.SetBounds(linkLeft, repositoryTop, linkWidth, rowHeight);

        int updateTop = S(164);
        _updateLabel.SetBounds(padding, updateTop, S(84), rowHeight);
        _updateActionLink.SetBounds(linkLeft, updateTop, linkWidth, rowHeight);

        int statusTop = S(194);
        _updateStatusLabel.SetBounds(padding, statusTop, Math.Max(S(80), width - padding * 2), S(20));

        int releaseTop = S(220);
        _releaseLink.SetBounds(padding, releaseTop, Math.Max(S(80), width - padding * 2), S(22));

        _closeButton.SetBounds(width - padding - S(110), height - S(20) - S(38), S(110), S(38));
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // If the browser cannot start, the address stays visible to copy.
        }
    }

}
