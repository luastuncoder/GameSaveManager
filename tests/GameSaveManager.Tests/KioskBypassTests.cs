using System.ComponentModel;
using System.Diagnostics;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

public sealed class KioskBypassTests : IDisposable
{
    private readonly string _tempRoot;

    public KioskBypassTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "GameSaveManager_KioskTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors
        }
    }

    [Fact]
    public void DragDropClassifier_FolderDroppedOnSavePathBoxOrMainWindow_SelectsSaveFolderFullPath()
    {
        var saveFolder = Path.Combine(_tempRoot, "Saves", "EldenRing");
        Directory.CreateDirectory(saveFolder);

        var onPathBox = DragDropPayloadClassifier.Classify([saveFolder], DropTargetSurface.SaveFolderPathBox, isBusy: false);
        Assert.Equal(DragDropActionKind.SetSaveFolderPath, onPathBox.Action);
        Assert.Equal(Path.GetFullPath(saveFolder), onPathBox.TargetFullPath);

        var onMainWindow = DragDropPayloadClassifier.Classify([saveFolder], DropTargetSurface.MainWindow, isBusy: false);
        Assert.Equal(DragDropActionKind.SetSaveFolderPath, onMainWindow.Action);
        Assert.Equal(Path.GetFullPath(saveFolder), onMainWindow.TargetFullPath);

        var onRestoreBtn = DragDropPayloadClassifier.Classify([saveFolder], DropTargetSurface.RestoreButton, isBusy: false);
        Assert.Equal(DragDropActionKind.None, onRestoreBtn.Action);
    }

    [Fact]
    public void DragDropClassifier_ZipDroppedOnRestoreButtonOrMainWindow_TriggersRestoreFlow()
    {
        var zipPath = Path.Combine(_tempRoot, "SpiderMan_2026-11-15_14-00.ZIP");
        File.WriteAllBytes(zipPath, [0x50, 0x4B, 0x05, 0x06]);

        var onRestoreBtn = DragDropPayloadClassifier.Classify([zipPath], DropTargetSurface.RestoreButton, isBusy: false);
        Assert.Equal(DragDropActionKind.RestoreBackupZip, onRestoreBtn.Action);
        Assert.Equal(Path.GetFullPath(zipPath), onRestoreBtn.TargetFullPath);

        var onMainWindow = DragDropPayloadClassifier.Classify([zipPath], DropTargetSurface.MainWindow, isBusy: false);
        Assert.Equal(DragDropActionKind.RestoreBackupZip, onMainWindow.Action);
        Assert.Equal(Path.GetFullPath(zipPath), onMainWindow.TargetFullPath);

        var onPathBox = DragDropPayloadClassifier.Classify([zipPath], DropTargetSurface.SaveFolderPathBox, isBusy: false);
        Assert.Equal(DragDropActionKind.None, onPathBox.Action);
    }

    [Fact]
    public void DragDropClassifier_ProfilesJsonDroppedOnMainWindow_ImportsConfigAndIgnoresCredentialsJson()
    {
        var profilesPath = Path.Combine(_tempRoot, "profiles.json");
        File.WriteAllText(profilesPath, "{}");

        var browserDuplicateProfilesPath = Path.Combine(_tempRoot, "profiles (1).json");
        File.WriteAllText(browserDuplicateProfilesPath, "{}");

        var credsPath = Path.Combine(_tempRoot, "credentials.json");
        File.WriteAllText(credsPath, "{}");

        var mainResult = DragDropPayloadClassifier.Classify([profilesPath], DropTargetSurface.MainWindow, isBusy: false);
        Assert.Equal(DragDropActionKind.ImportProfilesConfig, mainResult.Action);
        Assert.Equal(Path.GetFullPath(profilesPath), mainResult.TargetFullPath);

        var dupResult = DragDropPayloadClassifier.Classify([browserDuplicateProfilesPath], DropTargetSurface.MainWindow, isBusy: false);
        Assert.Equal(DragDropActionKind.ImportProfilesConfig, dupResult.Action);
        Assert.Equal(Path.GetFullPath(browserDuplicateProfilesPath), dupResult.TargetFullPath);

        // Must never misinterpret credentials.json as profiles.json
        var credsResult = DragDropPayloadClassifier.Classify([credsPath], DropTargetSurface.MainWindow, isBusy: false);
        Assert.Equal(DragDropActionKind.None, credsResult.Action);

        // Must reject drops when app is busy running an operation
        var busyResult = DragDropPayloadClassifier.Classify([profilesPath], DropTargetSurface.MainWindow, isBusy: true);
        Assert.Equal(DragDropActionKind.None, busyResult.Action);
    }

    [Fact]
    public void CustomFileSystemBrowser_ListsFoldersAndFiltersZipAndJsonModesCleanly()
    {
        var subB = Path.Combine(_tempRoot, "BetaSaves");
        var subA = Path.Combine(_tempRoot, "AlphaSaves");
        Directory.CreateDirectory(subB);
        Directory.CreateDirectory(subA);

        File.WriteAllBytes(Path.Combine(_tempRoot, "backup1.zip"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(_tempRoot, "other.json"), "{}");
        File.WriteAllText(Path.Combine(_tempRoot, "profiles.json"), "{}");
        File.WriteAllText(Path.Combine(_tempRoot, "notes.txt"), "hello");

        // Folder mode: only folders, sorted alphabetically
        var folderView = CustomFileSystemBrowserService.ListDirectory(_tempRoot, CustomPickerMode.SelectFolder);
        Assert.True(folderView.Success);
        Assert.Equal(["AlphaSaves", "BetaSaves"], folderView.Entries.Select(e => e.Name).ToArray());
        Assert.All(folderView.Entries, e => Assert.True(e.IsDirectory));

        // Zip mode: folders first, then .zip files
        var zipView = CustomFileSystemBrowserService.ListDirectory(_tempRoot, CustomPickerMode.SelectZipFile);
        Assert.Equal(["AlphaSaves", "BetaSaves", "backup1.zip"], zipView.Entries.Select(e => e.Name).ToArray());

        // Json config mode: folders first, then profiles.json prioritized ahead of other .json files
        var jsonView = CustomFileSystemBrowserService.ListDirectory(_tempRoot, CustomPickerMode.SelectJsonConfigFile);
        Assert.Equal(["AlphaSaves", "BetaSaves", "profiles.json", "other.json"], jsonView.Entries.Select(e => e.Name).ToArray());

        // ShowAllFiles = true includes notes.txt
        var allFilesView = CustomFileSystemBrowserService.ListDirectory(_tempRoot, CustomPickerMode.SelectZipFile, showAllFiles: true);
        Assert.Contains(allFilesView.Entries, e => e.Name == "notes.txt");
    }

    [Fact]
    public void CustomFileSystemBrowser_ProvidesQuickJumpsAndCreatesNewFolderViaSystemIo()
    {
        var userProfile = Path.Combine(_tempRoot, "kiosk");
        var docs = Path.Combine(userProfile, "Documents");
        var downloads = Path.Combine(userProfile, "Downloads");
        var appData = Path.Combine(userProfile, "AppData", "Roaming");
        var localAppData = Path.Combine(userProfile, "AppData", "Local");
        Directory.CreateDirectory(docs);
        Directory.CreateDirectory(downloads);
        Directory.CreateDirectory(appData);
        Directory.CreateDirectory(localAppData);

        var env = new EnvironmentPaths(
            UserProfile: userProfile,
            Documents: docs,
            Desktop: Path.Combine(userProfile, "Desktop"),
            Downloads: downloads,
            AppData: appData,
            LocalAppData: localAppData,
            SavedGames: Path.Combine(userProfile, "Saved Games"),
            WindowsDir: @"C:\Windows",
            ProgramFiles: @"C:\Program Files",
            ProgramFilesX86: @"C:\Program Files (x86)");

        var quickJumps = CustomFileSystemBrowserService.GetQuickJumpLocations(env, backupsDir: null);
        Assert.Contains(quickJumps, q => q.Label == "Documents" && q.FullPath == docs);
        Assert.Contains(quickJumps, q => q.Label == "Downloads" && q.FullPath == downloads);
        Assert.Contains(quickJumps, q => q.Label.Contains("AppData", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(quickJumps, q => q.IsDrive);

        var createResult = CustomFileSystemBrowserService.TryCreateSubfolder(docs, "Cyberpunk 2077");
        Assert.True(createResult.Success);
        Assert.True(Directory.Exists(createResult.CreatedFullPath));

        var invalidResult = CustomFileSystemBrowserService.TryCreateSubfolder(docs, "../escape");
        Assert.False(invalidResult.Success);
    }

    [Fact]
    public void ShellHandoffService_WhenExplorerBlockedByGroupPolicy_ReturnsGracefulPathStatusInsteadOfThrowing()
    {
        var saveDir = Path.Combine(_tempRoot, "SaveFolder");
        Directory.CreateDirectory(saveDir);
        var exportedConfig = Path.Combine(_tempRoot, "profiles.json");
        File.WriteAllText(exportedConfig, "{}");

        static void BlockedExplorerStarter(ProcessStartInfo psi)
        {
            throw new Win32Exception("This operation has been cancelled due to restrictions in effect on this computer.");
        }

        // Open Save Folder fallback when explorer.exe is blocked
        var folderResult = ShellHandoffService.TryOpenFolderInExplorer(saveDir, BlockedExplorerStarter);
        Assert.False(folderResult.Launched);
        Assert.Equal(Path.GetFullPath(saveDir), folderResult.FullTargetPath);
        Assert.Contains(Path.GetFullPath(saveDir), folderResult.UserStatusMessage, StringComparison.Ordinal);

        // Export Config / Backup highlight fallback when explorer.exe is blocked
        ProcessStartInfo? capturedPsi = null;
        var fileResult = ShellHandoffService.TryHighlightFileInExplorer(exportedConfig, psi =>
        {
            capturedPsi = psi;
            throw new Win32Exception("This operation has been cancelled due to restrictions in effect on this computer.");
        });

        Assert.NotNull(capturedPsi);
        Assert.Equal("explorer.exe", capturedPsi!.FileName);
        Assert.Contains("/select,", capturedPsi.Arguments, StringComparison.Ordinal);
        Assert.False(fileResult.Launched);
        Assert.Equal(Path.GetFullPath(exportedConfig), fileResult.FullTargetPath);
        Assert.Contains(Path.GetFullPath(exportedConfig), fileResult.UserStatusMessage, StringComparison.Ordinal);
    }
}
