using System.Collections.Concurrent;
using GameSaveManager.Core.Models;

namespace GameSaveManager.Core.Services;

public enum AutoBackupTickOutcome
{
    SkippedFolderMissingOrEmpty,
    SkippedNoChanges,
    SkippedBusy,
    UploadedRollingBackup
}

public sealed record AutoBackupTickResult(
    AutoBackupTickOutcome Outcome,
    string? LocalZipPath,
    string? RemoteFileId,
    bool UpdatedExistingRemoteFile,
    string Message);

public sealed class AutoBackupCoordinator
{
    private readonly ConcurrentDictionary<string, string> _lastFingerprintsByProfileId = new(StringComparer.Ordinal);

    public SemaphoreSlim OperationLock { get; } = new(1, 1);

    public void RecordCompletedBackupFingerprint(string profileId, string fingerprintHex)
    {
        if (!string.IsNullOrWhiteSpace(profileId) && !string.IsNullOrWhiteSpace(fingerprintHex))
        {
            _lastFingerprintsByProfileId[profileId] = fingerprintHex;
        }
    }

    public async Task<AutoBackupTickResult> RunTickAsync(
        GameProfile profile,
        string preferredBackupsDir,
        string fallbackBackupsDir,
        IGoogleDriveUploader uploader,
        IDictionary<string, string>? envOverrides = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(uploader);

        if (!await OperationLock.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return new AutoBackupTickResult(
                AutoBackupTickOutcome.SkippedBusy,
                null,
                null,
                false,
                "Auto-backup skipped: another backup or restore is currently running.");
        }

        try
        {
            var expandedSaveDir = PathPortabilityHelper.ExpandPath(profile.SourceSaveFolderPath, envOverrides);
            var fp = SaveFolderChangeDetector.ComputeFingerprint(expandedSaveDir);
            if (!fp.FolderExists || fp.FileCount == 0 || string.IsNullOrEmpty(fp.FingerprintHex))
            {
                return new AutoBackupTickResult(
                    AutoBackupTickOutcome.SkippedFolderMissingOrEmpty,
                    null,
                    null,
                    false,
                    "Auto-backup check: save folder is empty or not created yet.");
            }

            if (_lastFingerprintsByProfileId.TryGetValue(profile.Id, out var previousFp) &&
                string.Equals(previousFp, fp.FingerprintHex, StringComparison.Ordinal))
            {
                return new AutoBackupTickResult(
                    AutoBackupTickOutcome.SkippedNoChanges,
                    null,
                    null,
                    false,
                    $"Auto-backup check ({profile.DisplayName}): no save modifications detected.");
            }

            var backup = BackupService.CreateRollingAutoBackup(profile, preferredBackupsDir, fallbackBackupsDir, envOverrides);
            var remoteName = Path.GetFileName(backup.ZipFilePath);
            var folderId = GoogleDriveUrlParser.TryExtractFolderId(profile.GoogleDriveFolderUrl);

            var upload = await uploader.UpsertRollingFileAsync(backup.ZipFilePath, remoteName, folderId, ct).ConfigureAwait(false);
            _lastFingerprintsByProfileId[profile.Id] = backup.FolderFingerprintHex;

            var verb = upload.UpdatedExistingFile ? "updated existing rolling file" : "uploaded new rolling file";
            return new AutoBackupTickResult(
                AutoBackupTickOutcome.UploadedRollingBackup,
                backup.ZipFilePath,
                upload.FileId,
                upload.UpdatedExistingFile,
                $"Auto-backup complete ({profile.DisplayName}): {verb} '{remoteName}' on Google Drive.");
        }
        finally
        {
            OperationLock.Release();
        }
    }
}
