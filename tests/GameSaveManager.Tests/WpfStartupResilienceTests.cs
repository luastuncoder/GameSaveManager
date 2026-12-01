using System.Text;
using System.Text.RegularExpressions;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

/// <summary>
/// Startup-resilience contract tests: the launcher must never die silently.
/// The window shows before any risky configuration work, every startup step is
/// individually fault-isolated, global exception handlers write a crash log and
/// surface the error, and known runtime type-mismatch traps are banned from XAML.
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
        Assert.Contains("AppendLog($\"Startup step failed", loadBody, StringComparison.Ordinal);
    }

    [Fact]
    public void SelectedGameCardTrigger_AssignsBrushResource_NeverAColorResource()
    {
        // Runtime crash trap: assigning a Color (CardColorElevated) to a Brush-typed
        // property (Background) throws InvalidOperationException the instant the
        // first selected card renders. Only Brush resources may be assigned.
        Assert.Equal(0, Regex.Count(MainWindowXaml, "Property=\"Background\"\\s+Value=\"\\{StaticResource CardColor"));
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
        foreach (var match in Regex.Matches(AppXaml, "<Style[^>]*TargetType=\"ScrollViewer\"[^>]*>").Cast<Match>())
        {
            Assert.Contains("x:Key=", match.Value);
        }

        Assert.Contains("x:Name=\"OverviewScroll\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"PathsScroll\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ConfigScroll\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("Style=\"{StaticResource DarkScrollViewerStyle}\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Equal(4, Regex.Count(MainWindowXaml, "Style=\"\\{StaticResource DarkScrollViewerStyle\\}\""));
    }

    [Fact]
    public void XamlResourceReferences_NeverAssignColorResourcesToBrushTypedSlots()
    {
        // Crash-log root cause (#FF181F2C is not a valid value for Background):
        // <Color> resources pushed into Brush-typed slots (Background/Foreground/
        // BorderBrush/Fill/Stroke) throw at first template application. The ONLY
        // valid use of a Color resource is composing a brush via <SolidColorBrush
        // Color="{StaticResource ...}"/>. This scans every XAML file so the whole
        // bug class is dead, not just each individually-found instance.
        var colorKeys = new List<string>();
        foreach (var file in AllXamlFiles)
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(file, Encoding.UTF8), "<Color\\s+x:Key=\"([^\"]+)\""))
            {
                colorKeys.Add(m.Groups[1].Value);
            }
        }

        Assert.True(colorKeys.Count >= 10, "Expected the palette Color resources to exist.");
        var brushSlotPattern = string.Join("|", colorKeys);
        var propertyPattern = string.Join("|", colorKeys);

        foreach (var file in AllXamlFiles)
        {
            var xaml = File.ReadAllText(file, Encoding.UTF8);
            var fileName = Path.GetFileName(file);

            // Attribute-syntax brush slots
            foreach (Match m in Regex.Matches(
                xaml,
                $"\\b(?:Background|Foreground|BorderBrush|Fill|Stroke|SelectionBrush|CaretBrush)=\"\\{{(?:Static|Dynamic)Resource\\s+({brushSlotPattern})\""))
            {
                Assert.Fail(
                    $"{fileName}: Color resource '{m.Groups[1].Value}' assigned to a Brush-typed attribute — use the corresponding brush resource.");
            }

            // Setter syntax (with or without TargetName)
            foreach (Match m in Regex.Matches(
                xaml,
                $"<Setter(?:\\s+TargetName=\"[^\"]+\")?\\s+Property=\"(?:Background|Foreground|BorderBrush|Fill|Stroke)\"\\s+Value=\"[^\"]*({propertyPattern})\""))
            {
                Assert.Fail(
                    $"{fileName}: Setter assigns Color resource '{m.Groups[1].Value}' to a Brush-typed property — use the corresponding brush resource.");
            }
        }

        // Completeness: every Color resource must be composed into a brush.
        var appXaml = File.ReadAllText(Path.Combine(AppDir, "App.xaml"), Encoding.UTF8);
        foreach (var key in colorKeys)
        {
            var pattern = "<SolidColorBrush\\s+x:Key=\"[^\"]+\"\\s+Color=\"[{}]StaticResource " + key + "}\"";
            Assert.True(
                Regex.IsMatch(appXaml, pattern),
                $"Color resource '{key}' has no brush composition in App.xaml.");
        }
    }

    [Fact]
    public void Xaml_NeverUsesAttributeSyntaxEasingFunctions()
    {
        // Crash-log root cause ('BackEase' is not a valid value for EasingFunction):
        // EasingFunction takes an IEasingFunction INSTANCE - there is no string type
        // converter, so attribute syntax EasingFunction="BackEase" throws
        // ArgumentException the instant the template loads. Property-element syntax
        // (<X.EasingFunction><BackEase .../></X.EasingFunction>) is required.
        foreach (var file in AllXamlFiles)
        {
            var xaml = File.ReadAllText(file, Encoding.UTF8);
            Assert.False(
                Regex.IsMatch(xaml, @"EasingFunction\s*=\s*"""),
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
        // Crash log showed the same layout exception re-thrown on every resize =>
        // 38 identical dialogs. Each unique error may surface ONE dialog; repeats
        // are logged-only. The handler must still mark exceptions handled.
        Assert.Contains("_recentDialogErrors", AppCs, StringComparison.Ordinal);
        Assert.Contains("HashSet<string>", AppCs, StringComparison.Ordinal);
        Assert.Contains("e.Handled = true", AppCs, StringComparison.Ordinal);
        Assert.Contains("WriteCrashLog(e.Exception)", AppCs, StringComparison.Ordinal);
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
