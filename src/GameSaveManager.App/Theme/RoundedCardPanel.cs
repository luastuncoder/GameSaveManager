using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameSaveManager.App.Theme;

/// <summary>Elevated dark card container with rounded corners and a subtle border.</summary>
public sealed class RoundedCardPanel : Panel
{
    public int CornerRadius { get; set; } = 10;
    public Color FillColor { get; set; } = DarkPalette.Elevated;
    public Color BorderColor { get; set; } = DarkPalette.Border;

    public RoundedCardPanel()
    {
        BackColor = FillColor;
        BorderStyle = BorderStyle.None;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = RoundedButton.RoundedRectPath(rect, CornerRadius);
        using var brush = new SolidBrush(FillColor);
        g.FillPath(brush, path);

        using var pen = new Pen(BorderColor, 1F);
        g.DrawPath(pen, path);

        base.OnPaint(pevent);
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Fill is painted in OnPaint so rounded corners stay clean over the dark base.
    }
}
