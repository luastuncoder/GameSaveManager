using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GameSaveManager.App.Theme;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App;

/// <summary>
/// Kiosk-safe WPF path browser: strictly System.IO via the Core service,
/// zero shell namespace dialogs (blocked by kiosk Group Policy).
/// </summary>
public partial class KioskPathPickerWindow : Window
{
    private readonly CustomPickerMode _mode;
    private readonly EnvironmentPaths _envPaths;
    private string _currentDirectory = string.Empty;

    public string SelectedPath { get; private set; } = string.Empty;

    public KioskPathPickerWindow(
        CustomPickerMode mode,
        string title,
        string? initialPath,
        EnvironmentPaths envPaths,
        string? backupsDir)
    {
        _mode = mode;
        _envPaths = envPaths;

        InitializeComponent();
        WpfDarkTitleBarHelper.ApplyDarkTitleBar(this);
        Title = title;

        LblModeHint.Text = mode switch
        {
            CustomPickerMode.SelectFolder => "Select a folder (navigate into it, then Select).",
            CustomPickerMode.SelectZipFile => "Select a .zip backup archive.",
            CustomPickerMode.SelectJsonConfigFile => "Select a profiles.json config file.",
            CustomPickerMode.SelectImageFile => "Select a .png/.jpg cover image.",
            _ => string.Empty
        };

        BtnUp.Click += (_, _) => NavigateUp();
        BtnNewFolder.Click += (_, _) => CreateNewFolderInteractive();
        BtnCancel.Click += (_, _) => Close();
        BtnConfirm.Click += (_, _) => ConfirmSelection();
        ListEntries.MouseDoubleClick += ListDoubleClick;
        WindowChromeBehaviors.Attach(this, TitleBarCaption, BtnMinimizeWin, BtnMaximizeWin, BtnCloseWin);

        _currentDirectory = CustomFileSystemBrowserService.ResolveInitialDirectory(initialPath, envPaths, _mode);
        PopulateQuickJump(backupsDir);
        NavigateTo(_currentDirectory);
    }

    private void PopulateQuickJump(string? backupsDir)
    {
        QuickJumpPanel.Children.Clear();
        foreach (var location in CustomFileSystemBrowserService.GetQuickJumpLocations(_envPaths, backupsDir))
        {
            var chip = new Button
            {
                Content = location.Label,
                Style = (Style)FindResource("CompactButtonStyle"),
                Margin = new Thickness(0, 0, 8, 8),
                Tag = location.FullPath
            };
            chip.Click += (_, _) => NavigateTo((string)chip.Tag);
            QuickJumpPanel.Children.Add(chip);
        }
    }

    private void NavigateTo(string target)
    {
        var listing = CustomFileSystemBrowserService.ListDirectory(target, _mode);
        if (!listing.Success)
        {
            TxtAddress.Text = _currentDirectory;
            MessageBox.Show(
                this,
                listing.ErrorMessage ?? "Could not open that folder.",
                "Cannot Open Folder",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _currentDirectory = listing.DirectoryFullPath;
        TxtAddress.Text = _currentDirectory;
        TxtSelectedPath.Text = _currentDirectory;

        ListEntries.Items.Clear();
        if (!string.IsNullOrEmpty(listing.DirectoryFullPath))
        {
            var parent = Directory.GetParent(listing.DirectoryFullPath);
            if (parent is not null)
            {
                ListEntries.Items.Add(new ListBoxItem
                {
                    Content = "[..] Up one level",
                    Tag = parent.FullName,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextSecondaryBrush"),
                    FontStyle = FontStyles.Italic
                });
            }
        }

        foreach (var entry in listing.Entries.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            var label = entry.IsDirectory
                ? $"[Dir]  {entry.Name}"
                : $"{entry.Name}  ({FormatSize(entry.SizeBytes)})";
            ListEntries.Items.Add(new ListBoxItem
            {
                Content = label,
                Tag = entry.FullPath,
                FontWeight = entry.IsDirectory ? FontWeights.SemiBold : FontWeights.Normal
            });
        }
    }

    private static string FormatSize(long bytes)
        => bytes < 1024 ? $"{bytes} B" : $"{bytes / 1024d:0.#} KB";

    private void NavigateUp()
    {
        var parent = Directory.GetParent(_currentDirectory);
        if (parent is not null && Directory.Exists(parent.FullName))
        {
            NavigateTo(parent.FullName);
        }
    }

    private void AddressKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            NavigateTo(TxtAddress.Text);
        }
    }

    private void ListDoubleClick(object sender, MouseButtonEventArgs e) => ActivateSelectedEntry();

    private void ListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ActivateSelectedEntry();
        }
    }

    private void ActivateSelectedEntry()
    {
        if (ListEntries.SelectedItem is not ListBoxItem { Tag: string path })
        {
            return;
        }

        if (path == "..UP")
        {
            NavigateUp();
            return;
        }

        if (Directory.Exists(path))
        {
            NavigateTo(path);
            return;
        }

        if (File.Exists(path))
        {
            TxtSelectedPath.Text = path;
            ConfirmSelection();
        }
    }

    private void CreateNewFolderInteractive()
    {
        var prompt = new SyncCodePromptWindow(string.Empty)
        {
            Owner = this,
            Title = "New Folder Name",
            PromptText = "Enter the name of the new folder to create in the current directory:",
            ConfirmButtonText = "Create Folder"
        };

        if (prompt.ShowDialog() != true || string.IsNullOrWhiteSpace(prompt.SyncCodeText))
        {
            return;
        }

        var result = CustomFileSystemBrowserService.TryCreateSubfolder(_currentDirectory, prompt.SyncCodeText.Trim());
        if (!result.Success)
        {
            MessageBox.Show(this, result.ErrorMessage ?? "Could not create the folder.", "Create Folder Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        NavigateTo(_currentDirectory);
        AppendStatus($"Created folder '{result.CreatedFullPath}'.");
    }

    private void ConfirmSelection()
    {
        var selected = TxtSelectedPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(selected))
        {
            selected = _currentDirectory;
        }

        if (_mode == CustomPickerMode.SelectFolder)
        {
            if (!Directory.Exists(selected))
            {
                MessageBox.Show(this, "Select an existing folder (navigate into it, then press Select).", "No Folder Selected", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SelectedPath = Path.GetFullPath(selected);
        }
        else
        {
            if (!File.Exists(selected))
            {
                MessageBox.Show(this, "Select an existing file from the list.", "No File Selected", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var allowed = _mode switch
            {
                CustomPickerMode.SelectZipFile => CustomFileSystemBrowserService.IsCoverImageFileName(selected) is false && Path.GetExtension(selected).Equals(".zip", StringComparison.OrdinalIgnoreCase),
                CustomPickerMode.SelectJsonConfigFile => Path.GetExtension(selected).Equals(".json", StringComparison.OrdinalIgnoreCase),
                CustomPickerMode.SelectImageFile => CustomFileSystemBrowserService.IsCoverImageFileName(selected),
                _ => true
            };

            if (!allowed)
            {
                MessageBox.Show(this, "That file type is not valid for this picker.", "Wrong File Type", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SelectedPath = Path.GetFullPath(selected);
        }

        DialogResult = true;
        Close();
    }

    private void AppendStatus(string message)
    {
        Title = message;
    }
}
