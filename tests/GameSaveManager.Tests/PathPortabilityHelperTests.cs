using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

public sealed class PathPortabilityHelperTests
{
    [Fact]
    public void SanitizeFileNameSegment_StripsIllegalWindowsCharsAndTrailingDots()
    {
        var actual = PathPortabilityHelper.SanitizeFileNameSegment("Marvel's Spider-Man: Miles Morales?..");
        Assert.Equal("Marvel's_Spider-Man_Miles_Morales", actual);
    }

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul_txt")]
    [InlineData("LPT1", "_LPT1")]
    [InlineData("   ", "GameSave")]
    [InlineData("...", "GameSave")]
    public void SanitizeFileNameSegment_HandlesReservedWindowsDeviceNamesAndBlankInput(string raw, string expected)
    {
        var actual = PathPortabilityHelper.SanitizeFileNameSegment(raw);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ConvertToPortableUserProfilePath_ReplacesUserProfilePrefixPreservingSubpath()
    {
        var portable = PathPortabilityHelper.ConvertToPortableUserProfilePath(
            @"C:\Users\Alex\Documents\Spider-Man\76561197960287930",
            @"C:\Users\Alex");

        Assert.Equal(@"%USERPROFILE%\Documents\Spider-Man\76561197960287930", portable);
    }

    [Fact]
    public void ExpandPath_ExpandsPercentVariablesAcrossPlatforms()
    {
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["USERPROFILE"] = "/tmp/kiosk_user"
        };

        var expanded = PathPortabilityHelper.ExpandPath(
            @"%USERPROFILE%\Documents\Spider-Man\123",
            overrides);

        var expected = Path.Combine("/tmp/kiosk_user", "Documents", "Spider-Man", "123");
        Assert.Equal(expected, expanded);
    }

    [Fact]
    public void IsDangerousRestoreTarget_BlocksRootSystemAndTopLevelSpecialFolders_AllowsGameSubfolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "gsm_danger_test_" + Guid.NewGuid().ToString("N"));
        var env = new EnvironmentPaths(
            UserProfile: Path.Combine(root, "Users", "kiosk"),
            Documents: Path.Combine(root, "Users", "kiosk", "Documents"),
            Desktop: Path.Combine(root, "Users", "kiosk", "Desktop"),
            Downloads: Path.Combine(root, "Users", "kiosk", "Downloads"),
            AppData: Path.Combine(root, "Users", "kiosk", "AppData", "Roaming"),
            LocalAppData: Path.Combine(root, "Users", "kiosk", "AppData", "Local"),
            SavedGames: Path.Combine(root, "Users", "kiosk", "Saved Games"),
            WindowsDir: Path.Combine(root, "Windows"),
            ProgramFiles: Path.Combine(root, "Program Files"),
            ProgramFilesX86: Path.Combine(root, "Program Files (x86)"));

        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget("/", env, out _));
        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget(@"C:\", env, out _));
        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget(env.UserProfile, env, out _));
        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget(env.Documents, env, out _));
        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget(env.Desktop, env, out _));
        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget(env.Downloads, env, out _));
        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget(env.AppData, env, out _));
        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget(Path.Combine(env.WindowsDir, "System32"), env, out _));
        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget(Path.Combine(env.ProgramFiles, "Steam"), env, out _));

        var safeSubfolder = Path.Combine(env.Documents, "Marvel's Spider-Man Remastered", "76561197960287930");
        Assert.False(PathPortabilityHelper.IsDangerousRestoreTarget(safeSubfolder, env, out var safeReason));
        Assert.Equal(string.Empty, safeReason);
    }

    [Fact]
    public void IsDangerousRestoreTarget_BlocksWindowsDotDotTraversalResolvingBackToProtectedDocuments()
    {
        var winEnv = new EnvironmentPaths(
            UserProfile: @"C:\Users\kiosk",
            Documents: @"C:\Users\kiosk\Documents",
            Desktop: @"C:\Users\kiosk\Desktop",
            Downloads: @"C:\Users\kiosk\Downloads",
            AppData: @"C:\Users\kiosk\AppData\Roaming",
            LocalAppData: @"C:\Users\kiosk\AppData\Local",
            SavedGames: @"C:\Users\kiosk\Saved Games",
            WindowsDir: @"C:\Windows",
            ProgramFiles: @"C:\Program Files",
            ProgramFilesX86: @"C:\Program Files (x86)");

        Assert.True(PathPortabilityHelper.IsDangerousRestoreTarget(
            @"C:\Users\kiosk\Documents\SpiderMan\..",
            winEnv,
            out _));
    }

    [Fact]
    public void ResolveWritableDirectory_FallsBackWhenPreferredParentIsReadOnly()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "gsm_write_test_" + Guid.NewGuid().ToString("N"));
        var writablePreferred = Path.Combine(tempRoot, "writable", "Backups");
        var fallback = Path.Combine(tempRoot, "desktop", "Backups");
        var readOnlyParent = Path.Combine(tempRoot, "readonly_exe_dir");
        var blockedPreferred = Path.Combine(readOnlyParent, "Backups");

        Directory.CreateDirectory(readOnlyParent);
        try
        {
            var direct = PathPortabilityHelper.ResolveWritableDirectory(writablePreferred, fallback);
            Assert.Equal(writablePreferred, direct.DirectoryPath);
            Assert.False(direct.UsedFallback);
            Assert.True(Directory.Exists(writablePreferred));

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(readOnlyParent, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                var resolvedFallback = PathPortabilityHelper.ResolveWritableDirectory(blockedPreferred, fallback);
                Assert.Equal(fallback, resolvedFallback.DirectoryPath);
                Assert.True(resolvedFallback.UsedFallback);
                Assert.True(Directory.Exists(fallback));
            }
        }
        finally
        {
            if (!OperatingSystem.IsWindows() && Directory.Exists(readOnlyParent))
            {
                File.SetUnixFileMode(readOnlyParent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
