using GameSaveManager.Core.Models;

namespace GameSaveManager.Core.Services;

public enum ConfigSyncOutcome
{
    SyncedNewFile,
    SyncedUpdatedExisting,
    SkippedNoUploader,
    SkippedInvalidFolderUrl,
    Failed
}

public sealed record ConfigSyncResult(
    ConfigSyncOutcome Outcome,
    string? FileId,
    bool UpdatedExistingFile,
    string Message)
{
    public bool Success => Outcome is ConfigSyncOutcome.SyncedNewFile or ConfigSyncOutcome.SyncedUpdatedExisting;
}

/// <summary>
/// Auto-syncs the local profiles.json to a Google Drive folder in place:
/// PATCHes the existing remote profiles.json when present, otherwise POSTs a new one.
/// Never throws — all failures are returned as a <see cref="ConfigSyncResult"/> so the
/// UI can log them without interrupting gameplay or backup flows.
/// </summary>
public static class ConfigDriveSyncService
{
    public const string RemoteConfigFileName = "profiles.json";

    public static string? ResolveConfigFolderId(ProfileStoreData store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return GoogleDriveUrlParser.TryExtractFolderId(store.AppConfigDriveFolderUrl);
    }

    public static async Task<ConfigSyncResult> SyncAsync(
        ProfileStoreData store,
        string activeConfigPath,
        string baseDir,
        string desktopFallbackDir,
        IGoogleDriveUploader? uploader,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (uploader is null)
        {
            return new ConfigSyncResult(
                ConfigSyncOutcome.SkippedNoUploader,
                null,
                false,
                "Config Drive sync skipped: Direct Google Drive API is not active (no credentials.json). Local profiles.json was still saved.");
        }

        var folderId = ResolveConfigFolderId(store);
        if (string.IsNullOrWhiteSpace(folderId))
        {
            return new ConfigSyncResult(
                ConfigSyncOutcome.SkippedInvalidFolderUrl,
                null,
                false,
                $"Config Drive sync skipped: App Config Drive Folder URL is missing or invalid ('{store.AppConfigDriveFolderUrl}').");
        }

        string localPath;
        try
        {
            localPath = ProfileStoreService.Save(store, baseDir, desktopFallbackDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ConfigSyncResult(
                ConfigSyncOutcome.Failed,
                null,
                false,
                $"Config Drive sync failed: could not save local profiles.json: {ex.Message}");
        }

        if (!string.IsNullOrWhiteSpace(activeConfigPath))
        {
            localPath = activeConfigPath;
        }

        try
        {
            var upload = await uploader.UpsertRollingFileAsync(
                localPath, RemoteConfigFileName, folderId, ct).ConfigureAwait(false);

            store.LastConfigSyncUtc = DateTimeOffset.UtcNow;
            store.LastConfigSyncFileId = upload.FileId;

            var verb = upload.UpdatedExistingFile ? "updated existing" : "created new";
            return new ConfigSyncResult(
                upload.UpdatedExistingFile ? ConfigSyncOutcome.SyncedUpdatedExisting : ConfigSyncOutcome.SyncedNewFile,
                upload.FileId,
                upload.UpdatedExistingFile,
                $"Config synced to Drive ({verb} '{RemoteConfigFileName}', File ID: {upload.FileId}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return new ConfigSyncResult(
                ConfigSyncOutcome.Failed,
                null,
                false,
                $"Config Drive sync failed: {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ConfigSyncResult(
                ConfigSyncOutcome.Failed,
                null,
                false,
                $"Config Drive sync failed: {ex.Message}");
        }
    }
}
