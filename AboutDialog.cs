using System.Diagnostics;
using System.Runtime.InteropServices;
using UltimateLogViewer.Controls;

namespace UltimateLogViewer;

internal sealed class AboutDialog : Form
{
    public const string AuthorName = "Klaus Perner";
    public const string DonationUrl = "https://paypal.me/klausminator";
    public const string RepositoryUrl = "https://github.com/leckminartor/ultimate-log-viewer";

    private readonly BrandMark _brandMark = new();
    private readonly Label _titleLabel = new();
    private readonly Label _authorLabel = new();
    private readonly Label _versionLabel = new();
    private readonly Panel _divider = new();
    private readonly Label _donationLabel = new();
    private readonly LinkLabel _donationLink = new();
    private readonly Label _repositoryLabel = new();
    private readonly LinkLabel _repositoryLink = new();
    private readonly FlatButton _closeButton = new();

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
        SetupRowLink(_repositoryLink, RepositoryUrl, "GitHub repository : " + RepositoryUrl);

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

    private int S(float pixels)
    {
        return (int)Math.Round(pixels * DeviceDpi / 96f);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDarkTitleBar();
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
        ClientSize = new Size(S(480), S(224));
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

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
