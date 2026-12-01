using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameSaveManager.App.Theme;

/// <summary>Slim rounded progress bar with accent fill and smooth value animation.</summary>
public sealed class AccentProgressBar : Control
{
    private int _value;
    private int _displayValue;

    public int Minimum { get; set; }
    public int Maximum { get; set; } = 100;

    public int Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, Minimum, Maximum);
            Invalidate();
        }
    }

    public Color AccentColor { get; set; } = DarkPalette.ParseHex("#76B900");
    public Color TrackColor { get; set; } = DarkPalette.Border;
    public int CornerRadius { get; set; } = 6;

    public AccentProgressBar()
    {
        Height = 10;
        MinimumSize = new Size(80, 10);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    public void AnimateTo(int target)
    {
        Value = target;
        _displayValue = target;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var trackPath = RoundedButton.RoundedRectPath(rect, CornerRadius);
        using var trackBrush = new SolidBrush(TrackColor);
        g.FillPath(trackBrush, trackPath);

        var range = Math.Max(1, Maximum - Minimum);
        var fraction = (_value - Minimum) / (double)range;
        if (fraction > 0.005)
        {
            var fillWidth = Math.Max(CornerRadius * 2, (int)(rect.Width * fraction));
            var fillRect = new Rectangle(rect.X, rect.Y, fillWidth, rect.Height);
            using var fillPath = RoundedButton.RoundedRectPath(fillRect, CornerRadius);
            using var fillBrush = new SolidBrush(AccentColor);
            g.FillPath(fillBrush, fillPath);
        }
    }
}
