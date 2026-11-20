using GameSaveManager.Core.Services;

namespace GameSaveManager.App.Services;

public static class WindowsShellLauncher
{
    public static ShellHandoffResult TryOpenUrlInDefaultBrowser(string url)
        => ShellHandoffService.TryOpenUrlInDefaultBrowser(url);

    public static ShellHandoffResult TryOpenFolderInExplorer(string directoryPath)
        => ShellHandoffService.TryOpenFolderInExplorer(directoryPath);

    public static ShellHandoffResult TryHighlightFileInExplorer(string filePath)
        => ShellHandoffService.TryHighlightFileInExplorer(filePath);
}
