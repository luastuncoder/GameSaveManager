using System.IO.Compression;
using System.Text;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

public sealed class RestoreServiceTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "gsm_restore_test_" + Guid.NewGuid().ToString("N"));
    private readonly EnvironmentPaths _envPaths;
    private readonly string _preferredBackupsDir;
    private readonly string _fallbackBackupsDir;
    private readonly string _downloadsDir;

    public RestoreServiceTests()
    {
        var userRoot = Path.Combine(_tempRoot, "Users", "kiosk");
        _envPaths = new EnvironmentPaths(
            UserProfile: userRoot,
            Documents: Path.Combine(userRoot, "Documents"),
            Desktop: Path.Combine(userRoot, "Desktop"),
            Downloads: Path.Combine(userRoot, "Downloads"),
            AppData: Path.Combine(userRoot, "AppData", "Roaming"),
            LocalAppData: Path.Combine(userRoot, "AppData", "Local"),
            SavedGames: Path.Combine(userRoot, "Saved Games"),
            WindowsDir: Path.Combine(_tempRoot, "Windows"),
            ProgramFiles: Path.Combine(_tempRoot, "Program Files"),
            ProgramFilesX86: Path.Combine(_tempRoot, "Program Files (x86)"));

        _preferredBackupsDir = Path.Combine(_tempRoot, "exe_dir", "Backups");
        _fallbackBackupsDir = Path.Combine(_envPaths.Desktop, "Backups");
        _downloadsDir = _envPaths.Downloads;
        Directory.CreateDirectory(_downloadsDir);
        Directory.CreateDirectory(_envPaths.Documents);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            ClearReadOnlyRecursively(_tempRoot);
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void RestoreCleanReplace_WhenTargetFolderDoesNotExist_CreatesMissingParentsAndExtractsCleanly()
    {
        var zipPath = CreateTestZip("backup1.zip", new Dictionary<string, string>
        {
            ["slot0.sav"] = "hero-level-50",
            ["sub/options.cfg"] = "difficulty=hard"
        });

        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["USERPROFILE"] = _envPaths.UserProfile
        };

        var profile = new GameProfile
        {
            DisplayName = "MyGame",
            SourceSaveFolderPath = @"%USERPROFILE%\Documents\MyGame\76561197"
        };

        var result = RestoreService.RestoreCleanReplace(
            zipPath,
            profile,
            _preferredBackupsDir,
            _fallbackBackupsDir,
            _envPaths,
            new DateTime(2026, 11, 15, 14, 35, 10, DateTimeKind.Local),
            overrides);

        Assert.Equal(2, result.RestoredFileCount);
        Assert.Null(result.PreRestoreSnapshotZipPath);
        Assert.Equal("hero-level-50", File.ReadAllText(Path.Combine(result.TargetSaveFolderPath, "slot0.sav")));
        Assert.Equal("difficulty=hard", File.ReadAllText(Path.Combine(result.TargetSaveFolderPath, "sub", "options.cfg")));
    }

    [Fact]
    public void RestoreCleanReplace_WhenTargetHasExistingReadOnlyAndStaleFiles_SnapshotsFirstClearsAndRestores()
    {
        var saveFolder = Path.Combine(_envPaths.Documents, "MyGame", "76561197");
        Directory.CreateDirectory(saveFolder);

        var staleAutoSave = Path.Combine(saveFolder, "stale_autosave.sav");
        File.WriteAllText(staleAutoSave, "stale-cloud-autosave");
        File.SetAttributes(staleAutoSave, File.GetAttributes(staleAutoSave) | FileAttributes.ReadOnly);
        File.WriteAllText(Path.Combine(saveFolder, "slot0.sav"), "old-progress");

        var zipPath = CreateTestZip("clean_backup.zip", new Dictionary<string, string>
        {
            ["slot0.sav"] = "restored-progress-100pct"
        });

        var profile = new GameProfile
        {
            DisplayName = "MyGame",
            SourceSaveFolderPath = saveFolder
        };

        var ts = new DateTime(2026, 11, 15, 14, 35, 10, DateTimeKind.Local);
        var result = RestoreService.RestoreCleanReplace(
            zipPath,
            profile,
            _preferredBackupsDir,
            _fallbackBackupsDir,
            _envPaths,
            ts);

        Assert.Equal(1, result.RestoredFileCount);
        Assert.NotNull(result.PreRestoreSnapshotZipPath);
        Assert.Equal("MyGame_pre-restore_2026-11-15_14-35-10.zip", Path.GetFileName(result.PreRestoreSnapshotZipPath));
        Assert.True(File.Exists(result.PreRestoreSnapshotZipPath));

        // Verify stale_autosave.sav is gone from live folder, but preserved in rollback snapshot!
        Assert.False(File.Exists(staleAutoSave));
        Assert.Equal("restored-progress-100pct", File.ReadAllText(Path.Combine(saveFolder, "slot0.sav")));

        using var snapshotZip = ZipFile.OpenRead(result.PreRestoreSnapshotZipPath!);
        var snapshotEntries = snapshotZip.Entries.Select(e => e.FullName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(["slot0.sav", "stale_autosave.sav"], snapshotEntries);
    }

    [Fact]
    public void RestoreCleanReplace_WhenTargetIsProtectedDocumentsOrUserProfile_RefusesBeforeTouchingFiles()
    {
        var existingImportantDoc = Path.Combine(_envPaths.Documents, "keep_me.txt");
        File.WriteAllText(existingImportantDoc, "important");

        var zipPath = CreateTestZip("good.zip", new Dictionary<string, string>
        {
            ["slot0.sav"] = "data"
        });

        var badProfile = new GameProfile
        {
            DisplayName = "Misconfigured",
            SourceSaveFolderPath = _envPaths.Documents
        };

        Assert.Throws<InvalidOperationException>(() =>
            RestoreService.RestoreCleanReplace(
                zipPath,
                badProfile,
                _preferredBackupsDir,
                _fallbackBackupsDir,
                _envPaths,
                DateTime.Now));

        Assert.True(File.Exists(existingImportantDoc));
    }

    [Fact]
    public void RestoreCleanReplace_RejectsCorruptEmptyOrZipSlipArchiveLeavingExistingSavesIntact()
    {
        var saveFolder = Path.Combine(_envPaths.Documents, "SafeGame", "Saves");
        Directory.CreateDirectory(saveFolder);
        var existingSave = Path.Combine(saveFolder, "precious.sav");
        File.WriteAllText(existingSave, "precious-progress");

        var profile = new GameProfile
        {
            DisplayName = "SafeGame",
            SourceSaveFolderPath = saveFolder
        };

        // 1. Corrupt zip
        var corruptZip = Path.Combine(_downloadsDir, "corrupt.zip");
        File.WriteAllBytes(corruptZip, [0x01, 0x02, 0x03, 0x04]);
        Assert.Throws<InvalidDataException>(() =>
            RestoreService.RestoreCleanReplace(corruptZip, profile, _preferredBackupsDir, _fallbackBackupsDir, _envPaths, DateTime.Now));
        Assert.Equal("precious-progress", File.ReadAllText(existingSave));

        // 2. Empty zip (0 file entries)
        var emptyZip = CreateTestZip("empty.zip", new Dictionary<string, string>());
        Assert.Throws<InvalidDataException>(() =>
            RestoreService.RestoreCleanReplace(emptyZip, profile, _preferredBackupsDir, _fallbackBackupsDir, _envPaths, DateTime.Now));
        Assert.Equal("precious-progress", File.ReadAllText(existingSave));

        // 3. Zip-Slip path traversal entry
        var zipSlip = CreateTestZip("evil.zip", new Dictionary<string, string>
        {
            ["../../escaped_evil.bat"] = "@echo pwned"
        });
        Assert.Throws<InvalidDataException>(() =>
            RestoreService.RestoreCleanReplace(zipSlip, profile, _preferredBackupsDir, _fallbackBackupsDir, _envPaths, DateTime.Now));
        Assert.Equal("precious-progress", File.ReadAllText(existingSave));
        Assert.False(File.Exists(Path.Combine(_envPaths.Documents, "escaped_evil.bat")));
    }

    private string CreateTestZip(string fileName, IDictionary<string, string> files)
    {
        var path = Path.Combine(_downloadsDir, fileName);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var kvp in files)
        {
            var entry = zip.CreateEntry(kvp.Key);
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(kvp.Value);
        }

        return path;
    }

    private static void ClearReadOnlyRecursively(string dir)
    {
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            var attrs = File.GetAttributes(file);
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
            }
        }
    }
}
