using System.Drawing;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App.Theme;

/// <summary>Prominent segmented switcher for the two UI modes.</summary>
public sealed class UiModeSwitcher : FlowLayoutPanel
{
    private readonly RoundedButton _btnGaming = new();
    private readonly RoundedButton _btnAgent = new();

    public string SelectedModeId { get; private set; } = UiModeService.GamingToolId;

    public event EventHandler<string>? ModeChanged;

    public UiModeSwitcher()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FlowDirection = FlowDirection.LeftToRight;
        WrapContents = false;
        BackColor = DarkPalette.Elevated;
        Margin = new Padding(0, 0, 0, 0);

        _btnGaming.Text = "Gaming Tool";
        _btnGaming.MinimumSize = new Size(110, 30);
        _btnGaming.Padding = new Padding(10, 2, 10, 2);
        _btnGaming.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold);
        _btnGaming.Margin = new Padding(0, 0, 4, 0);

        _btnAgent.Text = "Agent's Choice";
        _btnAgent.MinimumSize = new Size(120, 30);
        _btnAgent.Padding = new Padding(10, 2, 10, 2);
        _btnAgent.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold);
        _btnAgent.Margin = Padding.Empty;

        _btnGaming.Click += (_, _) => Select(UiModeService.GamingToolId);
        _btnAgent.Click += (_, _) => Select(UiModeService.AgentChoiceId);

        Controls.Add(_btnGaming);
        Controls.Add(_btnAgent);
        RefreshStyles();
    }

    public void SetMode(string modeId, bool raiseEvent = false)
    {
        var resolved = UiModeService.NormalizeModeId(modeId);
        var changed = !string.Equals(SelectedModeId, resolved, StringComparison.OrdinalIgnoreCase);
        SelectedModeId = resolved;
        RefreshStyles();
        if (changed && raiseEvent)
        {
            ModeChanged?.Invoke(this, SelectedModeId);
        }
    }

    private void Select(string modeId)
    {
        if (string.Equals(SelectedModeId, modeId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SelectedModeId = UiModeService.NormalizeModeId(modeId);
        RefreshStyles();
        ModeChanged?.Invoke(this, SelectedModeId);
    }

    private void RefreshStyles()
    {
        var gamingSelected = string.Equals(SelectedModeId, UiModeService.GamingToolId, StringComparison.OrdinalIgnoreCase);
        if (gamingSelected)
        {
            _btnGaming.ApplyAccent(DarkPalette.ParseHex("#76B900"));
            _btnAgent.ApplyGhost();
        }
        else
        {
            _btnAgent.ApplyAccent(DarkPalette.ParseHex("#8B5CF6"));
            _btnGaming.ApplyGhost();
        }
    }

    public void ApplyAccent(Color accent)
    {
        var gamingSelected = string.Equals(SelectedModeId, UiModeService.GamingToolId, StringComparison.OrdinalIgnoreCase);
        if (gamingSelected)
        {
            _btnGaming.ApplyAccent(accent);
        }
        else
        {
            _btnAgent.ApplyAccent(accent);
        }
    }
}
