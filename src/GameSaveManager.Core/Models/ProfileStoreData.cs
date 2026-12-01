namespace GameSaveManager.Core.Models;

public sealed class ProfileStoreData
{
    public const string DefaultAppConfigDriveFolderUrl =
        "https://drive.google.com/drive/folders/1nI6OZAUm6HvOOBZ4HGKrtDN_wGCYyKMg";

    public const string DefaultAccentThemeId = "geforce-green";

    public const string DefaultUiModeId = "gaming-tool";

    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? SelectedProfileId { get; set; }
    public bool PreferDirectDriveUpload { get; set; } = true;
    public bool AutoBackupEnabled { get; set; }
    public int AutoBackupIntervalMinutes { get; set; } = 10;

    /// <summary>Google Drive folder URL where profiles.json is auto-synced (PATCH/POST in place).</summary>
    public string AppConfigDriveFolderUrl { get; set; } = DefaultAppConfigDriveFolderUrl;

    /// <summary>Accent theme id (geforce-green, cyber-blue, crimson-spider, violet-neon).</summary>
    public string AccentThemeId { get; set; } = DefaultAccentThemeId;

    /// <summary>UI mode id (gaming-tool, agent-choice).</summary>
    public string UiModeId { get; set; } = DefaultUiModeId;

    /// <summary>UTC timestamp of the last successful profiles.json Drive sync.</summary>
    public DateTimeOffset? LastConfigSyncUtc { get; set; }

    /// <summary>Google Drive file id of the synced profiles.json, if known.</summary>
    public string LastConfigSyncFileId { get; set; } = string.Empty;

    public List<GameProfile> Profiles { get; set; } = [];
}
