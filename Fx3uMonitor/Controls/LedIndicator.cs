using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace Fx3uMonitor.Controls;

/// <summary>
/// 顯示 PLC 接點 ON（綠燈）/ OFF（熄滅）狀態的圓形指示燈控制項。
/// </summary>
public sealed class LedIndicator : Control
{
    private bool _isOn;
    private string _labelText = string.Empty;

    public LedIndicator()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint,
            true);

        Size = new Size(64, 56);
    }

    [DefaultValue(false)]
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value) return;
            _isOn = value;
            Invalidate();
        }
    }

    [DefaultValue("")]
    public string LabelText
    {
        get => _labelText;
        set
        {
            if (_labelText == value) return;
            _labelText = value ?? string.Empty;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        const int ledSize = 24;
        int ledX = (Width - ledSize) / 2;
        const int ledY = 4;
        var ledRect = new Rectangle(ledX, ledY, ledSize, ledSize);

        Color fillColor = _isOn ? Color.LimeGreen : Color.FromArgb(64, 64, 64);
        Color borderColor = _isOn ? Color.ForestGreen : Color.FromArgb(40, 40, 40);

        using (var brush = new SolidBrush(fillColor))
        {
            g.FillEllipse(brush, ledRect);
        }

        if (_isOn)
        {
            using var glowBrush = new SolidBrush(Color.FromArgb(140, Color.White));
            g.FillEllipse(glowBrush, ledX + 5, ledY + 4, 7, 7);
        }

        using (var pen = new Pen(borderColor, 1.5f))
        {
            g.DrawEllipse(pen, ledRect);
        }

        if (!string.IsNullOrEmpty(_labelText))
        {
            var textRect = new Rectangle(0, ledY + ledSize + 3, Width, Height - (ledY + ledSize + 3));
            TextRenderer.DrawText(
                g,
                _labelText,
                Font,
                textRect,
                ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
        }
    }
}