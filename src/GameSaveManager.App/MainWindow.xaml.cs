using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GameSaveManager.App.Services;
using GameSaveManager.App.Theme;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App;

/// <summary>
/// Single cohesive gaming launcher (WPF). All backup / restore / Drive-sync /
/// kiosk-safe picking logic from the previous WinForms shell is preserved.
/// </summary>
public partial class MainWindow : Window
{
    private static readonly int[] AllowedAutoBackupMinutes = [5, 10, 15, 30];

    private readonly EnvironmentPaths _envPaths;
    private readonly string _baseDir;
    private readonly string _preferredBackupsDir;
    private readonly string _fallbackBackupsDir;
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromMinutes(10) };
    private readonly AutoBackupCoordinator _coordinator = new();
    private readonly DispatcherTimer _autoBackupTimer = new();
    private readonly DispatcherTimer _progressTimer = new();
    private readonly ObservableCollection<GameCardViewModel> _gameCards = [];

    private ProfileStoreData _store = new();
    private string _activeConfigPath = string.Empty;
    private string _selectedProfileId = string.Empty;
    private GoogleDriveClient? _driveClient;
    private bool _suppressUiEvents;
    private bool _isBusy;
    private AccentThemeDefinition _currentTheme = AccentThemeService.DefaultTheme;
    private Color _currentAccent = Color.FromRgb(0x76, 0xB9, 0x00);

    public ObservableCollection<GameCardViewModel> GameCards => _gameCards;

    public MainWindow()
    {
        _envPaths = EnvironmentPaths.FromCurrentEnvironment();
        _baseDir = AppContext.BaseDirectory;
        _preferredBackupsDir = Path.Combine(_baseDir, "Backups");
        _fallbackBackupsDir = Path.Combine(_envPaths.Desktop, "Backups");

        InitializeComponent();
        WpfDarkTitleBarHelper.ApplyDarkTitleBar(this);
        DataContext = this;

        _autoBackupTimer.Tick += async (_, _) => await OnAutoBackupTimerTickAsync();
        _progressTimer.Interval = TimeSpan.FromMilliseconds(120);
        _progressTimer.Tick += (_, _) =>
        {
            if (ProgressBackup.Value < 85)
            {
                ProgressBackup.Value = Math.Min(85, ProgressBackup.Value + 3);
            }
        };

        SizeChanged += (_, _) => ClampSidebarColumn();

        // Custom title-bar chrome (WindowChrome provides native drag/resize/snap;
        // these handlers cover the buttons and a defensive DragMove fallback).
        BtnMinimizeWin.Click += (_, _) => WindowState = WindowState.Minimized;
        BtnMaximizeWin.Click += (_, _) => ToggleMaximize();
        BtnCloseWin.Click += (_, _) => Close();
        StateChanged += (_, _) => UpdateMaximizeButtonGlyph();
        TabsMain.Loaded += (_, _) => MoveTabUnderline(animate: false);
        TabsMain.SizeChanged += (_, _) => MoveTabUnderline(animate: false);

        WireEvents();
        InitializeControlState();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WpfDarkTitleBarHelper.ApplyDarkTitleBar(this);
        RunStartupStep("Clamping window to the on-screen work area", ClampWindowToWorkArea);
        ApplySidebarClamp();

        // Configuration runs only after the window source (and the win32 handle)
        // exist, so even a failing service can never prevent the launcher from
        // appearing — every step below is individually fault-isolated.
        LoadInitialConfiguration();
    }

    /// <summary>
    /// Sidebar width: proportional (~24% of window width), clamped between 240px
    /// and 280px so the library stays usable on compact and ultrawide screens alike.
    /// </summary>
    internal static int ComputeSidebarWidth(int availableWidth)
        => Math.Clamp((int)Math.Round(availableWidth * 0.24), 240, 280);

    private void ApplySidebarClamp()
    {
        var target = ComputeSidebarWidth(Math.Max(820, (int)ActualWidth));
        SidebarColumn.Width = new GridLength(target);
    }

    private void ClampSidebarColumn()
    {
        var target = ComputeSidebarWidth(Math.Max(230, (int)ActualWidth));
        if (SidebarColumn.Width.IsAbsolute && Math.Abs(SidebarColumn.Width.Value - target) > 1)
        {
            SidebarColumn.Width = new GridLength(target);
        }
    }

    #region Custom title-bar chrome (crash-log #4)

    /// <summary>
    /// Crash-log #4: at 150% DPI the 1080x700 DIP window is 1620x1050 physical px —
    /// wider than the monitor, pushing the caption buttons and resize borders
    /// off-screen. Center on the primary work area, clamp size and position into
    /// the virtual desktop BEFORE the window is shown, and relax the minimum
    /// constraints when the display itself is smaller than the design size.
    /// </summary>
    private void ClampWindowToWorkArea()
    {
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, work.Width);
        Height = Math.Min(Height, work.Height);
        MinWidth = Math.Min(MinWidth, Width);
        MinHeight = Math.Min(MinHeight, Height);

        Left = work.Left + Math.Max(0, (work.Width - Width) / 2);
        Top = work.Top + Math.Max(0, (work.Height - Height) / 2);

        // Multi-monitor guard: never rest outside the virtual desktop.
        var vsLeft = SystemParameters.VirtualScreenLeft;
        var vsTop = SystemParameters.VirtualScreenTop;
        var vsRight = vsLeft + SystemParameters.VirtualScreenWidth;
        var vsBottom = vsTop + SystemParameters.VirtualScreenHeight;
        Left = Math.Max(vsLeft, Math.Min(Left, vsRight - Width));
        Top = Math.Max(vsTop, Math.Min(Top, vsBottom - Height));
    }

    private void TitleBarCaption_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => WindowChromeBehaviors.CaptionMouseDown(this, e);

    private void ToggleMaximize()
        => WindowChromeBehaviors.Toggle(this);

    private void UpdateMaximizeButtonGlyph()
        => BtnMaximizeWin.Content = WindowState == WindowState.Maximized ? "❐" : "□";

    #endregion

    private void InitializeControlState()
    {
        _suppressUiEvents = true;
        try
        {
            foreach (var mins in AllowedAutoBackupMinutes)
            {
                CmbAutoBackupMinutes.Items.Add($"{mins} min");
            }

            CmbAutoBackupMinutes.SelectedIndex = 1; // 10 min default
            foreach (var theme in AccentThemeService.AllThemes)
            {
                CmbAccentTheme.Items.Add(theme.DisplayName);
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }

        LblAutoBackupHint.Text = "while app stays open";
    }

    private void WireEvents()
    {
        BtnAddGame.Click += (_, _) => CreateNewProfile();
        BtnDuplicate.Click += (_, _) => DuplicateSelectedProfile();
        BtnDelete.Click += (_, _) => DeleteSelectedProfile();
        BtnSaveProfile.Click += async (_, _) => await SaveAndSyncAsync();
        BtnSyncConfigNow.Click += async (_, _) => await SyncConfigToDriveAsync("manual Sync Config Now");
        BtnQuickConfigSync.Click += (_, _) =>
        {
            TabsMain.SelectedIndex = 2;
            AnimateSelectedTabContent();
        };

        BtnBrowseSaveFolder.Click += (_, _) => BrowseForSaveFolder();
        BtnUsePortableVar.Click += (_, _) => ConvertSavePathToPortableVar();
        BtnOpenSaveFolder.Click += (_, _) => OpenCurrentSaveFolder();
        BtnOpenDriveUrl.Click += (_, _) => OpenCurrentDriveUrl();
        BtnOpenAppConfigDrive.Click += (_, _) => OpenAppConfigDriveUrl();
        BtnSetCover.Click += (_, _) => BrowseForCoverImage();
        BtnClearCover.Click += (_, _) => ClearCoverImage();

        TxtSaveFolderPath.TextChanged += (_, _) =>
        {
            UpdateResolvedPathPreview();
            RefreshSaveStats();
        };

        TxtAppConfigDriveUrl.TextChanged += (_, _) =>
        {
            if (_suppressUiEvents)
            {
                return;
            }

            _store.AppConfigDriveFolderUrl = TxtAppConfigDriveUrl.Text.Trim();
            PersistStoreQuietly();
        };

        CmbAccentTheme.SelectionChanged += (_, _) => OnAccentThemeChanged();

        BtnExportConfig.Click += async (_, _) => await ExportConfigAndHighlightAsync();
        BtnImportConfig.Click += (_, _) => ImportConfigFromDialog();
        BtnCopySyncCode.Click += (_, _) => CopySyncCodeToClipboard();
        BtnPasteSyncCode.Click += (_, _) => PasteSyncCodeDialog();

        BtnRefreshCredentials.Click += (_, _) => RefreshCredentialsAvailability(logResult: true);
        RbHybridMode.Checked += (_, _) => OnUploadModeChanged();
        RbDirectApiMode.Checked += (_, _) => OnUploadModeChanged();

        ChkAutoBackup.Checked += async (_, _) => await OnAutoBackupCheckedChangedAsync(true);
        ChkAutoBackup.Unchecked += async (_, _) => await OnAutoBackupCheckedChangedAsync(false);
        CmbAutoBackupMinutes.SelectionChanged += (_, _) => OnAutoBackupIntervalChanged();

        BtnBackupNow.Click += async (_, _) => await RunOneClickBackupAsync();
        BtnRestoreNow.Click += async (_, _) => await RunOneClickRestoreAsync();
    }

    // ── Startup & store binding ───────────────────────────────────────────

    private void LoadInitialConfiguration()
    {
        RunStartupStep("Loading profiles.json", () =>
        {
            var loadResult = ProfileStoreService.DiscoverAndLoad(_baseDir, _envPaths.Downloads, _envPaths.Desktop);
            _store = loadResult.Data;
            _activeConfigPath = loadResult.ActiveFilePath;

            if (_store.Profiles.Count == 0)
            {
                var starter = new GameProfile
                {
                    DisplayName = "Spider-Man Remastered",
                    SourceSaveFolderPath = @"%USERPROFILE%\Documents\Marvel's Spider-Man Remastered\76561197960287930",
                    GoogleDriveFolderUrl = "https://drive.google.com/drive/my-drive"
                };
                _store.Profiles.Add(starter);
                _store.SelectedProfileId = starter.Id;
            }

            LblConfigStatus.Text = $"Config: {loadResult.SourceDescription}";
            AppendLog($"Startup complete. {loadResult.SourceDescription}");
            if (!string.IsNullOrWhiteSpace(loadResult.WarningMessage))
            {
                AppendLog($"Warning: {loadResult.WarningMessage}");
            }
        });

        RunStartupStep("Detecting credentials.json", () => RefreshCredentialsAvailability(logResult: false));
        RunStartupStep("Binding game profiles", () => BindStoreToControls());
        RunStartupStep("Applying accent theme", () => ApplyAccentTheme(_store.AccentThemeId, persist: false));
        RunStartupStep("Refreshing sync status", () => UpdateSyncStatusIndicator());
    }

    private void RunStartupStep(string stepName, Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex)
        {
            try
            {
                AppendLog($"Startup step failed ({stepName}): {ex.GetType().Name} — {ex.Message}. The launcher stays usable; see the crash log for details.");
            }
            catch
            {
                // Logging must never be the thing that kills the app.
            }
        }
    }

    private void RefreshCredentialsAvailability(bool logResult)
    {
        var hasCreds = GoogleOAuthCredentials.HasCredentialsFile(_baseDir, out var credsPath);
        if (hasCreds)
        {
            if (_driveClient is null)
            {
                var tokenPath = Path.Combine(_baseDir, "drive_token.json");
                _driveClient = new GoogleDriveClient(
                    _httpClient,
                    credsPath,
                    tokenPath,
                    url =>
                    {
                        var launchResult = WindowsShellLauncher.TryOpenUrlInDefaultBrowser(url);
                        return Task.CompletedTask;
                    });
            }

            LblCredentialsBadge.Text = "credentials.json detected";
            LblCredentialsBadge.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");

            if (logResult)
            {
                AppendLog($"credentials.json detected at '{credsPath}'. Direct Google Drive API upload available.");
            }
        }
        else
        {
            _driveClient = null;
            LblCredentialsBadge.Text = "no credentials.json (Hybrid Mode)";
            LblCredentialsBadge.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

            if (ChkAutoBackup.IsChecked == true)
            {
                _suppressUiEvents = true;
                ChkAutoBackup.IsChecked = false;
                _suppressUiEvents = false;
                _autoBackupTimer.Stop();
            }

            if (logResult)
            {
                AppendLog($"No credentials.json found in '{_baseDir}'. Using Zero-Setup Hybrid Mode.");
            }
        }

        UpdateAutoBackupControlStates();
        UpdateSyncStatusIndicator();
    }

    private void BindStoreToControls()
    {
        _suppressUiEvents = true;
        try
        {
            _selectedProfileId = _store.SelectedProfileId ?? string.Empty;
            if (_store.Profiles.All(p => !string.Equals(p.Id, _selectedProfileId, StringComparison.Ordinal)))
            {
                _selectedProfileId = _store.Profiles.Count > 0 ? _store.Profiles[0].Id : string.Empty;
                _store.SelectedProfileId = _selectedProfileId;
            }

            RefreshProfileCards();

            var selected = GetSelectedProfile();
            if (selected is not null)
            {
                PopulateEditorFromProfile(selected);
            }
            else
            {
                ClearEditor();
            }

            TxtAppConfigDriveUrl.Text = _store.AppConfigDriveFolderUrl;

            var themeIndex = Array.FindIndex(
                AccentThemeService.AllThemes.ToArray(),
                t => string.Equals(t.Id, _store.AccentThemeId, StringComparison.OrdinalIgnoreCase));
            CmbAccentTheme.SelectedIndex = themeIndex >= 0 ? themeIndex : 0;

            var hasCreds = _driveClient is not null;
            if (hasCreds && _store.PreferDirectDriveUpload)
            {
                RbDirectApiMode.IsChecked = true;
            }
            else
            {
                RbHybridMode.IsChecked = true;
            }

            var idx = Array.IndexOf(AllowedAutoBackupMinutes, _store.AutoBackupIntervalMinutes);
            CmbAutoBackupMinutes.SelectedIndex = idx >= 0 ? idx : 1;

            var enableTimer = _store.AutoBackupEnabled && RbDirectApiMode.IsChecked == true && hasCreds;
            ChkAutoBackup.IsChecked = enableTimer;
            ConfigureTimerInterval();
            if (enableTimer)
            {
                _autoBackupTimer.Start();
            }
            else
            {
                _autoBackupTimer.Stop();
            }

            UpdateAutoBackupControlStates();
        }
        finally
        {
            _suppressUiEvents = false;
        }

        RefreshSaveStats();
    }

    // ── Editor / hero binding ─────────────────────────────────────────────

    private void PopulateEditorFromProfile(GameProfile profile)
    {
        LblHeroGameTitle.Text = string.IsNullOrWhiteSpace(profile.DisplayName) ? "(Unnamed Game)" : profile.DisplayName;
        LblHeroGameTitle.ToolTip = LblHeroGameTitle.Text;
        TxtDisplayName.Text = profile.DisplayName;
        TxtSaveFolderPath.Text = profile.SourceSaveFolderPath;
        TxtDriveUrl.Text = profile.GoogleDriveFolderUrl;
        UpdateResolvedPathPreview();
        RefreshCoverPreview();
        RefreshSaveStats();
    }

    private void ClearEditor()
    {
        LblHeroGameTitle.Text = "Select a game";
        LblHeroGameTitle.ToolTip = null;
        LblGameStatusPill.Text = "NO GAME SELECTED";
        LblGameStatusPill.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        TxtDisplayName.Text = string.Empty;
        TxtSaveFolderPath.Text = string.Empty;
        TxtDriveUrl.Text = string.Empty;
        LblResolvedSavePath.Text = string.Empty;
        LblSaveStats.Text = "No game selected";
        PicCoverPreview.Source = null;
    }

    private void UpdateResolvedPathPreview()
    {
        var raw = TxtSaveFolderPath.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            LblResolvedSavePath.Text = "Resolved path: (not set)";
            return;
        }

        var expanded = PathPortabilityHelper.ExpandPath(raw);
        var exists = Directory.Exists(expanded);
        LblResolvedSavePath.Text = exists
            ? $"Resolved path (exists): {expanded}"
            : $"Resolved path (will be created on restore): {expanded}";
        LblResolvedSavePath.ToolTip = expanded;
    }

    private void RefreshSaveStats()
    {
        var profile = GetSelectedProfile();
        UpdateHeroStatusPill(profile);
        if (profile is null)
        {
            LblSaveStats.Text = "No local save yet";
            return;
        }

        try
        {
            var expanded = PathPortabilityHelper.ExpandPath(TxtSaveFolderPath.Text);
            var stats = SaveFolderStatsService.ComputeStats(expanded);
            var lastBackup = ResolveLastBackupUtc(profile);
            LblSaveStats.Text = SaveFolderStatsService.FormatStatsLine(stats, lastBackup);
            LblSaveStats.ToolTip = LblSaveStats.Text;
        }
        catch
        {
            LblSaveStats.Text = "Save folder stats unavailable";
        }
    }

    private void UpdateHeroStatusPill(GameProfile? profile)
    {
        if (profile is null)
        {
            LblGameStatusPill.Text = "NO GAME SELECTED";
            LblGameStatusPill.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            return;
        }

        var lastBackup = ResolveLastBackupUtc(profile);
        if (lastBackup is null)
        {
            LblGameStatusPill.Text = "READY TO BACKUP";
            LblGameStatusPill.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
        }
        else
        {
            LblGameStatusPill.Text = $"BACKED UP {SaveFolderStatsService.FormatRelativeTime(lastBackup).ToUpperInvariant()}";
            LblGameStatusPill.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
        }
    }

    private DateTimeOffset? ResolveLastBackupUtc(GameProfile profile)
    {
        if (profile.LastBackupUtc is not null)
        {
            return profile.LastBackupUtc;
        }

        try
        {
            var latest = SaveFolderStatsService.FindLatestBackup(
                profile.DisplayName, _preferredBackupsDir, _fallbackBackupsDir);
            if (latest is not null)
            {
                return new DateTimeOffset(latest.LastWriteLocal, TimeZoneInfo.Local.GetUtcOffset(latest.LastWriteLocal));
            }
        }
        catch
        {
            // Fall through to null (never backed up)
        }

        return null;
    }

    private GameProfile? GetSelectedProfile()
        => _store.Profiles.FirstOrDefault(p => string.Equals(p.Id, _selectedProfileId, StringComparison.Ordinal));

    // ── Profile persistence ───────────────────────────────────────────────

    private async Task SaveAndSyncAsync()
    {
        if (!SaveCurrentProfileEdits(logConfirmation: true))
        {
            return;
        }

        await SyncConfigToDriveAsync("Save Profile Changes");
    }

    private bool SaveCurrentProfileEdits(bool logConfirmation)
    {
        var profile = GetSelectedProfile();
        if (profile is null)
        {
            return false;
        }

        var name = TxtDisplayName.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            MessageBox.Show(this, "Please enter a Game Display Name.", "Missing Name", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        profile.DisplayName = name;
        profile.SourceSaveFolderPath = TxtSaveFolderPath.Text.Trim();
        profile.GoogleDriveFolderUrl = TxtDriveUrl.Text.Trim();
        _store.AppConfigDriveFolderUrl = TxtAppConfigDriveUrl.Text.Trim();

        RefreshProfileCards();
        PersistStoreQuietly();
        RefreshSaveStats();

        if (logConfirmation)
        {
            AppendLog($"Saved profile '{profile.DisplayName}' to '{_activeConfigPath}'.");
        }

        return true;
    }

    private void SaveCurrentProfileEditsQuietlyIfValid()
    {
        var profile = GetSelectedProfile();
        if (profile is null || string.IsNullOrWhiteSpace(TxtDisplayName.Text))
        {
            return;
        }

        profile.DisplayName = TxtDisplayName.Text.Trim();
        profile.SourceSaveFolderPath = TxtSaveFolderPath.Text.Trim();
        profile.GoogleDriveFolderUrl = TxtDriveUrl.Text.Trim();
        _store.AppConfigDriveFolderUrl = TxtAppConfigDriveUrl.Text.Trim();
    }

    // ── Game library cards ────────────────────────────────────────────────

    private void RefreshProfileCards()
    {
        _gameCards.Clear();
        foreach (var profile in _store.Profiles)
        {
            var isSelected = string.Equals(profile.Id, _selectedProfileId, StringComparison.Ordinal);
            _gameCards.Add(BuildCardViewModel(profile, isSelected));
        }
    }

    private GameCardViewModel BuildCardViewModel(GameProfile profile, bool isSelected)
    {
        var lastBackup = ResolveLastBackupUtc(profile);
        var status = lastBackup is null
            ? "Ready to backup"
            : $"Last backup: {SaveFolderStatsService.FormatRelativeTime(lastBackup)}";
        var badgeText = lastBackup is null ? "READY" : $"{SaveFolderStatsService.FormatRelativeTime(lastBackup)}";
        var badgeBrush = lastBackup is null ? WarningBrush() : SuccessBrush();

        return new GameCardViewModel
        {
            Id = profile.Id,
            Title = string.IsNullOrWhiteSpace(profile.DisplayName) ? "(Unnamed Game)" : profile.DisplayName,
            Status = status,
            BadgeText = badgeText,
            BadgeBrush = badgeBrush,
            Cover = CoverImageLoader.LoadCoverImage(profile, _currentAccent.ToString()),
            IsSelected = isSelected
        };
    }

    private Brush WarningBrush() => (Brush)FindResource("WarningBrush");
    private Brush SuccessBrush() => (Brush)FindResource("SuccessBrush");

    private void CardClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string profileId })
        {
            SelectProfile(profileId);
        }
    }

    private void SelectProfile(string profileId)
    {
        if (_suppressUiEvents || string.IsNullOrWhiteSpace(profileId))
        {
            return;
        }

        SaveCurrentProfileEditsQuietlyIfValid();
        _selectedProfileId = profileId;
        _store.SelectedProfileId = profileId;

        foreach (var card in _gameCards)
        {
            card.IsSelected = string.Equals(card.Id, profileId, StringComparison.Ordinal);
        }

        var profile = GetSelectedProfile();
        if (profile is not null)
        {
            PopulateEditorFromProfile(profile);
            AnimateSelectedGameTransition();
        }

        PersistStoreQuietly();
    }

    private void CreateNewProfile()
    {
        SaveCurrentProfileEditsQuietlyIfValid();
        var created = new GameProfile
        {
            DisplayName = $"New Game {_store.Profiles.Count + 1}",
            SourceSaveFolderPath = @"%USERPROFILE%\Documents\",
            GoogleDriveFolderUrl = "https://drive.google.com/drive/my-drive"
        };
        _store.Profiles.Add(created);
        _selectedProfileId = created.Id;
        _store.SelectedProfileId = created.Id;
        PersistStoreQuietly();
        BindStoreToControls();
        TxtDisplayName.Focus();
        TxtDisplayName.SelectAll();
        AppendLog($"Added new game profile '{created.DisplayName}'.");
    }

    private void DuplicateSelectedProfile()
    {
        var selected = GetSelectedProfile();
        if (selected is null)
        {
            return;
        }

        SaveCurrentProfileEditsQuietlyIfValid();
        var copy = selected.Clone();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.DisplayName = $"{selected.DisplayName} (Copy)";
        _store.Profiles.Add(copy);
        _selectedProfileId = copy.Id;
        _store.SelectedProfileId = copy.Id;
        PersistStoreQuietly();
        BindStoreToControls();
        AppendLog($"Duplicated profile as '{copy.DisplayName}'.");
    }

    private void DeleteSelectedProfile()
    {
        var selected = GetSelectedProfile();
        if (selected is null)
        {
            return;
        }

        if (_store.Profiles.Count <= 1)
        {
            MessageBox.Show(this, "At least one profile must remain in the list.", "Delete Profile", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(
            this,
            $"Remove profile '{selected.DisplayName}' from profiles.json? (No game save files will be deleted.)",
            "Confirm Remove Profile",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        _store.Profiles.RemoveAll(p => string.Equals(p.Id, selected.Id, StringComparison.Ordinal));
        _selectedProfileId = _store.Profiles[0].Id;
        _store.SelectedProfileId = _selectedProfileId;
        PersistStoreQuietly();
        BindStoreToControls();
        AppendLog($"Removed profile '{selected.DisplayName}'.");
    }

    // ── Drag & drop (kiosk-safe payload classifier) ───────────────────────

    private void WindowDragEnter(object sender, DragEventArgs e)
    {
        SetDragEffect(e, DragDropPayloadClassifier.Classify(GetDroppedPaths(e), DropTargetSurface.MainWindow, _isBusy));
    }

    private async void WindowDragDrop(object sender, DragEventArgs e)
        => await HandleSurfaceDragDropAsync(GetDroppedPaths(e), DropTargetSurface.MainWindow);

    private void SavePathBoxDragDrop(object sender, DragEventArgs e)
    {
        SetDragEffect(e, DragDropPayloadClassifier.Classify(GetDroppedPaths(e), DropTargetSurface.SaveFolderPathBox, _isBusy));
    }

    private void CardDragEnter(object sender, DragEventArgs e)
    {
        SetDragEffect(e, DragDropPayloadClassifier.Classify(GetDroppedPaths(e), DropTargetSurface.GameCard, _isBusy));
    }

    private async void CardDragDrop(object sender, DragEventArgs e)
        => await HandleSurfaceDragDropAsync(GetDroppedPaths(e), DropTargetSurface.GameCard);

    private void RestoreButtonDragDrop(object sender, DragEventArgs e)
    {
        SetDragEffect(e, DragDropPayloadClassifier.Classify(GetDroppedPaths(e), DropTargetSurface.RestoreButton, _isBusy));
    }

    private async void CoverPreviewDragDrop(object sender, DragEventArgs e)
        => await HandleSurfaceDragDropAsync(GetDroppedPaths(e), DropTargetSurface.GameCard);

    private static string[]? GetDroppedPaths(DragEventArgs e)
        => e.Data.GetDataPresent(DataFormats.FileDrop)
            ? e.Data.GetData(DataFormats.FileDrop) as string[]
            : null;

    private static void SetDragEffect(DragEventArgs e, DragDropClassification classification)
        => e.Effects = classification.Action != DragDropActionKind.None
            ? DragDropEffects.Copy
            : DragDropEffects.None;

    private async Task HandleSurfaceDragDropAsync(string[]? droppedPaths, DropTargetSurface surface)
    {
        var classification = DragDropPayloadClassifier.Classify(droppedPaths, surface, _isBusy);

        switch (classification.Action)
        {
            case DragDropActionKind.SetSaveFolderPath:
                TxtSaveFolderPath.Text = classification.TargetFullPath;
                SaveCurrentProfileEditsQuietlyIfValid();
                PersistStoreQuietly();
                LblConfigStatus.Text = $"Save Folder Set: {classification.TargetFullPath}";
                AppendLog($"Populated Source Save Folder Path from dropped folder: '{classification.TargetFullPath}' (click 'Use %USERPROFILE%' anytime for cross-VM portability).");
                break;

            case DragDropActionKind.RestoreBackupZip:
                await ExecuteRestoreFromZipAsync(classification.TargetFullPath);
                break;

            case DragDropActionKind.ImportProfilesConfig:
                ImportConfigFromFilePath(classification.TargetFullPath);
                break;

            case DragDropActionKind.SetCoverImage:
                SetCoverForSelectedProfile(classification.TargetFullPath);
                break;
        }
    }

    // ── Kiosk-safe pickers & cover art ────────────────────────────────────

    private void BrowseForSaveFolder()
    {
        var dialog = new KioskPathPickerWindow(
            CustomPickerMode.SelectFolder,
            "Select Game Save Folder (Kiosk-Safe Browser)",
            TxtSaveFolderPath.Text,
            _envPaths,
            _preferredBackupsDir)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            TxtSaveFolderPath.Text = PathPortabilityHelper.ConvertToPortableUserProfilePath(dialog.SelectedPath, _envPaths.UserProfile);
            SaveCurrentProfileEditsQuietlyIfValid();
            PersistStoreQuietly();
            AppendLog($"Selected save folder via kiosk-safe browser: '{TxtSaveFolderPath.Text}'.");
        }
    }

    private void BrowseForCoverImage()
    {
        var profile = GetSelectedProfile();
        if (profile is null)
        {
            return;
        }

        var initial = string.IsNullOrWhiteSpace(profile.CoverImagePath)
            ? _envPaths.Downloads
            : profile.CoverImagePath;

        var dialog = new KioskPathPickerWindow(
            CustomPickerMode.SelectImageFile,
            $"Select Cover Image for {profile.DisplayName} (Kiosk-Safe Browser)",
            initial,
            _envPaths,
            _preferredBackupsDir)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            SetCoverForSelectedProfile(dialog.SelectedPath);
        }
    }

    private void SetCoverForSelectedProfile(string imagePath)
    {
        var profile = GetSelectedProfile();
        if (profile is null || string.IsNullOrWhiteSpace(imagePath))
        {
            return;
        }

        profile.CoverImagePath = PathPortabilityHelper.ConvertToPortableUserProfilePath(imagePath, _envPaths.UserProfile);
        PersistStoreQuietly();
        RefreshCoverPreview();
        RefreshProfileCards();
        AppendLog($"Set cover art for '{profile.DisplayName}' to '{profile.CoverImagePath}'.");
    }

    private void ClearCoverImage()
    {
        var profile = GetSelectedProfile();
        if (profile is null)
        {
            return;
        }

        profile.CoverImagePath = string.Empty;
        PersistStoreQuietly();
        RefreshCoverPreview();
        RefreshProfileCards();
        AppendLog($"Cleared cover art for '{profile.DisplayName}' (monogram fallback will be shown).");
    }

    private void RefreshCoverPreview()
    {
        var profile = GetSelectedProfile();
        if (profile is null)
        {
            PicCoverPreview.Source = null;
            return;
        }

        PicCoverPreview.Source = CoverImageLoader.LoadCoverImage(profile, _currentAccent.ToString(), 72);
        PicCoverPreview.ToolTip = string.IsNullOrWhiteSpace(profile.CoverImagePath)
            ? "Monogram fallback (no cover art set). Click Set Cover or drag & drop a .png/.jpg."
            : $"Cover art: {profile.CoverImagePath}";
    }

    private void ConvertSavePathToPortableVar()
    {
        var converted = PathPortabilityHelper.ConvertToPortableUserProfilePath(TxtSaveFolderPath.Text, _envPaths.UserProfile);
        TxtSaveFolderPath.Text = converted;
        SaveCurrentProfileEditsQuietlyIfValid();
        PersistStoreQuietly();
        AppendLog($"Converted save folder path to portable form: {converted}");
    }

    private void OpenCurrentSaveFolder()
    {
        var expanded = PathPortabilityHelper.ExpandPath(TxtSaveFolderPath.Text);
        var handoff = WindowsShellLauncher.TryOpenFolderInExplorer(expanded);
        if (!handoff.Launched && !string.IsNullOrEmpty(handoff.FullTargetPath))
        {
            LblConfigStatus.Text = $"Save Folder: {handoff.FullTargetPath}";
        }

        AppendLog(handoff.UserStatusMessage);
    }

    private void OpenCurrentDriveUrl()
    {
        var handoff = WindowsShellLauncher.TryOpenUrlInDefaultBrowser(TxtDriveUrl.Text);
        if (!handoff.Launched && !string.IsNullOrEmpty(handoff.FullTargetPath))
        {
            LblConfigStatus.Text = $"Drive URL: {handoff.FullTargetPath}";
        }

        AppendLog(handoff.UserStatusMessage);
    }

    private void OpenAppConfigDriveUrl()
    {
        var handoff = WindowsShellLauncher.TryOpenUrlInDefaultBrowser(TxtAppConfigDriveUrl.Text);
        if (!handoff.Launched && !string.IsNullOrEmpty(handoff.FullTargetPath))
        {
            LblConfigStatus.Text = $"App Config Drive URL: {handoff.FullTargetPath}";
        }

        AppendLog(handoff.UserStatusMessage);
    }

    // ── Config export / import / sync-code ────────────────────────────────

    private async Task ExportConfigAndHighlightAsync()
    {
        try
        {
            SaveCurrentProfileEditsQuietlyIfValid();
            var savedPath = ProfileStoreService.Save(_store, _baseDir, _envPaths.Desktop);
            _activeConfigPath = savedPath;
            LblConfigStatus.Text = $"Config: Exported ({savedPath})";
            AppendLog($"Exported profiles.json to '{savedPath}'.");

            await SyncConfigToDriveAsync("Export Config");

            var handoff = WindowsShellLauncher.TryHighlightFileInExplorer(savedPath);
            if (handoff.Launched)
            {
                AppendLog("Highlighted exported profiles.json in Explorer for Google Drive upload.");
            }
            else
            {
                AppendLog(handoff.UserStatusMessage);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not export profiles.json:\n{ex.Message}", "Export Config Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportConfigFromDialog()
    {
        var dialog = new KioskPathPickerWindow(
            CustomPickerMode.SelectJsonConfigFile,
            "Import profiles.json (Kiosk-Safe Browser)",
            _envPaths.Downloads,
            _envPaths,
            _preferredBackupsDir)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            ImportConfigFromFilePath(dialog.SelectedPath);
        }
    }

    private void ImportConfigFromFilePath(string filePath)
    {
        try
        {
            var imported = ProfileStoreService.ImportFromFile(filePath);
            _store = imported;
            _activeConfigPath = ProfileStoreService.Save(_store, _baseDir, _envPaths.Desktop);
            LblConfigStatus.Text = $"Config: Imported ({_activeConfigPath})";
            BindStoreToControls();
            ApplyAccentTheme(_store.AccentThemeId, persist: false);
            UpdateSyncStatusIndicator();
            AppendLog($"Imported {_store.Profiles.Count} game profile(s) from '{filePath}'.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not import config:\n{ex.Message}", "Import Config Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CopySyncCodeToClipboard()
    {
        try
        {
            SaveCurrentProfileEditsQuietlyIfValid();
            PersistStoreQuietly();
            var syncCode = SyncCodeService.Encode(_store);
            Clipboard.SetText(syncCode);
            AppendLog($"Copied Base64 Sync Code ({syncCode.Length} chars, {_store.Profiles.Count} profile(s)) to clipboard.");
            MessageBox.Show(
                this,
                $"Copied Sync Code for {_store.Profiles.Count} profile(s) to the clipboard!\n\nPaste it into a note, chat message, or Google Keep to restore your settings in 1 second on your next cloud VM session.",
                "Sync Code Copied",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not copy Sync Code:\n{ex.Message}", "Copy Sync Code Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PasteSyncCodeDialog()
    {
        var initialText = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : string.Empty;
        var prompt = new SyncCodePromptWindow(initialText) { Owner = this };
        if (prompt.ShowDialog() != true)
        {
            return;
        }

        var input = prompt.SyncCodeText;
        if (string.IsNullOrWhiteSpace(input))
        {
            return;
        }

        try
        {
            var decoded = SyncCodeService.Decode(input);
            _store = decoded;
            _activeConfigPath = ProfileStoreService.Save(_store, _baseDir, _envPaths.Desktop);
            LblConfigStatus.Text = $"Config: Restored from Sync Code ({_activeConfigPath})";
            BindStoreToControls();
            ApplyAccentTheme(_store.AccentThemeId, persist: false);
            UpdateSyncStatusIndicator();
            AppendLog($"Restored {_store.Profiles.Count} game profile(s) from Base64 Sync Code.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Invalid Sync Code:\n{ex.Message}", "Paste Sync Code Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ── Drive sync ────────────────────────────────────────────────────────

    private async Task SyncConfigToDriveAsync(string reason)
    {
        if (_driveClient is null || RbDirectApiMode.IsChecked != true)
        {
            LblSyncStatus.Text = "Hybrid Mode";
            LblSyncStatus.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            AppendLog($"Config Drive sync skipped ({reason}): Direct Google Drive API is not active. Local profiles.json was still saved.");
            return;
        }

        LblSyncStatus.Text = "Config syncing to Drive...";
        LblSyncStatus.SetResourceReference(TextBlock.ForegroundProperty, "InfoBrush");
        AppendLog($"Syncing profiles.json to Google Drive ({reason})...");

        try
        {
            SaveCurrentProfileEditsQuietlyIfValid();
            var result = await ConfigDriveSyncService.SyncAsync(
                _store, _activeConfigPath, _baseDir, _envPaths.Desktop, _driveClient);

            AppendLog(result.Message);
            if (result.Success)
            {
                _activeConfigPath = ProfileStoreService.Save(_store, _baseDir, _envPaths.Desktop);
                LblSyncStatus.Text = $"Config synced to Drive • {DateTime.Now:HH:mm}";
                LblSyncStatus.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            }
            else if (result.Outcome == ConfigSyncOutcome.SkippedInvalidFolderUrl)
            {
                LblSyncStatus.Text = "Drive sync: invalid config folder URL";
                LblSyncStatus.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
            }
            else
            {
                LblSyncStatus.Text = "Drive sync failed (see log)";
                LblSyncStatus.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            }
        }
        catch (Exception ex)
        {
            LblSyncStatus.Text = "Drive sync failed (see log)";
            LblSyncStatus.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            AppendLog($"Config Drive sync error: {ex.Message}");
        }
    }

    /// <summary>
    /// Tab 3's lower half previously sat as dead space; this summary card surfaces
    /// live profile / sync / config facts so the tab reads as a real dashboard.
    /// </summary>
    private void RefreshSyncSummary()
    {
        var selected = GetSelectedProfile();
        LblSummaryProfiles.Text = _store.Profiles.Count == 0
            ? "Profiles: none yet — click + Add Game"
            : $"Profiles: {_store.Profiles.Count}"
              + (selected is null ? string.Empty : $" • Selected: {selected.DisplayName}");

        LblSummaryLastSync.Text = _store.LastConfigSyncUtc is { } syncUtc
            ? $"Last config sync: {syncUtc.ToLocalTime():yyyy-MM-dd HH:mm}"
            : "Last config sync: never";

        LblSummaryConfigPath.Text = string.IsNullOrEmpty(_activeConfigPath)
            ? "Config: profiles.json not discovered yet"
            : $"Config: {_activeConfigPath}";
        LblSummaryConfigPath.ToolTip = string.IsNullOrEmpty(_activeConfigPath) ? null : _activeConfigPath;
    }

    private void UpdateSyncStatusIndicator()
    {
        RefreshSyncSummary();
        if (_driveClient is null || RbDirectApiMode.IsChecked != true)
        {
            LblSyncStatus.Text = "Hybrid Mode";
            LblSyncStatus.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            return;
        }

        if (_store.LastConfigSyncUtc is not null)
        {
            LblSyncStatus.Text = $"Drive Sync: Active • {_store.LastConfigSyncUtc.Value.ToLocalTime():HH:mm}";
            LblSyncStatus.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
        }
        else
        {
            LblSyncStatus.Text = "Drive Sync: Ready";
            LblSyncStatus.SetResourceReference(TextBlock.ForegroundProperty, "InfoBrush");
        }
    }

    // ── Accent themes ─────────────────────────────────────────────────────

    private void OnAccentThemeChanged()
    {
        if (_suppressUiEvents)
        {
            return;
        }

        var index = CmbAccentTheme.SelectedIndex;
        if (index < 0 || index >= AccentThemeService.AllThemes.Count)
        {
            return;
        }

        var theme = AccentThemeService.AllThemes[index];
        ApplyAccentTheme(theme.Id, persist: true);
        AppendLog($"Accent theme set to '{theme.DisplayName}' (saved in profiles.json).");
        _ = SyncConfigToDriveAsync("Accent Theme change");
    }

    private void ApplyAccentTheme(string? themeId, bool persist)
    {
        _currentTheme = AccentThemeService.Resolve(themeId);
        _currentAccent = ParseAccentColor(_currentTheme.PrimaryHex);

        Resources["AccentBrush"] = new SolidColorBrush(_currentAccent);
        Resources["AccentHoverBrush"] = new SolidColorBrush(ParseAccentColor(_currentTheme.PrimaryHoverHex));
        Resources["AccentDeepBrush"] = new SolidColorBrush(ParseAccentColor(_currentTheme.PrimaryActiveHex));
        Resources["AccentGlowBrush"] = new SolidColorBrush(_currentAccent);

        if (Resources["AccentGradientBrush"] is LinearGradientBrush gradient)
        {
            var baseColor = _currentAccent;
            gradient.GradientStops[0].Color = Lighten(baseColor, 0.22);
            gradient.GradientStops[1].Color = baseColor;
            gradient.GradientStops[2].Color = Darken(baseColor, 0.28);
        }

        // Hover gradient follows the accent too (brush-swap hover everywhere).
        if (Resources["AccentGradientHoverBrush"] is LinearGradientBrush hoverGradient)
        {
            var hoverBase = ParseAccentColor(_currentTheme.PrimaryHoverHex);
            hoverGradient.GradientStops[0].Color = Lighten(hoverBase, 0.22);
            hoverGradient.GradientStops[1].Color = hoverBase;
            hoverGradient.GradientStops[2].Color = Darken(hoverBase, 0.28);
        }

        _suppressUiEvents = true;
        try
        {
            var index = Array.FindIndex(
                AccentThemeService.AllThemes.ToArray(),
                t => string.Equals(t.Id, _currentTheme.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                CmbAccentTheme.SelectedIndex = index;
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }

        if (persist)
        {
            _store.AccentThemeId = _currentTheme.Id;
            PersistStoreQuietly();
        }

        RefreshProfileCards();
        RefreshCoverPreview();
    }

    private static Color ParseAccentColor(string hex)
    {
        if (HexColorParser.TryParse(hex, out var rgb, out var failure))
        {
            return Color.FromRgb(rgb.R, rgb.G, rgb.B);
        }

        AppendLogStatic($"Accent color '{hex}' was invalid ({failure}) — falling back to GeForce green.");
        return Color.FromRgb(0x76, 0xB9, 0x00);
    }

    private static void AppendLogStatic(string message)
    {
        // Static context (color parsing) — safe no-op logging to avoid UI coupling.
    }

    private static Color Lighten(Color c, double amount)
        => Color.FromRgb(
            (byte)Math.Min(255, c.R + 255 * amount),
            (byte)Math.Min(255, c.G + 255 * amount),
            (byte)Math.Min(255, c.B + 255 * amount));

    private static Color Darken(Color c, double amount)
        => Color.FromRgb(
            (byte)Math.Max(0, c.R * (1 - amount)),
            (byte)Math.Max(0, c.G * (1 - amount)),
            (byte)Math.Max(0, c.B * (1 - amount)));

    // ── Upload mode + Auto-Backup timer ───────────────────────────────────

    private void OnUploadModeChanged()
    {
        if (_suppressUiEvents)
        {
            return;
        }

        _store.PreferDirectDriveUpload = RbDirectApiMode.IsChecked == true;
        if (RbDirectApiMode.IsChecked != true && ChkAutoBackup.IsChecked == true)
        {
            _suppressUiEvents = true;
            ChkAutoBackup.IsChecked = false;
            _suppressUiEvents = false;
            _store.AutoBackupEnabled = false;
            _autoBackupTimer.Stop();
            AppendLog("Auto-Backup Timer paused (requires Direct Google Drive API mode so gameplay isn't interrupted).");
        }

        UpdateAutoBackupControlStates();
        UpdateSyncStatusIndicator();
        PersistStoreQuietly();
    }

    private void UpdateAutoBackupControlStates()
    {
        var directActive = RbDirectApiMode.IsChecked == true && _driveClient is not null;
        ChkAutoBackup.IsEnabled = directActive && !_isBusy;
        CmbAutoBackupMinutes.IsEnabled = directActive && !_isBusy;
        AutoBackupPill.Visibility = ChkAutoBackup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task OnAutoBackupCheckedChangedAsync(bool enabled)
    {
        if (_suppressUiEvents)
        {
            UpdateAutoBackupControlStates();
            return;
        }

        if (!enabled)
        {
            _autoBackupTimer.Stop();
            _store.AutoBackupEnabled = false;
            UpdateAutoBackupControlStates();
            PersistStoreQuietly();
            AppendLog("Auto-Backup Timer disabled.");
            return;
        }

        if (_driveClient is null || RbDirectApiMode.IsChecked != true)
        {
            _suppressUiEvents = true;
            ChkAutoBackup.IsChecked = false;
            _suppressUiEvents = false;
            UpdateAutoBackupControlStates();
            return;
        }

        if (!SaveCurrentProfileEdits(logConfirmation: false))
        {
            _suppressUiEvents = true;
            ChkAutoBackup.IsChecked = false;
            _suppressUiEvents = false;
            UpdateAutoBackupControlStates();
            return;
        }

        // Authenticate upfront right now so OAuth never pops up a browser window mid-game later!
        try
        {
            SetBusyState(true);
            AppendLog("Verifying Google Drive OAuth authentication before starting Auto-Backup Timer...");
            await _driveClient.EnsureAuthenticatedAsync();

            _store.AutoBackupEnabled = true;
            ConfigureTimerInterval();
            _autoBackupTimer.Start();
            PersistStoreQuietly();
            UpdateAutoBackupControlStates();
            StartPulseDot();
            AppendLog($"Auto-Backup Timer enabled (checking every {_store.AutoBackupIntervalMinutes} min while this window stays open).");
        }
        catch (Exception ex)
        {
            _suppressUiEvents = true;
            ChkAutoBackup.IsChecked = false;
            _suppressUiEvents = false;
            _store.AutoBackupEnabled = false;
            _autoBackupTimer.Stop();
            UpdateAutoBackupControlStates();
            StopPulseDot();
            AppendLog($"Auto-Backup Timer not started — OAuth verification failed: {ex.Message}");
            MessageBox.Show(
                this,
                $"Could not authenticate with Google Drive:\n{ex.Message}",
                "Google Drive Auth Required",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            SetBusyState(false);
        }
    }

    private void OnAutoBackupIntervalChanged()
    {
        if (_suppressUiEvents)
        {
            return;
        }

        var idx = CmbAutoBackupMinutes.SelectedIndex;
        if (idx >= 0 && idx < AllowedAutoBackupMinutes.Length)
        {
            _store.AutoBackupIntervalMinutes = AllowedAutoBackupMinutes[idx];
            ConfigureTimerInterval();
            PersistStoreQuietly();
            if (ChkAutoBackup.IsChecked == true)
            {
                AppendLog($"Updated Auto-Backup Timer interval to every {_store.AutoBackupIntervalMinutes} minutes.");
            }
        }
    }

    private void ConfigureTimerInterval()
    {
        var mins = _store.AutoBackupIntervalMinutes > 0 ? _store.AutoBackupIntervalMinutes : 10;
        _autoBackupTimer.Interval = TimeSpan.FromMinutes(mins);
    }

    private async Task OnAutoBackupTimerTickAsync()
    {
        if (ChkAutoBackup.IsChecked != true || _driveClient is null || RbDirectApiMode.IsChecked != true)
        {
            return;
        }

        SaveCurrentProfileEditsQuietlyIfValid();
        var profile = GetSelectedProfile();
        if (profile is null)
        {
            return;
        }

        try
        {
            var uploader = _driveClient;
            var result = await Task.Run(() => _coordinator.RunTickAsync(
                profile.Clone(),
                _preferredBackupsDir,
                _fallbackBackupsDir,
                uploader));

            AppendLog(result.Message);

            if (result.Outcome == AutoBackupTickOutcome.UploadedRollingBackup)
            {
                var stored = _store.Profiles.FirstOrDefault(p => string.Equals(p.Id, profile.Id, StringComparison.Ordinal));
                if (stored is not null)
                {
                    stored.LastBackupUtc = DateTimeOffset.UtcNow;
                    stored.LastBackupFileName = result.LocalZipPath is null ? string.Empty : Path.GetFileName(result.LocalZipPath);
                    PersistStoreQuietly();
                    RefreshProfileCards();
                    RefreshSaveStats();
                }
            }
        }
        catch (Exception ex)
        {
            // Never pop modal dialogs or steal fullscreen game focus during timer ticks
            AppendLog($"Auto-Backup tick warning: {ex.Message}");
        }
    }

    // ── One-click backup / restore ────────────────────────────────────────

    private async Task RunOneClickBackupAsync()
    {
        if (!SaveCurrentProfileEdits(logConfirmation: false))
        {
            return;
        }

        var profile = GetSelectedProfile();
        if (profile is null)
        {
            return;
        }

        var expandedSaveDir = PathPortabilityHelper.ExpandPath(profile.SourceSaveFolderPath);
        if (!Directory.Exists(expandedSaveDir))
        {
            MessageBox.Show(
                this,
                $"Save folder was not found:\n{expandedSaveDir}\n\nCheck the path or launch the game once first.",
                "Save Folder Not Found",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var allowEmpty = false;
        if (!Directory.EnumerateFiles(expandedSaveDir, "*", SearchOption.AllDirectories).Any())
        {
            var confirmEmpty = MessageBox.Show(
                this,
                $"The save folder exists but currently contains 0 files:\n{expandedSaveDir}\n\nCreate an empty backup archive anyway?",
                "Save Folder Is Empty",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirmEmpty != MessageBoxResult.Yes)
            {
                return;
            }

            allowEmpty = true;
        }

        await _coordinator.OperationLock.WaitAsync();
        SetBusyState(true);
        SetProgressVisible(true, 5);
        _progressTimer.Start();
        try
        {
            AppendLog($"Creating backup .zip for '{profile.DisplayName}'...");
            var profileSnapshot = profile.Clone();
            var backup = await Task.Run(() => BackupService.CreateTimestampedBackup(
                profileSnapshot,
                _preferredBackupsDir,
                _fallbackBackupsDir,
                DateTime.Now,
                allowEmpty));

            _progressTimer.Stop();
            SetProgressVisible(true, 60);
            _coordinator.RecordCompletedBackupFingerprint(profileSnapshot.Id, backup.FolderFingerprintHex);

            var sizeKb = Math.Max(1, backup.ZipSizeBytes / 1024);
            AppendLog($"Created '{backup.ZipFilePath}' ({backup.FileCount} file(s), {sizeKb:N0} KB).");

            var stored = _store.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileSnapshot.Id, StringComparison.Ordinal));
            if (stored is not null)
            {
                stored.LastBackupUtc = DateTimeOffset.UtcNow;
                stored.LastBackupFileName = Path.GetFileName(backup.ZipFilePath);
                PersistStoreQuietly();
                RefreshProfileCards();
                RefreshSaveStats();
            }

            if (RbDirectApiMode.IsChecked == true && _driveClient is not null)
            {
                try
                {
                    var folderId = GoogleDriveUrlParser.TryExtractFolderId(profileSnapshot.GoogleDriveFolderUrl);
                    AppendLog("Uploading backup directly to Google Drive via OAuth API...");
                    var progress = new Progress<long>(sent =>
                    {
                        var pct = backup.ZipSizeBytes > 0 ? (int)(sent * 100 / backup.ZipSizeBytes) : 100;
                        var scaled = 60 + (int)(Math.Clamp(pct, 0, 100) * 0.4);
                        ProgressBackup.Value = scaled;
                        LblProgressPercent.Text = $"{Math.Clamp(pct, 0, 100)}%";
                        BtnBackupNow.Content = $"UPLOADING TO DRIVE... {Math.Clamp(pct, 0, 100)}%";
                    });

                    var uploaded = await _driveClient.UploadNewFileAsync(backup.ZipFilePath, folderId, progress);
                    SetProgressVisible(true, 100);
                    AppendLog($"Uploaded '{uploaded.FileName}' to Google Drive (File ID: {uploaded.FileId}).");
                    MessageBox.Show(
                        this,
                        $"Backup uploaded directly to Google Drive!\n\nArchive: {Path.GetFileName(backup.ZipFilePath)}\nFiles archived: {backup.FileCount}\nLocal copy: {backup.ZipFilePath}",
                        "Backup & Cloud Upload Complete",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }
                catch (Exception apiEx)
                {
                    AppendLog($"Direct Google Drive API upload failed ({apiEx.Message}). Offering Zero-Setup Hybrid fallback...");
                    var fallbackAnswer = MessageBox.Show(
                        this,
                        $"Local backup .zip succeeded, but Direct Google Drive API upload failed:\n{apiEx.Message}\n\nOpen Google Drive in your browser + highlight the .zip in Explorer for instant drag-and-drop instead?",
                        "Direct Upload Failed — Use Hybrid Handoff?",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);

                    if (fallbackAnswer != MessageBoxResult.Yes)
                    {
                        return;
                    }
                }
            }

            SetProgressVisible(true, 100);

            if (GoogleDriveUrlParser.IsSafeBrowserHttpUrl(profileSnapshot.GoogleDriveFolderUrl))
            {
                var browserHandoff = WindowsShellLauncher.TryOpenUrlInDefaultBrowser(profileSnapshot.GoogleDriveFolderUrl);
                AppendLog(browserHandoff.UserStatusMessage);
            }
            else
            {
                AppendLog("Note: No valid https:// Google Drive URL set — skipping browser launch.");
            }

            var explorerHandoff = WindowsShellLauncher.TryHighlightFileInExplorer(backup.ZipFilePath);
            if (!explorerHandoff.Launched)
            {
                LblConfigStatus.Text = $"Backup Ready: {backup.ZipFilePath}";
            }

            AppendLog(explorerHandoff.UserStatusMessage);
        }
        catch (Exception ex)
        {
            AppendLog($"Backup error: {ex.Message}");
            MessageBox.Show(this, $"Backup failed:\n{ex.Message}", "Backup Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _progressTimer.Stop();
            BtnBackupNow.Content = "BACKUP NOW";
            SetBusyState(false);
            _coordinator.OperationLock.Release();
        }
    }

    private async Task RunOneClickRestoreAsync()
    {
        if (!SaveCurrentProfileEdits(logConfirmation: false))
        {
            return;
        }

        var profile = GetSelectedProfile();
        if (profile is null)
        {
            return;
        }

        var expandedTarget = PathPortabilityHelper.ExpandPath(profile.SourceSaveFolderPath);
        if (PathPortabilityHelper.IsDangerousRestoreTarget(expandedTarget, _envPaths, out var dangerReason))
        {
            MessageBox.Show(this, dangerReason, "Unsafe Save Folder Path", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var picker = new KioskPathPickerWindow(
            CustomPickerMode.SelectZipFile,
            $"Select Backup .zip to Restore for {profile.DisplayName} (Kiosk-Safe Browser)",
            _envPaths.Downloads,
            _envPaths,
            _preferredBackupsDir)
        {
            Owner = this
        };

        if (picker.ShowDialog() != true || string.IsNullOrWhiteSpace(picker.SelectedPath))
        {
            return;
        }

        await ExecuteRestoreFromZipAsync(picker.SelectedPath);
    }

    private async Task ExecuteRestoreFromZipAsync(string zipFile)
    {
        if (_isBusy)
        {
            return;
        }

        if (!SaveCurrentProfileEdits(logConfirmation: false))
        {
            return;
        }

        var profile = GetSelectedProfile();
        if (profile is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(zipFile) || !File.Exists(zipFile))
        {
            MessageBox.Show(this, $"Backup archive was not found:\n{zipFile}", "Archive Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var expandedTarget = PathPortabilityHelper.ExpandPath(profile.SourceSaveFolderPath);
        if (PathPortabilityHelper.IsDangerousRestoreTarget(expandedTarget, _envPaths, out var dangerReason))
        {
            MessageBox.Show(this, dangerReason, "Unsafe Save Folder Path", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Restore '{Path.GetFileName(zipFile)}' into:\n{expandedTarget}\n\nSafe Clean Replace will snapshot any existing files in that folder to Backups\\ before clearing stale autosaves and extracting.",
            "Confirm One-Click Restore",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        await _coordinator.OperationLock.WaitAsync();
        SetBusyState(true);
        SetProgressVisible(true, 10);
        try
        {
            var profileSnapshot = profile.Clone();
            AppendLog($"Restoring '{Path.GetFileName(zipFile)}' into '{expandedTarget}'...");

            var restoreResult = await Task.Run(() => RestoreService.RestoreCleanReplace(
                zipFile,
                profileSnapshot,
                _preferredBackupsDir,
                _fallbackBackupsDir,
                _envPaths,
                DateTime.Now));

            SetProgressVisible(true, 100);

            var postFp = SaveFolderChangeDetector.ComputeFingerprint(restoreResult.TargetSaveFolderPath);
            if (!string.IsNullOrEmpty(postFp.FingerprintHex))
            {
                _coordinator.RecordCompletedBackupFingerprint(profileSnapshot.Id, postFp.FingerprintHex);
            }

            UpdateResolvedPathPreview();
            RefreshSaveStats();

            var snapshotNote = restoreResult.PreRestoreSnapshotZipPath is null
                ? "Target folder was new/empty (no rollback snapshot needed)."
                : $"Previous save files backed up to:\n{restoreResult.PreRestoreSnapshotZipPath}";

            AppendLog($"Restored {restoreResult.RestoredFileCount} file(s) to '{restoreResult.TargetSaveFolderPath}'.");
            MessageBox.Show(
                this,
                $"Successfully restored {restoreResult.RestoredFileCount} file(s) for '{profileSnapshot.DisplayName}'!\n\nDestination:\n{restoreResult.TargetSaveFolderPath}\n\n{snapshotNote}",
                "Restore Complete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppendLog($"Restore error: {ex.Message}");
            MessageBox.Show(this, $"Restore failed (existing saves were kept safe):\n{ex.Message}", "Restore Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusyState(false);
            _coordinator.OperationLock.Release();
        }
    }

    private void SetProgressVisible(bool visible, int value)
    {
        // Progress ring (spin) replaces the frozen bar during backup/restore;
        // the determinate bar keeps receiving values but stays hidden.
        BackupProgressRing.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ProgressBackup.Visibility = Visibility.Collapsed;
        ProgressBackup.Value = value;
        LblProgressPercent.Text = value > 0 ? $"{value}%" : "Working...";
    }

    // ── Busy state / animations ───────────────────────────────────────────

    private void SetBusyState(bool busy)
    {
        _isBusy = busy;
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
        BtnBackupNow.IsEnabled = !busy;
        BtnRestoreNow.IsEnabled = !busy;
        BtnExportConfig.IsEnabled = !busy;
        BtnImportConfig.IsEnabled = !busy;
        BtnPasteSyncCode.IsEnabled = !busy;
        BtnSyncConfigNow.IsEnabled = !busy;
        BtnSetCover.IsEnabled = !busy;
        UpdateAutoBackupControlStates();
    }

    private void StartPulseDot()
    {
        var pulse = Resources["AutoBackupPulseStoryboard"] as Storyboard
            ?? CreatePulseStoryboard();
        AutoBackupPulseDot.BeginAnimation(OpacityProperty, null);
        pulse.Begin(AutoBackupPulseDot, HandoffBehavior.SnapshotAndReplace, true);
        AutoBackupPill.Visibility = Visibility.Visible;
    }

    private void StopPulseDot()
    {
        AutoBackupPulseDot.BeginAnimation(OpacityProperty, null);
        AutoBackupPulseDot.Opacity = 1;
        AutoBackupPill.Visibility = Visibility.Collapsed;
    }

    private Storyboard CreatePulseStoryboard()
    {
        var animation = new DoubleAnimation
        {
            From = 1.0,
            To = 0.3,
            Duration = TimeSpan.FromMilliseconds(1100),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        var storyboard = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        storyboard.Children.Add(animation);
        Storyboard.SetTargetProperty(animation, new PropertyPath(OpacityProperty));
        Resources["AutoBackupPulseStoryboard"] = storyboard;
        return storyboard;
    }

    private void TabsMain_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        AnimateSelectedTabContent();
        MoveTabUnderline(animate: true);
    }

    /// <summary>
    /// Sliding tab underline: ONE shared element repositions under the selected
    /// header (200 ms ease-out) — no per-item indicator flicker.
    /// </summary>
    private void MoveTabUnderline(bool animate)
    {
        if (TabsMain.SelectedItem is not TabItem item)
        {
            return;
        }

        try
        {
            var rect = item.TransformToAncestor(TabsMain)
                .TransformBounds(new Rect(0, 0, item.ActualWidth, item.ActualHeight));
            var targetX = rect.X + 6;
            var targetWidth = Math.Max(40, rect.Width - 12);
            Canvas.SetTop(TabUnderline, rect.Bottom - 2.5);

            if (!animate || !IsLoaded)
            {
                Canvas.SetLeft(TabUnderline, targetX);
                TabUnderline.Width = targetWidth;
                return;
            }

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            TabUnderline.BeginAnimation(
                Canvas.LeftProperty,
                new DoubleAnimation(Canvas.GetLeft(TabUnderline), targetX, TimeSpan.FromMilliseconds(200))
                {
                    EasingFunction = ease
                });
            TabUnderline.BeginAnimation(
                WidthProperty,
                new DoubleAnimation(TabUnderline.Width, targetWidth, TimeSpan.FromMilliseconds(200))
                {
                    EasingFunction = ease
                });
        }
        catch
        {
            // Cosmetic only — never break tab switching over underline geometry.
        }
    }

    private void OverviewScroll_SizeChanged(object sender, SizeChangedEventArgs e)
        => SyncOverviewLogHeight();

    /// <summary>
    /// The terminal log absorbs whatever vertical height the viewport has once the
    /// radio/checkbox rows are laid out (min 200px; scrolls when the window is small).
    /// </summary>
    private void SyncOverviewLogHeight()
    {
        if (OverviewScroll is null || LogOverviewCard is null || IsLoaded == false)
        {
            return;
        }

        try
        {
            var viewport = OverviewScroll.ViewportHeight;
            if (viewport < 120)
            {
                return; // tiny window — log keeps its minimum and the tab scrolls
            }

            var used = RbHybridMode.ActualHeight + RbDirectApiMode.ActualHeight + ChkAutoBackup.ActualHeight
                + LogOverviewCard.Margin.Top;
            var target = Math.Max(200, viewport - used - 14);
            LogOverviewCard.Height = target;
        }
        catch
        {
            // Cosmetic sizing only — never break layout.
        }
    }

    private void AnimateSelectedTabContent()
    {
        if (TabsMain.SelectedContent is not FrameworkElement content)
        {
            return;
        }

        if (TryFindResource("ViewFadeInStoryboard") is Storyboard transition)
        {
            transition.Clone().Begin(content, HandoffBehavior.SnapshotAndReplace, true);
        }
        else
        {
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            content.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void AnimateSelectedGameTransition()
        => AnimateSelectedTabContent();

    // ── Persistence & logging ─────────────────────────────────────────────

    private void PersistStoreQuietly()
    {
        try
        {
            _activeConfigPath = ProfileStoreService.Save(_store, _baseDir, _envPaths.Desktop);
        }
        catch (Exception ex)
        {
            AppendLog($"Config save warning: {ex.Message}");
        }
    }

    private void AppendLog(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => AppendLog(message));
            return;
        }

        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 0) };
        paragraph.Inlines.Add(new Run($"[{DateTime.Now:HH:mm:ss}] ")
        {
            Foreground = (Brush)FindResource("TextTertiaryBrush")
        });
        paragraph.Inlines.Add(new Run(message + Environment.NewLine)
        {
            Foreground = InferLogColor(message)
        });

        ActivityLog.Document.Blocks.Add(paragraph);
        ActivityLog.ScrollToEnd();
    }

    private Brush InferLogColor(string message)
    {
        var lower = message.ToLowerInvariant();
        if (lower.Contains("failed") || lower.Contains("error") || lower.Contains("not found") || lower.Contains("invalid"))
        {
            return (Brush)FindResource("DangerBrush");
        }

        if (lower.Contains("warning") || lower.Contains("skipped") || lower.Contains("not started") || lower.Contains("could not"))
        {
            return (Brush)FindResource("WarningBrush");
        }

        if (lower.Contains("complete") || lower.Contains("created") || lower.Contains("uploaded") ||
            lower.Contains("restored") || lower.Contains("synced") || lower.Contains("saved") ||
            lower.Contains("imported") || lower.Contains("detected") || lower.Contains("enabled"))
        {
            return (Brush)FindResource("SuccessBrush");
        }

        if (lower.Contains("creating") || lower.Contains("uploading") || lower.Contains("restoring") ||
            lower.Contains("verifying") || lower.Contains("syncing") || lower.Contains("check"))
        {
            return (Brush)FindResource("InfoBrush");
        }

        return (Brush)FindResource("TextSecondaryBrush");
    }
}

/// <summary>View model for a game-library card.</summary>
public sealed class GameCardViewModel : INotifyPropertyChanged
{
    private string _title = string.Empty;
    private string _status = string.Empty;
    private string _badgeText = string.Empty;
    private Brush _badgeBrush = Brushes.Gray;
    private ImageSource? _cover;
    private bool _isSelected;

    public string Id { get; init; } = string.Empty;
    public string Title { get => _title; init => _title = value; }
    public string Status { get => _status; init => _status = value; }
    public string BadgeText { get => _badgeText; init => _badgeText = value; }
    public Brush BadgeBrush { get => _badgeBrush; init => _badgeBrush = value; }
    public ImageSource? Cover { get => _cover; init => _cover = value; }

    /// <summary>Big single letter shown on the two-tone placeholder when no cover exists.</summary>
    public string Initial => string.IsNullOrEmpty(Title) ? "?" : char.ToUpperInvariant(Title[0]).ToString();

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
