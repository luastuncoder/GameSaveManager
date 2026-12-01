using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GameSaveManager.Tests;

public sealed class PublishedExecutableVerificationTests
{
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

    [Fact]
    public void AppManifest_EnforcesAsInvokerAndNeverRequestsAdminElevation()
    {
        var repoRoot = FindRepoRoot();
        var manifestPath = Path.Combine(repoRoot, "src", "GameSaveManager.App", "app.manifest");
        Assert.True(File.Exists(manifestPath), $"Missing app.manifest at {manifestPath}");

        var xml = File.ReadAllText(manifestPath, Encoding.UTF8);
        var doc = XDocument.Parse(xml);
        var execLevel = doc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "requestedExecutionLevel");

        Assert.NotNull(execLevel);
        Assert.Equal("asInvoker", execLevel!.Attribute("level")?.Value);
        Assert.Equal("false", execLevel.Attribute("uiAccess")?.Value);
        Assert.DoesNotContain("requireAdministrator", xml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("highestAvailable", xml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AppCsproj_ConfiguresWinExeWinFormsManifestAndZeroThirdPartyNuGetPackages()
    {
        var repoRoot = FindRepoRoot();
        var csprojPath = Path.Combine(repoRoot, "src", "GameSaveManager.App", "GameSaveManager.App.csproj");
        Assert.True(File.Exists(csprojPath), $"Missing csproj at {csprojPath}");

        var doc = XDocument.Load(csprojPath);
        Assert.Empty(doc.Descendants().Where(e => e.Name.LocalName == "PackageReference"));

        string? Prop(string name) => doc.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
        Assert.Equal("WinExe", Prop("OutputType"));
        Assert.Equal("true", Prop("UseWPF"));
        Assert.Equal("true", Prop("EnableWindowsTargeting"));
        Assert.Equal("app.manifest", Prop("ApplicationManifest"));
        Assert.Equal("GameSaveManager", Prop("AssemblyName"));
    }

    [Fact]
    public void AllProductionSourceFiles_NeverReferenceAdminRegistrySystemFoldersOrBlockedHooks()
    {
        var repoRoot = FindRepoRoot();
        var srcDir = Path.Combine(repoRoot, "src");
        var csFiles = Directory.EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(csFiles);

        string[] forbiddenTokens =
        [
            "HKEY_LOCAL_MACHINE",
            "Registry.LocalMachine",
            "SetWindowsHookEx",
            "CreateRemoteThread",
            "schtasks",
            "ServiceBase"
        ];

        foreach (var file in csFiles)
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            foreach (var token in forbiddenTokens)
            {
                Assert.DoesNotContain(token, text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void PublishedExecutable_ExistsAsStandaloneSingleFileWinX64BinaryWithEmbeddedAsInvokerManifest()
    {
        var repoRoot = FindRepoRoot();
        var publishDir = Path.Combine(repoRoot, "publish");
        var exePath = Path.Combine(publishDir, "GameSaveManager.exe");

        Assert.True(File.Exists(exePath), $"Expected compiled standalone executable at {exePath}");

        // Must be single-file: zero loose .dll files in publish/
        var dllFiles = Directory.GetFiles(publishDir, "*.dll", SearchOption.TopDirectoryOnly);
        Assert.Empty(dllFiles);

        var fileInfo = new FileInfo(exePath);
        Assert.True(fileInfo.Length > 10 * 1024 * 1024, "Self-contained single-file .exe should bundle the .NET runtime (>10 MB).");

        using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new BinaryReader(fs);

        // Verify MZ header + PE signature + x86_64 machine type (0x8664)
        Assert.Equal((ushort)0x5A4D, reader.ReadUInt16()); // 'MZ'
        fs.Seek(0x3C, SeekOrigin.Begin);
        var peOffset = reader.ReadInt32();
        fs.Seek(peOffset, SeekOrigin.Begin);
        Assert.Equal(0x00004550u, reader.ReadUInt32()); // "PE\0\0"
        Assert.Equal((ushort)0x8664, reader.ReadUInt16()); // IMAGE_FILE_MACHINE_AMD64

        // Scan binary resource bytes for embedded asInvoker manifest XML
        Assert.True(
            BinaryStreamContainsAscii(fs, "requestedExecutionLevel level=\"asInvoker\""),
            "Embedded Win32 RT_MANIFEST resource with requestedExecutionLevel level=\"asInvoker\" not found in GameSaveManager.exe.");
        Assert.False(
            BinaryStreamContainsAscii(fs, "requireAdministrator"),
            "GameSaveManager.exe must never contain requireAdministrator.");
    }

    private static bool BinaryStreamContainsAscii(Stream stream, string needleAscii)
    {
        var needle = Encoding.ASCII.GetBytes(needleAscii);
        stream.Seek(0, SeekOrigin.Begin);

        var buffer = new byte[256 * 1024];
        var overlap = needle.Length - 1;
        var carry = 0;

        while (true)
        {
            var read = stream.Read(buffer, carry, buffer.Length - carry);
            if (read == 0)
            {
                return false;
            }

            var total = carry + read;
            if ( buffer.AsSpan(0, total).IndexOf(needle) >= 0)
            {
                return true;
            }

            if (total > overlap)
            {
                Buffer.BlockCopy(buffer, total - overlap, buffer, 0, overlap);
                carry = overlap;
            }
            else
            {
                carry = total;
            }
        }
    }

    [Fact]
    public void MainForm_ConfiguresResponsiveDpiScalingAutoScrollCompactMinimumSizeAndWrappingFlows()
    {
        var repoRoot = FindRepoRoot();
        var appDir = Path.Combine(repoRoot, "src", "GameSaveManager.App");
        var xaml = File.ReadAllText(Path.Combine(appDir, "MainWindow.xaml"), Encoding.UTF8);
        var csproj = File.ReadAllText(Path.Combine(appDir, "GameSaveManager.App.csproj"), Encoding.UTF8);

        Assert.Contains("MinWidth=\"820\"", xaml, StringComparison.Ordinal);
        Assert.Contains("MinHeight=\"540\"", xaml, StringComparison.Ordinal);
        Assert.Contains("UseLayoutRounding=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("TextOptions.TextFormattingMode=\"Display\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ScrollViewer", xaml, StringComparison.Ordinal);
        Assert.Contains("<UseWPF>true</UseWPF>", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("UseWindowsForms", csproj, StringComparison.Ordinal);

        // Single launcher layout: no dual-UI mode remnants anywhere in the shell code.
        var mainCode = File.ReadAllText(Path.Combine(appDir, "MainWindow.xaml.cs"), Encoding.UTF8);
        Assert.DoesNotContain("UiModeService", mainCode, StringComparison.Ordinal);
        Assert.DoesNotContain("UiModeSwitcher", mainCode, StringComparison.Ordinal);
        Assert.DoesNotContain("DarkRadioButton", mainCode, StringComparison.Ordinal);
        Assert.DoesNotContain("DarkCheckBox", mainCode, StringComparison.Ordinal);
    }
    [Fact]
    public void AppSource_UsesCustomKioskPickerDragDropAndSafeExplorerFallbackWithoutRestrictedShellDialogs()
    {
        var repoRoot = FindRepoRoot();
        var appDir = Path.Combine(repoRoot, "src", "GameSaveManager.App");
        var csFiles = Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(csFiles);

        string[] forbiddenShellDialogs =
        [
            "FolderBrowserDialog",
            "OpenFileDialog",
            "SaveFileDialog"
        ];

        foreach (var file in csFiles)
        {
            var text = File.ReadAllText(file, Encoding.UTF8);
            foreach (var dialogType in forbiddenShellDialogs)
            {
                Assert.DoesNotContain(dialogType, text, StringComparison.Ordinal);
            }
        }

        var mainCode = File.ReadAllText(Path.Combine(appDir, "MainWindow.xaml.cs"), Encoding.UTF8);
        var mainXaml = File.ReadAllText(Path.Combine(appDir, "MainWindow.xaml"), Encoding.UTF8);

        Assert.Contains("AllowDrop=\"True\"", mainXaml, StringComparison.Ordinal);
        Assert.Contains("KioskPathPickerWindow", mainCode, StringComparison.Ordinal);
        Assert.Contains("DropTargetSurface.SaveFolderPathBox", mainCode, StringComparison.Ordinal);
        Assert.Contains("DropTargetSurface.RestoreButton", mainCode, StringComparison.Ordinal);
        Assert.Contains("DropTargetSurface.GameCard", mainCode, StringComparison.Ordinal);
    }
}
