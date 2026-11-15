using System.Text.RegularExpressions;

namespace GameSaveManager.Core.Services;

public static partial class GoogleDriveUrlParser
{
    [GeneratedRegex(@"/folders/([A-Za-z0-9_-]{10,})", RegexOptions.CultureInvariant)]
    private static partial Regex FoldersSegmentRegex();

    [GeneratedRegex(@"[?&]id=([A-Za-z0-9_-]{10,})", RegexOptions.CultureInvariant)]
    private static partial Regex QueryIdRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{15,}$", RegexOptions.CultureInvariant)]
    private static partial Regex RawFolderIdRegex();

    public static string? TryExtractFolderId(string? urlOrId)
    {
        if (string.IsNullOrWhiteSpace(urlOrId))
        {
            return null;
        }

        var trimmed = urlOrId.Trim();
        var folderMatch = FoldersSegmentRegex().Match(trimmed);
        if (folderMatch.Success)
        {
            return folderMatch.Groups[1].Value;
        }

        var queryMatch = QueryIdRegex().Match(trimmed);
        if (queryMatch.Success)
        {
            return queryMatch.Groups[1].Value;
        }

        if (!trimmed.Contains('/') && !trimmed.Contains(':') && RawFolderIdRegex().IsMatch(trimmed))
        {
            return trimmed;
        }

        return null;
    }

    public static bool IsSafeBrowserHttpUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        return parsed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || parsed.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
    }
}
