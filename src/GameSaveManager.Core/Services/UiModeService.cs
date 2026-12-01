namespace GameSaveManager.Core.Services;

/// <summary>
/// Dual-UI mode registry. Both modes share the same functional controls and
/// data; they differ only in structural layout and visual hierarchy.
/// </summary>
public sealed record UiModeDefinition(string Id, string DisplayName, string Description);

public static class UiModeService
{
    public const string GamingToolId = "gaming-tool";
    public const string AgentChoiceId = "agent-choice";

    public static IReadOnlyList<UiModeDefinition> AllModes { get; } =
    [
        new UiModeDefinition(
            GamingToolId, "Gaming Tool",
            "Bold, immersive PC gaming utility layout with hero backup actions."),
        new UiModeDefinition(
            AgentChoiceId, "Agent's Choice",
            "Calm command-deck layout with tabbed progressive disclosure.")
    ];

    public static UiModeDefinition DefaultMode => AllModes[0];

    public static UiModeDefinition Resolve(string? modeId)
    {
        if (!string.IsNullOrWhiteSpace(modeId))
        {
            var match = AllModes.FirstOrDefault(m =>
                string.Equals(m.Id, modeId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return DefaultMode;
    }

    public static string NormalizeModeId(string? modeId) => Resolve(modeId).Id;

    public static bool IsGamingTool(string? modeId)
        => string.Equals(Resolve(modeId).Id, GamingToolId, StringComparison.OrdinalIgnoreCase);
}
