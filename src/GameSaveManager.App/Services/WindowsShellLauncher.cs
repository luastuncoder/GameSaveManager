using System.Diagnostics;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App.Services;

public static class WindowsShellLauncher
{
    public static void OpenUrlInDefaultBrowser(string url)
    {
        if (!GoogleDriveUrlParser.IsSafeBrowserHttpUrl(url))
        {
            throw new InvalidOperationException("Google Drive URL must start with https:// or http://.");
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = url.Trim(),
            UseShellExecute = true
        });
    }

    public static void OpenFolderInExplorer(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException($"Folder does not exist yet: '{directoryPath}'");
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = Path.GetFullPath(directoryPath),
            UseShellExecute = true
        });
    }

    public static void HighlightFileInExplorer(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("Target file to highlight in Explorer was not found.", filePath);
        }

        var fullPath = Path.GetFullPath(filePath);
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{fullPath}\"",
            UseShellExecute = true
        });
    }
}
