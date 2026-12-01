using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;

namespace GameSaveManager.Tests;

/// <summary>
/// Contract tests for the single cohesive gaming launcher UI.
/// The dual Gaming Tool / Agent's Choice mode system is gone; one layout ships.
/// Overlap-freedom is verified with real <see cref="Rectangle.IntersectsWith(Rectangle)"/>
/// math across simulated DPI scales (WinForms controls cannot be instantiated off-Windows).
/// </summary>
public sealed class SingleLauncherLayoutTests
{
    [Fact]
    public void DualUiModeSystem_IsCompletelyRemoved()
    {
        var repoRoot = FindRepoRoot();
        foreach (var removed in new[]
                 {
                     Path.Combine("src", "GameSaveManager.App", "Theme", "UiModeSwitcher.cs"),
                     Path.Combine("src", "GameSaveManager.App", "Theme", "DarkRadioButton.cs"),
                     Path.Combine("src", "GameSaveManager.App", "Theme", "DarkCheckBox.cs"),
                     Path.Combine("src", "GameSaveManager.Core", "Services", "UiModeService.cs")
                 })
        {
            Assert.False(File.Exists(Path.Combine(repoRoot, removed)), $"Mode file must be deleted: {removed}");
        }

        var mainForm = ReadAppSource("Forms", "MainForm.cs");
        foreach (var token in new[]
                 {
                     "UiModeSwitcher", "UiModeService", "UiModeId", "RebuildLayoutForMode",
                     "SwitchUiMode", "_currentRoot", "_retiredRoots", "_rightWorkspaceScrollPanel",
                     "SyncRightWorkspaceScrollLayout", "BuildGamingLayout", "BuildAgentLayout"
                 })
        {
            Assert.DoesNotContain(token, mainForm, StringComparison.Ordinal);
        }

        foreach (var coreFile in Directory.EnumerateFiles(
                     Path.Combine(repoRoot, "src", "GameSaveManager.Core"), "*.cs", SearchOption.AllDirectories))
        {
            var coreSource = File.ReadAllText(coreFile, Encoding.UTF8);
            Assert.DoesNotContain("UiModeId", coreSource, StringComparison.Ordinal);
            Assert.DoesNotContain("UiModeService", coreSource, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RadioAndCheckbox_AreNativeControls_NeverCustomPainted()
    {
        var appDir = Path.Combine(FindRepoRoot(), "src", "GameSaveManager.App");
        foreach (var file in Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(file, Encoding.UTF8);
            Assert.DoesNotContain(": CheckBox", source, StringComparison.Ordinal);
            Assert.DoesNotContain(": RadioButton", source, StringComparison.Ordinal);
        }

        var mainForm = ReadAppSource("Forms", "MainForm.cs");
        Assert.Contains("private readonly RadioButton _rbHybridMode = new();", mainForm, StringComparison.Ordinal);
        Assert.Contains("private readonly RadioButton _rbDirectApiMode = new();", mainForm, StringComparison.Ordinal);
        Assert.Contains("private readonly CheckBox _chkAutoBackup = new();", mainForm, StringComparison.Ordinal);

        // Spec styling for the native controls:
        Assert.Contains("ForeColor = Color.FromArgb(226, 232, 240)", mainForm, StringComparison.Ordinal);
        Assert.Contains("Font = new Font(\"Segoe UI\", 9.5F)", mainForm, StringComparison.Ordinal);
    }

    [Fact]
    public void BackupRows_LiveInDistinctVerticalTableRows_NeverTheSameCoordinates()
    {
        var mainForm = ReadAppSource("Forms", "MainForm.cs");

        // Radio 1 owns row 0; radio 2 row 1 (with inline Re-check button + credentials badge);
        // auto-backup row 2 — one logical control set per TableLayoutPanel row.
        Assert.Contains("root.Controls.Add(_rbHybridMode, 0, 0);", mainForm, StringComparison.Ordinal);
        Assert.Contains("root.Controls.Add(_directApiRow, 0, 1);", mainForm, StringComparison.Ordinal);
        Assert.Contains("root.Controls.Add(_autoBackupRow, 0, 2);", mainForm, StringComparison.Ordinal);
        Assert.Contains("directRow.Controls.Add(_rbDirectApiMode, 0, 0);", mainForm, StringComparison.Ordinal);
        Assert.Contains("directRow.Controls.Add(_btnRefreshCredentials, 1, 0);", mainForm, StringComparison.Ordinal);
        Assert.Contains("autoRow.Controls.Add(_chkAutoBackup, 0, 0);", mainForm, StringComparison.Ordinal);
        Assert.Contains("autoRow.Controls.Add(_cmbAutoBackupMinutes, 1, 0);", mainForm, StringComparison.Ordinal);
        Assert.Contains("autoRow.Controls.Add(_lblAutoBackupHint, 2, 0);", mainForm, StringComparison.Ordinal);

        // Every overview row is an explicit AutoSize TableLayoutPanel row.
        var overviewStart = mainForm.IndexOf("private Control BuildOverviewTab", StringComparison.Ordinal);
        var overviewEnd = mainForm.IndexOf("private Control BuildPathsTab", overviewStart, StringComparison.Ordinal);
        var overview = mainForm[overviewStart..overviewEnd];
        Assert.Contains("RowStyles.Add(new RowStyle(SizeType.AutoSize))", overview, StringComparison.Ordinal);
    }

    [Fact]
    public void HeaderBar_HasWordmarkBadgeSyncPillThemeDropdownAndQuickConfigButton()
    {
        var mainForm = ReadAppSource("Forms", "MainForm.cs");
        Assert.Contains("\"GAMESAVEMANAGER\"", mainForm, StringComparison.Ordinal);
        Assert.Contains("\"CLOUD SAVE LAUNCHER\"", mainForm, StringComparison.Ordinal);
        Assert.Contains("_lblWordmarkBadge", mainForm, StringComparison.Ordinal);
        Assert.Contains("badgeRow.Controls.Add(_lblSyncStatus);", mainForm, StringComparison.Ordinal);
        Assert.Contains("rightRow.Controls.Add(_cmbAccentTheme);", mainForm, StringComparison.Ordinal);
        Assert.Contains("rightRow.Controls.Add(_btnQuickConfigSync);", mainForm, StringComparison.Ordinal);
        Assert.Contains("_btnQuickConfigSync.Click", mainForm, StringComparison.Ordinal);
        Assert.Contains("_tabsMain.SelectedIndex = 2;", mainForm, StringComparison.Ordinal);
    }

    [Fact]
    public void Sidebar_HasLibraryHeaderAddGameScrollableCardsAndBottomActions()
    {
        var mainForm = ReadAppSource("Forms", "MainForm.cs");
        Assert.Contains("\"GAME LIBRARY\"", mainForm, StringComparison.Ordinal);
        Assert.Contains("ConfigureAccentButton(_btnNewProfile, \"+ Add Game\");", mainForm, StringComparison.Ordinal);
        Assert.Contains("ConfigureSecondaryButton(_btnDuplicateProfile, \"Duplicate\");", mainForm, StringComparison.Ordinal);
        Assert.Contains("ConfigureSecondaryButton(_btnDeleteProfile, \"Delete\");", mainForm, StringComparison.Ordinal);
        Assert.Contains("bottomRow.Controls.Add(_btnDuplicateProfile, 0, 0);", mainForm, StringComparison.Ordinal);
        Assert.Contains("bottomRow.Controls.Add(_btnDeleteProfile, 1, 0);", mainForm, StringComparison.Ordinal);
        Assert.Contains("_profileCardsHost.AutoScroll = true;", mainForm, StringComparison.Ordinal);
    }

    [Fact]
    public void SidebarWidth_IsProportional24Percent_ClampedBetween230And300()
    {
        var mainForm = ReadAppSource("Forms", "MainForm.cs");
        var match = Regex.Match(mainForm, @"Math\.Clamp\(\(int\)Math\.Round\(availableWidth \* ([\d.]+)\), (\d+), (\d+)\)");
        Assert.True(match.Success, "ComputeSidebarWidth must clamp rounded 24% width between 230 and 300.");

        var factor = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var min = int.Parse(match.Groups[2].Value);
        var max = int.Parse(match.Groups[3].Value);
        Assert.Equal(0.24, factor, 3);
        Assert.Equal(230, min);
        Assert.Equal(300, max);

        // Replicate the clamp math at multiple window widths (simulated resize).
        Assert.Equal(230, Clamp(Math.Round(820 * factor), min, max));
        Assert.Equal(240, Clamp(Math.Round(1000 * factor), min, max));
        Assert.Equal(276, Clamp(Math.Round(1150 * factor), min, max));
        Assert.Equal(300, Clamp(Math.Round(1250 * factor), min, max));
        Assert.Equal(300, Clamp(Math.Round(1600 * factor), min, max));
    }

    [Fact]
    public void HeroCard_HasLargeCoverTitleStatsPillAndPinnedActionButtons()
    {
        var mainForm = ReadAppSource("Forms", "MainForm.cs");
        Assert.Contains("_picCoverPreview.Size = new Size(72, 72);", mainForm, StringComparison.Ordinal);
        Assert.Contains("Font = new Font(\"Segoe UI Semibold\", 15F", mainForm, StringComparison.Ordinal);
        Assert.Contains("infoStack.Controls.Add(_lblHeroGameTitle, 0, 0);", mainForm, StringComparison.Ordinal);
        Assert.Contains("infoStack.Controls.Add(_lblSaveStats, 0, 1);", mainForm, StringComparison.Ordinal);
        Assert.Contains("infoStack.Controls.Add(_lblGameStatusPill, 0, 2);", mainForm, StringComparison.Ordinal);
        Assert.Contains("ConfigurePrimaryHeroButton(_btnBackupNow, \"BACKUP NOW\");", mainForm, StringComparison.Ordinal);
        Assert.Contains("ConfigurePrimaryHeroButton(_btnRestoreNow, \"RESTORE SAVE\");", mainForm, StringComparison.Ordinal);
        Assert.Contains("actionButtons.Controls.Add(_btnBackupNow, 0, 0);", mainForm, StringComparison.Ordinal);
        Assert.Contains("actionButtons.Controls.Add(_btnRestoreNow, 1, 0);", mainForm, StringComparison.Ordinal);
    }

    [Fact]
    public void WorkspaceTabs_AreTheThreeSpecifiedTabs_WithScrollableContent()
    {
        var mainForm = ReadAppSource("Forms", "MainForm.cs");
        Assert.Contains("new TabPage(\"Overview & Auto-Backup\")", mainForm, StringComparison.Ordinal);
        Assert.Contains("new TabPage(\"Game Paths & Settings\")", mainForm, StringComparison.Ordinal);
        Assert.Contains("new TabPage(\"Cloud Sync & Config\")", mainForm, StringComparison.Ordinal);

        foreach (var builder in new[] { "BuildOverviewTab", "BuildPathsTab", "BuildConfigTab" })
        {
            var start = mainForm.IndexOf($"private Control {builder}", StringComparison.Ordinal);
            Assert.True(start >= 0, $"Missing builder {builder}");
            var end = mainForm.IndexOf("private ", start + 10, StringComparison.Ordinal);
            Assert.Contains("AutoScroll = true", mainForm[start..end], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ActivityLog_DockFillMonospaceTerminal_InOverviewTab()
    {
        var mainForm = ReadAppSource("Forms", "MainForm.cs");
        Assert.Contains("_txtActivityLog.Dock = DockStyle.Fill;", mainForm, StringComparison.Ordinal);
        Assert.Contains("Font = new Font(\"Cascadia Mono\", 9F", mainForm, StringComparison.Ordinal);
    }

    [Fact]
    public void GameCard_GeometryHasNoOverlaps_AtAnySimulatedDpiScale()
    {
        var card = ReadAppSource("Theme", "GameCardControl.cs");

        var height = ExtractInt(card, @"Height = (\d+);");
        Assert.Equal(76, height);

        var cover = ParseRect(card, @"_picCover\.Location = new Point\((\d+), (\d+)\);\s*_picCover\.Size = new Size\((\d+), (\d+)\)");
        var title = ParseRect(card, @"_lblTitle\.Location = new Point\((\d+), (\d+)\);\s*_lblTitle\.Size = new Size\((\d+), (\d+)\)");
        var subtitle = ParseRect(card, @"_lblSubtitle\.Location = new Point\((\d+), (\d+)\);\s*_lblSubtitle\.Size = new Size\((\d+), (\d+)\)");

        // Real Bounds.IntersectsWith checks across multiple simulated DPI scales —
        // geometry must stay overlap-free at 100%, 125%, 150% and 200% scaling.
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
        {
            var cardBounds = new Rectangle(0, 0, Round(280 * scale), Round(height * scale));
            var coverBounds = Scale(cover, scale);
            var titleBounds = Scale(title, scale);
            var subtitleBounds = Scale(subtitle, scale);

            Assert.False(coverBounds.IntersectsWith(titleBounds), $"cover/title overlap at {scale:P0} DPI");
            Assert.False(coverBounds.IntersectsWith(subtitleBounds), $"cover/subtitle overlap at {scale:P0} DPI");
            Assert.False(titleBounds.IntersectsWith(subtitleBounds), $"title/subtitle overlap at {scale:P0} DPI");

            Assert.True(cardBounds.Contains(coverBounds), $"cover escapes card at {scale:P0} DPI");
            Assert.True(cardBounds.Contains(titleBounds), $"title escapes card at {scale:P0} DPI");
            Assert.True(cardBounds.Contains(subtitleBounds), $"subtitle escapes card at {scale:P0} DPI");
        }
    }

    [Fact]
    public void MainForm_UsesFluidLayoutRules_Only()
    {
        var mainForm = ReadAppSource("Forms", "MainForm.cs");
        Assert.Contains("AutoScaleMode = AutoScaleMode.Dpi", mainForm, StringComparison.Ordinal);
        Assert.Contains("MinimumSize = new Size(820, 540)", mainForm, StringComparison.Ordinal);
        Assert.Contains("AutoScroll = true", mainForm, StringComparison.Ordinal);

        // Absolute positioning and size-collapsing flow configs are banned at the
        // layout level — two controls must never be placed at the same coordinates.
        Assert.DoesNotContain("Location = new Point(", mainForm, StringComparison.Ordinal);
        Assert.DoesNotContain("WrapContents = false", mainForm, StringComparison.Ordinal);
    }

    private static int Clamp(double value, int min, int max) => Math.Clamp((int)value, min, max);

    private static int Round(double value) => (int)Math.Round(value);

    private static Rectangle Scale(Rectangle rect, double scale) => new(
        Round(rect.X * scale),
        Round(rect.Y * scale),
        Round(rect.Width * scale),
        Round(rect.Height * scale));

    private static int ExtractInt(string source, string pattern)
    {
        var match = Regex.Match(source, pattern);
        Assert.True(match.Success, $"Pattern not found: {pattern}");
        return int.Parse(match.Groups[1].Value);
    }

    private static Rectangle ParseRect(string source, string pattern)
    {
        var match = Regex.Match(source, pattern);
        Assert.True(match.Success, $"Pattern not found: {pattern}");
        return new Rectangle(
            int.Parse(match.Groups[1].Value),
            int.Parse(match.Groups[2].Value),
            int.Parse(match.Groups[3].Value),
            int.Parse(match.Groups[4].Value));
    }

    private static string ReadAppSource(params string[] parts)
    {
        var path = Path.Combine([FindRepoRoot(), "src", "GameSaveManager.App", ..parts]);
        return File.ReadAllText(path, Encoding.UTF8);
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "GameSaveManager.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate GameSaveManager.sln above test output directory.");
    }
}
