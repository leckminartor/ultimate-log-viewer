using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace UltimateLogViewer;

internal static class Theme
{
    public static readonly Color Canvas = Color.FromArgb(11, 16, 22);
    public static readonly Color Sidebar = Color.FromArgb(15, 22, 30);
    public static readonly Color Surface = Color.FromArgb(19, 28, 38);
    public static readonly Color SurfaceRaised = Color.FromArgb(25, 37, 49);
    public static readonly Color Border = Color.FromArgb(35, 50, 66);
    public static readonly Color BorderSoft = Color.FromArgb(26, 39, 52);
    public static readonly Color TextPrimary = Color.FromArgb(230, 237, 243);
    public static readonly Color TextSecondary = Color.FromArgb(159, 176, 195);
    public static readonly Color TextMuted = Color.FromArgb(111, 130, 150);
    public static readonly Color Accent = Color.FromArgb(56, 189, 248);
    public static readonly Color AccentLight = Color.FromArgb(125, 211, 252);
    public static readonly Color AccentDeep = Color.FromArgb(14, 165, 233);
    public static readonly Color AccentDim = Color.FromArgb(18, 45, 61);
    public static readonly Color Success = Color.FromArgb(52, 211, 153);
    public static readonly Color Warning = Color.FromArgb(251, 191, 36);
    public static readonly Color Danger = Color.FromArgb(248, 113, 113);
    public static readonly Color Selection = Color.FromArgb(20, 43, 59);
    public static readonly Color RowHover = Color.FromArgb(19, 29, 40);
    public static readonly Color LogBackground = Color.FromArgb(8, 12, 17);
    public static readonly Color LogText = Color.FromArgb(213, 224, 235);

    private static readonly string UiFamily = PickFamily("Segoe UI Variable Text", "Segoe UI", "Tahoma");
    private static readonly string MonoFamily = PickFamily("Cascadia Mono", "Consolas", "Courier New");

    public static Font Ui(float size, FontStyle style = FontStyle.Regular)
    {
        return new Font(UiFamily, size, style, GraphicsUnit.Point);
    }

    public static Font Mono(float size)
    {
        return new Font(MonoFamily, size, FontStyle.Regular, GraphicsUnit.Point);
    }

    public static void ApplyDarkTitleBar(IntPtr handle)
    {
        try
        {
            int enabled = 1;
            if (DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
            }

            int captionColor = 0x0016100B; // COLORREF for the header color #0B1016
            DwmSetWindowAttribute(handle, 35, ref captionColor, sizeof(int));
            int captionText = 0x00F3EDE6; // COLORREF for #E6EDF3
            DwmSetWindowAttribute(handle, 36, ref captionText, sizeof(int));
        }
        catch
        {
            // Older Windows versions keep the standard title bar.
        }
    }

    public static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return path;
        }

        float diameter = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        if (diameter <= 0.5f)
        {
            path.AddRectangle(rect);
            return path;
        }

        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static string PickFamily(params string[] names)
    {
        try
        {
            var installed = new HashSet<string>(
                FontFamily.Families.Select(f => f.Name),
                StringComparer.OrdinalIgnoreCase);

            foreach (string name in names)
            {
                if (installed.Contains(name))
                {
                    return name;
                }
            }
        }
        catch
        {
            // Fall through to the generic family.
        }

        return FontFamily.GenericSansSerif.Name;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
