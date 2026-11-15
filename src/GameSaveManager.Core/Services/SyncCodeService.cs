using System.IO.Compression;
using System.Text;
using System.Text.Json;
using GameSaveManager.Core.Models;

namespace GameSaveManager.Core.Services;

public static class SyncCodeService
{
    public const string VersionPrefix = "GSM1:";
    private const int MaxDecodedBytes = 4 * 1024 * 1024; // 4 MB safety ceiling

    public static string Encode(ProfileStoreData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ProfileStoreService.NormalizeStore(data);

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(data, ProfileStoreService.CompactJsonOptions);
        using var compressedStream = new MemoryStream();
        using (var gzip = new GZipStream(compressedStream, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(jsonBytes, 0, jsonBytes.Length);
        }

        return VersionPrefix + Convert.ToBase64String(compressedStream.ToArray());
    }

    public static ProfileStoreData Decode(string syncCode)
    {
        if (string.IsNullOrWhiteSpace(syncCode))
        {
            throw new FormatException("Sync code is empty.");
        }

        var compact = StripAllWhitespace(syncCode);
        if (string.IsNullOrEmpty(compact))
        {
            throw new FormatException("Sync code is empty.");
        }

        byte[] jsonBytes;
        try
        {
            if (compact.StartsWith(VersionPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var base64Payload = compact[VersionPrefix.Length..];
                var compressedBytes = Convert.FromBase64String(base64Payload);
                jsonBytes = DecompressBoundedGZip(compressedBytes);
            }
            else
            {
                jsonBytes = Convert.FromBase64String(compact);
                if (jsonBytes.Length > MaxDecodedBytes)
                {
                    throw new FormatException("Sync code exceeds maximum allowed size.");
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException)
        {
            throw new FormatException($"Invalid sync code format: {ex.Message}", ex);
        }

        try
        {
            var decoded = JsonSerializer.Deserialize<ProfileStoreData>(jsonBytes, ProfileStoreService.IndentedJsonOptions);
            if (decoded is null || decoded.Profiles is null)
            {
                throw new FormatException("Sync code did not contain a valid GameSaveManager profile payload.");
            }

            ProfileStoreService.NormalizeStore(decoded);
            return decoded;
        }
        catch (JsonException ex)
        {
            throw new FormatException("Sync code decoded bytes are not valid profiles.json JSON.", ex);
        }
    }

    private static string StripAllWhitespace(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (!char.IsWhiteSpace(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static byte[] DecompressBoundedGZip(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();

        var buffer = new byte[8192];
        var totalRead = 0;
        int bytesRead;
        while ((bytesRead = gzip.Read(buffer, 0, buffer.Length)) > 0)
        {
            totalRead += bytesRead;
            if (totalRead > MaxDecodedBytes)
            {
                throw new FormatException("Decompressed sync code exceeds maximum allowed size.");
            }

            output.Write(buffer, 0, bytesRead);
        }

        return output.ToArray();
    }
}
