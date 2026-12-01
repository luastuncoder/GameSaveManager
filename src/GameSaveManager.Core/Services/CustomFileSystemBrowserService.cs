namespace GameSaveManager.Core.Services;

public enum CustomPickerMode
{
    SelectFolder,
    SelectZipFile,
    SelectJsonConfigFile,
    SelectImageFile
}

public sealed record FileSystemEntryItem(
    string Name,
    string FullPath,
    bool IsDirectory,
    long SizeBytes,
    DateTime LastModifiedLocal);

public sealed record DirectoryListingResult(
    bool Success,
    string DirectoryFullPath,
    IReadOnlyList<FileSystemEntryItem> Entries,
    string? ErrorMessage);

public sealed record QuickJumpLocation(
    string Label,
    string FullPath,
    bool IsDrive);

public sealed record CreateFolderResult(
    bool Success,
    string CreatedFullPath,
    string? ErrorMessage);

public static class CustomFileSystemBrowserService
{
    private static readonly EnumerationOptions SafeEnumerationOptions = new()
    {
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.System
    };

    public static string ResolveInitialDirectory(
        string? preferredPath,
        EnvironmentPaths envPaths,
        CustomPickerMode mode)
    {
        if (!string.IsNullOrWhiteSpace(preferredPath))
        {
            try
            {
                var expanded = PathPortabilityHelper.ExpandPath(preferredPath);
                if (Directory.Exists(expanded))
                {
                    return Path.GetFullPath(expanded);
                }

                if (File.Exists(expanded))
                {
                    var fileParent = Path.GetDirectoryName(Path.GetFullPath(expanded));
                    if (!string.IsNullOrEmpty(fileParent) && Directory.Exists(fileParent))
                    {
                        return fileParent;
                    }
                }

                // Walk upward to the closest existing ancestor directory if user typed a path not created yet
                var current = expanded;
                while (!string.IsNullOrWhiteSpace(current))
                {
                    var parent = Path.GetDirectoryName(current);
                    if (string.IsNullOrWhiteSpace(parent) || string.Equals(parent, current, StringComparison.Ordinal))
                    {
                        break;
                    }

                    if (Directory.Exists(parent))
                    {
                        return Path.GetFullPath(parent);
                    }

                    current = parent;
                }
            }
            catch
            {
                // Fall back to standard folders below
            }
        }

        string[] fallbacks = mode == CustomPickerMode.SelectFolder
            ? [envPaths.Documents, envPaths.SavedGames, envPaths.LocalAppData, envPaths.AppData, envPaths.UserProfile, AppContext.BaseDirectory]
            : [envPaths.Downloads, envPaths.Desktop, envPaths.Documents, envPaths.UserProfile, AppContext.BaseDirectory];

        foreach (var candidate in fallbacks)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && Directory.Exists(candidate))
            {
                try
                {
                    return Path.GetFullPath(candidate);
                }
                catch
                {
                    // Continue to next fallback
                }
            }
        }

        return AppContext.BaseDirectory;
    }

    public static DirectoryListingResult ListDirectory(
        string directoryPath,
        CustomPickerMode mode,
        bool showAllFiles = false)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return new DirectoryListingResult(false, string.Empty, [], "Directory path is empty.");
        }

        try
        {
            var expanded = PathPortabilityHelper.ExpandPath(directoryPath);
            var fullPath = Path.GetFullPath(expanded);
            var dirInfo = new DirectoryInfo(fullPath);
            if (!dirInfo.Exists)
            {
                return new DirectoryListingResult(false, fullPath, [], $"Folder was not found: '{fullPath}'");
            }

            var directories = new List<FileSystemEntryItem>();
            foreach (var subDir in dirInfo.EnumerateDirectories("*", SafeEnumerationOptions))
            {
                DateTime modified = DateTime.MinValue;
                try { modified = subDir.LastWriteTime; } catch { /* Ignore metadata restriction */ }
                directories.Add(new FileSystemEntryItem(subDir.Name, subDir.FullName, IsDirectory: true, SizeBytes: 0, modified));
            }

            directories.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));

            if (mode == CustomPickerMode.SelectFolder)
            {
                return new DirectoryListingResult(true, fullPath, directories, null);
            }

            var files = new List<FileSystemEntryItem>();
            foreach (var file in dirInfo.EnumerateFiles("*", SafeEnumerationOptions))
            {
                if (!showAllFiles && !MatchesFileFilter(file.Name, mode))
                {
                    continue;
                }

                long length = 0;
                DateTime modified = DateTime.MinValue;
                try
                {
                    length = file.Length;
                    modified = file.LastWriteTime;
                }
                catch
                {
                    // Ignore metadata restriction
                }

                files.Add(new FileSystemEntryItem(file.Name, file.FullName, IsDirectory: false, length, modified));
            }

            files.Sort((a, b) => CompareFilesForMode(a, b, mode));

            var combined = new List<FileSystemEntryItem>(directories.Count + files.Count);
            combined.AddRange(directories);
            combined.AddRange(files);
            return new DirectoryListingResult(true, fullPath, combined, null);
        }
        catch (Exception ex)
        {
            return new DirectoryListingResult(false, directoryPath, [], $"Cannot read folder '{directoryPath}': {ex.Message}");
        }
    }

    public static bool HasAccessibleSubdirectory(string directoryPath)
    {
        try
        {
            return Directory.EnumerateDirectories(directoryPath, "*", SafeEnumerationOptions).Any();
        }
        catch
        {
            return false;
        }
    }

    public static IReadOnlyList<QuickJumpLocation> GetQuickJumpLocations(
        EnvironmentPaths envPaths,
        string? backupsDir)
    {
        var results = new List<QuickJumpLocation>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAddSpecial(string label, string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                if (!Directory.Exists(path))
                {
                    return;
                }

                var full = Path.GetFullPath(path);
                if (seenPaths.Add(full))
                {
                    results.Add(new QuickJumpLocation(label, full, IsDrive: false));
                }
            }
            catch
            {
                // Ignore inaccessible paths
            }
        }

        TryAddSpecial("Documents", envPaths.Documents);
        TryAddSpecial("Downloads", envPaths.Downloads);

        // Offer AppData root (if present, containing Local/LocalLow/Roaming) plus Roaming & Local shortcuts
        var appDataRoot = !string.IsNullOrWhiteSpace(envPaths.UserProfile)
            ? Path.Combine(envPaths.UserProfile, "AppData")
            : null;
        if (!string.IsNullOrWhiteSpace(appDataRoot) && Directory.Exists(appDataRoot))
        {
            TryAddSpecial("AppData", appDataRoot);
        }
        else
        {
            TryAddSpecial("AppData", envPaths.AppData);
        }

        TryAddSpecial("AppData\\Local", envPaths.LocalAppData);
        TryAddSpecial("AppData\\Roaming", envPaths.AppData);
        TryAddSpecial("Saved Games", envPaths.SavedGames);
        TryAddSpecial("Desktop", envPaths.Desktop);
        TryAddSpecial("User Profile", envPaths.UserProfile);
        TryAddSpecial("Backups", backupsDir);

        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady)
                    {
                        continue;
                    }

                    var rootPath = drive.RootDirectory.FullName;
                    if (!Directory.Exists(rootPath))
                    {
                        continue;
                    }

                    var driveLabel = rootPath.TrimEnd('\\');
                    if (string.IsNullOrEmpty(driveLabel))
                    {
                        driveLabel = rootPath;
                    }

                    if (seenPaths.Add(rootPath))
                    {
                        results.Add(new QuickJumpLocation($"Drive {driveLabel}", rootPath, IsDrive: true));
                    }
                }
                catch
                {
                    // Skip unmounted or policy-restricted virtual drives cleanly
                }
            }
        }
        catch
        {
            // Ignore DriveInfo enumeration errors
        }

        return results;
    }

    public static CreateFolderResult TryCreateSubfolder(string parentDirectoryPath, string newFolderName)
    {
        if (string.IsNullOrWhiteSpace(parentDirectoryPath) || !Directory.Exists(parentDirectoryPath))
        {
            return new CreateFolderResult(false, string.Empty, "Current parent directory does not exist.");
        }

        var trimmed = (newFolderName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) ||
            trimmed is "." or ".." ||
            trimmed.Contains('/') ||
            trimmed.Contains('\\') ||
            trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return new CreateFolderResult(false, string.Empty, "Please enter a valid single folder name without slashes or special characters.");
        }

        try
        {
            var parentFull = Path.GetFullPath(parentDirectoryPath);
            var targetFull = Path.GetFullPath(Path.Combine(parentFull, trimmed));
            var expectedPrefix = parentFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!targetFull.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return new CreateFolderResult(false, string.Empty, "New folder must stay inside the current folder.");
            }

            Directory.CreateDirectory(targetFull);
            return new CreateFolderResult(true, targetFull, null);
        }
        catch (Exception ex)
        {
            return new CreateFolderResult(false, string.Empty, $"Could not create folder: {ex.Message}");
        }
    }

    public static bool IsCoverImageFileName(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        return string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".bmp", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".webp", StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesFileFilter(string fileName, CustomPickerMode mode) => mode switch
    {
        CustomPickerMode.SelectZipFile => string.Equals(Path.GetExtension(fileName), ".zip", StringComparison.OrdinalIgnoreCase),
        CustomPickerMode.SelectJsonConfigFile => string.Equals(Path.GetExtension(fileName), ".json", StringComparison.OrdinalIgnoreCase),
        CustomPickerMode.SelectImageFile => IsCoverImageFileName(fileName),
        _ => false
    };

    private static int CompareFilesForMode(FileSystemEntryItem a, FileSystemEntryItem b, CustomPickerMode mode)
    {
        if (mode == CustomPickerMode.SelectJsonConfigFile)
        {
            var aIsProfiles = a.Name.Equals("profiles.json", StringComparison.OrdinalIgnoreCase);
            var bIsProfiles = b.Name.Equals("profiles.json", StringComparison.OrdinalIgnoreCase);
            if (aIsProfiles != bIsProfiles)
            {
                return aIsProfiles ? -1 : 1;
            }
        }

        return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
    }
}
