using System.Drawing.Drawing2D;
using System.Globalization;

namespace UltimateLogViewer.Controls;

internal abstract class BufferedControl : Control
{
    protected BufferedControl()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        TabStop = false;
    }

    protected int S(float pixels)
    {
        return (int)Math.Round(pixels * DeviceDpi / 96f);
    }

    protected float SF(float pixels)
    {
        return pixels * DeviceDpi / 96f;
    }
}

internal sealed class BrandMark : BufferedControl
{
    public BrandMark()
    {
        AccessibleRole = AccessibleRole.Graphic;
        AccessibleName = "Ultimate Log Viewer";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float size = Math.Min(Width, Height) - 1f;
        var rect = new RectangleF(0.5f, 0.5f, size, size);
        using GraphicsPath path = Theme.RoundedRect(rect, size * 0.27f);
        using var fill = new LinearGradientBrush(rect, Theme.AccentLight, Theme.AccentDeep, 45f);
        g.FillPath(fill, path);

        using var linePen = new Pen(Color.FromArgb(5, 31, 46), SF(3.1f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };

        float x = SF(9);
        g.DrawLine(linePen, x, SF(12.2f), x + SF(16), SF(12.2f));
        g.DrawLine(linePen, x, SF(19), x + SF(11.5f), SF(19));
        g.DrawLine(linePen, x, SF(25.8f), x + SF(14), SF(25.8f));

        using var dot = new SolidBrush(Color.FromArgb(5, 31, 46));
        g.FillEllipse(dot, x + SF(19.5f), SF(23.2f), SF(5.2f), SF(5.2f));
    }
}

internal enum ButtonIcon
{
    None,
    Refresh,
    Stop,
}

internal sealed class FlatButton : BufferedControl
{
    private bool _hover;
    private bool _pressed;
    private bool _accent = true;
    private ButtonIcon _icon = ButtonIcon.None;

    public FlatButton()
    {
        SetStyle(ControlStyles.Selectable, true);
        // The button calls PerformClick itself in OnMouseUp. Without this,
        // the base Control class raises a second Click for the same mouse
        // click, so a Click handler runs twice.
        SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
        Font = Theme.Ui(9.5f, FontStyle.Bold);
        Size = new Size(150, 40);
    }

    public void PerformClick()
    {
        if (Enabled)
        {
            OnClick(EventArgs.Empty);
        }
    }

    protected override AccessibleObject CreateAccessibilityInstance()
    {
        return new FlatButtonAccessibleObject(this);
    }

    public bool Accent
    {
        get => _accent;
        set
        {
            if (_accent == value)
            {
                return;
            }

            _accent = value;
            Invalidate();
        }
    }

    public ButtonIcon Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
            {
                return;
            }

            _icon = value;
            Invalidate();
        }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        AccessibleName = Text;
        Invalidate();
        base.OnTextChanged(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Enabled)
        {
            _pressed = true;
            Focus();
            Invalidate();
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _pressed)
        {
            _pressed = false;
            Invalidate();
            if (ClientRectangle.Contains(e.Location))
            {
                PerformClick();
            }
        }

        base.OnMouseUp(e);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && e.KeyCode is Keys.Enter or Keys.Space)
        {
            _pressed = true;
            Invalidate();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (Enabled && _pressed && e.KeyCode is Keys.Enter or Keys.Space)
        {
            _pressed = false;
            Invalidate();
            e.Handled = true;
            PerformClick();
        }

        base.OnKeyUp(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Canvas);

        Color background;
        Color foreground;
        Color border;

        if (_accent)
        {
            if (!Enabled)
            {
                background = Theme.SurfaceRaised;
                foreground = Theme.TextMuted;
                border = Theme.Border;
            }
            else if (_pressed)
            {
                background = Color.FromArgb(2, 132, 199);
                foreground = Color.White;
                border = background;
            }
            else if (_hover)
            {
                background = Theme.AccentLight;
                foreground = Color.FromArgb(4, 22, 33);
                border = background;
            }
            else
            {
                background = Theme.Accent;
                foreground = Color.FromArgb(4, 22, 33);
                border = Theme.Accent;
            }
        }
        else
        {
            background = _pressed ? Theme.Canvas : _hover ? Theme.SurfaceRaised : Theme.Surface;
            foreground = Enabled ? Theme.TextPrimary : Theme.TextMuted;
            border = _hover || _pressed ? Theme.Accent : Theme.Border;
        }

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using GraphicsPath path = Theme.RoundedRect(rect, SF(9));
        using var fill = new SolidBrush(background);
        g.FillPath(fill, path);
        using var borderPen = new Pen(border, 1f);
        g.DrawPath(borderPen, path);

        if (Focused && ShowFocusCues)
        {
            var focusRect = new RectangleF(3.5f, 3.5f, Width - 7f, Height - 7f);
            using GraphicsPath focusPath = Theme.RoundedRect(focusRect, SF(6));
            using var focusPen = new Pen(Color.FromArgb(150, foreground), 1f) { DashStyle = DashStyle.Dot };
            g.DrawPath(focusPen, focusPath);
        }

        Size textSize = TextRenderer.MeasureText(
            Text,
            Font,
            Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        float iconSize = _icon == ButtonIcon.None ? 0f : SF(16);
        float gap = _icon == ButtonIcon.None ? 0f : SF(8);
        float totalWidth = iconSize + gap + textSize.Width;
        float startX = (Width - totalWidth) / 2f;
        float centerY = Height / 2f;

        if (_icon != ButtonIcon.None)
        {
            DrawIcon(g, new RectangleF(startX, centerY - iconSize / 2f, iconSize, iconSize), foreground);
        }

        var textRect = new Rectangle(
            (int)Math.Round(startX + iconSize + gap),
            0,
            textSize.Width + 2,
            Height);
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            textRect,
            foreground,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    private void DrawIcon(Graphics g, RectangleF box, Color color)
    {
        float cx = box.X + box.Width / 2f;
        float cy = box.Y + box.Height / 2f;

        if (_icon == ButtonIcon.Stop)
        {
            float side = box.Width * 0.58f;
            using GraphicsPath square = Theme.RoundedRect(
                new RectangleF(cx - side / 2f, cy - side / 2f, side, side),
                side * 0.22f);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, square);
            return;
        }

        float radius = box.Width * 0.31f;
        using var pen = new Pen(color, SF(1.9f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        g.DrawArc(pen, cx - radius, cy - radius, radius * 2f, radius * 2f, -45f, 295f);

        float endAngle = (-45f + 295f) * MathF.PI / 180f;
        float px = cx + radius * MathF.Cos(endAngle);
        float py = cy + radius * MathF.Sin(endAngle);
        float tx = -MathF.Sin(endAngle);
        float ty = MathF.Cos(endAngle);
        float length = box.Width * 0.32f;
        float nx = -ty;
        float ny = tx;

        PointF tip = new(px + tx * length * 0.6f, py + ty * length * 0.6f);
        PointF baseCenter = new(px - tx * length * 0.45f, py - ty * length * 0.45f);
        PointF b1 = new(baseCenter.X + nx * length * 0.62f, baseCenter.Y + ny * length * 0.62f);
        PointF b2 = new(baseCenter.X - nx * length * 0.62f, baseCenter.Y - ny * length * 0.62f);

        using var arrow = new SolidBrush(color);
        g.FillPolygon(arrow, new[] { tip, b1, b2 });
    }

    private sealed class FlatButtonAccessibleObject : Control.ControlAccessibleObject
    {
        private readonly FlatButton _owner;

        public FlatButtonAccessibleObject(FlatButton owner)
            : base(owner)
        {
            _owner = owner;
        }

        public override string? DefaultAction => "Press";

        public override void DoDefaultAction()
        {
            _owner.PerformClick();
        }
    }
}

internal sealed class ToggleSwitch : BufferedControl
{
    private bool _checked;
    private bool _hover;
    private bool _pressed;
    private int _trackWidth;
    private int _trackHeight;
    private int _gap;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.CheckButton;
        Font = Theme.Ui(8.75f, FontStyle.Bold);
        RefreshMetrics();
    }

    public event EventHandler? CheckedChanged;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value)
            {
                return;
            }

            _checked = value;
            AccessibleDescription = value ? "On" : "Off";
            Invalidate();
        }
    }

    public void SetCheckedSilently(bool value)
    {
        if (_checked == value)
        {
            return;
        }

        _checked = value;
        AccessibleDescription = value ? "On" : "Off";
        Invalidate();
    }

    public void Toggle()
    {
        if (!Enabled)
        {
            return;
        }

        Checked = !Checked;
        CheckedChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RefreshMetrics()
    {
        _trackWidth = S(32);
        _trackHeight = S(18);
        _gap = S(9);
        Size textSize = TextRenderer.MeasureText(
            Text ?? string.Empty,
            Font,
            Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        Width = _trackWidth + _gap + textSize.Width + S(6);
        Height = S(34);
        Invalidate();
    }

    protected override AccessibleObject CreateAccessibilityInstance()
    {
        return new ToggleAccessibleObject(this);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        AccessibleName = Text;
        RefreshMetrics();
        base.OnTextChanged(e);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        RefreshMetrics();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Enabled)
        {
            _pressed = true;
            Focus();
            Invalidate();
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && _pressed)
        {
            _pressed = false;
            Invalidate();
            if (ClientRectangle.Contains(e.Location))
            {
                Toggle();
            }
        }

        base.OnMouseUp(e);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && e.KeyCode is Keys.Enter or Keys.Space)
        {
            _pressed = true;
            Invalidate();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (Enabled && _pressed && e.KeyCode is Keys.Enter or Keys.Space)
        {
            _pressed = false;
            Invalidate();
            e.Handled = true;
            Toggle();
        }

        base.OnKeyUp(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Canvas);

        float top = (Height - _trackHeight) / 2f;
        var track = new RectangleF(0.5f, top + 0.5f, _trackWidth - 1f, _trackHeight - 1f);
        using GraphicsPath path = Theme.RoundedRect(track, track.Height / 2f);

        Color trackFill;
        Color trackBorder;
        if (_checked)
        {
            trackFill = _pressed ? Color.FromArgb(2, 132, 199) : _hover ? Theme.AccentLight : Theme.Accent;
            trackBorder = trackFill;
        }
        else
        {
            trackFill = _pressed ? Theme.Canvas : _hover ? Theme.SurfaceRaised : Theme.Surface;
            trackBorder = _hover || _pressed ? Theme.Accent : Theme.Border;
        }

        using (var fill = new SolidBrush(trackFill))
        {
            g.FillPath(fill, path);
        }

        using (var borderPen = new Pen(trackBorder, 1f))
        {
            g.DrawPath(borderPen, path);
        }

        float knob = _trackHeight - SF(6f);
        float knobX = _checked ? _trackWidth - SF(3f) - knob - 1f : SF(3f);
        float knobY = (Height - knob) / 2f;
        using (var knobBrush = new SolidBrush(_checked ? Color.FromArgb(4, 22, 33) : Theme.TextMuted))
        {
            g.FillEllipse(knobBrush, knobX, knobY, knob, knob);
        }

        var textRect = new Rectangle(
            _trackWidth + _gap,
            0,
            Math.Max(0, Width - _trackWidth - _gap),
            Height);
        Color textColor = !Enabled
            ? Theme.TextMuted
            : _checked || _hover || _pressed ? Theme.TextPrimary : Theme.TextSecondary;
        TextRenderer.DrawText(
            g,
            Text ?? string.Empty,
            Font,
            textRect,
            textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        if (Focused && ShowFocusCues)
        {
            var focusRect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using GraphicsPath focusPath = Theme.RoundedRect(focusRect, SF(7));
            using var focusPen = new Pen(Color.FromArgb(150, Theme.TextSecondary), 1f) { DashStyle = DashStyle.Dot };
            g.DrawPath(focusPen, focusPath);
        }
    }

    private sealed class ToggleAccessibleObject : ControlAccessibleObject
    {
        private readonly ToggleSwitch _owner;

        public ToggleAccessibleObject(ToggleSwitch owner)
            : base(owner)
        {
            _owner = owner;
        }

        public override string? DefaultAction => "Toggle";

        public override AccessibleStates State
        {
            get
            {
                AccessibleStates state = base.State;
                if (_owner.Checked)
                {
                    state |= AccessibleStates.Checked;
                }

                return state;
            }
        }

        public override void DoDefaultAction()
        {
            _owner.Toggle();
        }
    }
}

internal sealed class SearchBox : BufferedControl
{
    private readonly TextBox _textBox = new();
    private Rectangle _clearRect;
    private bool _hoverClear;

    public SearchBox()
    {
        BackColor = Theme.Sidebar;

        _textBox.BorderStyle = BorderStyle.None;
        _textBox.BackColor = Theme.Surface;
        _textBox.ForeColor = Theme.TextPrimary;
        _textBox.PlaceholderText = "Filter by name or folder…";
        _textBox.AccessibleName = "Filter log files";
        _textBox.TextChanged += (_, _) =>
        {
            if (!_hoverClear)
            {
                Cursor = Cursors.Default;
            }

            Invalidate();
            QueryChanged?.Invoke(this, EventArgs.Empty);
        };
        _textBox.GotFocus += (_, _) => Invalidate();
        _textBox.LostFocus += (_, _) =>
        {
            _hoverClear = false;
            Invalidate();
        };
        _textBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                if (e.Shift)
                {
                    SearchPreviousRequested?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    SearchNextRequested?.Invoke(this, EventArgs.Empty);
                }

                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape && _textBox.TextLength > 0)
            {
                _textBox.Clear();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        Controls.Add(_textBox);
    }

    public event EventHandler? QueryChanged;
    public event EventHandler? SearchNextRequested;
    public event EventHandler? SearchPreviousRequested;

    public string Query => _textBox.Text;

    public void SetPlaceholder(string placeholder, string accessibleName)
    {
        _textBox.PlaceholderText = placeholder;
        _textBox.AccessibleName = accessibleName;
    }

    public void Clear()
    {
        _textBox.Clear();
        _textBox.Focus();
    }

    public void FocusInput()
    {
        _textBox.Focus();
    }

    public void SelectAllInput()
    {
        _textBox.Focus();
        _textBox.SelectAll();
    }

    public void RefreshMetrics()
    {
        LayoutChildren();
        Invalidate();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        _textBox.Font = Font;
        base.OnFontChanged(e);
        LayoutChildren();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        LayoutChildren();
    }

    private void LayoutChildren()
    {
        int left = S(36);
        int right = S(36);
        int height = _textBox.PreferredHeight;
        _textBox.SetBounds(left, Math.Max(2, (Height - height) / 2), Math.Max(10, Width - left - right), height);
        _clearRect = new Rectangle(Width - S(32), 0, S(32), Height);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool hover = _textBox.TextLength > 0 && _clearRect.Contains(e.Location);
        if (hover != _hoverClear)
        {
            _hoverClear = hover;
            Cursor = hover ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (_hoverClear)
        {
            _hoverClear = false;
            Cursor = Cursors.Default;
            Invalidate();
        }

        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (_textBox.TextLength > 0 && _clearRect.Contains(e.Location))
            {
                Clear();
            }
            else
            {
                _textBox.Focus();
            }
        }

        base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using GraphicsPath path = Theme.RoundedRect(rect, SF(9));
        using var fill = new SolidBrush(Theme.Surface);
        g.FillPath(fill, path);
        bool focused = _textBox.Focused;
        using var borderPen = new Pen(focused ? Theme.Accent : Theme.Border, focused ? SF(1.25f) : 1f);
        g.DrawPath(borderPen, path);

        Color iconColor = focused ? Theme.Accent : Theme.TextMuted;
        using var iconPen = new Pen(iconColor, SF(1.65f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        float radius = SF(4.9f);
        float cx = SF(17f);
        float cy = Height / 2f - SF(0.8f);
        g.DrawEllipse(iconPen, cx - radius, cy - radius, radius * 2f, radius * 2f);
        g.DrawLine(iconPen, cx + radius * 0.72f, cy + radius * 0.72f, cx + radius * 1.5f, cy + radius * 1.5f);

        if (_textBox.TextLength > 0)
        {
            float bx = _clearRect.X + _clearRect.Width / 2f;
            float by = Height / 2f;
            float br = SF(8f);
            using var circle = new SolidBrush(_hoverClear ? Theme.SurfaceRaised : Color.FromArgb(32, 46, 61));
            g.FillEllipse(circle, bx - br, by - br, br * 2f, br * 2f);

            using var xPen = new Pen(_hoverClear ? Theme.TextPrimary : Theme.TextMuted, SF(1.5f))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };
            float xr = SF(3.2f);
            g.DrawLine(xPen, bx - xr, by - xr, bx + xr, by + xr);
            g.DrawLine(xPen, bx + xr, by - xr, bx - xr, by + xr);
        }
    }
}

internal sealed class PillBadge : BufferedControl
{
    private bool _showDot = true;
    private Color _dotColor = Theme.TextMuted;
    private Color _textColor = Theme.TextSecondary;
    private Color _fillColor = Theme.SurfaceRaised;
    private Color _borderColor = Theme.BorderSoft;

    public PillBadge()
    {
        Font = Theme.Ui(8.25f, FontStyle.Bold);
        AccessibleRole = AccessibleRole.StaticText;
        Height = S(26);
    }

    public void SetBadge(string text, bool showDot, Color dotColor, Color textColor, Color fillColor, Color borderColor)
    {
        _showDot = showDot;
        _dotColor = dotColor;
        _textColor = textColor;
        _fillColor = fillColor;
        _borderColor = borderColor;
        if (Text != text)
        {
            Text = text;
        }
        else
        {
            UpdateMetrics();
            Invalidate();
        }
    }

    public void RefreshMetrics()
    {
        UpdateMetrics();
        Invalidate();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        AccessibleName = Text;
        UpdateMetrics();
        base.OnTextChanged(e);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateMetrics();
    }

    private void UpdateMetrics()
    {
        Size textSize = TextRenderer.MeasureText(
            Text ?? string.Empty,
            Font,
            Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        int dotWidth = _showDot ? S(7) + S(6) : 0;
        Width = S(11) + dotWidth + textSize.Width + S(11);
        Height = S(26);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using GraphicsPath path = Theme.RoundedRect(rect, Height / 2f);
        using var fill = new SolidBrush(_fillColor);
        g.FillPath(fill, path);
        using var borderPen = new Pen(_borderColor, 1f);
        g.DrawPath(borderPen, path);

        float x = S(11);
        if (_showDot)
        {
            float radius = SF(3.2f);
            float dotX = x + radius;
            float dotY = Height / 2f;
            using var dot = new SolidBrush(_dotColor);
            g.FillEllipse(dot, dotX - radius, dotY - radius, radius * 2f, radius * 2f);
            x += S(7) + S(6);
        }

        var textRect = new Rectangle((int)Math.Round(x), 0, Math.Max(0, Width - (int)Math.Round(x) - S(8)), Height);
        TextRenderer.DrawText(
            g,
            Text ?? string.Empty,
            Font,
            textRect,
            _textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}

internal enum EmptyIcon
{
    LogFile,
    Search,
}

internal sealed class EmptyState : BufferedControl
{
    private string _title = string.Empty;
    private string _description = string.Empty;
    private EmptyIcon _icon = EmptyIcon.LogFile;
    private bool _large;
    private bool _mutedIcon;

    public EmptyState()
    {
        AccessibleRole = AccessibleRole.StaticText;
    }

    public bool Large
    {
        get => _large;
        set
        {
            if (_large != value)
            {
                _large = value;
                Invalidate();
            }
        }
    }

    public bool MutedIcon
    {
        get => _mutedIcon;
        set
        {
            if (_mutedIcon != value)
            {
                _mutedIcon = value;
                Invalidate();
            }
        }
    }

    public void SetContent(string title, string description, EmptyIcon icon, bool mutedIcon = false)
    {
        if (_title == title && _description == description && _icon == icon && _mutedIcon == mutedIcon)
        {
            return;
        }

        _title = title;
        _description = description;
        _icon = icon;
        _mutedIcon = mutedIcon;
        AccessibleName = title;
        AccessibleDescription = description;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(BackColor);

        int sidePadding = S(_large ? 28 : 22);
        int maxTextWidth = Math.Max(S(80), Math.Min(Width - sidePadding * 2, S(_large ? 420 : 320)));
        Font titleFont = Theme.Ui(_large ? 15f : 11f, FontStyle.Bold);
        Font descriptionFont = Theme.Ui(_large ? 10f : 8.75f);

        var titleFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        var descFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

        Size titleSize = TextRenderer.MeasureText(g, _title, titleFont, new Size(maxTextWidth, int.MaxValue), titleFlags);
        Size descSize = TextRenderer.MeasureText(g, _description, descriptionFont, new Size(maxTextWidth, int.MaxValue), descFlags);

        int iconHeight = S(_large ? 116 : 62);
        int iconGap = S(_large ? 24 : 12);
        int titleDescGap = S(_large ? 9 : 6);
        int totalHeight = iconHeight + iconGap + titleSize.Height + titleDescGap + descSize.Height;
        int top = Math.Max(S(12), (Height - totalHeight) / 2 - S(_large ? 10 : 12));

        var iconBox = new Rectangle(Width / 2 - S(_large ? 62 : 34), top, S(_large ? 124 : 68), iconHeight);
        DrawIllustration(g, iconBox, _large);

        int titleTop = top + iconHeight + iconGap;
        TextRenderer.DrawText(
            g,
            _title,
            titleFont,
            new Rectangle((Width - maxTextWidth) / 2, titleTop, maxTextWidth, titleSize.Height + S(2)),
            _large || !_mutedIcon ? Theme.TextPrimary : Theme.TextSecondary,
            titleFlags);

        int descTop = titleTop + titleSize.Height + titleDescGap;
        TextRenderer.DrawText(
            g,
            _description,
            descriptionFont,
            new Rectangle((Width - maxTextWidth) / 2, descTop, maxTextWidth, descSize.Height + S(4)),
            _large ? Theme.TextSecondary : Theme.TextMuted,
            descFlags);

        titleFont.Dispose();
        descriptionFont.Dispose();
    }

    private void DrawIllustration(Graphics g, Rectangle box, bool large)
    {
        Color accent = _mutedIcon ? Theme.TextMuted : Theme.Accent;

        if (large)
        {
            float haloSize = SF(122);
            float hx = box.X + box.Width / 2f - haloSize / 2f;
            float hy = box.Y + box.Height / 2f - haloSize / 2f;
            using var halo = new SolidBrush(Color.FromArgb(16, 36, 50));
            g.FillEllipse(halo, hx, hy, haloSize, haloSize);
            using var haloPen = new Pen(Color.FromArgb(27, 54, 72), 1.2f);
            g.DrawEllipse(haloPen, hx, hy, haloSize, haloSize);
        }

        float sheetW = SF(large ? 60 : 40);
        float sheetH = SF(large ? 76 : 50);
        float sheetX = box.X + box.Width / 2f - sheetW / 2f;
        float sheetY = box.Y + (large ? SF(8) : SF(6));
        float fold = sheetW * 0.27f;

        var sheet = new GraphicsPath();
        sheet.AddLines(new[]
        {
            new PointF(sheetX, sheetY),
            new PointF(sheetX + sheetW - fold, sheetY),
            new PointF(sheetX + sheetW, sheetY + fold),
            new PointF(sheetX + sheetW, sheetY + sheetH),
            new PointF(sheetX, sheetY + sheetH),
        });
        sheet.CloseFigure();

        using (sheet)
        {
            using var sheetFill = new SolidBrush(large ? Theme.SurfaceRaised : Theme.Surface);
            g.FillPath(sheetFill, sheet);
            using var sheetPen = new Pen(large ? Theme.Border : Theme.Border, 1.4f) { LineJoin = LineJoin.Round };
            g.DrawPath(sheetPen, sheet);
        }

        var foldPoints = new[]
        {
            new PointF(sheetX + sheetW - fold, sheetY),
            new PointF(sheetX + sheetW - fold, sheetY + fold),
            new PointF(sheetX + sheetW, sheetY + fold),
        };
        using (var foldFill = new SolidBrush(large ? Theme.Border : Theme.BorderSoft))
        {
            g.FillPolygon(foldFill, foldPoints);
        }

        using (var foldPen = new Pen(Theme.Border, 1.2f) { LineJoin = LineJoin.Round })
        {
            g.DrawLines(foldPen, foldPoints);
        }

        float lineX = sheetX + sheetW * 0.2f;
        float thick = SF(large ? 3.2f : 2.2f);
        float gap = sheetH * 0.155f;
        float startY = sheetY + sheetH * 0.42f;

        using (var accentPen = new Pen(accent, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(accentPen, lineX, startY, lineX + sheetW * 0.44f, startY);
        }

        using (var mutedPen = new Pen(large ? Theme.TextMuted : Color.FromArgb(85, 100, 116), thick) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(mutedPen, lineX, startY + gap, lineX + sheetW * 0.58f, startY + gap);
            g.DrawLine(mutedPen, lineX, startY + gap * 2f, lineX + sheetW * 0.34f, startY + gap * 2f);
        }

        if (_icon == EmptyIcon.Search)
        {
            float radius = SF(large ? 15 : 10);
            float cx = sheetX + sheetW + (large ? SF(2) : SF(1));
            float cy = sheetY + sheetH - (large ? SF(10) : SF(7));
            using var lensFill = new SolidBrush(Theme.Canvas);
            g.FillEllipse(lensFill, cx - radius, cy - radius, radius * 2f, radius * 2f);
            using var lensPen = new Pen(accent, SF(large ? 4.2f : 3f));
            g.DrawEllipse(lensPen, cx - radius, cy - radius, radius * 2f, radius * 2f);
            using var handlePen = new Pen(accent, SF(large ? 4.2f : 3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float offset = radius * 0.72f;
            g.DrawLine(handlePen, cx + offset, cy + offset, cx + offset + radius * 0.78f, cy + offset + radius * 0.78f);
        }
        else if (large)
        {
            float badge = SF(24);
            float bx = sheetX + sheetW - badge * 0.62f;
            float by = sheetY + sheetH - badge * 0.62f;
            using var badgeFill = new SolidBrush(Color.FromArgb(15, 44, 36));
            g.FillEllipse(badgeFill, bx, by, badge, badge);
            using var badgePen = new Pen(Color.FromArgb(25, 75, 60), 1.2f);
            g.DrawEllipse(badgePen, bx, by, badge, badge);
            float dot = SF(7);
            using var dotFill = new SolidBrush(Theme.Success);
            g.FillEllipse(dotFill, bx + badge / 2f - dot / 2f, by + badge / 2f - dot / 2f, dot, dot);
        }
    }
}

internal sealed class PulseBar : BufferedControl
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 20 };
    private bool _active;
    private float _phase = -0.25f;

    public PulseBar()
    {
        BackColor = Theme.Sidebar;
        _timer.Tick += (_, _) =>
        {
            _phase += 0.018f;
            if (_phase > 1.25f)
            {
                _phase = -0.25f;
            }

            Invalidate();
        };
    }

    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value)
            {
                return;
            }

            _active = value;
            _phase = -0.25f;
            if (value)
            {
                _timer.Start();
            }
            else
            {
                _timer.Stop();
            }

            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        int height = Math.Max(2, S(2));
        int y = (Height - height) / 2;
        using (var track = new SolidBrush(Theme.BorderSoft))
        {
            g.FillRectangle(track, 0, y, Width, height);
        }

        if (!_active || Width <= 0)
        {
            return;
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        float width = Math.Max(SF(90), Width * 0.3f);
        float x = _phase * (Width + width) - width;
        var gradientRect = new RectangleF(x, y, width, Math.Max(1, height));
        using var brush = new LinearGradientBrush(gradientRect, Theme.Accent, Theme.Accent, 0f);
        brush.InterpolationColors = new ColorBlend
        {
            Colors = new[] { Color.FromArgb(0, Theme.Accent), Theme.Accent, Color.FromArgb(0, Theme.Accent) },
            Positions = new[] { 0f, 0.5f, 1f },
        };
        g.FillRectangle(brush, gradientRect);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
        }

        base.Dispose(disposing);
    }
}

internal sealed class LogSurface : Panel
{
    public LogSurface()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        BackColor = Theme.Canvas;
    }

    private int S(float pixels)
    {
        return (int)Math.Round(pixels * DeviceDpi / 96f);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using GraphicsPath path = Theme.RoundedRect(rect, S(12));
        using var fill = new SolidBrush(Theme.LogBackground);
        g.FillPath(fill, path);
        using var borderPen = new Pen(Theme.Border, 1f);
        g.DrawPath(borderPen, path);
    }
}

internal sealed class MessageBanner : BufferedControl
{
    private string _message = string.Empty;
    private bool _isError;

    public MessageBanner()
    {
        Font = Theme.Ui(9f);
        AccessibleRole = AccessibleRole.StaticText;
        Visible = false;
    }

    public string Message => _message;

    public void ShowMessage(string message, bool isError)
    {
        _message = message;
        _isError = isError;
        AccessibleName = message;
        Text = message;
        if (!Visible)
        {
            Visible = true;
        }

        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.LogBackground);

        Color accent = _isError ? Theme.Danger : Theme.Warning;
        Color fill = _isError ? Color.FromArgb(48, 22, 25) : Color.FromArgb(47, 38, 18);
        Color border = _isError ? Color.FromArgb(92, 39, 44) : Color.FromArgb(90, 72, 28);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using GraphicsPath path = Theme.RoundedRect(rect, SF(8));
        using var fillBrush = new SolidBrush(fill);
        g.FillPath(fillBrush, path);
        using var borderPen = new Pen(border, 1f);
        g.DrawPath(borderPen, path);

        float radius = SF(8);
        float cx = SF(19);
        float cy = Height / 2f;
        using (var circle = new SolidBrush(accent))
        {
            g.FillEllipse(circle, cx - radius, cy - radius, radius * 2f, radius * 2f);
        }

        var markRect = new Rectangle((int)(cx - radius), 0, (int)(radius * 2f), Height);
        TextRenderer.DrawText(
            g,
            "!",
            Font,
            markRect,
            fill,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        var textRect = new Rectangle(S(36), 0, Math.Max(0, Width - S(46)), Height);
        TextRenderer.DrawText(
            g,
            _message,
            Font,
            textRect,
            Theme.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}

internal sealed class LogListBox : ListBox
{
    private const int WmEraseBackground = 0x0014;

    private int _hotIndex = -1;

    public LogListBox()
    {
        DrawMode = DrawMode.OwnerDrawVariable;
        BorderStyle = BorderStyle.None;
        BackColor = Theme.Sidebar;
        ForeColor = Theme.TextPrimary;
        SelectionMode = SelectionMode.One;
        IntegralHeight = false;
        HorizontalScrollbar = false;
        TabStop = true;
        AccessibleName = "Log files";
        AccessibleRole = AccessibleRole.List;
        Font = Theme.Ui(9.5f);
        ItemHeight = S(74);
    }

    public void RefreshMetrics()
    {
        ItemHeight = S(74);
        Invalidate();
    }

    protected override void OnMeasureItem(MeasureItemEventArgs e)
    {
        base.OnMeasureItem(e);
        if (e.Index >= 0 && e.Index < Items.Count && Items[e.Index] is Models.LogGroupHeader)
        {
            e.ItemHeight = S(34);
        }
        else
        {
            e.ItemHeight = S(74);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        // A group header is a label, not a file. Clicking it selects nothing.
        int index = IndexFromPoint(e.Location);
        if (index >= 0 && index < Items.Count && Items[index] is Models.LogGroupHeader)
        {
            return;
        }

        base.OnMouseDown(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ItemHeight = S(74);
        try
        {
            // Ask Windows for dark scrollbars where the current theme supports them.
            SetWindowTheme(Handle, "DarkMode_Explorer", null);
        }
        catch
        {
            // Older Windows versions keep the default scrollbar theme.
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmEraseBackground)
        {
            using (Graphics graphics = Graphics.FromHdc(m.WParam))
            {
                graphics.Clear(BackColor);
            }

            m.Result = (IntPtr)1;
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int index = IndexFromPoint(e.Location);
        if (index != _hotIndex)
        {
            int old = _hotIndex;
            _hotIndex = index;
            if (old >= 0 && old < Items.Count)
            {
                Invalidate(GetItemRectangle(old));
            }

            if (_hotIndex >= 0 && _hotIndex < Items.Count)
            {
                Invalidate(GetItemRectangle(_hotIndex));
            }
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (_hotIndex != -1)
        {
            int old = _hotIndex;
            _hotIndex = -1;
            if (old >= 0 && old < Items.Count)
            {
                Invalidate(GetItemRectangle(old));
            }
        }

        base.OnMouseLeave(e);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count)
        {
            return;
        }

        if (Items[e.Index] is Models.LogGroupHeader header)
        {
            DrawGroupHeader(e.Graphics, e.Bounds, header);
            return;
        }

        if (Items[e.Index] is not Models.LogFileEntry entry)
        {
            return;
        }

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle bounds = e.Bounds;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        bool hot = e.Index == _hotIndex && !selected;

        using (var background = new SolidBrush(selected ? Theme.Selection : hot ? Theme.RowHover : Theme.Sidebar))
        {
            g.FillRectangle(background, bounds);
        }

        if (selected)
        {
            using var bar = new SolidBrush(Theme.Accent);
            g.FillRectangle(bar, bounds.X, bounds.Y + S(9), Math.Max(2, S(3)), bounds.Height - S(18));
        }

        int left = S(18);
        int iconSize = S(34);
        int iconTop = bounds.Y + S(17);
        var iconRect = new RectangleF(left, iconTop, iconSize, iconSize);
        using (GraphicsPath iconPath = Theme.RoundedRect(iconRect, SF(9)))
        using (var iconFill = new SolidBrush(selected ? Color.FromArgb(25, 62, 84) : Theme.SurfaceRaised))
        {
            g.FillPath(iconFill, iconPath);
        }

        Color lineColor = selected ? Theme.Accent : Theme.TextSecondary;
        using (var linePen = new Pen(lineColor, SF(1.8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            float lx = left + SF(9);
            float ly = iconTop + SF(11);
            g.DrawLine(linePen, lx, ly, lx + SF(13), ly);
            using var mutedPen = new Pen(selected ? Theme.TextSecondary : Theme.TextMuted, SF(1.8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(mutedPen, lx, ly + SF(5.5f), lx + SF(16), ly + SF(5.5f));
            g.DrawLine(mutedPen, lx, ly + SF(11), lx + SF(10), ly + SF(11));
        }

        int textLeft = left + iconSize + S(12);
        int textRight = bounds.Right - S(16);
        int textWidth = Math.Max(10, textRight - textLeft);

        Font nameFont = Theme.Ui(10f, FontStyle.Bold);
        Font metaFont = Theme.Ui(8f);
        try
        {
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(
                g,
                entry.FileName,
                nameFont,
                new Rectangle(textLeft, bounds.Y + S(10), textWidth, S(22)),
                selected ? Theme.TextPrimary : Theme.TextPrimary,
                flags);

            TextRenderer.DrawText(
                g,
                entry.FolderPath,
                Font,
                new Rectangle(textLeft, bounds.Y + S(32), textWidth, S(19)),
                selected ? Theme.TextSecondary : Theme.TextMuted,
                flags);

            string meta = $"{FormatSize(entry.Length)}  ·  Modified {FormatRelative(entry.LastWriteTimeUtc.ToLocalTime())}";
            TextRenderer.DrawText(
                g,
                meta,
                metaFont,
                new Rectangle(textLeft, bounds.Y + S(50), textWidth, S(17)),
                selected ? Theme.TextSecondary : Color.FromArgb(96, 114, 133),
                flags);
        }
        finally
        {
            nameFont.Dispose();
            metaFont.Dispose();
        }

        using var separator = new Pen(Theme.BorderSoft, 1f);
        g.DrawLine(separator, textLeft, bounds.Bottom - 1, bounds.Right - S(14), bounds.Bottom - 1);
    }

    private void DrawGroupHeader(Graphics g, Rectangle bounds, Models.LogGroupHeader header)
    {
        using (var background = new SolidBrush(Theme.Sidebar))
        {
            g.FillRectangle(background, bounds);
        }

        using var separator = new Pen(Theme.BorderSoft, 1f);
        g.DrawLine(separator, S(24), bounds.Bottom - 1, bounds.Right - S(18), bounds.Bottom - 1);

        Font font = Theme.Ui(8.25f, FontStyle.Bold);
        try
        {
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            string count = header.Count == 1 ? "1 file" : $"{header.Count} files";
            TextRenderer.DrawText(
                g,
                count,
                font,
                new Rectangle(bounds.Right - S(102), bounds.Y, S(84), bounds.Height),
                Theme.TextMuted,
                flags | TextFormatFlags.Right);

            TextRenderer.DrawText(
                g,
                header.Name.ToUpperInvariant(),
                font,
                new Rectangle(S(24), bounds.Y, Math.Max(10, bounds.Width - S(24) - S(112)), bounds.Height),
                Theme.TextSecondary,
                flags);
        }
        finally
        {
            font.Dispose();
        }
    }

    private int S(float pixels)
    {
        return (int)Math.Round(pixels * DeviceDpi / 96f);
    }

    private float SF(float pixels)
    {
        return pixels * DeviceDpi / 96f;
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

    private static string FormatRelative(DateTime local)
    {
        DateTime now = DateTime.Now;
        TimeSpan age = now - local;
        if (age.TotalSeconds < 45)
        {
            return "just now";
        }

        if (age.TotalMinutes < 60)
        {
            int minutes = Math.Max(1, (int)Math.Round(age.TotalMinutes));
            return $"{minutes} min ago";
        }

        if (age.TotalHours < 24 && local.Date == now.Date)
        {
            return $"today {local:HH:mm}";
        }

        if (age.TotalHours < 48 && local.Date == now.Date.AddDays(-1))
        {
            return $"yesterday {local:HH:mm}";
        }

        return local.Year == now.Year
            ? local.ToString("d MMM, HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string? pszSubIdList);
}

/// <summary>
/// Creates dark context menus that match the app colors.
/// </summary>
internal static class DarkMenu
{
    public static ContextMenuStrip Create()
    {
        var menu = new ContextMenuStrip
        {
            BackColor = Theme.Surface,
            ForeColor = Theme.TextPrimary,
            ShowImageMargin = false,
            ShowCheckMargin = false,
            Renderer = new ToolStripProfessionalRenderer(new DarkColors()) { RoundedEdges = false },
        };
        return menu;
    }

    public static ToolStripMenuItem Add(ContextMenuStrip menu, string text, Action action, Func<bool>? enabled = null)
    {
        var item = new ToolStripMenuItem(text)
        {
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.Surface,
        };
        item.Click += (_, _) => action();
        if (enabled is not null)
        {
            menu.Opening += (_, _) => item.Enabled = enabled();
        }

        menu.Items.Add(item);
        return item;
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Surface;
        public override Color ImageMarginGradientBegin => Theme.Surface;
        public override Color ImageMarginGradientMiddle => Theme.Surface;
        public override Color ImageMarginGradientEnd => Theme.Surface;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.Selection;
        public override Color MenuItemSelected => Theme.Selection;
        public override Color MenuItemSelectedGradientBegin => Theme.Selection;
        public override Color MenuItemSelectedGradientEnd => Theme.Selection;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Border;
    }
}
