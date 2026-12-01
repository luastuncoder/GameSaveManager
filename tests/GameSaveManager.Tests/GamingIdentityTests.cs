using System.Text;
using System.Text.RegularExpressions;

namespace GameSaveManager.Tests;

/// <summary>
/// Phase-2 gaming identity contracts (chosen reference direction: STEAM LIBRARY —
/// cover-art-first cards over the existing obsidian palette; NOT Xbox/GOG/NZXT).
/// </summary>
public sealed class GamingIdentityTests
{
    private static string AppDir => Path.Combine(FindRepoRoot(), "src", "GameSaveManager.App");
    private static string AppXaml => File.ReadAllText(Path.Combine(AppDir, "App.xaml"), Encoding.UTF8);
    private static string MainWindowXaml => File.ReadAllText(Path.Combine(AppDir, "MainWindow.xaml"), Encoding.UTF8);
    private static string MainWindowCs => File.ReadAllText(Path.Combine(AppDir, "MainWindow.xaml.cs"), Encoding.UTF8);
    private static string Csproj => File.ReadAllText(Path.Combine(AppDir, "GameSaveManager.App.csproj"), Encoding.UTF8);

    [Fact]
    public void Typography_DisplayFontEmbedded_AndAppliedToChromeAndHeaders()
    {
        // Chakra Petch (SIL OFL 1.1) shipped as embedded resources — survives
        // single-file publish because pack-URI fonts load from the assembly
        // resource stream (no loose file on disk).
        Assert.True(File.Exists(Path.Combine(AppDir, "Fonts", "ChakraPetch-Bold.ttf")), "Bold TTF must exist.");
        Assert.True(File.Exists(Path.Combine(AppDir, "Fonts", "ChakraPetch-SemiBold.ttf")), "SemiBold TTF must exist.");
        Assert.Contains("Fonts\\ChakraPetch-Bold.ttf", Csproj, StringComparison.Ordinal);
        Assert.Contains("Fonts\\ChakraPetch-SemiBold.ttf", Csproj, StringComparison.Ordinal);
        Assert.Contains("pack://application:,,,/Fonts/#Chakra Petch", AppXaml, StringComparison.Ordinal);

        // Applied to: window caption, wordmark, tab headers, gaming buttons, card
        // titles, hero title, section headers, placeholder initials (>= 7 usages).
        Assert.True(Regex.Count(MainWindowXaml, Regex.Escape("DisplayFontFamily")) >= 7,
            $"Display font used {Regex.Count(MainWindowXaml, Regex.Escape("DisplayFontFamily"))} times in MainWindow.xaml.");
        var tabStyle = AppXaml[AppXaml.IndexOf("x:Key=\"LauncherTabItemStyle\"", StringComparison.Ordinal)..];
        Assert.Contains("DisplayFontFamily", tabStyle[..Math.Min(800, tabStyle.Length)], StringComparison.Ordinal);
        var gamingStyle = AppXaml[AppXaml.IndexOf("x:Key=\"GamingButtonStyle\"", StringComparison.Ordinal)..];
        Assert.Contains("DisplayFontFamily", gamingStyle[..Math.Min(900, gamingStyle.Length)], StringComparison.Ordinal);
    }

    [Fact]
    public void ShapeLanguage_ChamferedButtons_NotchedCards_NoPillCorners()
    {
        var chamfer = "M 0,0 L 1,0 L 1,0.72 L 0.88,1 L 0,1 Z";
        Assert.Contains(chamfer, AppXaml, StringComparison.Ordinal);
        Assert.Equal(3, Regex.Count(AppXaml, Regex.Escape(chamfer))); // Gaming + Steel + BackupNow templates

        // The old pill look is gone from the gaming buttons.
        Assert.DoesNotContain("CornerRadius=\"9\"", AppXaml, StringComparison.Ordinal);

        // Compact buttons: asymmetric corner (chamfer-feel, not a rounded pill).
        Assert.Contains("CornerRadius=\"3,3,8,3\"", AppXaml, StringComparison.Ordinal);

        // Cards + hero cover carry the notched top-right corner.
        Assert.Contains("M 0,0 L 14,0 L 14,14 Z", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("M 0,0 L 16,0 L 16,16 Z", MainWindowXaml, StringComparison.Ordinal);

        // Section headers carry the accent bar (GAME LIBRARY + SYNC SUMMARY).
        Assert.Contains("Text=\"GAME LIBRARY\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"SYNC SUMMARY\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.True(Regex.Count(MainWindowXaml, "GAME LIBRARY[\\s\\S]{0,220}?AccentBrush") >= 1
                    || Regex.Count(MainWindowXaml, "AccentBrush[\\s\\S]{0,220}?GAME LIBRARY") >= 1,
            "GAME LIBRARY header must sit next to an accent bar.");
    }

    [Fact]
    public void Cards_AreCoverFirst_WithGradientOverlayAndInitialPlaceholder()
    {
        var anchor = MainWindowXaml.IndexOf("x:Name=\"GameCardsList\"", StringComparison.Ordinal);
        var template = MainWindowXaml[anchor..Math.Min(MainWindowXaml.Length, anchor + 14000)];

        Assert.Contains("UniformToFill", template, StringComparison.Ordinal);           // art fills the card
        Assert.Contains("CoverPlaceholder", template, StringComparison.Ordinal);        // two-tone initial panel
        Assert.Contains("{Binding Initial}", template, StringComparison.Ordinal);
        Assert.Contains("#F2131822", template, StringComparison.Ordinal);               // bottom gradient overlay
        Assert.Contains("#00131822", template, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource AccentBrush}", template, StringComparison.Ordinal); // selected border follows accent
        Assert.Contains("CardLift", template, StringComparison.Ordinal);                // hover lift transform
        Assert.Contains("To=\"-2\"", template, StringComparison.Ordinal);               // -2px lift
        Assert.Contains("<CubicEase", template, StringComparison.Ordinal);              // element-syntax easing
    }

    [Fact]
    public void Motion_SlidingUnderlineRingShimmer_AreTheOnlyAmbientLoops()
    {
        // Sliding underline: ONE shared element repositioned in code (200 ms).
        Assert.Contains("x:Name=\"TabUnderline\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("MoveTabUnderline", MainWindowCs, StringComparison.Ordinal);
        Assert.Contains("FromMilliseconds(200)", MainWindowCs, StringComparison.Ordinal);

        // Ring spin + shimmer are XAML loops with functional markers.
        Assert.Contains("x:Name=\"RingSpin\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"BackupNowButtonStyle\"", AppXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ShimmerMove\"", AppXaml, StringComparison.Ordinal);
        // Static depth only — no per-frame animation of the vignette/scanlines.
        Assert.Contains("IsHitTestVisible=\"False\"", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("DrawingBrush", MainWindowXaml, StringComparison.Ordinal);
        Assert.Contains("RadialGradientBrush", MainWindowXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void AccentDropdown_PropagatesThroughNewChrome()
    {
        // Accent-driven chrome must bind via DynamicResource so the accent dropdown
        // re-skins buttons, underline, ring, edge bars and selection states.
        // (Steel button edge is deliberately InfoBrush — fixed steel-blue identity.)
        Assert.True(Regex.Count(AppXaml, "AccentEdge[\\s\\S]{0,120}DynamicResource AccentBrush") >= 2,
            "Gaming + BackupNow templates: AccentEdge must follow the accent.");
        Assert.True(Regex.Count(AppXaml, "AccentEdge[\\s\\S]{0,120}StaticResource InfoBrush") >= 1,
            "Steel template edge stays InfoBrush.");
        Assert.Matches("(?s)x:Name=\"TabUnderline\"[\\s\\S]{0,200}DynamicResource AccentBrush", MainWindowXaml);
        Assert.Matches("(?s)x:Name=\"RingArc\"[\\s\\S]{0,300}DynamicResource AccentBrush", MainWindowXaml);
        Assert.Matches(@"(?s)Binding=""\{Binding IsSelected\}""\s+Value=""True""[\s\S]{0,400}DynamicResource AccentBrush", MainWindowXaml); // selected card border follows accent

        // Hover gradients exist as resources and follow theme swaps in code.
        Assert.Contains("AccentGradientHoverBrush", AppXaml, StringComparison.Ordinal);
        Assert.Contains("SteelGradientHoverBrush", AppXaml, StringComparison.Ordinal);
        Assert.Contains("AccentGradientHoverBrush", MainWindowCs, StringComparison.Ordinal);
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
