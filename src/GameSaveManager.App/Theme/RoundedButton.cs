using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameSaveManager.App.Theme;

/// <summary>Custom-painted rounded button with smooth hover / active color transitions.</summary>
public sealed class RoundedButton : Button
{
    private bool _isHovered;
    private bool _isPressed;

    public int CornerRadius { get; set; } = 8;
    public Color BaseColor { get; set; } = DarkPalette.ElevatedHover;
    public Color HoverColor { get; set; } = DarkPalette.ElevatedHover;
    public Color ActiveColor { get; set; } = DarkPalette.Border;
    public Color BorderColor { get; set; } = DarkPalette.Border;
    public Color TextColor { get; set; } = DarkPalette.TextPrimary;

    public RoundedButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Color.Transparent;
        FlatAppearance.MouseDownBackColor = Color.Transparent;
        BackColor = BaseColor;
        ForeColor = TextColor;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        MouseEnter += (_, _) => { _isHovered = true; Invalidate(); };
        MouseLeave += (_, _) => { _isHovered = false; _isPressed = false; Invalidate(); };
        MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { _isPressed = true; Invalidate(); } };
        MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) { _isPressed = false; Invalidate(); } };
    }

    public void ApplyAccent(Color accent)
    {
        BaseColor = accent;
        HoverColor = DarkPalette.Lighten(accent, 0.18);
        ActiveColor = DarkPalette.Darken(accent, 0.22);
        BorderColor = DarkPalette.Darken(accent, 0.15);
        TextColor = Color.White;
        Invalidate();
    }

    public void ApplyGhost()
    {
        BaseColor = DarkPalette.ElevatedHover;
        HoverColor = DarkPalette.Border;
        ActiveColor = DarkPalette.Base;
        BorderColor = DarkPalette.Border;
        TextColor = DarkPalette.TextPrimary;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill;
        Color textColor;
        if (!Enabled)
        {
            fill = DarkPalette.DisabledBackground;
            textColor = DarkPalette.DisabledText;
        }
        else if (_isPressed)
        {
            fill = ActiveColor;
            textColor = TextColor;
        }
        else if (_isHovered)
        {
            fill = HoverColor;
            textColor = TextColor;
        }
        else
        {
            fill = BaseColor;
            textColor = TextColor;
        }

        using var path = RoundedRectPath(rect, CornerRadius);
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);

        using var pen = new Pen(Enabled ? BorderColor : DarkPalette.Border, 1F);
        g.DrawPath(pen, path);

        if (!string.IsNullOrEmpty(Text))
        {
            var textRect = new Rectangle(4, 0, Width - 8, Height);
            TextRenderer.DrawText(
                g,
                Text,
                Font,
                textRect,
                textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }

    internal static GraphicsPath RoundedRectPath(Rectangle rect, int radius)
    {
        var r = Math.Max(0, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2));
        var path = new GraphicsPath();
        if (r <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }

        var d = r * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.X + rect.Width - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.X + rect.Width - d, rect.Y + rect.Height - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Y + rect.Height - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
