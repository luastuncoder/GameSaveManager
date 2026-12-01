namespace GameSaveManager.Core.Services;

public enum DropTargetSurface
{
    MainWindow,
    SaveFolderPathBox,
    RestoreButton,
    GameCard
}

public enum DragDropActionKind
{
    None,
    SetSaveFolderPath,
    RestoreBackupZip,
    ImportProfilesConfig,
    SetCoverImage
}

public sealed record DragDropClassification(
    DragDropActionKind Action,
    string TargetFullPath);

public static class DragDropPayloadClassifier
{
    private static readonly DragDropClassification NoAction = new(DragDropActionKind.None, string.Empty);

    public static DragDropClassification Classify(
        IReadOnlyList<string>? droppedPaths,
        DropTargetSurface surface,
        bool isBusy)
    {
        if (isBusy || droppedPaths is null || droppedPaths.Count == 0)
        {
            return NoAction;
        }

        foreach (var rawPath in droppedPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(rawPath.Trim());
            }
            catch
            {
                continue;
            }

            switch (surface)
            {
                case DropTargetSurface.SaveFolderPathBox:
                    if (Directory.Exists(fullPath))
                    {
                        return new DragDropClassification(DragDropActionKind.SetSaveFolderPath, fullPath);
                    }
                    break;

                case DropTargetSurface.RestoreButton:
                    if (IsExistingZipFile(fullPath))
                    {
                        return new DragDropClassification(DragDropActionKind.RestoreBackupZip, fullPath);
                    }
                    break;

                case DropTargetSurface.GameCard:
                    if (IsExistingCoverImageFile(fullPath))
                    {
                        return new DragDropClassification(DragDropActionKind.SetCoverImage, fullPath);
                    }
                    break;

                case DropTargetSurface.MainWindow:
                    if (Directory.Exists(fullPath))
                    {
                        return new DragDropClassification(DragDropActionKind.SetSaveFolderPath, fullPath);
                    }

                    if (IsExistingZipFile(fullPath))
                    {
                        return new DragDropClassification(DragDropActionKind.RestoreBackupZip, fullPath);
                    }

                    if (IsExistingProfilesConfigFile(fullPath))
                    {
                        return new DragDropClassification(DragDropActionKind.ImportProfilesConfig, fullPath);
                    }

                    if (IsExistingCoverImageFile(fullPath))
                    {
                        return new DragDropClassification(DragDropActionKind.SetCoverImage, fullPath);
                    }
                    break;
            }
        }

        return NoAction;
    }

    private static bool IsExistingZipFile(string fullPath)
        => File.Exists(fullPath) &&
           string.Equals(Path.GetExtension(fullPath), ".zip", StringComparison.OrdinalIgnoreCase);

    private static bool IsExistingCoverImageFile(string fullPath)
        => File.Exists(fullPath) && CustomFileSystemBrowserService.IsCoverImageFileName(fullPath);

    private static bool IsExistingProfilesConfigFile(string fullPath)
    {
        if (!File.Exists(fullPath))
        {
            return false;
        }

        var fileName = Path.GetFileName(fullPath);
        if (!string.Equals(Path.GetExtension(fileName), ".json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Accept profiles.json as well as browser-renamed copies like "profiles (1).json" or "profiles_backup.json",
        // while ignoring unrelated JSON files such as credentials.json or drive_token.json.
        var stem = Path.GetFileNameWithoutExtension(fileName);
        return stem.StartsWith("profiles", StringComparison.OrdinalIgnoreCase);
    }
}
