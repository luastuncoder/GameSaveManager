namespace GameSaveManager.Core.Services;

/// <summary>
/// Framework-free strict hex color parsing: accepts "#RRGGBB", "RRGGBB",
/// "#AARRGGBB" (alpha ignored), optional surrounding whitespace, and rejects
/// everything else without throwing. WPF's ColorConverter throws on any
/// malformed string — theme values come from profiles.json, so parsing must
/// never crash the launcher.
/// </summary>
public static class HexColorParser
{
    public static bool TryParse(string? hex, out (byte R, byte G, byte B) rgb, out string? failureReason)
    {
        rgb = (0, 0, 0);
        failureReason = null;

        if (string.IsNullOrWhiteSpace(hex))
        {
            failureReason = "Color string is empty.";
            return false;
        }

        var value = hex.Trim().TrimStart('#');
        if (value.Length == 8)
        {
            value = value[2..]; // AARRGGBB — alpha is ignored for accent purposes
        }

        if (value.Length != 6 || !IsHex(value))
        {
            failureReason = $"'{hex.Trim()}' is not a valid 6-digit hex color (expected #RRGGBB).";
            return false;
        }

        rgb = (
            Convert.ToByte(value[..2], 16),
            Convert.ToByte(value[2..4], 16),
            Convert.ToByte(value[4..6], 16));
        return true;
    }

    private static bool IsHex(string value)
    {
        foreach (var c in value)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
