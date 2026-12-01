namespace GameSaveManager.Core.Services;

public sealed record SaveFolderStats(
    bool FolderExists,
    int FileCount,
    long TotalBytes,
    DateTime? LatestFileWriteLocal);

public sealed record LatestBackupInfo(
    string ZipFilePath,
    string FileName,
    DateTime LastWriteLocal,
    long SizeBytes);

public static class SaveFolderStatsService
{
    public static SaveFolderStats ComputeStats(string? expandedFolderPath)
    {
        if (string.IsNullOrWhiteSpace(expandedFolderPath) || !Directory.Exists(expandedFolderPath))
        {
            return new SaveFolderStats(FolderExists: false, FileCount: 0, TotalBytes: 0, LatestFileWriteLocal: null);
        }

        var fullRoot = Path.GetFullPath(expandedFolderPath);
        var count = 0;
        long total = 0;
        DateTime? latest = null;

        try
        {
            foreach (var filePath in Directory.EnumerateFiles(fullRoot, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var info = new FileInfo(filePath);
                    if (!info.Exists)
                    {
                        continue;
                    }

                    count++;
                    total += info.Length;
                    var write = info.LastWriteTime;
                    if (latest is null || write > latest.Value)
                    {
                        latest = write;
                    }
                }
                catch (IOException)
                {
                    // Transient file locked/deleted by the game mid-scan
                }
                catch (UnauthorizedAccessException)
                {
                    // Skip inaccessible files on restricted kiosk VMs
                }
            }
        }
        catch (IOException)
        {
            // Return partial stats collected so far
        }
        catch (UnauthorizedAccessException)
        {
        }

        return new SaveFolderStats(FolderExists: true, FileCount: count, TotalBytes: total, LatestFileWriteLocal: latest);
    }

    /// <summary>
    /// Finds the newest local backup archive for a game by scanning the preferred and
    /// fallback backup directories for timestamped and rolling AutoBackup zips.
    /// </summary>
    public static LatestBackupInfo? FindLatestBackup(
        string displayName,
        string preferredBackupsDir,
        string fallbackBackupsDir)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return null;
        }

        var safeName = PathPortabilityHelper.SanitizeFileNameSegment(displayName);
        var rollingName = BackupService.GetRollingBackupFileName(displayName);
        LatestBackupInfo? best = null;

        foreach (var dir in new[] { preferredBackupsDir, fallbackBackupsDir })
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                continue;
            }

            IEnumerable<string> candidates;
            try
            {
                candidates = Directory.EnumerateFiles(dir, "*.zip", SearchOption.TopDirectoryOnly);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var candidate in candidates)
            {
                var fileName = Path.GetFileName(candidate);
                var isRolling = string.Equals(fileName, rollingName, StringComparison.OrdinalIgnoreCase);
                var isTimestamped = fileName.StartsWith(safeName + "_", StringComparison.OrdinalIgnoreCase);
                if (!isRolling && !isTimestamped)
                {
                    continue;
                }

                try
                {
                    var info = new FileInfo(candidate);
                    if (!info.Exists)
                    {
                        continue;
                    }

                    var entry = new LatestBackupInfo(candidate, fileName, info.LastWriteTime, info.Length);
                    if (best is null || entry.LastWriteLocal > best.LastWriteLocal)
                    {
                        best = entry;
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        return best;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:F1} KB";
        }

        if (bytes < 1024L * 1024 * 1024)
        {
            return $"{bytes / (1024.0 * 1024.0):F1} MB";
        }

        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    public static string FormatRelativeTime(DateTimeOffset? utcTime, DateTimeOffset? nowUtc = null)
    {
        if (utcTime is null)
        {
            return "never";
        }

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var elapsed = now - utcTime.Value;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        if (elapsed < TimeSpan.FromSeconds(45))
        {
            return "just now";
        }

        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "1m ago";
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            return $"{(int)elapsed.TotalMinutes}m ago";
        }

        if (elapsed < TimeSpan.FromDays(1))
        {
            return $"{(int)elapsed.TotalHours}h ago";
        }

        if (elapsed < TimeSpan.FromDays(30))
        {
            return $"{(int)elapsed.TotalDays}d ago";
        }

        return utcTime.Value.ToLocalTime().ToString("yyyy-MM-dd");
    }

    /// <summary>Builds the compact stats line, e.g. "24.6 MB • 14 files • Last backed up 8m ago".</summary>
    public static string FormatStatsLine(SaveFolderStats stats, DateTimeOffset? lastBackupUtc)
    {
        if (!stats.FolderExists)
        {
            return "Save folder not found yet — launch the game once or browse to set it";
        }

        var size = FormatBytes(stats.TotalBytes);
        var files = stats.FileCount == 1 ? "1 file" : $"{stats.FileCount} files";
        var backup = lastBackupUtc is null
            ? "Never backed up"
            : $"Last backed up {FormatRelativeTime(lastBackupUtc)}";
        return $"{size} • {files} • {backup}";
    }
}
