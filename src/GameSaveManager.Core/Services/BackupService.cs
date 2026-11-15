using System.IO.Compression;
using GameSaveManager.Core.Models;

namespace GameSaveManager.Core.Services;

public sealed record BackupResult(
    string ZipFilePath,
    int FileCount,
    long ZipSizeBytes,
    bool UsedFallbackDirectory,
    string FolderFingerprintHex);

public static class BackupService
{
    public static string GetRollingBackupFileName(string displayName)
        => $"AutoBackup_{PathPortabilityHelper.SanitizeFileNameSegment(displayName)}.zip";

    public static BackupResult CreateTimestampedBackup(
        GameProfile profile,
        string preferredBackupsDir,
        string fallbackBackupsDir,
        DateTime timestampLocal,
        bool allowEmptyFolder = false,
        IDictionary<string, string>? envOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var expandedSourceDir = ValidateAndResolveSourceFolder(profile, envOverrides);
        var (backupsDir, usedFallback) = PathPortabilityHelper.ResolveWritableDirectory(preferredBackupsDir, fallbackBackupsDir);

        var safeName = PathPortabilityHelper.SanitizeFileNameSegment(profile.DisplayName);
        var baseStamp = timestampLocal.ToString("yyyy-MM-dd_HH-mm");
        var zipPath = ResolveUniqueTimestampedZipPath(backupsDir, safeName, baseStamp, timestampLocal);

        var (fileCount, fingerprintHex) = WriteDirectoryContentsAtomicallyToZip(expandedSourceDir, zipPath, allowEmptyFolder);
        var sizeBytes = new FileInfo(zipPath).Length;

        return new BackupResult(zipPath, fileCount, sizeBytes, usedFallback, fingerprintHex);
    }

    public static BackupResult CreateRollingAutoBackup(
        GameProfile profile,
        string preferredBackupsDir,
        string fallbackBackupsDir,
        IDictionary<string, string>? envOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var expandedSourceDir = ValidateAndResolveSourceFolder(profile, envOverrides);
        var (backupsDir, usedFallback) = PathPortabilityHelper.ResolveWritableDirectory(preferredBackupsDir, fallbackBackupsDir);

        var rollingFileName = GetRollingBackupFileName(profile.DisplayName);
        var zipPath = Path.Combine(backupsDir, rollingFileName);

        var (fileCount, fingerprintHex) = WriteDirectoryContentsAtomicallyToZip(expandedSourceDir, zipPath, allowEmptyFolder: false);
        var sizeBytes = new FileInfo(zipPath).Length;

        return new BackupResult(zipPath, fileCount, sizeBytes, usedFallback, fingerprintHex);
    }

    internal static (int FileCount, string FingerprintHex) WriteDirectoryContentsAtomicallyToZip(
        string sourceDir,
        string destinationZipPath,
        bool allowEmptyFolder)
    {
        var fullSourceDir = Path.GetFullPath(sourceDir);
        if (!Directory.Exists(fullSourceDir))
        {
            throw new DirectoryNotFoundException($"Source save directory does not exist: '{fullSourceDir}'.");
        }

        var sourceFiles = Directory.EnumerateFiles(fullSourceDir, "*", SearchOption.AllDirectories)
            .Select(f => (FullPath: f, RelativeEntryName: Path.GetRelativePath(fullSourceDir, f).Replace('\\', '/')))
            .OrderBy(x => x.RelativeEntryName, StringComparer.Ordinal)
            .ToList();

        if (sourceFiles.Count == 0 && !allowEmptyFolder)
        {
            throw new InvalidOperationException($"Source save directory '{fullSourceDir}' contains no save files to back up.");
        }

        var destParent = Path.GetDirectoryName(Path.GetFullPath(destinationZipPath))
            ?? throw new InvalidOperationException("Cannot determine backup destination directory.");
        Directory.CreateDirectory(destParent);

        var tempZipPath = Path.Combine(destParent, $".{Path.GetFileName(destinationZipPath)}.{Guid.NewGuid():N}.tmp");
        var archivedCount = 0;

        try
        {
            using (var zipStream = new FileStream(tempZipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                foreach (var (fullPath, relativeEntryName) in sourceFiles)
                {
                    if (!File.Exists(fullPath))
                    {
                        continue;
                    }

                    using var input = new FileStream(
                        fullPath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);

                    var entry = archive.CreateEntry(relativeEntryName, CompressionLevel.Optimal);
                    var lastWriteLocal = File.GetLastWriteTime(fullPath);
                    if (lastWriteLocal.Year is >= 1980 and <= 2107)
                    {
                        entry.LastWriteTime = lastWriteLocal;
                    }

                    using var entryStream = entry.Open();
                    input.CopyTo(entryStream);
                    archivedCount++;
                }
            }

            if (archivedCount == 0 && !allowEmptyFolder)
            {
                File.Delete(tempZipPath);
                throw new InvalidOperationException($"Source save directory '{fullSourceDir}' contains no readable save files.");
            }

            File.Move(tempZipPath, destinationZipPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempZipPath))
            {
                try { File.Delete(tempZipPath); } catch { /* best-effort cleanup */ }
            }

            throw;
        }

        var fp = SaveFolderChangeDetector.ComputeFingerprint(fullSourceDir);
        return (archivedCount, fp.FingerprintHex ?? string.Empty);
    }

    private static string ValidateAndResolveSourceFolder(GameProfile profile, IDictionary<string, string>? envOverrides)
    {
        if (string.IsNullOrWhiteSpace(profile.SourceSaveFolderPath))
        {
            throw new InvalidOperationException("Profile does not have a Source Save Folder Path configured.");
        }

        var expanded = PathPortabilityHelper.ExpandPath(profile.SourceSaveFolderPath, envOverrides);
        if (!Directory.Exists(expanded))
        {
            throw new DirectoryNotFoundException($"Save folder not found: '{expanded}'.");
        }

        return Path.GetFullPath(expanded);
    }

    private static string ResolveUniqueTimestampedZipPath(string backupsDir, string safeName, string baseStamp, DateTime timestampLocal)
    {
        var candidate = Path.Combine(backupsDir, $"{safeName}_{baseStamp}.zip");
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        var withSeconds = Path.Combine(backupsDir, $"{safeName}_{baseStamp}-{timestampLocal:ss}.zip");
        if (!File.Exists(withSeconds))
        {
            return withSeconds;
        }

        var counter = 2;
        while (true)
        {
            var numbered = Path.Combine(backupsDir, $"{safeName}_{baseStamp}-{timestampLocal:ss}_{counter}.zip");
            if (!File.Exists(numbered))
            {
                return numbered;
            }

            counter++;
        }
    }
}
