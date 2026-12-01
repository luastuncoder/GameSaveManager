namespace GameSaveManager.Core.Models;

public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; set; } = string.Empty;
    public string SourceSaveFolderPath { get; set; } = string.Empty;
    public string GoogleDriveFolderUrl { get; set; } = string.Empty;

    /// <summary>Optional cover art image path (may use %USERPROFILE% portable tokens).</summary>
    public string CoverImagePath { get; set; } = string.Empty;

    /// <summary>UTC timestamp of the most recent successful backup, if known.</summary>
    public DateTimeOffset? LastBackupUtc { get; set; }

    /// <summary>File name of the most recent backup archive, if known.</summary>
    public string LastBackupFileName { get; set; } = string.Empty;

    public GameProfile Clone() => new()
    {
        Id = Id,
        DisplayName = DisplayName,
        SourceSaveFolderPath = SourceSaveFolderPath,
        GoogleDriveFolderUrl = GoogleDriveFolderUrl,
        CoverImagePath = CoverImagePath,
        LastBackupUtc = LastBackupUtc,
        LastBackupFileName = LastBackupFileName
    };
}
