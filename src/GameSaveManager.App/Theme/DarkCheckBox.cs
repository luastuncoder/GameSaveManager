using System.Drawing;
using System.Drawing.Drawing2D;

namespace GameSaveManager.App.Theme;

/// <summary>
/// Check box with custom painting so disabled labels stay readable
/// (muted light-gray) on dark backgrounds instead of WinForms' default dark text.
/// </summary>
public sealed class DarkCheckBox : CheckBox
{
    public Color AccentColor { get; set; } = DarkPalette.ParseHex("#76B900");

    public DarkCheckBox()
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

        var boxSize = 16;
        var boxRect = new Rectangle(1, (Height - boxSize) / 2, boxSize, boxSize);

        var borderColor = Enabled ? DarkPalette.Border : DarkPalette.TextMuted;
        using (var brush = new SolidBrush(DarkPalette.InputBackground))
        {
            g.FillRectangle(brush, boxRect);
        }

        using (var pen = new Pen(borderColor, 1.5F))
        {
            g.DrawRectangle(pen, boxRect);
        }

        if (Checked)
        {
            var checkColor = Enabled ? AccentColor : DarkPalette.TextMuted;
            using var checkPen = new Pen(checkColor, 2.5F)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            var points = new[]
            {
                new Point(boxRect.X + 3, boxRect.Y + boxSize / 2),
                new Point(boxRect.X + 6, boxRect.Y + boxSize - 4),
                new Point(boxRect.X + boxSize - 3, boxRect.Y + 3)
            };
            g.DrawLines(checkPen, points);
        }

        var textColor = Enabled ? DarkPalette.TextPrimary : DarkPalette.TextSecondary;
        var textRect = new Rectangle(boxRect.Right + 6, 0, Width - boxRect.Right - 6, Height);
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            textRect,
            textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    /// <summary>
    /// Preferred size must reflect OUR custom glyph (16px box + 6px gap), not the
    /// stock WinForms checkbox metrics, so flow/table layouts never clip the label text.
    /// </summary>
    public override Size GetPreferredSize(Size proposedSize)
    {
        var textSize = TextRenderer.MeasureText(Text, Font, proposedSize, TextFormatFlags.SingleLine);
        var width = 1 + 16 + 6 + textSize.Width + 2;
        var height = Math.Max(16 + 4, textSize.Height + 4);
        return new Size(width, height);
    }
}
