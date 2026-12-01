using System.Text;
using System.Text.Json;
using GameSaveManager.Core.Models;

namespace GameSaveManager.Core.Services;

public sealed record ProfileLoadResult(
    ProfileStoreData Data,
    string ActiveFilePath,
    string SourceDescription,
    string? WarningMessage = null);

public static class ProfileStoreService
{
    public const string DefaultConfigFileName = "profiles.json";

    internal static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    internal static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public static ProfileLoadResult DiscoverAndLoad(string baseDir, string downloadsDir, string desktopFallbackDir)
    {
        var baseCandidatePath = Path.Combine(baseDir, DefaultConfigFileName);
        var downloadsCandidatePath = Path.Combine(downloadsDir, DefaultConfigFileName);
        var warnings = new List<string>();

        var baseLoaded = TryReadCandidate(baseCandidatePath, "app folder", warnings);
        var downloadsLoaded = !string.Equals(
                Path.GetFullPath(baseCandidatePath),
                Path.GetFullPath(downloadsCandidatePath),
                StringComparison.OrdinalIgnoreCase)
            ? TryReadCandidate(downloadsCandidatePath, "Downloads", warnings)
            : null;

        var warningText = warnings.Count > 0 ? string.Join(" ", warnings) : null;

        if (baseLoaded is null && downloadsLoaded is null)
        {
            var writable = PathPortabilityHelper.ResolveWritableDirectory(baseDir, desktopFallbackDir);
            var targetFile = Path.Combine(writable.DirectoryPath, DefaultConfigFileName);
            return new ProfileLoadResult(
                new ProfileStoreData(),
                targetFile,
                "New configuration (no existing profiles.json found)",
                warningText);
        }

        CandidateConfig chosen;
        bool fromDownloads;
        if (baseLoaded is not null && downloadsLoaded is not null)
        {
            if (downloadsLoaded.EffectiveTimestamp >= baseLoaded.EffectiveTimestamp)
            {
                chosen = downloadsLoaded;
                fromDownloads = true;
            }
            else
            {
                chosen = baseLoaded;
                fromDownloads = false;
            }
        }
        else if (downloadsLoaded is not null)
        {
            chosen = downloadsLoaded;
            fromDownloads = true;
        }
        else
        {
            chosen = baseLoaded!;
            fromDownloads = false;
        }

        NormalizeStore(chosen.Data);

        if (fromDownloads)
        {
            try
            {
                var writable = PathPortabilityHelper.ResolveWritableDirectory(baseDir, desktopFallbackDir);
                var syncedActivePath = Path.Combine(writable.DirectoryPath, DefaultConfigFileName);
                WriteAtomically(chosen.Data, syncedActivePath);
                return new ProfileLoadResult(
                    chosen.Data,
                    syncedActivePath,
                    $"Auto-loaded from Downloads ({downloadsCandidatePath})",
                    warningText);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new ProfileLoadResult(
                    chosen.Data,
                    downloadsCandidatePath,
                    $"Auto-loaded from Downloads ({downloadsCandidatePath})",
                    warningText);
            }
        }

        return new ProfileLoadResult(
            chosen.Data,
            baseCandidatePath,
            $"Loaded from app directory ({baseCandidatePath})",
            warningText);
    }

    public static string Save(ProfileStoreData data, string preferredDir, string fallbackDir)
    {
        ArgumentNullException.ThrowIfNull(data);
        NormalizeStore(data);
        data.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var writable = PathPortabilityHelper.ResolveWritableDirectory(preferredDir, fallbackDir);
        var targetFilePath = Path.Combine(writable.DirectoryPath, DefaultConfigFileName);
        WriteAtomically(data, targetFilePath);
        return targetFilePath;
    }

    public static string ExportToFile(ProfileStoreData data, string destinationFilePath)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (string.IsNullOrWhiteSpace(destinationFilePath))
        {
            throw new ArgumentException("Destination file path is required.", nameof(destinationFilePath));
        }

        NormalizeStore(data);
        if (data.UpdatedAtUtc == default)
        {
            data.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        var parentDir = Path.GetDirectoryName(Path.GetFullPath(destinationFilePath));
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        WriteAtomically(data, destinationFilePath);
        return Path.GetFullPath(destinationFilePath);
    }

    public static ProfileStoreData ImportFromFile(string sourceFilePath)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("Configuration file not found.", sourceFilePath);
        }

        var json = File.ReadAllText(sourceFilePath, Encoding.UTF8);
        var parsed = JsonSerializer.Deserialize<ProfileStoreData>(json, IndentedJsonOptions)
            ?? throw new InvalidDataException("Configuration file deserialized to null.");

        NormalizeStore(parsed);
        return parsed;
    }

    internal static void NormalizeStore(ProfileStoreData store)
    {
        store.SchemaVersion = store.SchemaVersion <= 0 ? 1 : store.SchemaVersion;
        store.Profiles ??= [];
        if (store.AutoBackupIntervalMinutes <= 0)
        {
            store.AutoBackupIntervalMinutes = 10;
        }

        if (string.IsNullOrWhiteSpace(store.AppConfigDriveFolderUrl))
        {
            store.AppConfigDriveFolderUrl = ProfileStoreData.DefaultAppConfigDriveFolderUrl;
        }

        store.AccentThemeId = AccentThemeService.NormalizeThemeId(store.AccentThemeId);
        store.UiModeId = UiModeService.NormalizeModeId(store.UiModeId);
        store.LastConfigSyncFileId ??= string.Empty;

        foreach (var profile in store.Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Id))
            {
                profile.Id = Guid.NewGuid().ToString("N");
            }

            profile.DisplayName ??= string.Empty;
            profile.SourceSaveFolderPath ??= string.Empty;
            profile.GoogleDriveFolderUrl ??= string.Empty;
            profile.CoverImagePath ??= string.Empty;
            profile.LastBackupFileName ??= string.Empty;
        }

        if (store.Profiles.Count > 0 &&
            (string.IsNullOrWhiteSpace(store.SelectedProfileId) ||
             store.Profiles.All(p => !string.Equals(p.Id, store.SelectedProfileId, StringComparison.Ordinal))))
        {
            store.SelectedProfileId = store.Profiles[0].Id;
        }
    }

    private static void WriteAtomically(ProfileStoreData data, string filePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))
            ?? throw new InvalidOperationException("Cannot resolve parent directory.");
        Directory.CreateDirectory(directory);

        var tempFile = Path.Combine(directory, $".profiles_{Guid.NewGuid():N}.tmp");
        var json = JsonSerializer.Serialize(data, IndentedJsonOptions);
        File.WriteAllText(tempFile, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempFile, filePath, overwrite: true);
    }

    private static CandidateConfig? TryReadCandidate(string filePath, string label, List<string> warnings)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(filePath, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<ProfileStoreData>(json, IndentedJsonOptions);
            if (parsed is null || parsed.Profiles is null)
            {
                warnings.Add($"Skipped invalid profiles.json in {label}.");
                return null;
            }

            var fileWriteUtc = new DateTimeOffset(File.GetLastWriteTimeUtc(filePath), TimeSpan.Zero);
            var effectiveTimestamp = parsed.UpdatedAtUtc != default ? parsed.UpdatedAtUtc : fileWriteUtc;
            return new CandidateConfig(parsed, filePath, effectiveTimestamp);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            warnings.Add($"Skipped unreadable/corrupt profiles.json in {label} ({ex.GetType().Name}).");
            return null;
        }
    }

    private sealed record CandidateConfig(ProfileStoreData Data, string FilePath, DateTimeOffset EffectiveTimestamp);
}
