namespace GameSaveManager.Core.Models;

public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; set; } = string.Empty;
    public string SourceSaveFolderPath { get; set; } = string.Empty;
    public string GoogleDriveFolderUrl { get; set; } = string.Empty;

    public GameProfile Clone() => new()
    {
        Id = Id,
        DisplayName = DisplayName,
        SourceSaveFolderPath = SourceSaveFolderPath,
        GoogleDriveFolderUrl = GoogleDriveFolderUrl
    };
}
