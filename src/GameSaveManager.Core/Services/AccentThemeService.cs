namespace GameSaveManager.Core.Services;

/// <summary>
/// Accent theme presets for the dark gaming launcher UI.
/// Colors are stored as #RRGGBB hex strings so the Core library stays UI-framework free.
/// </summary>
public sealed record AccentThemeDefinition(
    string Id,
    string DisplayName,
    string PrimaryHex,
    string PrimaryHoverHex,
    string PrimaryActiveHex,
    string GlowHex);

public static class AccentThemeService
{
    public const string GeForceGreenId = "geforce-green";
    public const string CyberBlueId = "cyber-blue";
    public const string CrimsonSpiderId = "crimson-spider";
    public const string VioletNeonId = "violet-neon";

    public static IReadOnlyList<AccentThemeDefinition> AllThemes { get; } =
    [
        new AccentThemeDefinition(
            GeForceGreenId, "GeForce Green",
            PrimaryHex: "#76B900", PrimaryHoverHex: "#8FD400", PrimaryActiveHex: "#5E9400", GlowHex: "#76B900"),
        new AccentThemeDefinition(
            CyberBlueId, "Cyber Blue",
            PrimaryHex: "#00A8E8", PrimaryHoverHex: "#33C2F5", PrimaryActiveHex: "#0085B8", GlowHex: "#00A8E8"),
        new AccentThemeDefinition(
            CrimsonSpiderId, "Crimson Spider",
            PrimaryHex: "#E62429", PrimaryHoverHex: "#F04448", PrimaryActiveHex: "#B81C20", GlowHex: "#E62429"),
        new AccentThemeDefinition(
            VioletNeonId, "Violet Neon",
            PrimaryHex: "#8B5CF6", PrimaryHoverHex: "#A78BFA", PrimaryActiveHex: "#6D28D9", GlowHex: "#8B5CF6")
    ];

    public static AccentThemeDefinition DefaultTheme => AllThemes[0];

    public static AccentThemeDefinition Resolve(string? themeId)
    {
        if (!string.IsNullOrWhiteSpace(themeId))
        {
            var match = AllThemes.FirstOrDefault(t =>
                string.Equals(t.Id, themeId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return DefaultTheme;
    }

    public static string NormalizeThemeId(string? themeId) => Resolve(themeId).Id;

    public static bool IsValidHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        var trimmed = hex.Trim().TrimStart('#');
        if (trimmed.Length != 6)
        {
            return false;
        }

        return trimmed.All(c =>
            (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'));
    }
}
