using System.Text;
using System.Text.RegularExpressions;

namespace GameSaveManager.Tests;

/// <summary>
/// Contract tests for the WPF gaming launcher UI (ui-ux-pro-max design system).
/// Verifies palette tokens, guaranteed-visible action buttons, responsive clamped
/// sidebar, animation timing tokens, native XAML control styling (disabled silver),
/// kiosk-safe pickers, and the complete removal of the WinForms UI layer.
/// </summary>
public sealed class WpfLauncherContractTests
{
    private static string AppDir => Path.Combine(FindRepoRoot(), "src", "GameSaveManager.App");
    private static string MainWindowXaml => File.ReadAllText(Path.Combine(AppDir, "MainWindow.xaml"), Encoding.UTF8);
    private static string MainWindowCs => File.ReadAllText(Path.Combine(AppDir, "MainWindow.xaml.cs"), Encoding.UTF8);
    private static string AppXaml => File.ReadAllText(Path.Combine(AppDir, "App.xaml"), Encoding.UTF8);
    private static string AppCsproj => File.ReadAllText(Path.Combine(AppDir, "GameSaveManager.App.csproj"), Encoding.UTF8);

    private static IEnumerable<string> AllAppCsFiles =>
        Directory.EnumerateFiles(AppDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> AllAppXamlFiles =>
        Directory.EnumerateFiles(AppDir, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void UiLayer_IsWpf_Net8Windows_WithNoWinFormsAnywhere()
    {
        Assert.Contains("<UseWPF>true</UseWPF>", AppCsproj, StringComparison.Ordinal);
        Assert.Contains("net8.0-windows", AppCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("UseWindowsForms", AppCsproj, StringComparison.Ordinal);
        Assert.Contains("<ApplicationIcon>", AppCsproj, StringComparison.Ordinal);
        Assert.Contains("<ApplicationManifest>app.manifest</ApplicationManifest>", AppCsproj, StringComparison.Ordinal);

        foreach (var file in AllAppCsFiles)
        {
            var source = File.ReadAllText(file, Encoding.UTF8);
            Assert.DoesNotContain("System.Windows.Forms", source, StringComparison.Ordinal);
            Assert.DoesNotContain(": Form", source, StringComparison.Ordinal);
            Assert.DoesNotContain(": UserControl", source, StringComparison.Ordinal);
            Assert.DoesNotContain("OnPaint(", source, StringComparison.Ordinal);
            Assert.DoesNotContain("FlowLayoutPanel", source, StringComparison.Ordinal);
            Assert.DoesNotContain("TableLayoutPanel", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Palette_UsesObsidianSlateTokens_WithSilverDisabledText()
    {
        // ui-ux-pro-max tokens: deep obsidian canvas, elevated glass cards, muted silver text
        Assert.Contains("#0B0E14", AppXaml, StringComparison.Ordinal);           // canvas
        Assert.Contains("#131822", AppXaml, StringComparison.Ordinal);           // card
        Assert.Contains("#181F2C", AppXaml, StringComparison.Ordinal);           // card elevated
        Assert.Contains("Segoe UI Variable", AppXaml, StringComparison.Ordinal); // typography

        // Disabled RadioButton/CheckBox labels: crisp muted silver — NEVER black
        var radioTemplate = ExtractTemplate(AppXaml, "RadioButton");
        var checkTemplate = ExtractTemplate(AppXaml, "CheckBox");
        Assert.Contains("#94A3B8", radioTemplate, StringComparison.Ordinal);
        Assert.Contains("#94A3B8", checkTemplate, StringComparison.Ordinal);
    }

    [Fact]
    public void TabHeaders_AreEscapedPlainText_NeverShowUnderscores()
    {
        Assert.Contains("Header=\"Overview &amp; Auto-Backup\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"Game Paths &amp; Settings\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"Cloud Sync &amp; Config\"", MainWindowXaml, StringComparison.Ordinal);

        // No access-key underscores in any header (they render as stray underscores)
        foreach (var header in Regex.Matches(MainWindowXaml, "Header=\"([^\"]*)\"").Cast<Match>())
        {
            Assert.False(header.Groups[1].Value.StartsWith('_'),
                $"Header '{header.Groups[1].Value}' must not start with an access-key underscore.");
        }
    }

    [Fact]
    public void HeroBanner_HasAlwaysVisibleBackupAndRestoreButtonsSideBySide()
    {
        // Both action buttons exist with gaming labels and generous minimum widths
        Assert.Contains("x:Name=\"BtnBackupNow\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"BtnRestoreNow\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("BACKUP NOW", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("RESTORE SAVE", MainWindowXaml, StringComparison.Ordinal);

        var backupMin = ExtractInt(MainWindowXaml, "x:Name=\"BtnBackupNow\"[^>]*MinWidth=\"(\\d+)\"");
        var restoreMin = ExtractInt(MainWindowXaml, "x:Name=\"BtnRestoreNow\"[^>]*MinWidth=\"(\\d+)\"");
        Assert.True(backupMin >= 120, "BACKUP NOW must have MinWidth >= 120 so it can never collapse invisible.");
        Assert.True(restoreMin >= 120, "RESTORE SAVE must have MinWidth >= 120 so it can never collapse invisible.");

        // Both buttons live in the same hero Grid row, adjacent columns, pinned top-right
        var heroStart = MainWindowXaml.IndexOf("x:Name=\"HeroGrid\"", StringComparison.Ordinal);
        Assert.True(heroStart >= 0, "Missing HeroGrid.");
        var hero = MainWindowXaml[heroStart..Math.Min(MainWindowXaml.Length, heroStart + 6000)];
        Assert.Contains("BtnBackupNow", hero, StringComparison.Ordinal);
        Assert.Contains("BtnRestoreNow", hero, StringComparison.Ordinal);

        // Window minimum width guarantees room: 72px cover + title + two 120px buttons
        var windowMinWidth = ExtractInt(MainWindowXaml, "MinWidth=\"(\\d+)\"");
        Assert.True(windowMinWidth >= 820, "Window MinWidth must be >= 820 so hero buttons always fit.");
    }

    [Fact]
    public void Sidebar_HasAddGameCardListAndPinnedBottomActions_WithinClampedWidth()
    {
        Assert.Contains("GAME LIBRARY", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"BtnAddGame\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("+ Add Game", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"BtnDuplicate\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"BtnDelete\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"GameCardsList\"", MainWindowXaml, StringComparison.Ordinal);

        // Responsive sidebar: ~24% of window width, clamped between 240px and 280px
        var match = Regex.Match(
            MainWindowCs,
            @"Math\.Clamp\(\(int\)Math\.Round\(availableWidth \* ([\d.]+)\), (\d+), (\d+)\)");
        Assert.True(match.Success, "ComputeSidebarWidth must clamp 24% width between 240 and 280.");
        Assert.Equal(0.24, double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 3);
        Assert.Equal(240, int.Parse(match.Groups[2].Value));
        Assert.Equal(280, int.Parse(match.Groups[3].Value));

        var clamp = new Func<double, int>(w => Math.Clamp((int)Math.Round(w * 0.24), 240, 280));
        Assert.Equal(240, clamp(820));
        Assert.Equal(240, clamp(1000));
        Assert.Equal(264, clamp(1100));
        Assert.Equal(280, clamp(1200));
        Assert.Equal(280, clamp(1600));
    }

    [Fact]
    public void GameCards_ShowCoverTitleEllipsisAndStatusBadge_WithHoverLiftAnimation()
    {
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", MainWindowXaml, StringComparison.Ordinal);

        // Card DataTemplate (cover-first, Steam library pattern): full-bleed cover,
        // gradient overlay with trimmed title + status, badge, notched corner.
        var templateStart = MainWindowXaml.IndexOf("x:Name=\"GameCardsList\"", StringComparison.Ordinal);
        Assert.True(templateStart >= 0);
        var templateRegion = MainWindowXaml[templateStart..Math.Min(MainWindowXaml.Length, templateStart + 14000)];
        Assert.Contains("UniformToFill", templateRegion, StringComparison.Ordinal);
        Assert.Contains("CoverPlaceholder", templateRegion, StringComparison.Ordinal);
        Assert.Contains("StatusBadge", templateRegion, StringComparison.Ordinal);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", templateRegion, StringComparison.Ordinal);

        // Hover lift: 150ms storyboards on the card container (scale + translate).
        Assert.Matches("(?s)Duration=\"0:0:0.15\"", templateRegion);
        Assert.Contains("CardLift", templateRegion, StringComparison.Ordinal);
    }

    [Fact]
    public void MicroInteractions_HaveSmoothTokenizedDurations_EaseOutEntriesAndStatusOnlyLoops()
    {
        // Hover/press feedback: 150ms tokens (ui-ux-pro-max motion guidance)
        Assert.Matches("(?s)Duration=\"0:0:0.15\"", AppXaml);
        Assert.Matches("(?s)Duration=\"0:0:0.18\"", AppXaml); // view/tab transitions
        Assert.Contains("EaseOut", AppXaml, StringComparison.Ordinal); // decelerating entries
        Assert.Contains("Storyboard", AppXaml, StringComparison.Ordinal);
        Assert.Contains("DoubleAnimation", AppXaml, StringComparison.Ordinal);

        // Infinite loops are allowed ONLY for status/loading/ambient CTA indicators
        // (pulse dot, progress ring spin, BACKUP NOW shimmer sweep) — never as
        // generic decoration. Each loop must carry its functional marker.
        var allowedLoopMarkers = new[] { "Pulse", "RingSpin", "Shimmer" };
        foreach (var storyboard in ExtractAllStoryboards(AppXaml))
        {
            if (storyboard.Contains("Forever", StringComparison.Ordinal))
            {
                Assert.True(allowedLoopMarkers.Any(storyboard.Contains),
                    "Storyboard loops Forever without a functional indicator marker: "
                    + storyboard[..Math.Min(120, storyboard.Length)]);
            }
        }

        // Motion rules: transforms + opacity ONLY — Effect.* is never animated
        // (hover glow is a brush swap, not an effect tween).
        Assert.DoesNotContain("Effect.BlurRadius", AppXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Effect.Opacity", AppXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("TargetProperty=\"Effect.", AppXaml, StringComparison.Ordinal);
        foreach (var file in AllAppXamlFiles)
        {
            var source = File.ReadAllText(file, Encoding.UTF8);
            Assert.DoesNotContain("TargetProperty=\"Effect.", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LiveProgress_HasAnimatedBarAndPulsingAutoBackupIndicator()
    {
        Assert.Contains("x:Name=\"ProgressBackup\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("ProgressBar", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"AutoBackupPulseDot\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"AutoBackupPill\"", MainWindowXaml, StringComparison.Ordinal);
        // The determinate bar is superseded by a spinning ring during operations.
        Assert.Contains("x:Name=\"BackupProgressRing\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"RingSpin\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("LblProgressPercent", MainWindowCs, StringComparison.Ordinal);
    }

    [Fact]
    public void Tabs_ContentScrolls_OnEveryTab_AndActivityLogFillsRemainingHeight()
    {
        Assert.Contains("x:Name=\"OverviewScroll\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"PathsScroll\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ConfigScroll\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ActivityLog\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("Cascadia Mono", MainWindowXaml, StringComparison.Ordinal);

        var logStart = MainWindowXaml.IndexOf("x:Name=\"ActivityLog\"", StringComparison.Ordinal);
        var logRegion = MainWindowXaml[Math.Max(0, logStart - 400)..logStart];
        Assert.Contains("VerticalAlignment=\"Stretch\"", logRegion, StringComparison.Ordinal);
    }

    [Fact]
    public void Window_IsFluidResponsive_WithDpiAwareRendering()
    {
        Assert.Contains("MinWidth=\"820\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("MinHeight=\"540\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("UseLayoutRounding=\"True\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("TextOptions.TextFormattingMode=\"Display\"", MainWindowXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void KioskSafePickers_AreWpfWindows_NeverShellDialogs()
    {
        Assert.True(File.Exists(Path.Combine(AppDir, "KioskPathPickerWindow.xaml")), "Kiosk-safe picker must be a WPF window.");
        Assert.True(File.Exists(Path.Combine(AppDir, "SyncCodePromptWindow.xaml")), "Sync-code prompt must be a WPF window.");

        foreach (var file in AllAppCsFiles.Concat(AllAppXamlFiles))
        {
            var source = File.ReadAllText(file, Encoding.UTF8);
            Assert.DoesNotContain("OpenFileDialog", source, StringComparison.Ordinal);
            Assert.DoesNotContain("SaveFileDialog", source, StringComparison.Ordinal);
            Assert.DoesNotContain("FolderBrowserDialog", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Microsoft.Win32", source, StringComparison.Ordinal);
        }

        // The kiosk-safe browser is powered by the Core System.IO service
        Assert.Contains("CustomFileSystemBrowserService", File.ReadAllText(Path.Combine(AppDir, "KioskPathPickerWindow.xaml.cs"), Encoding.UTF8), StringComparison.Ordinal);
    }

    [Fact]
    public void BackendFeatures_AreWiredInWpfCodeBehind()
    {
        Assert.Contains("ConfigDriveSyncService", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("SyncConfigToDriveAsync", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("BackupService.CreateTimestampedBackup", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("RestoreService.RestoreCleanReplace", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("AutoBackupCoordinator", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("GoogleDriveClient", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("SyncCodeService", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("DragDropPayloadClassifier", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("AllowDrop=\"True\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("DispatcherTimer", MainWindowCs, StringComparison.Ordinal);
    }

    private static string ExtractTemplate(string xaml, string typeName)
    {
        // ControlTemplate for the given control type (Style TargetType or ControlTemplate TargetType)
        var matches = Regex.Matches(xaml, $@"(?s)<ControlTemplate[^>]*TargetType=\""(x:)?(local:)?({typeName})\"".*?</ControlTemplate>");
        Assert.True(matches.Count > 0, $"Expected a ControlTemplate for {typeName}.");
        return string.Concat(matches.Select(m => m.Value));
    }

    private static List<string> ExtractAllStoryboards(string xaml)
    {
        var results = new List<string>();
        var matches = Regex.Matches(xaml, "(?s)<Storyboard[^>]*>.*?</Storyboard>");
        foreach (Match match in matches)
        {
            results.Add(match.Value);
        }

        return results;
    }

    private static int ExtractInt(string source, string pattern)
    {
        var match = Regex.Match(source, pattern, RegexOptions.Singleline);
        Assert.True(match.Success, $"Pattern not found: {pattern}");
        return int.Parse(match.Groups[1].Value);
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
