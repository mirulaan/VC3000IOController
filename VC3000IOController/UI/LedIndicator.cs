using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace VC3000IOController.UI;

/// <summary>
/// Industrial HMI LED indicator card for displaying Digital Input (DI1..DI8) state.
/// </summary>
public sealed class LedIndicator : Control
{
    private bool _isActive;
    private string _channelLabel = "DI1";
    private bool _interactiveHint;

    public LedIndicator()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.UserPaint, true);
        Size = new Size(140, 64);
        BackColor = Color.FromArgb(27, 31, 39);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Channel { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive != value)
            {
                _isActive = value;
                Invalidate();
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string ChannelLabel
    {
        get => _channelLabel;
        set
        {
            _channelLabel = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool InteractiveHint
    {
        get => _interactiveHint;
        set
        {
            if (_interactiveHint != value)
            {
                _interactiveHint = value;
                Cursor = value ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var cardRect = new RectangleF(1f, 1f, Width - 3f, Height - 3f);
        Color activeGreen = Color.FromArgb(34, 197, 94);
        Color cardBg = _isActive ? Color.FromArgb(20, 52, 36) : Color.FromArgb(24, 28, 35);
        Color borderColor = _isActive ? activeGreen : Color.FromArgb(58, 66, 80);

        using (var path = CreateRoundedPath(cardRect, 5f))
        using (var bgBrush = new SolidBrush(cardBg))
        using (var borderPen = new Pen(borderColor, _isActive ? 1.6f : 1f))
        {
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);
        }

        // Metallic bezel + LED
        float ledDiam = 20f;
        float ledX = 12f;
        float ledY = (Height - ledDiam) / 2f;
        var bezelRect = new RectangleF(ledX - 3f, ledY - 3f, ledDiam + 6f, ledDiam + 6f);
        using (var bezelBrush = new LinearGradientBrush(bezelRect, Color.FromArgb(88, 98, 114), Color.FromArgb(40, 46, 56), 45f))
        {
            g.FillEllipse(bezelBrush, bezelRect);
        }

        if (_isActive)
        {
            using var glowBrush = new SolidBrush(Color.FromArgb(65, activeGreen));
            g.FillEllipse(glowBrush, ledX - 5f, ledY - 5f, ledDiam + 10f, ledDiam + 10f);
        }

        Color ledCore = _isActive ? activeGreen : Color.FromArgb(62, 70, 84);
        Color ledRim = _isActive ? Color.FromArgb(185, 255, 215) : Color.FromArgb(46, 52, 62);
        using (var ledBrush = new SolidBrush(ledCore))
        using (var rimPen = new Pen(ledRim, 1.3f))
        {
            g.FillEllipse(ledBrush, ledX, ledY, ledDiam, ledDiam);
            g.DrawEllipse(rimPen, ledX, ledY, ledDiam, ledDiam);
        }

        // Label + state text
        float textX = ledX + ledDiam + 11f;
        float midY = Height / 2f;
        using var labelBrush = new SolidBrush(_isActive ? Color.White : Color.FromArgb(215, 224, 238));
        using var stateFont = new Font("Consolas", 8f, FontStyle.Bold);
        using var stateBrush = new SolidBrush(_isActive ? Color.FromArgb(130, 245, 175) : Color.FromArgb(135, 146, 164));

        g.DrawString(_channelLabel, Font, labelBrush, textX, midY - 15f);
        string stateText = _isActive ? "HIGH" : "LOW";
        if (_interactiveHint)
        {
            stateText += " [SIM]";
        }
        g.DrawString(stateText, stateFont, stateBrush, textX, midY + 3f);

        // Bit badge (1 / 0) on the right
        var badgeRect = new RectangleF(Width - 36f, midY - 9f, 24f, 18f);
        using var badgePath = CreateRoundedPath(badgeRect, 4f);
        using var badgeBg = new SolidBrush(_isActive ? Color.FromArgb(40, activeGreen) : Color.FromArgb(30, 35, 44));
        using var badgeBorder = new Pen(_isActive ? activeGreen : Color.FromArgb(58, 66, 80), 1f);
        using var bitBrush = new SolidBrush(_isActive ? activeGreen : Color.FromArgb(115, 126, 144));
        g.FillPath(badgeBg, badgePath);
        g.DrawPath(badgeBorder, badgePath);
        g.DrawString(_isActive ? "1" : "0", stateFont, bitBrush, badgeRect,
            new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
    }

    private static GraphicsPath CreateRoundedPath(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2f;
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
