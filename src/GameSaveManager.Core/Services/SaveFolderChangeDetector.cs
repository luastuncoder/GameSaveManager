using System.Security.Cryptography;
using System.Text;

namespace GameSaveManager.Core.Services;

public sealed record FolderFingerprintResult(
    bool FolderExists,
    int FileCount,
    string? FingerprintHex);

public static class SaveFolderChangeDetector
{
    public static FolderFingerprintResult ComputeFingerprint(string expandedFolderPath)
    {
        if (string.IsNullOrWhiteSpace(expandedFolderPath) || !Directory.Exists(expandedFolderPath))
        {
            return new FolderFingerprintResult(FolderExists: false, FileCount: 0, FingerprintHex: null);
        }

        var fullRoot = Path.GetFullPath(expandedFolderPath);
        var entries = new List<(string RelativePath, long Length, long LastWriteTicks)>();

        foreach (var filePath in Directory.EnumerateFiles(fullRoot, "*", SearchOption.AllDirectories))
        {
            try
            {
                var info = new FileInfo(filePath);
                if (!info.Exists)
                {
                    continue;
                }

                var rel = Path.GetRelativePath(fullRoot, filePath).Replace('\\', '/');
                entries.Add((rel, info.Length, info.LastWriteTimeUtc.Ticks));
            }
            catch (FileNotFoundException)
            {
                // Transient temp file deleted by game mid-scan
            }
        }

        if (entries.Count == 0)
        {
            return new FolderFingerprintResult(FolderExists: true, FileCount: 0, FingerprintHex: null);
        }

        entries.Sort((a, b) => StringComparer.Ordinal.Compare(a.RelativePath, b.RelativePath));

        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in entries)
        {
            var line = $"{entry.RelativePath}|{entry.Length}|{entry.LastWriteTicks}\n";
            sha256.AppendData(Encoding.UTF8.GetBytes(line));
        }

        var hex = Convert.ToHexString(sha256.GetHashAndReset());
        return new FolderFingerprintResult(FolderExists: true, FileCount: entries.Count, FingerprintHex: hex);
    }
}
