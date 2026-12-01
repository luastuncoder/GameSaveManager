using System.Text;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

public sealed class DualUiModeTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "gsm_dualmode_test_" + Guid.NewGuid().ToString("N"));

    public DualUiModeTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors
        }
    }

    [Fact]
    public void UiModeService_ResolvesBothModesAndFallsBackForUnknown()
    {
        Assert.Equal(2, UiModeService.AllModes.Count);
        Assert.Equal("Gaming Tool", UiModeService.Resolve("gaming-tool").DisplayName);
        Assert.Equal("Agent's Choice", UiModeService.Resolve("AGENT-CHOICE").DisplayName);
        Assert.Equal("gaming-tool", UiModeService.Resolve("bogus").Id);
        Assert.Equal("gaming-tool", UiModeService.Resolve(null).Id);
        Assert.True(UiModeService.IsGamingTool("gaming-tool"));
        Assert.False(UiModeService.IsGamingTool("agent-choice"));
    }

    [Fact]
    public void ProfileStore_UiModeId_DefaultsAndRoundTripsThroughProfilesJson()
    {
        var store = new ProfileStoreData();
        Assert.Equal("gaming-tool", store.UiModeId);

        store.UiModeId = "agent-choice";
        var savedPath = ProfileStoreService.ExportToFile(store, Path.Combine(_tempRoot, "profiles.json"));
        var reloaded = ProfileStoreService.ImportFromFile(savedPath);
        Assert.Equal("agent-choice", reloaded.UiModeId);

        // Unknown modes normalize back to the default on load
        store.UiModeId = "unknown-mode";
        var saved2 = ProfileStoreService.ExportToFile(store, Path.Combine(_tempRoot, "profiles2.json"));
        var reloaded2 = ProfileStoreService.ImportFromFile(saved2);
        Assert.Equal("gaming-tool", reloaded2.UiModeId);
    }

    [Fact]
    public void AppCsproj_EmbedsMultiResolutionApplicationIcon()
    {
        var repoRoot = FindRepoRoot();
        var csprojPath = Path.Combine(repoRoot, "src", "GameSaveManager.App", "GameSaveManager.App.csproj");
        var csproj = File.ReadAllText(csprojPath, Encoding.UTF8);
        Assert.Contains("<ApplicationIcon>GameSaveManager.ico</ApplicationIcon>", csproj, StringComparison.Ordinal);

        var icoPath = Path.Combine(repoRoot, "src", "GameSaveManager.App", "GameSaveManager.ico");
        Assert.True(File.Exists(icoPath), $"Missing embedded icon at {icoPath}");
        var bytes = File.ReadAllBytes(icoPath);
        Assert.True(bytes.Length > 1024, "Multi-resolution .ico should be larger than 1 KB.");

        // ICO header: reserved(2)=0, type(2)=1, count(2)
        Assert.Equal((byte)0, bytes[0]);
        Assert.Equal((byte)0, bytes[1]);
        Assert.Equal((byte)1, bytes[2]);
        var count = bytes[4] | (bytes[5] << 8);
        Assert.True(count >= 4, $"Expected at least 4 icon sizes, found {count}.");

        var sizes = new HashSet<int>();
        for (var i = 0; i < count; i++)
        {
            var offset = 6 + (i * 16);
            var width = bytes[offset] == 0 ? 256 : bytes[offset];
            sizes.Add(width);
        }

        Assert.Contains(16, sizes);
        Assert.Contains(32, sizes);
        Assert.Contains(48, sizes);
        Assert.Contains(256, sizes);
    }

    [Fact]
    public void AppSource_DualModeSwitcherDarkControlsAndWindowIconWiring()
    {
        var repoRoot = FindRepoRoot();
        var mainFormPath = Path.Combine(repoRoot, "src", "GameSaveManager.App", "Forms", "MainForm.cs");
        var source = File.ReadAllText(mainFormPath, Encoding.UTF8);

        // Dual-mode structural layouts + switcher
        Assert.Contains("UiModeSwitcher", source, StringComparison.Ordinal);
        Assert.Contains("BuildGamingLayout", source, StringComparison.Ordinal);
        Assert.Contains("BuildAgentLayout", source, StringComparison.Ordinal);
        Assert.Contains("SwitchUiMode", source, StringComparison.Ordinal);
        Assert.Contains("TabControl", source, StringComparison.Ordinal);
        Assert.Contains("Gaming Tool", source, StringComparison.Ordinal);
        Assert.Contains("Agent's Choice", source, StringComparison.Ordinal);

        // Window/taskbar icon from embedded exe icon
        Assert.Contains("Icon.ExtractAssociatedIcon", source, StringComparison.Ordinal);

        // Readable disabled controls (custom-drawn, not stock WinForms)
        Assert.Contains("DarkRadioButton", source, StringComparison.Ordinal);
        Assert.Contains("DarkCheckBox", source, StringComparison.Ordinal);
        Assert.DoesNotContain("private readonly RadioButton _rbHybridMode", source, StringComparison.Ordinal);
        Assert.DoesNotContain("private readonly CheckBox _chkAutoBackup", source, StringComparison.Ordinal);

        var radioSource = File.ReadAllText(
            Path.Combine(repoRoot, "src", "GameSaveManager.App", "Theme", "DarkRadioButton.cs"), Encoding.UTF8);
        Assert.Contains("OnPaint", radioSource, StringComparison.Ordinal);
        Assert.Contains("TextSecondary", radioSource, StringComparison.Ordinal);

        var checkSource = File.ReadAllText(
            Path.Combine(repoRoot, "src", "GameSaveManager.App", "Theme", "DarkCheckBox.cs"), Encoding.UTF8);
        Assert.Contains("OnPaint", checkSource, StringComparison.Ordinal);
        Assert.Contains("TextSecondary", checkSource, StringComparison.Ordinal);

        // Game card clipping fix (88px card with breathing room for the sub-label)
        var cardSource = File.ReadAllText(
            Path.Combine(repoRoot, "src", "GameSaveManager.App", "Theme", "GameCardControl.cs"), Encoding.UTF8);
        Assert.Contains("Height = 88", cardSource, StringComparison.Ordinal);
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
