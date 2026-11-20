using System.Diagnostics;

namespace GameSaveManager.Core.Services;

public sealed record ShellHandoffResult(
    bool Launched,
    string FullTargetPath,
    string UserStatusMessage,
    string? ErrorDetail);

public static class ShellHandoffService
{
    public static ShellHandoffResult TryOpenFolderInExplorer(
        string directoryPath,
        Action<ProcessStartInfo>? processStarter = null)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return new ShellHandoffResult(
                Launched: false,
                FullTargetPath: string.Empty,
                UserStatusMessage: "Save folder path is not set yet.",
                ErrorDetail: "Empty directory path.");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(directoryPath);
        }
        catch (Exception ex)
        {
            return new ShellHandoffResult(
                Launched: false,
                FullTargetPath: directoryPath,
                UserStatusMessage: $"Invalid folder path '{directoryPath}': {ex.Message}",
                ErrorDetail: ex.Message);
        }

        if (!Directory.Exists(fullPath))
        {
            return new ShellHandoffResult(
                Launched: false,
                FullTargetPath: fullPath,
                UserStatusMessage: $"Save folder does not exist yet: {fullPath}",
                ErrorDetail: "Directory does not exist.");
        }

        var psi = new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{fullPath}\"",
            UseShellExecute = true
        };

        return ExecuteExplorerStart(
            psi,
            fullPath,
            successMessage: $"Opened folder in Windows Explorer: {fullPath}",
            blockedPrefix: "Windows policy blocked explorer.exe — folder path",
            processStarter);
    }

    public static ShellHandoffResult TryHighlightFileInExplorer(
        string filePath,
        Action<ProcessStartInfo>? processStarter = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return new ShellHandoffResult(
                Launched: false,
                FullTargetPath: string.Empty,
                UserStatusMessage: "Target file path is empty.",
                ErrorDetail: "Empty file path.");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
        }
        catch (Exception ex)
        {
            return new ShellHandoffResult(
                Launched: false,
                FullTargetPath: filePath,
                UserStatusMessage: $"Invalid file path '{filePath}': {ex.Message}",
                ErrorDetail: ex.Message);
        }

        if (!File.Exists(fullPath))
        {
            return new ShellHandoffResult(
                Launched: false,
                FullTargetPath: fullPath,
                UserStatusMessage: $"File was not found: {fullPath}",
                ErrorDetail: "File does not exist.");
        }

        var psi = new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{fullPath}\"",
            UseShellExecute = true
        };

        return ExecuteExplorerStart(
            psi,
            fullPath,
            successMessage: $"Highlighted file in Windows Explorer: {fullPath}",
            blockedPrefix: "Windows policy blocked explorer.exe — file saved at",
            processStarter);
    }

    public static ShellHandoffResult TryOpenUrlInDefaultBrowser(
        string url,
        Action<ProcessStartInfo>? processStarter = null)
    {
        if (!GoogleDriveUrlParser.IsSafeBrowserHttpUrl(url))
        {
            return new ShellHandoffResult(
                Launched: false,
                FullTargetPath: url ?? string.Empty,
                UserStatusMessage: "Google Drive URL must start with https:// or http://.",
                ErrorDetail: "Invalid HTTP/HTTPS URL.");
        }

        var cleanUrl = url.Trim();
        var psi = new ProcessStartInfo
        {
            FileName = cleanUrl,
            UseShellExecute = true
        };

        try
        {
            var starter = processStarter ?? DefaultStartProcess;
            starter(psi);
            return new ShellHandoffResult(
                Launched: true,
                FullTargetPath: cleanUrl,
                UserStatusMessage: $"Opened URL in default browser: {cleanUrl}",
                ErrorDetail: null);
        }
        catch (Exception ex)
        {
            return new ShellHandoffResult(
                Launched: false,
                FullTargetPath: cleanUrl,
                UserStatusMessage: $"Browser launch blocked ({ex.Message}) — open manually: {cleanUrl}",
                ErrorDetail: ex.Message);
        }
    }

    private static ShellHandoffResult ExecuteExplorerStart(
        ProcessStartInfo psi,
        string fullTargetPath,
        string successMessage,
        string blockedPrefix,
        Action<ProcessStartInfo>? processStarter)
    {
        try
        {
            var starter = processStarter ?? DefaultStartProcess;
            starter(psi);
            return new ShellHandoffResult(
                Launched: true,
                FullTargetPath: fullTargetPath,
                UserStatusMessage: successMessage,
                ErrorDetail: null);
        }
        catch (Exception ex)
        {
            return new ShellHandoffResult(
                Launched: false,
                FullTargetPath: fullTargetPath,
                UserStatusMessage: $"{blockedPrefix}: {fullTargetPath} ({ex.Message})",
                ErrorDetail: ex.Message);
        }
    }

    private static void DefaultStartProcess(ProcessStartInfo psi)
    {
        Process.Start(psi);
    }
}
