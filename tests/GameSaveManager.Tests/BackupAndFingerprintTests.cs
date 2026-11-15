using System.IO.Compression;
using System.Text;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

public sealed class BackupAndFingerprintTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "gsm_backup_test_" + Guid.NewGuid().ToString("N"));
    private readonly string _saveDir;
    private readonly string _preferredBackupsDir;
    private readonly string _fallbackBackupsDir;

    public BackupAndFingerprintTests()
    {
        _saveDir = Path.Combine(_tempRoot, "Users", "kiosk", "Documents", "SpiderMan", "76561197");
        _preferredBackupsDir = Path.Combine(_tempRoot, "exe_dir", "Backups");
        _fallbackBackupsDir = Path.Combine(_tempRoot, "Desktop", "Backups");
        Directory.CreateDirectory(_saveDir);
    }

    public void Dispose()
    {
        var readOnlyParent = Path.GetDirectoryName(_preferredBackupsDir);
        if (!OperatingSystem.IsWindows() && !string.IsNullOrEmpty(readOnlyParent) && Directory.Exists(readOnlyParent))
        {
            File.SetUnixFileMode(readOnlyParent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ComputeFingerprint_IsDeterministicAndDetectsContentOrFileSetMutations()
    {
        var slot0 = Path.Combine(_saveDir, "slot0.sav");
        var subCfg = Path.Combine(_saveDir, "config", "settings.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(subCfg)!);
        File.WriteAllText(slot0, "chapter-1");
        File.WriteAllText(subCfg, "fov=90");

        var fp1 = SaveFolderChangeDetector.ComputeFingerprint(_saveDir);
        var fp2 = SaveFolderChangeDetector.ComputeFingerprint(_saveDir);

        Assert.True(fp1.FolderExists);
        Assert.Equal(2, fp1.FileCount);
        Assert.NotNull(fp1.FingerprintHex);
        Assert.Equal(fp1.FingerprintHex, fp2.FingerprintHex);

        // Modify file content + timestamp
        File.WriteAllText(slot0, "chapter-2-boss-defeated");
        File.SetLastWriteTimeUtc(slot0, DateTime.UtcNow.AddSeconds(5));
        var fp3 = SaveFolderChangeDetector.ComputeFingerprint(_saveDir);
        Assert.NotEqual(fp1.FingerprintHex, fp3.FingerprintHex);

        // Add another file
        File.WriteAllText(Path.Combine(_saveDir, "slot1.sav"), "new-slot");
        var fp4 = SaveFolderChangeDetector.ComputeFingerprint(_saveDir);
        Assert.Equal(3, fp4.FileCount);
        Assert.NotEqual(fp3.FingerprintHex, fp4.FingerprintHex);
    }

    [Fact]
    public void CreateTimestampedBackup_CreatesExpectedFileNameRootRelativeEntriesAndAvoidsSameMinuteCollision()
    {
        File.WriteAllText(Path.Combine(_saveDir, "slot0.sav"), "save-bytes-0");
        Directory.CreateDirectory(Path.Combine(_saveDir, "config"));
        File.WriteAllText(Path.Combine(_saveDir, "config", "settings.ini"), "hdr=true");

        var profile = new GameProfile
        {
            DisplayName = "Spider-Man: Remastered",
            SourceSaveFolderPath = _saveDir,
            GoogleDriveFolderUrl = "https://drive.google.com/drive/folders/1Abc"
        };

        var ts = new DateTime(2026, 11, 15, 14, 30, 5, DateTimeKind.Local);
        var first = BackupService.CreateTimestampedBackup(profile, _preferredBackupsDir, _fallbackBackupsDir, ts);
        var second = BackupService.CreateTimestampedBackup(profile, _preferredBackupsDir, _fallbackBackupsDir, ts);

        Assert.Equal("Spider-Man_Remastered_2026-11-15_14-30.zip", Path.GetFileName(first.ZipFilePath));
        Assert.NotEqual(first.ZipFilePath, second.ZipFilePath);
        Assert.True(File.Exists(first.ZipFilePath));
        Assert.True(File.Exists(second.ZipFilePath));
        Assert.Equal(2, first.FileCount);

        using var archive = ZipFile.OpenRead(first.ZipFilePath);
        var entryNames = archive.Entries.Select(e => e.FullName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(["config/settings.ini", "slot0.sav"], entryNames);
    }

    [Fact]
    public void CreateTimestampedBackup_RejectsMissingOrEmptySaveDirectoryByDefault()
    {
        var emptyProfile = new GameProfile
        {
            DisplayName = "Spider-Man",
            SourceSaveFolderPath = _saveDir
        };

        Assert.Throws<InvalidOperationException>(() =>
            BackupService.CreateTimestampedBackup(emptyProfile, _preferredBackupsDir, _fallbackBackupsDir, DateTime.Now));

        var missingProfile = new GameProfile
        {
            DisplayName = "Spider-Man",
            SourceSaveFolderPath = Path.Combine(_tempRoot, "does_not_exist")
        };

        Assert.Throws<DirectoryNotFoundException>(() =>
            BackupService.CreateTimestampedBackup(missingProfile, _preferredBackupsDir, _fallbackBackupsDir, DateTime.Now));
    }

    [Fact]
    public void CreateRollingAutoBackup_SucceedsWhileGameHoldsSharedReadWriteFileLockAndLeavesNoTempFiles()
    {
        var activeSavePath = Path.Combine(_saveDir, "autosave_live.sav");
        var payload = Encoding.UTF8.GetBytes("live-in-game-autosave-payload-v1");

        using var gameWriteStream = new FileStream(
            activeSavePath,
            FileMode.Create,
            FileAccess.ReadWrite,
            FileShare.ReadWrite);
        gameWriteStream.Write(payload, 0, payload.Length);
        gameWriteStream.Flush();

        var profile = new GameProfile
        {
            DisplayName = "Spider-Man: Remastered",
            SourceSaveFolderPath = _saveDir
        };

        var fp = SaveFolderChangeDetector.ComputeFingerprint(_saveDir);
        Assert.True(fp.FolderExists);
        Assert.Equal(1, fp.FileCount);

        var result1 = BackupService.CreateRollingAutoBackup(profile, _preferredBackupsDir, _fallbackBackupsDir);
        Assert.Equal("AutoBackup_Spider-Man_Remastered.zip", Path.GetFileName(result1.ZipFilePath));

        // Update file while still open and run rolling backup again (atomic overwrite)
        var payloadV2 = Encoding.UTF8.GetBytes("live-in-game-autosave-payload-v2-updated");
        gameWriteStream.SetLength(0);
        gameWriteStream.Write(payloadV2, 0, payloadV2.Length);
        gameWriteStream.Flush();

        var result2 = BackupService.CreateRollingAutoBackup(profile, _preferredBackupsDir, _fallbackBackupsDir);
        Assert.Equal(result1.ZipFilePath, result2.ZipFilePath);

        var filesInBackups = Directory.GetFiles(_preferredBackupsDir);
        Assert.Single(filesInBackups);

        using var archive = ZipFile.OpenRead(result2.ZipFilePath);
        var entry = Assert.Single(archive.Entries);
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        Assert.Equal("live-in-game-autosave-payload-v2-updated", reader.ReadToEnd());
    }

    [Fact]
    public void CreateRollingAutoBackup_FallsBackWhenPreferredDirectoryParentIsReadOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.WriteAllText(Path.Combine(_saveDir, "slot1.sav"), "data");
        var readOnlyParent = Path.GetDirectoryName(_preferredBackupsDir)!;
        Directory.CreateDirectory(readOnlyParent);
        File.SetUnixFileMode(readOnlyParent, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        var profile = new GameProfile
        {
            DisplayName = "Hades",
            SourceSaveFolderPath = _saveDir
        };

        var result = BackupService.CreateRollingAutoBackup(profile, _preferredBackupsDir, _fallbackBackupsDir);
        Assert.True(result.UsedFallbackDirectory);
        Assert.StartsWith(_fallbackBackupsDir, result.ZipFilePath, StringComparison.Ordinal);
        Assert.True(File.Exists(result.ZipFilePath));
    }
}
