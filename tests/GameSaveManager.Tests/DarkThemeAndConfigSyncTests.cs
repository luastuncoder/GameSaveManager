using System.Net;
using System.Text;
using System.Text.Json;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

public sealed class DarkThemeAndConfigSyncTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "gsm_darktheme_test_" + Guid.NewGuid().ToString("N"));

    public DarkThemeAndConfigSyncTests()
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
    public void ProfileStore_Defaults_AppConfigDriveFolderUrlAndAccentTheme()
    {
        var store = new ProfileStoreData();
        Assert.Equal("https://drive.google.com/drive/folders/1nI6OZAUm6HvOOBZ4HGKrtDN_wGCYyKMg", store.AppConfigDriveFolderUrl);
        Assert.Equal("geforce-green", store.AccentThemeId);

        // Normalize (via save/import) fills blanks and unknown themes
        store.AppConfigDriveFolderUrl = "  ";
        store.AccentThemeId = "unknown-theme";
        var savedPath = ProfileStoreService.ExportToFile(store, Path.Combine(_tempRoot, "profiles.json"));
        var reloaded = ProfileStoreService.ImportFromFile(savedPath);
        Assert.Equal(ProfileStoreData.DefaultAppConfigDriveFolderUrl, reloaded.AppConfigDriveFolderUrl);
        Assert.Equal("geforce-green", reloaded.AccentThemeId);
    }

    [Fact]
    public void AccentThemeService_ResolvesAllFourPresetsAndFallsBackForUnknown()
    {
        Assert.Equal(4, AccentThemeService.AllThemes.Count);
        Assert.Equal("GeForce Green", AccentThemeService.Resolve("geforce-green").DisplayName);
        Assert.Equal("Cyber Blue", AccentThemeService.Resolve("CYBER-BLUE").DisplayName);
        Assert.Equal("Crimson Spider", AccentThemeService.Resolve("crimson-spider").DisplayName);
        Assert.Equal("Violet Neon", AccentThemeService.Resolve("violet-neon").DisplayName);
        Assert.Equal("geforce-green", AccentThemeService.Resolve("bogus").Id);
        Assert.Equal("geforce-green", AccentThemeService.Resolve(null).Id);

        foreach (var theme in AccentThemeService.AllThemes)
        {
            Assert.True(AccentThemeService.IsValidHexColor(theme.PrimaryHex), theme.Id);
            Assert.True(AccentThemeService.IsValidHexColor(theme.PrimaryHoverHex), theme.Id);
            Assert.True(AccentThemeService.IsValidHexColor(theme.PrimaryActiveHex), theme.Id);
        }
    }

    [Fact]
    public void SaveFolderStatsService_ComputesSizeCountAndFormatsRelativeTime()
    {
        var saveDir = Path.Combine(_tempRoot, "Saves");
        Directory.CreateDirectory(saveDir);
        File.WriteAllBytes(Path.Combine(saveDir, "a.sav"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(saveDir, "b.sav"), new byte[2048]);

        var stats = SaveFolderStatsService.ComputeStats(saveDir);
        Assert.True(stats.FolderExists);
        Assert.Equal(2, stats.FileCount);
        Assert.Equal(3072, stats.TotalBytes);
        Assert.Equal("3.0 KB", SaveFolderStatsService.FormatBytes(3072));
        Assert.Equal("24.6 MB", SaveFolderStatsService.FormatBytes((long)(24.6 * 1024 * 1024)));

        var now = DateTimeOffset.UtcNow;
        Assert.Equal("just now", SaveFolderStatsService.FormatRelativeTime(now, now));
        Assert.Equal("8m ago", SaveFolderStatsService.FormatRelativeTime(now.AddMinutes(-8), now));
        Assert.Equal("3h ago", SaveFolderStatsService.FormatRelativeTime(now.AddHours(-3), now));
        Assert.Equal("2d ago", SaveFolderStatsService.FormatRelativeTime(now.AddDays(-2), now));
        Assert.Equal("never", SaveFolderStatsService.FormatRelativeTime(null, now));

        var line = SaveFolderStatsService.FormatStatsLine(stats, DateTimeOffset.UtcNow.AddMinutes(-8));
        Assert.Contains("3.0 KB", line, StringComparison.Ordinal);
        Assert.Contains("2 files", line, StringComparison.Ordinal);
        Assert.Contains("Last backed up 8m ago", line, StringComparison.Ordinal);

        var missing = SaveFolderStatsService.ComputeStats(Path.Combine(_tempRoot, "does-not-exist"));
        Assert.False(missing.FolderExists);
    }

    [Fact]
    public void SaveFolderStatsService_FindLatestBackup_PicksNewestTimestampedOrRolling()
    {
        var backups = Path.Combine(_tempRoot, "Backups");
        var fallback = Path.Combine(_tempRoot, "DesktopBackups");
        Directory.CreateDirectory(backups);
        Directory.CreateDirectory(fallback);

        var older = Path.Combine(backups, "Elden_Ring_2026-11-10_10-00.zip");
        var newer = Path.Combine(backups, "Elden_Ring_2026-11-15_10-00.zip");
        var otherGame = Path.Combine(backups, "Hades_2026-11-15_11-00.zip");
        File.WriteAllBytes(older, [1]);
        File.WriteAllBytes(newer, [1, 2]);
        File.WriteAllBytes(otherGame, [1, 2, 3]);
        File.SetLastWriteTime(older, new DateTime(2026, 11, 10, 10, 0, 0));
        File.SetLastWriteTime(newer, new DateTime(2026, 11, 15, 10, 0, 0));
        File.SetLastWriteTime(otherGame, new DateTime(2026, 11, 15, 11, 0, 0));

        var latest = SaveFolderStatsService.FindLatestBackup("Elden Ring", backups, fallback);
        Assert.NotNull(latest);
        Assert.Equal("Elden_Ring_2026-11-15_10-00.zip", latest!.FileName);

        // Rolling AutoBackup wins when it is the newest
        var rolling = Path.Combine(backups, "AutoBackup_Elden_Ring.zip");
        File.WriteAllBytes(rolling, [9]);
        File.SetLastWriteTime(rolling, new DateTime(2026, 11, 15, 12, 0, 0));
        var latest2 = SaveFolderStatsService.FindLatestBackup("Elden Ring", backups, fallback);
        Assert.Equal("AutoBackup_Elden_Ring.zip", latest2!.FileName);
    }

    [Fact]
    public void GameProfile_Clone_PreservesCoverAndLastBackupMetadata()
    {
        var original = new GameProfile
        {
            Id = "p1",
            DisplayName = "Hades II",
            CoverImagePath = @"%USERPROFILE%\Pictures\hades.png",
            LastBackupUtc = new DateTimeOffset(2026, 11, 15, 8, 30, 0, TimeSpan.Zero),
            LastBackupFileName = "Hades_II_2026-11-15_08-30.zip"
        };

        var clone = original.Clone();
        Assert.Equal(original.CoverImagePath, clone.CoverImagePath);
        Assert.Equal(original.LastBackupUtc, clone.LastBackupUtc);
        Assert.Equal(original.LastBackupFileName, clone.LastBackupFileName);
    }

    [Fact]
    public async Task ConfigDriveSyncService_SkipsWithoutUploaderOrInvalidFolder_WithoutThrowing()
    {
        var store = new ProfileStoreData
        {
            Profiles = [new GameProfile { DisplayName = "Test Game" }]
        };

        var noUploader = await ConfigDriveSyncService.SyncAsync(
            store, string.Empty, _tempRoot, _tempRoot, uploader: null);
        Assert.Equal(ConfigSyncOutcome.SkippedNoUploader, noUploader.Outcome);
        Assert.False(noUploader.Success);

        store.AppConfigDriveFolderUrl = "https://drive.google.com/drive/my-drive";
        var badFolder = await ConfigDriveSyncService.SyncAsync(
            store, string.Empty, _tempRoot, _tempRoot, new FakeUploader());
        Assert.Equal(ConfigSyncOutcome.SkippedInvalidFolderUrl, badFolder.Outcome);
    }

    [Fact]
    public async Task ConfigDriveSyncService_UploadsProfilesJsonInPlaceAndRecordsSyncMetadata()
    {
        var store = new ProfileStoreData
        {
            AppConfigDriveFolderUrl = "https://drive.google.com/drive/folders/1ConfigFolderId",
            Profiles = [new GameProfile { DisplayName = "Baldur's Gate 3" }]
        };
        var fake = new FakeUploader(updatedExisting: true);

        var result = await ConfigDriveSyncService.SyncAsync(store, string.Empty, _tempRoot, _tempRoot, fake);

        Assert.True(result.Success);
        Assert.Equal(ConfigSyncOutcome.SyncedUpdatedExisting, result.Outcome);
        Assert.Equal("profiles.json", fake.LastRemoteName);
        Assert.Equal("1ConfigFolderId", fake.LastFolderId);
        Assert.True(File.Exists(fake.LastLocalPath));
        Assert.NotNull(store.LastConfigSyncUtc);
        Assert.Equal("fake_config_id", store.LastConfigSyncFileId);
    }

    [Fact]
    public async Task GoogleDriveClient_ProfilesJsonUpsert_SendsApplicationJsonOnPatch()
    {
        var credsDir = Path.Combine(_tempRoot, "creds");
        Directory.CreateDirectory(credsDir);
        var credsPath = Path.Combine(credsDir, "credentials.json");
        File.WriteAllText(credsPath, """
        {
          "installed": {
            "client_id": "123456-test.apps.googleusercontent.com",
            "auth_uri": "https://accounts.google.com/o/oauth2/auth",
            "token_uri": "https://oauth2.googleapis.com/token",
            "client_secret": "GOCSPX-testsecret"
          }
        }
        """);

        var tokenPath = Path.Combine(credsDir, "drive_token.json");
        File.WriteAllText(tokenPath, JsonSerializer.Serialize(new GoogleOAuthToken
        {
            AccessToken = "valid_access_token",
            RefreshToken = "valid_refresh_token",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddHours(1)
        }));

        var localConfig = Path.Combine(credsDir, "profiles.json");
        File.WriteAllText(localConfig, "{ \"profiles\": [] }");

        string? patchContentType = null;
        var handler = new FakeHttpHandler(req =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/drive/v3/files")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{ "files": [{ "id": "existing_config_id", "name": "profiles.json" }] }""",
                        Encoding.UTF8, "application/json")
                });
            }

            if (req.Method == HttpMethod.Patch && req.RequestUri!.AbsolutePath.StartsWith("/upload/drive/v3/files/"))
            {
                patchContentType = req.Content?.Headers.ContentType?.MediaType;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{ "id": "existing_config_id", "name": "profiles.json" }""",
                        Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
        });

        using var httpClient = new HttpClient(handler);
        var client = new GoogleDriveClient(httpClient, credsPath, tokenPath, _ => Task.CompletedTask);

        var result = await client.UpsertRollingFileAsync(localConfig, "profiles.json", "1ConfigFolderId");
        Assert.True(result.UpdatedExistingFile);
        Assert.Equal("application/json", patchContentType);
    }

    [Fact]
    public void DragDropClassifier_ImageOnMainWindowOrGameCard_SetsCoverImage()
    {
        var imagePath = Path.Combine(_tempRoot, "cover.png");
        File.WriteAllBytes(imagePath, [0x89, 0x50, 0x4E, 0x47]);

        var onWindow = DragDropPayloadClassifier.Classify([imagePath], DropTargetSurface.MainWindow, isBusy: false);
        Assert.Equal(DragDropActionKind.SetCoverImage, onWindow.Action);
        Assert.Equal(Path.GetFullPath(imagePath), onWindow.TargetFullPath);

        var onCard = DragDropPayloadClassifier.Classify([imagePath], DropTargetSurface.GameCard, isBusy: false);
        Assert.Equal(DragDropActionKind.SetCoverImage, onCard.Action);

        var onPathBox = DragDropPayloadClassifier.Classify([imagePath], DropTargetSurface.SaveFolderPathBox, isBusy: false);
        Assert.Equal(DragDropActionKind.None, onPathBox.Action);
    }

    [Fact]
    public void CustomFileSystemBrowser_ImageMode_FiltersPngAndJpgOnly()
    {
        File.WriteAllBytes(Path.Combine(_tempRoot, "cover.png"), [1]);
        File.WriteAllBytes(Path.Combine(_tempRoot, "photo.jpg"), [1]);
        File.WriteAllBytes(Path.Combine(_tempRoot, "notes.txt"), [1]);
        File.WriteAllBytes(Path.Combine(_tempRoot, "backup.zip"), [1]);

        var view = CustomFileSystemBrowserService.ListDirectory(_tempRoot, CustomPickerMode.SelectImageFile);
        Assert.True(view.Success);
        Assert.Equal(["cover.png", "photo.jpg"], view.Entries.Select(e => e.Name).ToArray());
    }

    [Fact]
    public void AppSource_DarkThemeConfigSyncCardsStatsAndProgressWiring()
    {
        var repoRoot = FindRepoRoot();
        var source = File.ReadAllText(
            Path.Combine(repoRoot, "src", "GameSaveManager.App", "MainWindow.xaml.cs"), Encoding.UTF8);
        var xaml = File.ReadAllText(
            Path.Combine(repoRoot, "src", "GameSaveManager.App", "MainWindow.xaml"), Encoding.UTF8);

        // Dark title bar (WPF interop) + terminal log
        Assert.Contains("DwmSetWindowAttribute", File.ReadAllText(
            Path.Combine(repoRoot, "src", "GameSaveManager.App", "Theme", "WpfDarkTitleBarHelper.cs"), Encoding.UTF8), StringComparison.Ordinal);
        Assert.Contains("Cascadia Mono", xaml, StringComparison.Ordinal);
        Assert.Contains("RichTextBox", xaml, StringComparison.Ordinal);

        // Config auto-sync wiring
        Assert.Contains("AppConfigDriveFolderUrl", source, StringComparison.Ordinal);
        Assert.Contains("Sync Config Now", xaml, StringComparison.Ordinal);
        Assert.Contains("ConfigDriveSyncService", source, StringComparison.Ordinal);
        Assert.Contains("Config synced to Drive", source, StringComparison.Ordinal);

        // Game cards + cover art + stats + progress + themes
        Assert.Contains("GameCardsList", xaml, StringComparison.Ordinal);
        Assert.Contains("SelectImageFile", source, StringComparison.Ordinal);
        Assert.Contains("SaveFolderStatsService", source, StringComparison.Ordinal);
        Assert.Contains("ProgressBackup", xaml, StringComparison.Ordinal);
        Assert.Contains("AccentThemeService", source, StringComparison.Ordinal);
        Assert.Contains("Save Profile Changes", xaml, StringComparison.Ordinal);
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

    private sealed class FakeUploader(bool updatedExisting = false) : IGoogleDriveUploader
    {
        public string? LastLocalPath { get; private set; }
        public string? LastRemoteName { get; private set; }
        public string? LastFolderId { get; private set; }

        public Task EnsureAuthenticatedAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task<GoogleDriveUploadResult> UploadNewFileAsync(
            string zipPath, string? folderId, IProgress<long>? progress = null, CancellationToken ct = default)
            => Task.FromResult(new GoogleDriveUploadResult("fake_new_id", Path.GetFileName(zipPath), null, false));

        public Task<GoogleDriveUploadResult> UpsertRollingFileAsync(
            string zipPath, string remoteFileName, string? folderId, CancellationToken ct = default)
        {
            LastLocalPath = zipPath;
            LastRemoteName = remoteFileName;
            LastFolderId = folderId;
            return Task.FromResult(new GoogleDriveUploadResult("fake_config_id", remoteFileName, null, updatedExisting));
        }
    }

    private sealed class FakeHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request);
    }
}
