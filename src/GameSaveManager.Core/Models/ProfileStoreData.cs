namespace GameSaveManager.Core.Models;

public sealed class ProfileStoreData
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? SelectedProfileId { get; set; }
    public bool PreferDirectDriveUpload { get; set; } = true;
    public bool AutoBackupEnabled { get; set; }
    public int AutoBackupIntervalMinutes { get; set; } = 10;
    public List<GameProfile> Profiles { get; set; } = [];
}
