using System.IO.Compression;
using GameSaveManager.Core.Models;

namespace GameSaveManager.Core.Services;

public sealed record RestoreResult(
    int RestoredFileCount,
    string TargetSaveFolderPath,
    string? PreRestoreSnapshotZipPath);

public static class RestoreService
{
    public static RestoreResult RestoreCleanReplace(
        string zipFilePath,
        GameProfile profile,
        string preferredBackupsDir,
        string fallbackBackupsDir,
        EnvironmentPaths envPaths,
        DateTime timestampLocal,
        IDictionary<string, string>? envOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(envPaths);

        if (string.IsNullOrWhiteSpace(zipFilePath) || !File.Exists(zipFilePath))
        {
            throw new FileNotFoundException("Selected backup .zip archive does not exist.", zipFilePath);
        }

        if (string.IsNullOrWhiteSpace(profile.SourceSaveFolderPath))
        {
            throw new InvalidOperationException("Selected profile does not have a Source Save Folder Path configured.");
        }

        var expandedTarget = PathPortabilityHelper.ExpandPath(profile.SourceSaveFolderPath, envOverrides);
        if (PathPortabilityHelper.IsDangerousRestoreTarget(expandedTarget, envPaths, out var dangerReason))
        {
            throw new InvalidOperationException(dangerReason);
        }

        var fullTargetDir = Path.GetFullPath(expandedTarget)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullTargetDirWithSep = fullTargetDir + Path.DirectorySeparatorChar;
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        // Pre-flight archive integrity & Zip-Slip validation BEFORE touching disk
        using var zipStream = new FileStream(zipFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: false);

        var fileEntries = new List<(ZipArchiveEntry Entry, string FullDestinationPath)>();
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')))
            {
                continue; // Directory marker entry
            }

            var relativeNormalized = entry.FullName
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);

            if (Path.IsPathRooted(relativeNormalized))
            {
                throw new InvalidDataException($"Backup archive contains rooted path entry '{entry.FullName}'.");
            }

            var candidateDestPath = Path.GetFullPath(Path.Combine(fullTargetDir, relativeNormalized));
            if (!candidateDestPath.StartsWith(fullTargetDirWithSep, pathComparison))
            {
                throw new InvalidDataException($"Backup archive contains unsafe path traversal entry '{entry.FullName}'.");
            }

            fileEntries.Add((entry, candidateDestPath));
        }

        if (fileEntries.Count == 0)
        {
            throw new InvalidDataException("Selected backup .zip archive contains zero save files.");
        }

        // Snapshot existing files if target directory already exists and is non-empty
        string? preRestoreSnapshotZipPath = null;
        if (Directory.Exists(fullTargetDir) && Directory.EnumerateFiles(fullTargetDir, "*", SearchOption.AllDirectories).Any())
        {
            var (backupsDir, _) = PathPortabilityHelper.ResolveWritableDirectory(preferredBackupsDir, fallbackBackupsDir);
            var safeName = PathPortabilityHelper.SanitizeFileNameSegment(profile.DisplayName);
            var stamp = timestampLocal.ToString("yyyy-MM-dd_HH-mm-ss");
            var snapshotCandidate = Path.Combine(backupsDir, $"{safeName}_pre-restore_{stamp}.zip");
            if (File.Exists(snapshotCandidate))
            {
                snapshotCandidate = Path.Combine(backupsDir, $"{safeName}_pre-restore_{stamp}_{Guid.NewGuid().ToString("N")[..6]}.zip");
            }

            BackupService.WriteDirectoryContentsAtomicallyToZip(fullTargetDir, snapshotCandidate, allowEmptyFolder: false);
            preRestoreSnapshotZipPath = snapshotCandidate;

            ClearDirectoryContents(fullTargetDir);
        }
        else
        {
            Directory.CreateDirectory(fullTargetDir);
        }

        // Extract validated archive entries
        var extractedCount = 0;
        foreach (var (entry, destPath) in fileEntries)
        {
            var parentDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            using (var entryStream = entry.Open())
            using (var outputStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                entryStream.CopyTo(outputStream);
            }

            if (entry.LastWriteTime.Year is >= 1980 and <= 2107)
            {
                try { File.SetLastWriteTimeUtc(destPath, entry.LastWriteTime.UtcDateTime); } catch { /* non-fatal */ }
            }

            extractedCount++;
        }

        return new RestoreResult(extractedCount, fullTargetDir, preRestoreSnapshotZipPath);
    }

    private static void ClearDirectoryContents(string targetDir)
    {
        foreach (var filePath in Directory.EnumerateFiles(targetDir, "*", SearchOption.AllDirectories))
        {
            var attrs = File.GetAttributes(filePath);
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(filePath, attrs & ~FileAttributes.ReadOnly);
            }

            File.Delete(filePath);
        }

        foreach (var subDir in Directory.GetDirectories(targetDir))
        {
            Directory.Delete(subDir, recursive: true);
        }
    }
}
