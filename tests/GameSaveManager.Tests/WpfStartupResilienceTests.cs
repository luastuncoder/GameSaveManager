using System.Text;
using System.Text.RegularExpressions;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

/// <summary>
/// Startup-resilience contract tests: the launcher must never die silently.
/// Verbatim-string regex patterns throughout — backslashes stay literal, quotes
/// are doubled, and string.Format substitutions avoid interpolation-brace traps.
/// </summary>
public sealed class WpfStartupResilienceTests
{
    private static string AppDir => Path.Combine(FindRepoRoot(), "src", "GameSaveManager.App");
    private static string AppXaml => File.ReadAllText(Path.Combine(AppDir, "App.xaml"), Encoding.UTF8);
    private static string AppCs => File.ReadAllText(Path.Combine(AppDir, "App.xaml.cs"), Encoding.UTF8);
    private static string MainWindowXaml => File.ReadAllText(Path.Combine(AppDir, "MainWindow.xaml"), Encoding.UTF8);
    private static string MainWindowCs => File.ReadAllText(Path.Combine(AppDir, "MainWindow.xaml.cs"), Encoding.UTF8);

    private static IEnumerable<string> AllXamlFiles =>
        Directory.EnumerateFiles(AppDir, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void App_RegistersGlobalExceptionHandlers_AndWritesCrashLogWithFallbackChain()
    {
        Assert.Contains("DispatcherUnhandledException += ", AppCs, StringComparison.Ordinal);
        Assert.Contains("AppDomain.CurrentDomain.UnhandledException += ", AppCs, StringComparison.Ordinal);
        Assert.Contains("WriteCrashLog", AppCs, StringComparison.Ordinal);
        Assert.Contains("e.Handled = true", AppCs, StringComparison.Ordinal);
        Assert.Contains("MessageBox.Show", AppCs, StringComparison.Ordinal);

        // Crash log must survive read-only exe dirs: baseDir -> Desktop -> Downloads chain
        Assert.Contains("AppContext.BaseDirectory, envPaths.Desktop, envPaths.Downloads", AppCs, StringComparison.Ordinal);
        Assert.Contains("GameSaveManager-crash.log", AppCs, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_ShowsWindowBeforeRiskyConfiguration_AndFaultIsolatesEachStartupStep()
    {
        // The constructor must not run config loading; it happens after the window
        // source exists (OnSourceInitialized) so the UI is always on screen.
        var ctorStart = MainWindowCs.IndexOf("public MainWindow()", StringComparison.Ordinal);
        var ctorEnd = MainWindowCs.IndexOf("protected override void OnSourceInitialized", ctorStart, StringComparison.Ordinal);
        var ctorBody = MainWindowCs[ctorStart..ctorEnd];
        Assert.DoesNotContain("LoadInitialConfiguration()", ctorBody, StringComparison.Ordinal);
        Assert.Contains("OnSourceInitialized", MainWindowCs, StringComparison.Ordinal);

        // Config load fault-isolates each step: one failing service can never kill the app.
        var loadStart = MainWindowCs.IndexOf("private void LoadInitialConfiguration()", StringComparison.Ordinal);
        var loadEnd = MainWindowCs.IndexOf("private void RefreshCredentialsAvailability", loadStart, StringComparison.Ordinal);
        var loadBody = MainWindowCs[loadStart..loadEnd];
        Assert.Contains("try", loadBody, StringComparison.Ordinal);
        Assert.Contains("Startup step failed", loadBody, StringComparison.Ordinal);
    }

    [Fact]
    public void SelectedGameCardTrigger_AssignsBrushResource_NeverAColorResource()
    {
        // Runtime crash trap: assigning a Color (CardColorElevated) to a Brush-typed
        // property (Background) throws InvalidOperationException the instant the
        // first selected card renders. Only Brush resources may be assigned.
        Assert.Equal(0, Regex.Count(MainWindowXaml, @"Property=""Background""\s+Value=""\{StaticResource CardColor"));
        Assert.Contains("Value=\"{StaticResource CardElevatedBrush}\"", MainWindowXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgressBarTemplate_UsesStandardTemplatePartNames()
    {
        var styleStart = AppXaml.IndexOf("x:Key=\"GamingProgressStyle\"", StringComparison.Ordinal);
        var styleEnd = AppXaml.IndexOf("x:Key=\"LauncherTabStyle\"", styleStart, StringComparison.Ordinal);
        var style = AppXaml[styleStart..styleEnd];
        Assert.Contains("PART_Track", style, StringComparison.Ordinal);
        Assert.Contains("PART_Indicator", style, StringComparison.Ordinal);
    }

    [Fact]
    public void ScrollViewerStyle_IsExplicitlyKeyed_NeverImplicit()
    {
        // An implicit ScrollViewer style re-templates the ScrollViewers inside
        // RichTextBox/TextBox/ListBox internals — crash-prone. It must be keyed
        // and applied only to the launcher's own scroll surfaces.
        foreach (var match in Regex.Matches(AppXaml, @"<Style[^>]*TargetType=""ScrollViewer""[^>]*>").Cast<Match>())
        {
            Assert.Contains("x:Key=", match.Value);
        }

        Assert.Contains("x:Name=\"OverviewScroll\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"PathsScroll\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ConfigScroll\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("Style=\"{StaticResource DarkScrollViewerStyle}\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Equal(4, Regex.Count(MainWindowXaml, @"Style=""\{StaticResource DarkScrollViewerStyle\}"""));
    }

    [Fact]
    public void XamlResourceReferences_NeverAssignColorResourcesToBrushTypedSlots()
    {
        // Crash #4 root cause ('#FF131822' is not a valid value for property
        // 'Background' in KioskPathPickerWindow.InitializeComponent): <Color>
        // resources assigned to Brush-typed slots throw at first template use.
        //
        // LESSON (the previous sweep was vacuous): its patterns anchored to the
        // closing quote WITHOUT accounting for the '}' between key and quote
        // (text is: {StaticResource CardColor}") so they matched NOTHING, ever.
        // These patterns anchor on the KEY + word boundary and never assume what
        // follows it; they also report file + line for every hit.
        var colorKeys = new List<string>();
        var colorKeyPattern = new Regex(@"<Color\s+x:Key=""([^""]+)""");
        foreach (var file in AllXamlFiles)
        {
            foreach (Match m in colorKeyPattern.Matches(File.ReadAllText(file, Encoding.UTF8)))
            {
                colorKeys.Add(m.Groups[1].Value);
            }
        }

        Assert.True(colorKeys.Count >= 10, "Expected the palette Color resources to exist.");
        var keys = string.Join("|", colorKeys);
        const string brushProps = "Background|Foreground|BorderBrush|Fill|Stroke|OpacityMask|SelectionBrush|CaretBrush";
        var violations = new List<string>();

        var attrPattern = new Regex(
            @"(?<prop>" + brushProps + @")=""[{](?:Static|Dynamic)Resource\s+(?<key>" + keys + @")\b");
        var setterPattern = new Regex(string.Format(
            @"<Setter(?:\s+TargetName=""[^""]+"")?\s+Property=""(?<prop>{0})""\s+Value=""[^""]*(?<key>{1})\b",
            brushProps, keys));

        foreach (var file in AllXamlFiles)
        {
            var xaml = File.ReadAllText(file, Encoding.UTF8);
            var fileName = Path.GetFileName(file);

            foreach (Match m in attrPattern.Matches(xaml))
            {
                var line = xaml[..m.Index].Count(ch => ch == '\n') + 1;
                violations.Add($"{fileName}:{line} — attribute {m.Groups["prop"].Value} references Color resource '{m.Groups["key"].Value}'");
            }

            foreach (Match m in setterPattern.Matches(xaml))
            {
                var line = xaml[..m.Index].Count(ch => ch == '\n') + 1;
                violations.Add($"{fileName}:{line} — Setter on {m.Groups["prop"].Value} references Color resource '{m.Groups["key"].Value}'");
            }
        }

        Assert.True(violations.Count == 0,
            "Color resources assigned to Brush-typed properties:\n" + string.Join("\n", violations));

        // Completeness: every Color resource must be composed into a brush.
        var composedPattern = new Regex(@"<SolidColorBrush\s+x:Key=""[^""]+""\s+Color=""[{]StaticResource (?<key>[A-Za-z]+)}""");
        var composedKeys = composedPattern.Matches(AppXaml).Select(m => m.Groups["key"].Value).ToHashSet();
        foreach (var key in colorKeys)
        {
            Assert.True(composedKeys.Contains(key), $"Color resource '{key}' has no brush composition in App.xaml.");
        }
    }

    [Fact]
    public void Xaml_NeverUsesAttributeSyntaxEasingFunctions()
    {
        // Crash #3 root cause ('BackEase' is not a valid value for EasingFunction):
        // EasingFunction takes an IEasingFunction INSTANCE - there is no string type
        // converter, so attribute syntax EasingFunction="BackEase" throws
        // ArgumentException the instant the template loads. Property-element syntax
        // (<X.EasingFunction><BackEase .../></X.EasingFunction>) is required.
        var attributePattern = new Regex(@"EasingFunction\s*=\s*""(?![{])");
        foreach (var file in AllXamlFiles)
        {
            var xaml = File.ReadAllText(file, Encoding.UTF8);
            var match = attributePattern.Match(xaml);
            Assert.False(match.Success,
                $"{Path.GetFileName(file)} uses invalid attribute-syntax EasingFunction — must use property-element syntax.");
        }

        // The animations do use easing (motion tokens), via element syntax.
        var allXaml = string.Concat(AllXamlFiles.Select(f => File.ReadAllText(f, Encoding.UTF8)));
        Assert.Matches("(?s)EasingMode=\"EaseOut\"", allXaml);
        Assert.Matches("(?s)<BackEase", allXaml);
    }

    [Fact]
    public void GlobalExceptionHandler_DeduplicatesRepeatedErrors_InsteadOfDialogStorms()
    {
        // Crash log #3 showed the same layout exception re-thrown on every resize =>
        // 38 identical dialogs. Each unique error may surface ONE dialog; repeats
        // are logged-only. The handler must still mark exceptions handled.
        Assert.Contains("_recentDialogErrors", AppCs, StringComparison.Ordinal);
        Assert.Contains("HashSet<string>", AppCs, StringComparison.Ordinal);
        Assert.Contains("e.Handled = true", AppCs, StringComparison.Ordinal);
        Assert.Contains("WriteCrashLog(e.Exception)", AppCs, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_HasWorkingCustomTitleBarChrome_AndNeverOpensOffScreen()
    {
        // Crash-log #4 aftermath: the window opened LARGER than the monitor
        // (1080x700 DIP = 1620x1050 px at 150% DPI), pushing the caption buttons
        // and resize borders off-screen. Chrome must be explicit and the window
        // must clamp to the work area before it is shown.
        Assert.Contains("<WindowChrome.WindowChrome>", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("CaptionHeight=\"36\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("ResizeBorderThickness=\"6\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("GlassFrameThickness=\"0\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("UseAeroCaptionButtons=\"False\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("WindowStyle=\"None\"", MainWindowXaml, StringComparison.Ordinal);

        Assert.Contains("x:Name=\"BtnMinimizeWin\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"BtnMaximizeWin\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"BtnCloseWin\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("BtnMinimizeWin.Click", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("BtnMaximizeWin.Click", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("BtnCloseWin.Click", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("TitleBarCaption_MouseLeftButtonDown", MainWindowCs, StringComparison.Ordinal);
        // DragMove fallback lives in the shared chrome helper used by all three windows.
        Assert.Contains("DragMove()", File.ReadAllText(
            Path.Combine(AppDir, "Theme", "WindowChromeBehaviors.cs"), Encoding.UTF8), StringComparison.Ordinal);
        Assert.Contains("ToggleMaximize", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("WindowChrome.IsHitTestVisibleInChrome", MainWindowXaml, StringComparison.Ordinal);

        // Off-screen guard: clamp size + position to the virtual screen on init.
        Assert.Contains("ClampWindowToWorkArea", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("SystemParameters.WorkArea", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("SystemParameters.VirtualScreenLeft", MainWindowCs, StringComparison.Ordinal);
    }

    [Fact]
    public void TrimmedText_AlwaysCarriesFullTextTooltip_AndSidebarHasMinWidth()
    {
        // Cards: every trimming label binds a ToolTip with the full text.
        var templateStart = MainWindowXaml.IndexOf("x:Name=\"GameCardsList\"", StringComparison.Ordinal);
        var templateRegion = MainWindowXaml[templateStart..Math.Min(MainWindowXaml.Length, templateStart + 10000)];
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", templateRegion, StringComparison.Ordinal);
        Assert.Contains("ToolTip=\"{Binding Title}\"", templateRegion, StringComparison.Ordinal);
        Assert.Contains("ToolTip=\"{Binding Status}\"", templateRegion, StringComparison.Ordinal);
        Assert.Contains("ToolTip=\"{Binding BadgeText}\"", templateRegion, StringComparison.Ordinal);

        // Hero + paths: tooltips are set alongside the text in code-behind.
        Assert.Contains("LblHeroGameTitle.ToolTip =", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("LblSaveStats.ToolTip =", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("LblResolvedSavePath.ToolTip =", MainWindowCs, StringComparison.Ordinal);

        // Sidebar minimum width (clamped responsive column can never collapse).
        Assert.Contains("MinWidth=\"232\"", MainWindowXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Tab3_SyncSummaryCard_FillsDeadSpaceWithRealContent()
    {
        Assert.Contains("x:Name=\"SyncSummaryCard\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"LblSummaryProfiles\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"LblSummaryLastSync\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"LblSummaryConfigPath\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("RefreshSyncSummary", MainWindowCs, StringComparison.Ordinal);
    }

    [Fact]
    public void HexColorParser_HandlesThemeFormats_AndFallsBackForGarbage()
    {
        Assert.True(HexColorParser.TryParse("#76B900", out var green, out _));
        Assert.Equal((0x76, 0xB9, 0x00), (green.R, green.G, green.B));

        Assert.True(HexColorParser.TryParse("76B900", out var noHash, out _));
        Assert.Equal(green, noHash);

        Assert.True(HexColorParser.TryParse("#FF76B900", out var argb, out _)); // alpha ignored
        Assert.Equal(green, argb);

        Assert.True(HexColorParser.TryParse("  #76b900  ", out var spaced, out _)); // trimmed + case
        Assert.Equal(green, spaced);

        Assert.False(HexColorParser.TryParse("not-a-color", out _, out var failure));
        Assert.False(HexColorParser.TryParse("", out _, out _));
        Assert.False(HexColorParser.TryParse("#12345", out _, out _));
        Assert.False(HexColorParser.TryParse("#GGGGGG", out _, out _));
        Assert.Contains("hex", failure, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WpfCode_UsesSafeHexParser_NeverRawColorConverterOnThemeStrings()
    {
        Assert.DoesNotContain("ColorConverter.ConvertFromString", MainWindowCs, StringComparison.Ordinal);
        Assert.DoesNotContain("ColorConverter.ConvertFromString", File.ReadAllText(
            Path.Combine(AppDir, "Theme", "CoverImageLoader.cs"), Encoding.UTF8), StringComparison.Ordinal);
        Assert.Contains("HexColorParser.TryParse", MainWindowCs, StringComparison.Ordinal);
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
