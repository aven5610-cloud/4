using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace Fx3uMonitor.Controls;

/// <summary>
/// 工業面板二段／三段切換旋鈕控制項（用於 COS1、COS2）。
/// Position: -1 = 左切, 0 = 中間（僅三段）, +1 = 右切。
/// </summary>
public sealed class RotarySwitchControl : Control
{
    private int _position = -1;
    private bool _threePosition;
    private string _title = string.Empty;
    private string _leftLabel = string.Empty;
    private string _centerLabel = string.Empty;
    private string _rightLabel = string.Empty;

    public RotarySwitchControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint,
            true);

        Size = new Size(135, 92);
    }

    [DefaultValue(-1)]
    public int Position
    {
        get => _position;
        set
        {
            int clamped = _threePosition ? Math.Clamp(value, -1, 1) : (value >= 0 ? 1 : -1);
            if (_position == clamped) return;
            _position = clamped;
            Invalidate();
        }
    }

    [DefaultValue(false)]
    public bool ThreePosition
    {
        get => _threePosition;
        set { _threePosition = value; Invalidate(); }
    }

    [DefaultValue("")]
    public string Title
    {
        get => _title;
        set { _title = value ?? string.Empty; Invalidate(); }
    }

    [DefaultValue("")]
    public string LeftLabel
    {
        get => _leftLabel;
        set { _leftLabel = value ?? string.Empty; Invalidate(); }
    }

    [DefaultValue("")]
    public string CenterLabel
    {
        get => _centerLabel;
        set { _centerLabel = value ?? string.Empty; Invalidate(); }
    }

    [DefaultValue("")]
    public string RightLabel
    {
        get => _rightLabel;
        set { _rightLabel = value ?? string.Empty; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int cx = Width / 2;
        int cy = 48;
        const int radius = 19;

        // 標題與位置文字
        using var smallFont = new Font(Font.FontFamily, 8F, FontStyle.Bold);
        if (_threePosition)
        {
            TextRenderer.DrawText(g, _centerLabel, smallFont, new Rectangle(0, 4, Width, 16),
                _position == 0 ? Color.RoyalBlue : Color.DimGray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
        }

        TextRenderer.DrawText(g, _leftLabel, smallFont, new Rectangle(2, cy - 8, cx - radius - 4, 18),
            _position == -1 ? Color.RoyalBlue : Color.DimGray,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

        TextRenderer.DrawText(g, _rightLabel, smallFont, new Rectangle(cx + radius + 4, cy - 8, Width - (cx + radius + 6), 18),
            _position == 1 ? Color.RoyalBlue : Color.DimGray,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

        // 旋鈕外圈與本體
        var knobRect = new Rectangle(cx - radius, cy - radius, radius * 2, radius * 2);
        using (var bgBrush = new SolidBrush(Color.FromArgb(48, 52, 58)))
        {
            g.FillEllipse(bgBrush, knobRect);
        }
        using (var borderPen = new Pen(Color.FromArgb(110, 118, 128), 2f))
        {
            g.DrawEllipse(borderPen, knobRect);
        }

        // 旋鈕指針角度：左 -45°、中 0°、右 +45°
        double angleDeg = _position switch
        {
            -1 => -45.0,
            1 => 45.0,
            _ => 0.0
        };
        double rad = (angleDeg - 90.0) * Math.PI / 180.0;
        float dx = (float)Math.Cos(rad);
        float dy = (float)Math.Sin(rad);

        using (var pointerPen = new Pen(Color.White, 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(pointerPen, cx - dx * 9, cy - dy * 9, cx + dx * (radius - 4), cy + dy * (radius - 4));
        }

        TextRenderer.DrawText(g, _title, Font, new Rectangle(0, Height - 20, Width, 18),
            ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
    }
}

/// <summary>
/// 工業面板按鈕與急停壓扣開關顯示控制項（用於 ST/RST、STOP、EMS）。
/// </summary>
public sealed class PushButtonIndicator : Control
{
    private bool _isActive;
    private bool _isEmergencyStyle;
    private string _title = string.Empty;
    private string _stateText = string.Empty;
    private Color _activeColor = Color.LimeGreen;

    public PushButtonIndicator()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint,
            true);

        Size = new Size(96, 92);
    }

    [DefaultValue(false)]
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            Invalidate();
        }
    }

    [DefaultValue(false)]
    public bool IsEmergencyStyle
    {
        get => _isEmergencyStyle;
        set { _isEmergencyStyle = value; Invalidate(); }
    }

    [DefaultValue("")]
    public string Title
    {
        get => _title;
        set { _title = value ?? string.Empty; Invalidate(); }
    }

    [DefaultValue("")]
    public string StateText
    {
        get => _stateText;
        set { _stateText = value ?? string.Empty; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color ActiveColor
    {
        get => _activeColor;
        set { _activeColor = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int cx = Width / 2;
        const int cy = 36;
        int outerR = _isEmergencyStyle ? 22 : 19;
        int innerR = _isEmergencyStyle ? 17 : 14;

        // 黃色急停底座或金屬外框
        Color bezelColor = _isEmergencyStyle ? Color.Gold : Color.Silver;
        using (var bezelBrush = new SolidBrush(bezelColor))
        {
            g.FillEllipse(bezelBrush, cx - outerR, cy - outerR, outerR * 2, outerR * 2);
        }
        using (var bezelPen = new Pen(Color.FromArgb(90, 90, 90), 1.5f))
        {
            g.DrawEllipse(bezelPen, cx - outerR, cy - outerR, outerR * 2, outerR * 2);
        }

        Color capColor = _isEmergencyStyle
            ? (_isActive ? Color.Red : Color.DarkRed)
            : (_isActive ? _activeColor : Color.FromArgb(95, 100, 106));

        using (var capBrush = new SolidBrush(capColor))
        {
            g.FillEllipse(capBrush, cx - innerR, cy - innerR, innerR * 2, innerR * 2);
        }

        if (_isActive)
        {
            using var glowBrush = new SolidBrush(Color.FromArgb(110, Color.White));
            g.FillEllipse(glowBrush, cx - innerR + 4, cy - innerR + 3, 9, 9);
        }

        using var smallFont = new Font(Font.FontFamily, 8F, FontStyle.Bold);
        TextRenderer.DrawText(g, _title, Font, new Rectangle(0, cy + outerR + 3, Width, 16),
            ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);

        TextRenderer.DrawText(g, _stateText, smallFont, new Rectangle(0, Height - 18, Width, 16),
            _isActive && _isEmergencyStyle ? Color.Firebrick : Color.DimGray,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
    }
}