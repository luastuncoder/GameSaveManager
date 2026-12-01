using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameSaveManager.App.Theme;

/// <summary>
/// Radio button with custom painting so disabled labels stay readable
/// (muted light-gray) on dark backgrounds instead of WinForms' default dark text.
/// </summary>
public sealed class DarkRadioButton : RadioButton
{
    public Color AccentColor { get; set; } = DarkPalette.ParseHex("#76B900");

    public DarkRadioButton()
    {
        Appearance = Appearance.Normal;
        AutoSize = true;
        BackColor = DarkPalette.Elevated;
        ForeColor = DarkPalette.TextPrimary;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var indicatorSize = 16;
        var indicatorRect = new Rectangle(1, (Height - indicatorSize) / 2, indicatorSize, indicatorSize);
        var borderColor = Enabled ? DarkPalette.Border : DarkPalette.TextMuted;
        using (var brush = new SolidBrush(DarkPalette.InputBackground))
        {
            g.FillEllipse(brush, indicatorRect);
        }

        using (var pen = new Pen(borderColor, 1.5F))
        {
            g.DrawEllipse(pen, indicatorRect);
        }

        if (Checked)
        {
            var dotSize = 8;
            var dotRect = new Rectangle(
                indicatorRect.X + (indicatorSize - dotSize) / 2,
                indicatorRect.Y + (indicatorSize - dotSize) / 2,
                dotSize, dotSize);
            using var dotBrush = new SolidBrush(Enabled ? AccentColor : DarkPalette.TextMuted);
            g.FillEllipse(dotBrush, dotRect);
        }

        var textColor = Enabled ? DarkPalette.TextPrimary : DarkPalette.TextSecondary;
        var textRect = new Rectangle(indicatorRect.Right + 6, 0, Width - indicatorRect.Right - 6, Height);
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            textRect,
            textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    /// <summary>
    /// Preferred size must reflect OUR custom glyph (16px indicator + 6px gap), not the
    /// stock WinForms radio metrics, so flow/table layouts never clip the label text.
    /// </summary>
    public override Size GetPreferredSize(Size proposedSize)
    {
        var textSize = TextRenderer.MeasureText(Text, Font, proposedSize, TextFormatFlags.SingleLine);
        var width = 1 + 16 + 6 + textSize.Width + 2;
        var height = Math.Max(16 + 4, textSize.Height + 4);
        return new Size(width, height);
    }
}
