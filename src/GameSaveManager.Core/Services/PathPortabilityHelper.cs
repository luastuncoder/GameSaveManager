using System.Collections;
using System.Text;
using System.Text.RegularExpressions;

namespace GameSaveManager.Core.Services;

public sealed record EnvironmentPaths(
    string UserProfile,
    string Documents,
    string Desktop,
    string Downloads,
    string AppData,
    string LocalAppData,
    string SavedGames,
    string WindowsDir,
    string ProgramFiles,
    string ProgramFilesX86)
{
    public static EnvironmentPaths FromCurrentEnvironment()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            userProfile = Environment.GetEnvironmentVariable("USERPROFILE")
                ?? Environment.GetEnvironmentVariable("HOME")
                ?? AppContext.BaseDirectory;
        }

        string ResolveOrCombine(Environment.SpecialFolder folder, string relativeFallback)
        {
            var resolved = Environment.GetFolderPath(folder);
            return string.IsNullOrWhiteSpace(resolved)
                ? Path.Combine(userProfile, relativeFallback)
                : resolved;
        }

        return new EnvironmentPaths(
            UserProfile: userProfile,
            Documents: ResolveOrCombine(Environment.SpecialFolder.MyDocuments, "Documents"),
            Desktop: ResolveOrCombine(Environment.SpecialFolder.DesktopDirectory, "Desktop"),
            Downloads: Path.Combine(userProfile, "Downloads"),
            AppData: ResolveOrCombine(Environment.SpecialFolder.ApplicationData, Path.Combine("AppData", "Roaming")),
            LocalAppData: ResolveOrCombine(Environment.SpecialFolder.LocalApplicationData, Path.Combine("AppData", "Local")),
            SavedGames: Path.Combine(userProfile, "Saved Games"),
            WindowsDir: Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows",
            ProgramFiles: Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files",
            ProgramFilesX86: Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)");
    }
}

public static partial class PathPortabilityHelper
{
    private static readonly char[] WindowsInvalidFileNameChars =
    [
        '<', '>', ':', '"', '/', '\\', '|', '?', '*'
    ];

    private static readonly HashSet<string> ReservedWindowsDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    [GeneratedRegex(@"%([A-Za-z_][A-Za-z0-9_()]*)%")]
    private static partial Regex PercentEnvVarRegex();

    public static string ExpandPath(string rawPath, IDictionary<string, string>? envOverrides = null)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return string.Empty;
        }

        var trimmed = rawPath.Trim().Trim('"');
        var expanded = PercentEnvVarRegex().Replace(trimmed, match =>
        {
            var key = match.Groups[1].Value;
            if (envOverrides is not null && envOverrides.TryGetValue(key, out var overrideVal) && !string.IsNullOrEmpty(overrideVal))
            {
                return overrideVal;
            }

            var envVal = Environment.GetEnvironmentVariable(key);
            if (!string.IsNullOrEmpty(envVal))
            {
                return envVal;
            }

            if (string.Equals(key, "USERPROFILE", StringComparison.OrdinalIgnoreCase))
            {
                var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                {
                    return profile;
                }
            }

            return match.Value;
        });

        expanded = Environment.ExpandEnvironmentVariables(expanded);

        if (Path.DirectorySeparatorChar == '/')
        {
            expanded = expanded.Replace('\\', '/');
        }
        else
        {
            expanded = expanded.Replace('/', '\\');
        }

        return expanded;
    }

    public static string ConvertToPortableUserProfilePath(string rawPath, string userProfilePath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || string.IsNullOrWhiteSpace(userProfilePath))
        {
            return rawPath;
        }

        var normalizedRaw = rawPath.Trim().Replace('/', '\\');
        var normalizedProfile = userProfilePath.Trim().Replace('/', '\\').TrimEnd('\\');

        if (normalizedRaw.Equals(normalizedProfile, StringComparison.OrdinalIgnoreCase))
        {
            return "%USERPROFILE%";
        }

        var prefix = normalizedProfile + "\\";
        if (normalizedRaw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return "%USERPROFILE%\\" + normalizedRaw[prefix.Length..];
        }

        return rawPath.Trim();
    }

    public static string SanitizeFileNameSegment(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return "GameSave";
        }

        var invalidSet = new HashSet<char>(Path.GetInvalidFileNameChars().Concat(WindowsInvalidFileNameChars));
        var sb = new StringBuilder(rawName.Length);
        var lastWasUnderscore = false;

        foreach (var ch in rawName.Trim())
        {
            if (char.IsControl(ch) || invalidSet.Contains(ch) || char.IsWhiteSpace(ch) || ch == '.')
            {
                if (!lastWasUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    lastWasUnderscore = true;
                }
            }
            else if (ch == '_')
            {
                if (!lastWasUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    lastWasUnderscore = true;
                }
            }
            else
            {
                sb.Append(ch);
                lastWasUnderscore = false;
            }
        }

        var cleaned = sb.ToString().Trim('_', ' ', '.');
        if (string.IsNullOrEmpty(cleaned))
        {
            return "GameSave";
        }

        var stemBeforeFirstUnderscore = cleaned;
        if (ReservedWindowsDeviceNames.Contains(cleaned))
        {
            return "_" + cleaned;
        }

        var firstToken = cleaned.Split('_', 2)[0];
        if (ReservedWindowsDeviceNames.Contains(firstToken) && rawName.Trim().Contains('.'))
        {
            return "_" + cleaned;
        }

        return stemBeforeFirstUnderscore;
    }

    public static bool IsDangerousRestoreTarget(string expandedTargetPath, EnvironmentPaths envPaths, out string reason)
    {
        if (string.IsNullOrWhiteSpace(expandedTargetPath))
        {
            reason = "Save folder path is empty.";
            return true;
        }

        var rawTrimmed = expandedTargetPath.Trim();
        if (Regex.IsMatch(rawTrimmed, @"^[A-Za-z]:[\\/]*$") || rawTrimmed is "/" or "\\")
        {
            reason = "Target save folder cannot be a filesystem drive root.";
            return true;
        }

        string NormalizeCanonical(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            if (Regex.IsMatch(path.Trim(), @"^[A-Za-z]:"))
            {
                if (OperatingSystem.IsWindows())
                {
                    return Path.GetFullPath(path.Trim()).TrimEnd('\\', '/');
                }

                return CollapseWindowsDriveSegments(path.Trim());
            }

            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        var canonicalTarget = NormalizeCanonical(rawTrimmed);
        if (string.IsNullOrEmpty(canonicalTarget) || Regex.IsMatch(canonicalTarget, @"^[A-Za-z]:$"))
        {
            reason = "Target save folder cannot be a root directory.";
            return true;
        }

        var comparison = StringComparison.OrdinalIgnoreCase;

        string[] exactBlockedDirs =
        [
            envPaths.UserProfile,
            envPaths.Documents,
            envPaths.Desktop,
            envPaths.Downloads,
            envPaths.AppData,
            envPaths.LocalAppData,
            envPaths.SavedGames
        ];

        foreach (var dir in exactBlockedDirs)
        {
            var canonicalBlocked = NormalizeCanonical(dir);
            if (!string.IsNullOrEmpty(canonicalBlocked) && canonicalTarget.Equals(canonicalBlocked, comparison))
            {
                reason = $"Target save folder points directly to protected user directory '{dir}'. Choose a game-specific subfolder instead.";
                return true;
            }

            var parentOfUser = Path.GetDirectoryName(canonicalBlocked);
            if (ReferenceEquals(dir, envPaths.UserProfile) && !string.IsNullOrEmpty(parentOfUser) && canonicalTarget.Equals(parentOfUser, comparison))
            {
                reason = "Target save folder points to the top-level Users directory.";
                return true;
            }
        }

        string[] blockedSystemTrees =
        [
            envPaths.WindowsDir,
            envPaths.ProgramFiles,
            envPaths.ProgramFilesX86
        ];

        foreach (var sysRoot in blockedSystemTrees)
        {
            var canonicalSys = NormalizeCanonical(sysRoot);
            if (string.IsNullOrEmpty(canonicalSys))
            {
                continue;
            }

            if (canonicalTarget.Equals(canonicalSys, comparison) ||
                canonicalTarget.StartsWith(canonicalSys + "\\", comparison) ||
                canonicalTarget.StartsWith(canonicalSys + "/", comparison))
            {
                reason = $"Target save folder cannot be inside protected system directory '{sysRoot}'.";
                return true;
            }
        }

        reason = string.Empty;
        return false;
    }

    public static (string DirectoryPath, bool UsedFallback) ResolveWritableDirectory(string preferredDir, string fallbackDir)
    {
        if (TryEnsureWritableDirectory(preferredDir))
        {
            return (preferredDir, false);
        }

        if (TryEnsureWritableDirectory(fallbackDir))
        {
            return (fallbackDir, true);
        }

        throw new IOException($"Neither preferred directory '{preferredDir}' nor fallback directory '{fallbackDir}' is writable.");
    }

    private static bool TryEnsureWritableDirectory(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return false;
        }

        try
        {
            Directory.CreateDirectory(directoryPath);
            var probePath = Path.Combine(directoryPath, $".gsm_write_probe_{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.WriteByte(0x4F);
            }

            File.Delete(probePath);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static string CollapseWindowsDriveSegments(string winPath)
    {
        var normalized = winPath.Replace('/', '\\');
        var drive = normalized[..2];
        var remainder = normalized[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var stack = new List<string>();

        foreach (var part in remainder)
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (stack.Count > 0)
                {
                    stack.RemoveAt(stack.Count - 1);
                }
            }
            else
            {
                stack.Add(part);
            }
        }

        return stack.Count == 0 ? drive : drive + "\\" + string.Join("\\", stack);
    }
}
