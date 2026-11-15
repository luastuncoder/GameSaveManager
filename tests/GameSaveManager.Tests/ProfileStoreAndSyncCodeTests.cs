using System.Text;
using System.Text.Json;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

public sealed class ProfileStoreAndSyncCodeTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "gsm_store_test_" + Guid.NewGuid().ToString("N"));
    private readonly string _baseDir;
    private readonly string _downloadsDir;
    private readonly string _desktopDir;

    public ProfileStoreAndSyncCodeTests()
    {
        _baseDir = Path.Combine(_tempRoot, "exe_dir");
        _downloadsDir = Path.Combine(_tempRoot, "Downloads");
        _desktopDir = Path.Combine(_tempRoot, "Desktop");
        Directory.CreateDirectory(_baseDir);
        Directory.CreateDirectory(_downloadsDir);
        Directory.CreateDirectory(_desktopDir);
    }

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows() && Directory.Exists(_baseDir))
        {
            File.SetUnixFileMode(_baseDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void DiscoverAndLoad_WhenNeitherFileExists_ReturnsEmptyDefaultStore()
    {
        var result = ProfileStoreService.DiscoverAndLoad(_baseDir, _downloadsDir, _desktopDir);

        Assert.Empty(result.Data.Profiles);
        Assert.Equal(Path.Combine(_baseDir, "profiles.json"), result.ActiveFilePath);
        Assert.Null(result.WarningMessage);
    }

    [Fact]
    public void DiscoverAndLoad_WhenOnlyDownloadsFileExists_AutoLoadsAndCopiesToWritableBaseDir()
    {
        var store = CreateSampleStore("Spider-Man Remastered", DateTimeOffset.Parse("2026-11-15T06:00:00Z"));
        ProfileStoreService.ExportToFile(store, Path.Combine(_downloadsDir, "profiles.json"));

        var result = ProfileStoreService.DiscoverAndLoad(_baseDir, _downloadsDir, _desktopDir);

        Assert.Single(result.Data.Profiles);
        Assert.Equal("Spider-Man Remastered", result.Data.Profiles[0].DisplayName);
        Assert.Contains("Downloads", result.SourceDescription, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(_baseDir, "profiles.json")));
    }

    [Fact]
    public void DiscoverAndLoad_WhenBothExist_SelectsNewerConfigByUpdatedAtUtc()
    {
        var olderBase = CreateSampleStore("Old Local Profile", DateTimeOffset.Parse("2026-11-10T01:00:00Z"));
        var newerDownloads = CreateSampleStore("Fresh Downloaded Profile", DateTimeOffset.Parse("2026-11-15T08:00:00Z"));

        File.WriteAllText(Path.Combine(_baseDir, "profiles.json"), JsonSerializer.Serialize(olderBase));
        File.WriteAllText(Path.Combine(_downloadsDir, "profiles.json"), JsonSerializer.Serialize(newerDownloads));

        var result = ProfileStoreService.DiscoverAndLoad(_baseDir, _downloadsDir, _desktopDir);

        Assert.Single(result.Data.Profiles);
        Assert.Equal("Fresh Downloaded Profile", result.Data.Profiles[0].DisplayName);
        Assert.Contains("Downloads", result.SourceDescription, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DiscoverAndLoad_WhenDownloadsJsonIsCorrupt_SkipsWithWarningAndLoadsValidBaseConfig()
    {
        var validBase = CreateSampleStore("Valid Local Game", DateTimeOffset.Parse("2026-11-14T12:00:00Z"));
        ProfileStoreService.ExportToFile(validBase, Path.Combine(_baseDir, "profiles.json"));
        File.WriteAllText(Path.Combine(_downloadsDir, "profiles.json"), "{broken-truncated-json");

        var result = ProfileStoreService.DiscoverAndLoad(_baseDir, _downloadsDir, _desktopDir);

        Assert.Single(result.Data.Profiles);
        Assert.Equal("Valid Local Game", result.Data.Profiles[0].DisplayName);
        Assert.NotNull(result.WarningMessage);
        Assert.Contains("Downloads", result.WarningMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_FallsBackToDesktopWhenBaseDirIsReadOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(_baseDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var store = CreateSampleStore("Cyberpunk 2077", DateTimeOffset.UtcNow);

        var savedPath = ProfileStoreService.Save(store, _baseDir, _desktopDir);

        Assert.Equal(Path.Combine(_desktopDir, "profiles.json"), savedPath);
        Assert.True(File.Exists(savedPath));
        var reimported = ProfileStoreService.ImportFromFile(savedPath);
        Assert.Single(reimported.Profiles);
        Assert.Equal("Cyberpunk 2077", reimported.Profiles[0].DisplayName);
    }

    [Fact]
    public void SyncCodeService_EncodeAndDecode_PreservesAllProfilesAndSettingsAcrossMultilineWhitespace()
    {
        var original = CreateSampleStore("Baldur's Gate 3", DateTimeOffset.UtcNow);
        original.AutoBackupEnabled = true;
        original.AutoBackupIntervalMinutes = 15;
        original.PreferDirectDriveUpload = true;
        original.Profiles.Add(new GameProfile
        {
            Id = "p2",
            DisplayName = "Elden Ring",
            SourceSaveFolderPath = @"%APPDATA%\EldenRing\76561197960287930",
            GoogleDriveFolderUrl = "https://drive.google.com/drive/folders/1EldenFolderId"
        });

        var code = SyncCodeService.Encode(original);
        Assert.StartsWith("GSM1:", code, StringComparison.Ordinal);

        var pastedWithLineBreaks = $"  \r\n{code[..12]}\n{code[12..]}  \t ";
        var decoded = SyncCodeService.Decode(pastedWithLineBreaks);

        Assert.Equal(2, decoded.Profiles.Count);
        Assert.Equal("Baldur's Gate 3", decoded.Profiles[0].DisplayName);
        Assert.Equal("Elden Ring", decoded.Profiles[1].DisplayName);
        Assert.True(decoded.AutoBackupEnabled);
        Assert.Equal(15, decoded.AutoBackupIntervalMinutes);
    }

    [Fact]
    public void SyncCodeService_Decode_AcceptsPlainUncompressedBase64JsonAndRejectsGarbage()
    {
        var store = CreateSampleStore("Hades II", DateTimeOffset.UtcNow);
        var rawJson = JsonSerializer.Serialize(store);
        var plainBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawJson));

        var decoded = SyncCodeService.Decode(plainBase64);
        Assert.Single(decoded.Profiles);
        Assert.Equal("Hades II", decoded.Profiles[0].DisplayName);

        Assert.Throws<FormatException>(() => SyncCodeService.Decode("not-valid-base64!!!"));
        Assert.Throws<FormatException>(() => SyncCodeService.Decode("   "));
    }

    private static ProfileStoreData CreateSampleStore(string displayName, DateTimeOffset updatedAt) => new()
    {
        SchemaVersion = 1,
        UpdatedAtUtc = updatedAt,
        SelectedProfileId = "p1",
        Profiles =
        [
            new GameProfile
            {
                Id = "p1",
                DisplayName = displayName,
                SourceSaveFolderPath = @"%USERPROFILE%\Documents\Marvel's Spider-Man Remastered\76561197960287930",
                GoogleDriveFolderUrl = "https://drive.google.com/drive/folders/1SpiderFolder"
            }
        ]
    };
}
