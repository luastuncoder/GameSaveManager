using System.Drawing;
using System.Globalization;

namespace GameSaveManager.App.Theme;

/// <summary>Cohesive dark gaming palette (Steam / Playnite / GeForce Experience inspired).</summary>
public static class DarkPalette
{
    public static readonly Color Base = ParseHex("#111318");
    public static readonly Color Elevated = ParseHex("#1A1D26");
    public static readonly Color ElevatedHover = ParseHex("#222633");
    public static readonly Color Border = ParseHex("#2A2F3D");
    public static readonly Color TextPrimary = ParseHex("#F3F4F6");
    public static readonly Color TextSecondary = ParseHex("#B6BCC8");
    // 6.5:1 on Elevated, 7.2:1 on Base — passes the ui-ux-pro-max 4.5:1 minimum.
    public static readonly Color TextMuted = ParseHex("#98A2B3");
    public static readonly Color LogBackground = ParseHex("#0B0D12");
    public static readonly Color InputBackground = ParseHex("#0F1219");
    public static readonly Color Success = ParseHex("#4ADE80");
    public static readonly Color Info = ParseHex("#22D3EE");
    public static readonly Color Warning = ParseHex("#FBBF24");
    public static readonly Color Danger = ParseHex("#F87171");
    public static readonly Color DisabledBackground = ParseHex("#2A2F3D");
    public static readonly Color DisabledText = ParseHex("#98A2B3");

    public static Color ParseHex(string hex)
    {
        var trimmed = (hex ?? "#000000").Trim().TrimStart('#');
        if (trimmed.Length == 3)
        {
            trimmed = new string(trimmed.SelectMany(c => new[] { c, c }).ToArray());
        }

        if (trimmed.Length != 6 ||
            !int.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return Color.Black;
        }

        return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
    }

    public static Color Blend(Color from, Color to, double fraction)
    {
        var t = Math.Clamp(fraction, 0.0, 1.0);
        return Color.FromArgb(
            (int)(from.R + (to.R - from.R) * t),
            (int)(from.G + (to.G - from.G) * t),
            (int)(from.B + (to.B - from.B) * t));
    }

    public static Color Darken(Color color, double fraction = 0.25)
        => Blend(color, Color.Black, fraction);

    public static Color Lighten(Color color, double fraction = 0.25)
        => Blend(color, Color.White, fraction);
}
