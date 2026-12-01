using System.Drawing;
using GameSaveManager.App.Services;
using GameSaveManager.App.Theme;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App.Forms;

public sealed class MainForm : Form
{
    private static readonly int[] AllowedAutoBackupMinutes = [5, 10, 15, 30];

    private readonly EnvironmentPaths _envPaths;
    private readonly string _baseDir;
    private readonly string _preferredBackupsDir;
    private readonly string _fallbackBackupsDir;
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromMinutes(10) };
    private readonly AutoBackupCoordinator _coordinator = new();
    private readonly System.Windows.Forms.Timer _autoBackupTimer = new();
    private readonly System.Windows.Forms.Timer _progressTimer = new();
    private readonly ToolTip _toolTip = new();

    private ProfileStoreData _store = new();
    private string _activeConfigPath = string.Empty;
    private string _selectedProfileId = string.Empty;
    private GoogleDriveClient? _driveClient;
    private bool _suppressUiEvents;
    private bool _isBusy;
    private AccentThemeDefinition _currentTheme = AccentThemeService.DefaultTheme;
    private Color _currentAccent = DarkPalette.ParseHex("#76B900");
    private readonly UiModeSwitcher _uiModeSwitcher = new();
    private string _currentUiModeId = UiModeService.GamingToolId;
    private Control? _currentRoot;
    private readonly List<Control> _retiredRoots = [];

    // Header / Config controls
    private readonly Label _lblConfigStatus = new();
    private readonly Label _lblSyncStatus = new();
    private readonly Label _lblCredentialsBadge = new();
    private readonly RoundedButton _btnExportConfig = new();
    private readonly RoundedButton _btnImportConfig = new();
    private readonly RoundedButton _btnCopySyncCode = new();
    private readonly RoundedButton _btnPasteSyncCode = new();
    private readonly RoundedButton _btnSyncConfigNow = new();
    private readonly TextBox _txtAppConfigDriveUrl = new();
    private readonly Button _btnOpenAppConfigDrive = new();
    private readonly ComboBox _cmbAccentTheme = new();

    // Left game library cards
    private readonly Panel _profileCardsHost = new();
    private readonly RoundedButton _btnNewProfile = new();
    private readonly RoundedButton _btnDuplicateProfile = new();
    private readonly RoundedButton _btnDeleteProfile = new();

    // Right profile editor controls
    private readonly PictureBox _picCoverPreview = new();
    private readonly Button _btnSetCover = new();
    private readonly Button _btnClearCover = new();
    private readonly TextBox _txtDisplayName = new();
    private readonly TextBox _txtSaveFolderPath = new();
    private readonly Label _lblResolvedSavePath = new();
    private readonly Button _btnBrowseSaveFolder = new();
    private readonly Button _btnUsePortableVar = new();
    private readonly Button _btnOpenSaveFolder = new();
    private readonly TextBox _txtDriveUrl = new();
    private readonly Button _btnOpenDriveUrl = new();
    private readonly RoundedButton _btnSaveProfile = new();
    private readonly Label _lblSaveStats = new();
    private readonly AccentProgressBar _progressBackup = new();

    // Backup / Restore / Auto-Backup controls
    private readonly DarkRadioButton _rbHybridMode = new();
    private readonly DarkRadioButton _rbDirectApiMode = new();
    private readonly Button _btnRefreshCredentials = new();
    private readonly DarkCheckBox _chkAutoBackup = new();
    private readonly ComboBox _cmbAutoBackupMinutes = new();
    private readonly Label _lblAutoBackupHint = new();
    private readonly RoundedButton _btnBackupNow = new();
    private readonly RoundedButton _btnRestoreNow = new();

    // Workspace layout containers tracked for responsive scroll sizing
    private readonly Panel _rightWorkspaceScrollPanel = new();
    private readonly TableLayoutPanel _rightStack = new();
    private Panel _editorCard = null!;
    private Panel _actionsCard = null!;
    private TableLayoutPanel _actionsLayout = null!;
    private TableLayoutPanel _bigButtonsGrid = null!;
    private bool _inScrollSync;

    // Activity Log (color-coded terminal style)
    private readonly RichTextBox _txtActivityLog = new();

    public MainForm()
    {
        _envPaths = EnvironmentPaths.FromCurrentEnvironment();
        _baseDir = AppContext.BaseDirectory;
        _preferredBackupsDir = Path.Combine(_baseDir, "Backups");
        _fallbackBackupsDir = Path.Combine(_envPaths.Desktop, "Backups");

        InitializeLayout();
        WireEvents();
        LoadInitialConfiguration();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _autoBackupTimer.Stop();
            _autoBackupTimer.Dispose();
            _progressTimer.Stop();
            _progressTimer.Dispose();
            _toolTip.Dispose();
            _httpClient.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBarHelper.ApplyDarkTitleBar(this);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        DarkTitleBarHelper.ApplyDarkTitleBar(this);
        SyncRightWorkspaceScrollLayout();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDpiScaledBounds();
        SyncRightWorkspaceScrollLayout();
    }

    private void InitializeLayout()
    {
        SuspendLayout();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AllowDrop = true;
        Text = "GameSaveManager — Portable Cloud Save Backup & Restore";
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            // Icon is cosmetic — never break startup
        }

        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(800, 540);
        Size = new Size(980, 640);
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = DarkPalette.Base;
        ForeColor = DarkPalette.TextPrimary;

        CreateControls();
        RebuildLayoutForMode(UiModeService.GamingToolId);

        ResumeLayout(performLayout: true);
        SyncRightWorkspaceScrollLayout();
    }

    private void CreateControls()
    {
        _lblConfigStatus.AutoSize = true;
        _lblConfigStatus.AutoEllipsis = true;
        _lblConfigStatus.Dock = DockStyle.Fill;
        _lblConfigStatus.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold);
        _lblConfigStatus.ForeColor = DarkPalette.TextPrimary;
        _lblConfigStatus.Text = "Config: discovering profiles.json...";

        _lblSyncStatus.AutoSize = true;
        _lblSyncStatus.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        _lblSyncStatus.Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);
        _lblSyncStatus.ForeColor = DarkPalette.TextMuted;
        _lblSyncStatus.Text = "Drive sync: off";
        _lblSyncStatus.Margin = new Padding(8, 2, 8, 0);

        _lblCredentialsBadge.AutoSize = true;
        _lblCredentialsBadge.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        _lblCredentialsBadge.Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);

        ConfigureSecondaryButton(_btnExportConfig, "Export Config (Show in Explorer)");
        ConfigureSecondaryButton(_btnImportConfig, "Import Config...");
        ConfigureSecondaryButton(_btnCopySyncCode, "Copy Sync Code");
        ConfigureSecondaryButton(_btnPasteSyncCode, "Paste Sync Code");
        ConfigureAccentButton(_btnSyncConfigNow, "Sync Config Now");
        _toolTip.SetToolTip(_btnSyncConfigNow, "Upload/update profiles.json in place on Google Drive (PATCH if it exists, POST to create). Runs automatically on Save Profile Changes and Export Config while Direct API is active.");

        StyleTextBox(_txtAppConfigDriveUrl);
        _txtAppConfigDriveUrl.Dock = DockStyle.Fill;
        _txtAppConfigDriveUrl.Margin = new Padding(0, 1, 6, 1);
        _txtAppConfigDriveUrl.PlaceholderText = "https://drive.google.com/drive/folders/...";
        _toolTip.SetToolTip(_txtAppConfigDriveUrl, "Google Drive folder where profiles.json is auto-synced. Stored inside profiles.json itself.");
        ConfigureSecondaryButton(_btnOpenAppConfigDrive, "Open");
        _btnOpenAppConfigDrive.Margin = Padding.Empty;

        _cmbAccentTheme.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbAccentTheme.Width = 180;
        _cmbAccentTheme.Margin = new Padding(0, 1, 6, 1);
        _cmbAccentTheme.BackColor = DarkPalette.InputBackground;
        _cmbAccentTheme.ForeColor = DarkPalette.TextPrimary;
        foreach (var theme in AccentThemeService.AllThemes)
        {
            _cmbAccentTheme.Items.Add(theme.DisplayName);
        }

        _profileCardsHost.Dock = DockStyle.Fill;
        _profileCardsHost.AutoScroll = true;
        _profileCardsHost.BackColor = DarkPalette.Elevated;
        _profileCardsHost.Padding = new Padding(2);
        _toolTip.SetToolTip(_profileCardsHost, "Select a game card. Drag & drop a .png/.jpg onto a card (or the window) to set its cover art.");

        ConfigureSecondaryButton(_btnNewProfile, "+ New");
        _btnNewProfile.AutoSizeMode = AutoSizeMode.GrowOnly;
        _btnNewProfile.Dock = DockStyle.Fill;
        _btnNewProfile.Margin = new Padding(0, 0, 3, 0);
        ConfigureSecondaryButton(_btnDuplicateProfile, "Copy");
        _btnDuplicateProfile.AutoSizeMode = AutoSizeMode.GrowOnly;
        _btnDuplicateProfile.Dock = DockStyle.Fill;
        _btnDuplicateProfile.Margin = new Padding(2, 0, 2, 0);
        ConfigureSecondaryButton(_btnDeleteProfile, "Delete");
        _btnDeleteProfile.AutoSizeMode = AutoSizeMode.GrowOnly;
        _btnDeleteProfile.Dock = DockStyle.Fill;
        _btnDeleteProfile.Margin = new Padding(3, 0, 0, 0);

        _picCoverPreview.Size = new Size(56, 56);
        _picCoverPreview.SizeMode = PictureBoxSizeMode.Zoom;
        _picCoverPreview.BackColor = DarkPalette.Base;
        _picCoverPreview.Margin = new Padding(0, 0, 8, 0);
        _picCoverPreview.AllowDrop = true;
        _toolTip.SetToolTip(_picCoverPreview, "Cover art preview. Click Set Cover... to pick a .png/.jpg, or drag & drop an image here.");
        ConfigureSecondaryButton(_btnSetCover, "Set Cover...");
        _btnSetCover.Margin = new Padding(0, 16, 5, 0);
        ConfigureSecondaryButton(_btnClearCover, "Clear");
        _btnClearCover.Margin = new Padding(0, 16, 0, 0);
        _toolTip.SetToolTip(_btnSetCover, "Pick a .png/.jpg cover image via the kiosk-safe browser (or drag & drop an image onto the game card).");

        StyleTextBox(_txtDisplayName);
        _txtDisplayName.Dock = DockStyle.Fill;
        _txtDisplayName.Margin = new Padding(0, 0, 0, 2);
        _txtDisplayName.PlaceholderText = "Spider-Man Remastered";

        _txtSaveFolderPath.AllowDrop = true;
        StyleTextBox(_txtSaveFolderPath);
        _txtSaveFolderPath.Dock = DockStyle.Fill;
        _txtSaveFolderPath.Margin = new Padding(0, 1, 6, 1);
        _txtSaveFolderPath.PlaceholderText = @"%USERPROFILE%\Documents\Marvel's Spider-Man Remastered\76561197960287930";
        _toolTip.SetToolTip(_txtSaveFolderPath, "Type, browse, or drag-and-drop a game save folder directly onto this box.");
        ConfigureSecondaryButton(_btnBrowseSaveFolder, "Browse Folder...");
        _btnBrowseSaveFolder.Margin = Padding.Empty;

        _lblResolvedSavePath.AutoSize = false;
        _lblResolvedSavePath.AutoEllipsis = true;
        _lblResolvedSavePath.Dock = DockStyle.Fill;
        _lblResolvedSavePath.TextAlign = ContentAlignment.MiddleLeft;
        _lblResolvedSavePath.Font = new Font("Segoe UI", 8F, FontStyle.Regular);
        _lblResolvedSavePath.ForeColor = DarkPalette.TextMuted;
        _lblResolvedSavePath.Margin = new Padding(0, 0, 6, 0);

        ConfigureSecondaryButton(_btnUsePortableVar, "Use %USERPROFILE%");
        ConfigureSecondaryButton(_btnOpenSaveFolder, "Open Folder");
        _btnOpenSaveFolder.Margin = Padding.Empty;

        _lblSaveStats.AutoSize = true;
        _lblSaveStats.Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);
        _lblSaveStats.ForeColor = DarkPalette.TextSecondary;
        _lblSaveStats.Margin = new Padding(0, 2, 0, 2);
        _lblSaveStats.Text = "Save folder stats loading...";

        _progressBackup.Dock = DockStyle.Fill;
        _progressBackup.Margin = new Padding(0, 0, 0, 4);
        _progressBackup.Visible = false;

        StyleTextBox(_txtDriveUrl);
        _txtDriveUrl.Dock = DockStyle.Fill;
        _txtDriveUrl.Margin = new Padding(0, 1, 6, 1);
        _txtDriveUrl.PlaceholderText = "https://drive.google.com/drive/folders/...";

        ConfigureSecondaryButton(_btnOpenDriveUrl, "Open Drive");
        ConfigureAccentButton(_btnSaveProfile, "Save Profile Changes");
        _btnSaveProfile.Margin = Padding.Empty;
        _toolTip.SetToolTip(_btnSaveProfile, "Saves this profile to profiles.json and, while Direct Google Drive API is active, auto-syncs profiles.json to Drive in place.");

        _rbHybridMode.AutoSize = true;
        _rbHybridMode.Margin = new Padding(3, 1, 3, 1);
        _rbHybridMode.Text = "Zero-Setup Hybrid Mode (Open Drive in Browser + Highlight .zip in Explorer)";
        _rbHybridMode.Checked = true;

        _rbDirectApiMode.AutoSize = true;
        _rbDirectApiMode.Text = "Direct Google Drive API Upload (OAuth credentials.json)";
        _rbDirectApiMode.Margin = new Padding(3, 3, 8, 2);
        ConfigureSecondaryButton(_btnRefreshCredentials, "Re-check credentials.json");

        _chkAutoBackup.AutoSize = true;
        _chkAutoBackup.Text = "Auto-Backup while window stays open every";
        _chkAutoBackup.Margin = new Padding(3, 4, 4, 2);

        _cmbAutoBackupMinutes.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbAutoBackupMinutes.Width = 78;
        _cmbAutoBackupMinutes.Margin = new Padding(0, 1, 6, 2);
        _cmbAutoBackupMinutes.BackColor = DarkPalette.InputBackground;
        _cmbAutoBackupMinutes.ForeColor = DarkPalette.TextPrimary;
        foreach (var mins in AllowedAutoBackupMinutes)
        {
            _cmbAutoBackupMinutes.Items.Add($"{mins} min");
        }
        _cmbAutoBackupMinutes.SelectedIndex = 1; // 10 min default

        _lblAutoBackupHint.AutoSize = true;
        _lblAutoBackupHint.ForeColor = DarkPalette.TextMuted;
        _lblAutoBackupHint.Font = new Font("Segoe UI", 8.25F, FontStyle.Regular);
        _lblAutoBackupHint.Margin = new Padding(2, 5, 0, 2);
        _lblAutoBackupHint.Text = "(Silently replaces rolling AutoBackup_<Game>.zip)";

        ConfigurePrimaryHeroButton(_btnBackupNow, "ONE-CLICK BACKUP (.ZIP + DRIVE)");
        _btnBackupNow.Margin = new Padding(0, 0, 5, 0);
        ConfigurePrimaryHeroButton(_btnRestoreNow, "ONE-CLICK RESTORE (PICK OR DROP .ZIP)");
        _btnRestoreNow.AllowDrop = true;
        _btnRestoreNow.Margin = new Padding(5, 0, 0, 0);
        _toolTip.SetToolTip(_btnRestoreNow, "Click to pick a .zip archive via the kiosk-safe picker, or drag-and-drop a .zip file directly onto this button.");

        _txtActivityLog.Dock = DockStyle.Fill;
        _txtActivityLog.Multiline = true;
        _txtActivityLog.ReadOnly = true;
        _txtActivityLog.ScrollBars = RichTextBoxScrollBars.Vertical;
        _txtActivityLog.BackColor = DarkPalette.LogBackground;
        _txtActivityLog.ForeColor = DarkPalette.TextPrimary;
        _txtActivityLog.BorderStyle = BorderStyle.None;
        _txtActivityLog.Font = new Font("Cascadia Mono", 9F, FontStyle.Regular);
        _txtActivityLog.WordWrap = false;
    }

    private void RebuildLayoutForMode(string modeId)
    {
        _currentUiModeId = UiModeService.NormalizeModeId(modeId);
        SuspendLayout();

        var oldRoot = _currentRoot;
        _currentRoot = UiModeService.IsGamingTool(_currentUiModeId)
            ? BuildGamingLayout()
            : BuildAgentLayout();

        // Never dispose the old root here — not now, not deferred. Mode-unique field
        // controls (e.g. _rightWorkspaceScrollPanel exists only in the Gaming root)
        // remain inside the retired tree, and disposing them would throw
        // ObjectDisposedException when the mode switches back and they are
        // re-attached. Retire the detached tree instead: it stays hidden, its shared
        // children were already re-parented into the new root during the Build* pass,
        // and the bounded retire list lets GC reclaim the oldest dormant trees.
        if (oldRoot is not null)
        {
            Controls.Remove(oldRoot);
            _retiredRoots.Add(oldRoot);
            while (_retiredRoots.Count > 3)
            {
                _retiredRoots.RemoveAt(0);
            }
        }

        Controls.Add(_currentRoot);
        _uiModeSwitcher.SetMode(_currentUiModeId);
        ApplyDpiScaledBounds();
        ResumeLayout(performLayout: true);
        SyncRightWorkspaceScrollLayout();
    }

    private void SwitchUiMode(string modeId)
    {
        var normalized = UiModeService.NormalizeModeId(modeId);
        if (string.Equals(_currentUiModeId, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentUiModeId = normalized;
        _store.UiModeId = normalized;
        PersistStoreQuietly();
        RebuildLayoutForMode(normalized);
        AppendLog($"UI mode switched to '{UiModeService.Resolve(normalized).DisplayName}' (saved in profiles.json).");
    }

    // ── Mode 1: Gaming Tool (bold immersive utility) ──────────────────────
    private Control BuildGamingLayout()
    {
        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8)
        };
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 76F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 24F));

        rootLayout.Controls.Add(BuildGamingHeader(), 0, 0);

        var centerGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 6, 0, 6)
        };
        centerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        centerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70F));
        centerGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        centerGrid.Controls.Add(BuildLibraryCard(), 0, 0);
        centerGrid.Controls.Add(BuildGamingWorkspace(), 1, 0);
        rootLayout.Controls.Add(centerGrid, 0, 1);
        rootLayout.Controls.Add(BuildLogCard(), 0, 2);
        return rootLayout;
    }

    private Control BuildGamingHeader()
    {
        var topCard = CreateCardPanel();
        var topLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 5,
            AutoSize = true
        };
        topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var i = 0; i < 5; i++)
        {
            topLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var wordmarkPanel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0),
            BackColor = DarkPalette.Elevated
        };
        var wordmark = new Label
        {
            Text = "GAMESAVEMANAGER",
            Font = new Font("Segoe UI Semibold", 16F, FontStyle.Bold),
            ForeColor = DarkPalette.TextPrimary,
            AutoSize = true,
            Margin = new Padding(0)
        };
        var subtitle = new Label
        {
            Text = "Portable Cloud Save Backup & Restore",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            ForeColor = DarkPalette.TextMuted,
            AutoSize = true,
            Margin = new Padding(0, 3, 0, 0)
        };
        var accentBar = new Panel
        {
            Height = 3,
            Width = 180,
            Margin = new Padding(1, 6, 0, 0),
            BackColor = _currentAccent
        };
        // FlowLayoutPanel stacks these vertically: heights are content-driven, so the
        // title/subtitle/accent bar can never overlap regardless of DPI or font size.
        wordmarkPanel.Controls.Add(wordmark);
        wordmarkPanel.Controls.Add(subtitle);
        wordmarkPanel.Controls.Add(accentBar);

        var statusLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 0)
        };
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusLayout.Controls.Add(_lblConfigStatus, 0, 0);
        statusLayout.Controls.Add(_lblSyncStatus, 1, 0);
        statusLayout.Controls.Add(_lblCredentialsBadge, 2, 0);

        var configButtonsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 4, 0, 0)
        };
        configButtonsFlow.Controls.AddRange([_btnExportConfig, _btnImportConfig, _btnCopySyncCode, _btnPasteSyncCode, _btnSyncConfigNow]);

        var lblAppConfigUrl = new Label
        {
            Text = "App Config Drive Folder URL (auto-syncs profiles.json):",
            AutoSize = true,
            ForeColor = DarkPalette.TextSecondary,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Margin = new Padding(0, 4, 0, 1)
        };

        var appConfigRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1
        };
        appConfigRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        appConfigRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        appConfigRow.Controls.Add(_txtAppConfigDriveUrl, 0, 0);
        appConfigRow.Controls.Add(_btnOpenAppConfigDrive, 1, 0);

        var themeRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 2, 0, 0)
        };
        var lblTheme = new Label
        {
            Text = "Accent Theme:",
            AutoSize = true,
            ForeColor = DarkPalette.TextSecondary,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Margin = new Padding(0, 5, 4, 0)
        };
        var lblThemeHint = new Label
        {
            Text = "(saved in profiles.json)",
            AutoSize = true,
            ForeColor = DarkPalette.TextMuted,
            Font = new Font("Segoe UI", 8F, FontStyle.Regular),
            Margin = new Padding(0, 6, 0, 0)
        };
        themeRow.Controls.AddRange([lblTheme, _cmbAccentTheme, lblThemeHint]);

        topLayout.Controls.Add(wordmarkPanel, 0, 0);
        topLayout.Controls.Add(_uiModeSwitcher, 1, 0);
        topLayout.Controls.Add(statusLayout, 0, 1);
        topLayout.SetColumnSpan(statusLayout, 2);
        topLayout.Controls.Add(configButtonsFlow, 0, 2);
        topLayout.SetColumnSpan(configButtonsFlow, 2);
        topLayout.Controls.Add(lblAppConfigUrl, 0, 3);
        topLayout.SetColumnSpan(lblAppConfigUrl, 2);
        topLayout.Controls.Add(appConfigRow, 0, 4);
        topLayout.SetColumnSpan(appConfigRow, 2);

        var themeFooter = new Panel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            Height = 30,
            BackColor = DarkPalette.Elevated
        };
        themeFooter.Controls.Add(themeRow);
        themeRow.Dock = DockStyle.Fill;
        // AutoSize + Dock=Bottom lets the footer grow to the theme row's real height
        // (combo boxes get taller at high DPI), so the row can never clip.
        topCard.Controls.Add(topLayout);
        topCard.Controls.Add(themeFooter);
        return topCard;
    }

    private Control BuildGamingWorkspace()
    {
        _rightWorkspaceScrollPanel.Dock = DockStyle.Fill;
        _rightWorkspaceScrollPanel.AutoScroll = true;
        _rightWorkspaceScrollPanel.Margin = Padding.Empty;
        _rightWorkspaceScrollPanel.BackColor = DarkPalette.Base;

        _rightStack.Location = Point.Empty;
        _rightStack.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        _rightStack.ColumnCount = 1;
        _rightStack.RowCount = 2;
        _rightStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _rightStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _editorCard = CreateCardPanel();
        _editorCard.Margin = new Padding(0, 0, 0, 6);
        var editorHeader = new Label
        {
            Text = "Selected Game Profile",
            Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
            ForeColor = DarkPalette.TextPrimary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };
        var editorContent = CreateEditorContent();
        editorContent.Controls.Add(editorHeader);
        _editorCard.Controls.Add(editorContent);

        _actionsCard = CreateCardPanel();
        _actionsCard.Margin = Padding.Empty;
        _actionsLayout = CreateActionsContent();
        _actionsCard.Controls.Add(_actionsLayout);

        _rightStack.Controls.Clear();
        _rightStack.Controls.Add(_editorCard, 0, 0);
        _rightStack.Controls.Add(_actionsCard, 0, 1);
        _rightWorkspaceScrollPanel.Controls.Clear();
        _rightWorkspaceScrollPanel.Controls.Add(_rightStack);
        return _rightWorkspaceScrollPanel;
    }

    // ── Mode 2: Agent's Choice (calm command deck, tabbed disclosure) ─────
    private Control BuildAgentLayout()
    {
        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8)
        };
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 76F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 24F));

        rootLayout.Controls.Add(BuildAgentToolbar(), 0, 0);

        var centerGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 6, 0, 6)
        };
        centerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28F));
        centerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72F));
        centerGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        centerGrid.Controls.Add(BuildLibraryCard(), 0, 0);
        centerGrid.Controls.Add(BuildAgentTabs(), 1, 0);
        rootLayout.Controls.Add(centerGrid, 0, 1);
        rootLayout.Controls.Add(BuildLogCard(), 0, 2);
        return rootLayout;
    }

    private Control BuildAgentToolbar()
    {
        var toolbar = CreateCardPanel();
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            AutoSize = true
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var titlePanel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0),
            BackColor = DarkPalette.Elevated
        };
        var title = new Label
        {
            Text = "GameSaveManager",
            Font = new Font("Segoe UI Semibold", 12F, FontStyle.Bold),
            ForeColor = DarkPalette.TextPrimary,
            AutoSize = true,
            Margin = new Padding(0)
        };
        var subtitle = new Label
        {
            Text = "Command deck — pick a game, manage its profile, back up & restore.",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            ForeColor = DarkPalette.TextMuted,
            AutoSize = true,
            Margin = new Padding(0, 3, 0, 0)
        };
        // FlowLayoutPanel stacks title above subtitle with content-driven heights —
        // they can never collide, even when fonts scale up with the system DPI.
        titlePanel.Controls.Add(title);
        titlePanel.Controls.Add(subtitle);

        var statusLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 0)
        };
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        statusLayout.Controls.Add(_lblConfigStatus, 0, 0);
        statusLayout.Controls.Add(_lblSyncStatus, 1, 0);
        statusLayout.Controls.Add(_lblCredentialsBadge, 2, 0);
        statusLayout.Controls.Add(_cmbAccentTheme, 3, 0);

        layout.Controls.Add(titlePanel, 0, 0);
        layout.Controls.Add(_uiModeSwitcher, 1, 0);
        layout.Controls.Add(statusLayout, 0, 1);
        layout.SetColumnSpan(statusLayout, 2);
        toolbar.Controls.Add(layout);
        return toolbar;
    }

    private Control BuildAgentTabs()
    {
        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            DrawMode = TabDrawMode.OwnerDrawFixed,
            ItemSize = new Size(150, 34),
            BackColor = DarkPalette.Base
        };

        var profilePage = new TabPage("Profile") { BackColor = DarkPalette.Elevated, Padding = new Padding(8) };
        var profileScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = DarkPalette.Elevated };
        profileScroll.Controls.Add(CreateEditorContent());
        profilePage.Controls.Add(profileScroll);

        var backupPage = new TabPage("Backup & Restore") { BackColor = DarkPalette.Elevated, Padding = new Padding(8) };
        var backupScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = DarkPalette.Elevated };
        backupScroll.Controls.Add(CreateActionsContent());
        backupPage.Controls.Add(backupScroll);

        var configPage = new TabPage("Config & Sync") { BackColor = DarkPalette.Elevated, Padding = new Padding(8) };
        var configScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = DarkPalette.Elevated };
        configScroll.Controls.Add(CreateConfigContent());
        configPage.Controls.Add(configScroll);

        tabs.TabPages.AddRange([profilePage, backupPage, configPage]);
        tabs.DrawItem += (_, e) =>
        {
            var selected = e.Index == tabs.SelectedIndex;
            var bg = selected ? DarkPalette.ElevatedHover : DarkPalette.Base;
            using var brush = new SolidBrush(bg);
            e.Graphics.FillRectangle(brush, e.Bounds);
            if (selected)
            {
                using var accentBrush = new SolidBrush(_currentAccent);
                e.Graphics.FillRectangle(accentBrush, e.Bounds.X, e.Bounds.Bottom - 3, e.Bounds.Width, 3);
            }

            var textColor = selected ? DarkPalette.TextPrimary : DarkPalette.TextMuted;
            TextRenderer.DrawText(
                e.Graphics,
                tabs.TabPages[e.Index].Text,
                new Font("Segoe UI Semibold", 9F, FontStyle.Bold),
                e.Bounds,
                textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };

        return tabs;
    }

    private Control BuildLibraryCard()
    {
        var leftCard = CreateCardPanel();
        leftCard.MinimumSize = new Size(210, 0);
        leftCard.Margin = new Padding(0, 0, 8, 0);

        var leftLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        leftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblProfilesHeader = new Label
        {
            Text = "Game Library",
            Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
            ForeColor = DarkPalette.TextPrimary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        var leftBtnGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 6, 0, 0)
        };
        leftBtnGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
        leftBtnGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
        leftBtnGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
        leftBtnGrid.Controls.Add(_btnNewProfile, 0, 0);
        leftBtnGrid.Controls.Add(_btnDuplicateProfile, 1, 0);
        leftBtnGrid.Controls.Add(_btnDeleteProfile, 2, 0);

        leftLayout.Controls.Add(lblProfilesHeader, 0, 0);
        leftLayout.Controls.Add(_profileCardsHost, 0, 1);
        leftLayout.Controls.Add(leftBtnGrid, 0, 2);
        leftCard.Controls.Add(leftLayout);
        return leftCard;
    }

    private Control BuildLogCard()
    {
        var logCard = CreateCardPanel();
        logCard.Padding = new Padding(8, 6, 8, 6);
        logCard.MinimumSize = new Size(0, 68);
        logCard.Margin = Padding.Empty;
        logCard.Controls.Add(_txtActivityLog);
        return logCard;
    }

    private TableLayoutPanel CreateEditorContent()
    {
        var editorLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 10,
            AutoSize = true
        };
        editorLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var coverRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 2, 0, 2)
        };
        coverRow.Controls.AddRange([_picCoverPreview, _btnSetCover, _btnClearCover]);

        var lblName = CreateFieldLabel("Game Display Name:");
        var lblSavePath = CreateFieldLabel(@"Source Save Folder Path (%USERPROFILE%, %APPDATA%, %LOCALAPPDATA% — or drag folder here):");
        var saveInputRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 1)
        };
        saveInputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        saveInputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        saveInputRow.Controls.Add(_txtSaveFolderPath, 0, 0);
        saveInputRow.Controls.Add(_btnBrowseSaveFolder, 1, 0);

        var saveMetaAndHelpersRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 1, 0, 2)
        };
        saveMetaAndHelpersRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        saveMetaAndHelpersRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var pathButtonsFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = Padding.Empty
        };
        pathButtonsFlow.Controls.AddRange([_btnUsePortableVar, _btnOpenSaveFolder]);
        saveMetaAndHelpersRow.Controls.Add(_lblResolvedSavePath, 0, 0);
        saveMetaAndHelpersRow.Controls.Add(pathButtonsFlow, 1, 0);

        var lblDriveUrl = CreateFieldLabel("Target Google Drive Folder URL:");
        var driveInputRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1
        };
        driveInputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        driveInputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var driveFooterPanel = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = Padding.Empty
        };
        driveFooterPanel.Controls.AddRange([_btnOpenDriveUrl, _btnSaveProfile]);
        driveInputRow.Controls.Add(_txtDriveUrl, 0, 0);
        driveInputRow.Controls.Add(driveFooterPanel, 1, 0);

        editorLayout.Controls.Add(coverRow, 0, 0);
        editorLayout.Controls.Add(lblName, 0, 1);
        editorLayout.Controls.Add(_txtDisplayName, 0, 2);
        editorLayout.Controls.Add(lblSavePath, 0, 3);
        editorLayout.Controls.Add(saveInputRow, 0, 4);
        editorLayout.Controls.Add(saveMetaAndHelpersRow, 0, 5);
        editorLayout.Controls.Add(_lblSaveStats, 0, 6);
        editorLayout.Controls.Add(_progressBackup, 0, 7);
        editorLayout.Controls.Add(lblDriveUrl, 0, 8);
        editorLayout.Controls.Add(driveInputRow, 0, 9);
        return editorLayout;
    }

    private TableLayoutPanel CreateActionsContent()
    {
        var actionsLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5
        };
        actionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        actionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        actionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        actionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        actionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        actionsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var lblActionsHeader = new Label
        {
            Text = "Backup, Auto-Backup Timer, & Safe Restore",
            Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
            ForeColor = DarkPalette.TextPrimary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };

        // Full-width flow rows: AutoSize WITHOUT GrowAndShrink so the panel takes the
        // whole cell width and reports a correct wrapped height — with GrowAndShrink
        // the unconstrained preferred size collapsed these rows into overlapping
        // garbled text at narrow widths.
        var directApiRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 1, 0, 2)
        };
        directApiRow.Controls.AddRange([_rbDirectApiMode, _btnRefreshCredentials]);

        var autoBackupRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 1, 0, 4)
        };
        autoBackupRow.Controls.AddRange([_chkAutoBackup, _cmbAutoBackupMinutes, _lblAutoBackupHint]);

        _bigButtonsGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 2, 0, 0)
        };
        _bigButtonsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        _bigButtonsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        _bigButtonsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        _bigButtonsGrid.Controls.Add(_btnBackupNow, 0, 0);
        _bigButtonsGrid.Controls.Add(_btnRestoreNow, 1, 0);

        actionsLayout.Controls.Add(lblActionsHeader, 0, 0);
        actionsLayout.Controls.Add(_rbHybridMode, 0, 1);
        actionsLayout.Controls.Add(directApiRow, 0, 2);
        actionsLayout.Controls.Add(autoBackupRow, 0, 3);
        actionsLayout.Controls.Add(_bigButtonsGrid, 0, 4);
        return actionsLayout;
    }

    private TableLayoutPanel CreateConfigContent()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            AutoSize = true
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var lblHeader = new Label
        {
            Text = "Config & Drive Sync",
            Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
            ForeColor = DarkPalette.TextPrimary,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };

        var lblAppConfigUrl = new Label
        {
            Text = "App Config Drive Folder URL (auto-syncs profiles.json):",
            AutoSize = true,
            ForeColor = DarkPalette.TextSecondary,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Margin = new Padding(0, 4, 0, 1)
        };

        var appConfigRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1
        };
        appConfigRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        appConfigRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        appConfigRow.Controls.Add(_txtAppConfigDriveUrl, 0, 0);
        appConfigRow.Controls.Add(_btnOpenAppConfigDrive, 1, 0);

        var buttonsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 6, 0, 0)
        };
        buttonsFlow.Controls.AddRange([_btnExportConfig, _btnImportConfig, _btnCopySyncCode, _btnPasteSyncCode, _btnSyncConfigNow]);

        var lblNote = new Label
        {
            Text = "While Direct Google Drive API is active, Save Profile Changes and Export Config auto-sync profiles.json in place (PATCH/POST).",
            AutoSize = true,
            ForeColor = DarkPalette.TextMuted,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Margin = new Padding(0, 6, 0, 0)
        };

        layout.Controls.Add(lblHeader, 0, 0);
        layout.Controls.Add(lblAppConfigUrl, 0, 1);
        layout.Controls.Add(appConfigRow, 0, 2);
        layout.Controls.Add(buttonsFlow, 0, 3);
        layout.Controls.Add(lblNote, 0, 4);
        return layout;
    }


    private void ApplyDpiScaledBounds()
    {
        var minHeroHeight = LogicalToDeviceUnits(56);
        var maxHeroHeight = LogicalToDeviceUnits(78);
        _btnBackupNow.MinimumSize = new Size(LogicalToDeviceUnits(140), minHeroHeight);
        _btnBackupNow.MaximumSize = new Size(0, maxHeroHeight);
        _btnRestoreNow.MinimumSize = new Size(LogicalToDeviceUnits(140), minHeroHeight);
        _btnRestoreNow.MaximumSize = new Size(0, maxHeroHeight);
    }

    private void SyncRightWorkspaceScrollLayout()
    {
        if (_inScrollSync || IsDisposed || _rightWorkspaceScrollPanel.IsDisposed || _editorCard is null || _actionsCard is null ||
            _editorCard.Parent is null || _actionsCard.Parent is null)
        {
            return;
        }

        _inScrollSync = true;
        try
        {
            var availWidth = Math.Max(260, _rightWorkspaceScrollPanel.ClientSize.Width);
            var availHeight = Math.Max(180, _rightWorkspaceScrollPanel.ClientSize.Height);

            var editorMinHeight = _editorCard.GetPreferredSize(new Size(availWidth, 0)).Height + _editorCard.Margin.Vertical;

            var actionsHeaderRowsHeight = _actionsCard.Padding.Vertical + _bigButtonsGrid.Margin.Vertical;
            for (var r = 0; r < 4; r++)
            {
                var rowCtrl = _actionsLayout.GetControlFromPosition(0, r);
                if (rowCtrl is not null)
                {
                    actionsHeaderRowsHeight += rowCtrl.GetPreferredSize(new Size(availWidth - _actionsCard.Padding.Horizontal, 0)).Height + rowCtrl.Margin.Vertical;
                }
            }

            var actionsMinHeight = actionsHeaderRowsHeight + LogicalToDeviceUnits(58);
            var requiredMinHeight = editorMinHeight + actionsMinHeight;
            var targetHeight = Math.Max(availHeight, requiredMinHeight);

            if (_rightStack.Width != availWidth || _rightStack.Height != targetHeight)
            {
                _rightStack.Size = new Size(availWidth, targetHeight);
            }

            // Second pass in case toggling VerticalScroll.Visible changed ClientSize.Width
            var postScrollWidth = Math.Max(260, _rightWorkspaceScrollPanel.ClientSize.Width);
            if (_rightStack.Width != postScrollWidth)
            {
                _rightStack.Width = postScrollWidth;
            }
        }
        finally
        {
            _inScrollSync = false;
        }
    }

    private void WireEvents()
    {
        _rightWorkspaceScrollPanel.ClientSizeChanged += (_, _) => SyncRightWorkspaceScrollLayout();
        _rightWorkspaceScrollPanel.Layout += (_, _) => SyncRightWorkspaceScrollLayout();
        _profileCardsHost.Resize += (_, _) => LayoutProfileCards();

        DragEnter += (_, e) => HandleSurfaceDragEnter(e, DropTargetSurface.MainWindow);
        DragDrop += async (_, e) => await HandleSurfaceDragDropAsync(e, DropTargetSurface.MainWindow);

        _txtSaveFolderPath.DragEnter += (_, e) => HandleSurfaceDragEnter(e, DropTargetSurface.SaveFolderPathBox);
        _txtSaveFolderPath.DragDrop += async (_, e) => await HandleSurfaceDragDropAsync(e, DropTargetSurface.SaveFolderPathBox);

        _btnRestoreNow.DragEnter += (_, e) => HandleSurfaceDragEnter(e, DropTargetSurface.RestoreButton);
        _btnRestoreNow.DragDrop += async (_, e) => await HandleSurfaceDragDropAsync(e, DropTargetSurface.RestoreButton);

        _picCoverPreview.DragEnter += (_, e) => HandleSurfaceDragEnter(e, DropTargetSurface.GameCard);
        _picCoverPreview.DragDrop += async (_, e) => await HandleSurfaceDragDropAsync(e, DropTargetSurface.GameCard);

        _txtSaveFolderPath.TextChanged += (_, _) =>
        {
            UpdateResolvedPathPreview();
            RefreshSaveStats();
        };

        _btnNewProfile.Click += (_, _) => CreateNewProfile();
        _btnDuplicateProfile.Click += (_, _) => DuplicateSelectedProfile();
        _btnDeleteProfile.Click += (_, _) => DeleteSelectedProfile();
        _btnSaveProfile.Click += async (_, _) => await SaveAndSyncAsync();
        _btnSyncConfigNow.Click += async (_, _) => await SyncConfigToDriveAsync("manual Sync Config Now");

        _btnBrowseSaveFolder.Click += (_, _) => BrowseForSaveFolder();
        _btnUsePortableVar.Click += (_, _) => ConvertSavePathToPortableVar();
        _btnOpenSaveFolder.Click += (_, _) => OpenCurrentSaveFolder();
        _btnOpenDriveUrl.Click += (_, _) => OpenCurrentDriveUrl();
        _btnOpenAppConfigDrive.Click += (_, _) => OpenAppConfigDriveUrl();
        _btnSetCover.Click += (_, _) => BrowseForCoverImage();
        _btnClearCover.Click += (_, _) => ClearCoverImage();

        _txtAppConfigDriveUrl.TextChanged += (_, _) =>
        {
            if (_suppressUiEvents)
            {
                return;
            }

            _store.AppConfigDriveFolderUrl = _txtAppConfigDriveUrl.Text.Trim();
            PersistStoreQuietly();
        };

        _cmbAccentTheme.SelectedIndexChanged += (_, _) => OnAccentThemeChanged();

        _btnExportConfig.Click += async (_, _) => await ExportConfigAndHighlightAsync();
        _btnImportConfig.Click += (_, _) => ImportConfigFromDialog();
        _btnCopySyncCode.Click += (_, _) => CopySyncCodeToClipboard();
        _btnPasteSyncCode.Click += (_, _) => PasteSyncCodeDialog();

        _btnRefreshCredentials.Click += (_, _) => RefreshCredentialsAvailability(logResult: true);
        _rbHybridMode.CheckedChanged += (_, _) => OnUploadModeChanged();
        _rbDirectApiMode.CheckedChanged += (_, _) => OnUploadModeChanged();

        _chkAutoBackup.CheckedChanged += async (_, _) => await OnAutoBackupCheckedChangedAsync();
        _cmbAutoBackupMinutes.SelectedIndexChanged += (_, _) => OnAutoBackupIntervalChanged();
        _autoBackupTimer.Tick += async (_, _) => await OnAutoBackupTimerTickAsync();

        _btnBackupNow.Click += async (_, _) => await RunOneClickBackupAsync();
        _btnRestoreNow.Click += async (_, _) => await RunOneClickRestoreAsync();

        _uiModeSwitcher.ModeChanged += (_, modeId) => SwitchUiMode(modeId);

        _progressTimer.Interval = 120;
        _progressTimer.Tick += (_, _) =>
        {
            if (_progressBackup.Value < 85)
            {
                _progressBackup.Value = Math.Min(85, _progressBackup.Value + 3);
            }
        };
    }

    private void LoadInitialConfiguration()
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

        _lblConfigStatus.Text = $"Config: {loadResult.SourceDescription}";
        AppendLog($"Startup complete. {loadResult.SourceDescription}");
        if (!string.IsNullOrWhiteSpace(loadResult.WarningMessage))
        {
            AppendLog($"Warning: {loadResult.WarningMessage}");
        }

        RefreshCredentialsAvailability(logResult: false);
        BindStoreToControls();
        ApplyAccentTheme(_store.AccentThemeId, persist: false);
        RebuildLayoutForMode(_store.UiModeId);
        UpdateSyncStatusIndicator();
    }

    private void RefreshCredentialsAvailability(bool logResult)
    {
        var hasCreds = GoogleOAuthCredentials.HasCredentialsFile(_baseDir, out var credsPath);
        if (hasCreds)
        {
            var configDir = Path.GetDirectoryName(_activeConfigPath) ?? _baseDir;
            var tokenPath = Path.Combine(configDir, "drive_token.json");
            _driveClient ??= new GoogleDriveClient(
                _httpClient,
                credsPath,
                tokenPath,
                url =>
                {
                    var launchResult = WindowsShellLauncher.TryOpenUrlInDefaultBrowser(url);
                    if (!launchResult.Launched)
                    {
                        AppendLog(launchResult.UserStatusMessage);
                    }
                    return Task.CompletedTask;
                });

            _lblCredentialsBadge.Text = "Direct Drive API: credentials.json detected";
            _lblCredentialsBadge.ForeColor = DarkPalette.Success;
            _rbDirectApiMode.Enabled = true;

            if (logResult)
            {
                AppendLog($"Detected OAuth credentials at '{credsPath}'. Direct Google Drive API mode is available.");
            }
        }
        else
        {
            _driveClient = null;
            _lblCredentialsBadge.Text = "Zero-Setup Hybrid Mode (no credentials.json)";
            _lblCredentialsBadge.ForeColor = DarkPalette.TextMuted;
            _rbDirectApiMode.Enabled = false;
            if (_rbDirectApiMode.Checked)
            {
                _rbHybridMode.Checked = true;
            }

            if (_chkAutoBackup.Checked)
            {
                _suppressUiEvents = true;
                _chkAutoBackup.Checked = false;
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

            _txtAppConfigDriveUrl.Text = _store.AppConfigDriveFolderUrl;
            _uiModeSwitcher.SetMode(_store.UiModeId);

            var themeIndex = Array.FindIndex(
                AccentThemeService.AllThemes.ToArray(),
                t => string.Equals(t.Id, _store.AccentThemeId, StringComparison.OrdinalIgnoreCase));
            _cmbAccentTheme.SelectedIndex = themeIndex >= 0 ? themeIndex : 0;

            var hasCreds = _driveClient is not null;
            if (hasCreds && _store.PreferDirectDriveUpload)
            {
                _rbDirectApiMode.Checked = true;
            }
            else
            {
                _rbHybridMode.Checked = true;
            }

            var idx = Array.IndexOf(AllowedAutoBackupMinutes, _store.AutoBackupIntervalMinutes);
            _cmbAutoBackupMinutes.SelectedIndex = idx >= 0 ? idx : 1;

            var enableTimer = _store.AutoBackupEnabled && _rbDirectApiMode.Checked && hasCreds;
            _chkAutoBackup.Checked = enableTimer;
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

    private void PopulateEditorFromProfile(GameProfile profile)
    {
        _txtDisplayName.Text = profile.DisplayName;
        _txtSaveFolderPath.Text = profile.SourceSaveFolderPath;
        _txtDriveUrl.Text = profile.GoogleDriveFolderUrl;
        UpdateResolvedPathPreview();
        RefreshCoverPreview();
        RefreshSaveStats();
    }

    private void ClearEditor()
    {
        _txtDisplayName.Text = string.Empty;
        _txtSaveFolderPath.Text = string.Empty;
        _txtDriveUrl.Text = string.Empty;
        _lblResolvedSavePath.Text = string.Empty;
        _lblSaveStats.Text = "No game selected";
        _picCoverPreview.Image?.Dispose();
        _picCoverPreview.Image = null;
    }

    private void UpdateResolvedPathPreview()
    {
        var raw = _txtSaveFolderPath.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            _lblResolvedSavePath.Text = "Resolved path: (not set)";
            return;
        }

        var expanded = PathPortabilityHelper.ExpandPath(raw);
        var exists = Directory.Exists(expanded);
        var statusText = exists
            ? $"Resolved path (exists): {expanded}"
            : $"Resolved path (will be created on restore): {expanded}";
        _lblResolvedSavePath.Text = statusText;
        _toolTip.SetToolTip(_lblResolvedSavePath, expanded);
    }

    private void RefreshSaveStats()
    {
        var profile = GetSelectedProfile();
        if (profile is null)
        {
            _lblSaveStats.Text = "No game selected";
            return;
        }

        try
        {
            var expanded = PathPortabilityHelper.ExpandPath(_txtSaveFolderPath.Text);
            var stats = SaveFolderStatsService.ComputeStats(expanded);
            var lastBackup = ResolveLastBackupUtc(profile);
            _lblSaveStats.Text = SaveFolderStatsService.FormatStatsLine(stats, lastBackup);
        }
        catch
        {
            _lblSaveStats.Text = "Save folder stats unavailable";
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

        var name = _txtDisplayName.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            MessageBox.Show(this, "Please enter a Game Display Name.", "Missing Name", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        profile.DisplayName = name;
        profile.SourceSaveFolderPath = _txtSaveFolderPath.Text.Trim();
        profile.GoogleDriveFolderUrl = _txtDriveUrl.Text.Trim();
        _store.AppConfigDriveFolderUrl = _txtAppConfigDriveUrl.Text.Trim();

        RefreshProfileCards();
        PersistStoreQuietly();
        RefreshSaveStats();

        if (logConfirmation)
        {
            AppendLog($"Saved profile '{profile.DisplayName}' to '{_activeConfigPath}'.");
        }

        return true;
    }

    private void RefreshProfileCards()
    {
        _profileCardsHost.SuspendLayout();
        _profileCardsHost.Controls.Clear();

        foreach (var profile in _store.Profiles)
        {
            var card = new GameCardControl();
            card.Margin = new Padding(2, 0, 2, 6);
            var isSelected = string.Equals(profile.Id, _selectedProfileId, StringComparison.Ordinal);
            card.Bind(profile, _currentAccent, isSelected, ResolveLastBackupUtc(profile));
            card.CardClicked += (_, _) => SelectProfile(profile.Id);
            card.DragEnter += (_, e) => HandleSurfaceDragEnter(e, DropTargetSurface.GameCard);
            card.DragDrop += async (_, e) => await HandleSurfaceDragDropAsync(e, DropTargetSurface.GameCard);
            _profileCardsHost.Controls.Add(card);
        }

        _profileCardsHost.ResumeLayout(performLayout: true);
        LayoutProfileCards();
    }

    private void LayoutProfileCards()
    {
        var width = Math.Max(180, _profileCardsHost.ClientSize.Width - 10);
        foreach (GameCardControl card in _profileCardsHost.Controls.OfType<GameCardControl>())
        {
            card.Width = width;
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

        foreach (GameCardControl card in _profileCardsHost.Controls.OfType<GameCardControl>())
        {
            card.SetSelected(string.Equals(card.Profile.Id, profileId, StringComparison.Ordinal));
        }

        var profile = GetSelectedProfile();
        if (profile is not null)
        {
            PopulateEditorFromProfile(profile);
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
        _txtDisplayName.Focus();
        _txtDisplayName.SelectAll();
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
            MessageBox.Show(this, "At least one profile must remain in the list.", "Delete Profile", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var answer = MessageBox.Show(
            this,
            $"Remove profile '{selected.DisplayName}' from profiles.json? (No game save files will be deleted.)",
            "Confirm Remove Profile",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (answer != DialogResult.Yes)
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

    private void SaveCurrentProfileEditsQuietlyIfValid()
    {
        var profile = GetSelectedProfile();
        if (profile is null || string.IsNullOrWhiteSpace(_txtDisplayName.Text))
        {
            return;
        }

        profile.DisplayName = _txtDisplayName.Text.Trim();
        profile.SourceSaveFolderPath = _txtSaveFolderPath.Text.Trim();
        profile.GoogleDriveFolderUrl = _txtDriveUrl.Text.Trim();
        _store.AppConfigDriveFolderUrl = _txtAppConfigDriveUrl.Text.Trim();
    }

    private void HandleSurfaceDragEnter(DragEventArgs e, DropTargetSurface surface)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) != true)
        {
            e.Effect = DragDropEffects.None;
            return;
        }

        var droppedPaths = e.Data.GetData(DataFormats.FileDrop) as string[];
        var classification = DragDropPayloadClassifier.Classify(droppedPaths, surface, _isBusy);
        e.Effect = classification.Action != DragDropActionKind.None
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private async Task HandleSurfaceDragDropAsync(DragEventArgs e, DropTargetSurface surface)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) != true)
        {
            return;
        }

        var droppedPaths = e.Data.GetData(DataFormats.FileDrop) as string[];
        var classification = DragDropPayloadClassifier.Classify(droppedPaths, surface, _isBusy);

        switch (classification.Action)
        {
            case DragDropActionKind.SetSaveFolderPath:
                _txtSaveFolderPath.Text = classification.TargetFullPath;
                SaveCurrentProfileEditsQuietlyIfValid();
                PersistStoreQuietly();
                _lblConfigStatus.Text = $"Save Folder Set: {classification.TargetFullPath}";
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

    private void BrowseForSaveFolder()
    {
        using var dialog = new CustomPathPickerDialog(
            CustomPickerMode.SelectFolder,
            "Select Game Save Folder (Kiosk-Safe Browser)",
            _txtSaveFolderPath.Text,
            _envPaths,
            _preferredBackupsDir);

        if (dialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            _txtSaveFolderPath.Text = PathPortabilityHelper.ConvertToPortableUserProfilePath(dialog.SelectedPath, _envPaths.UserProfile);
            SaveCurrentProfileEditsQuietlyIfValid();
            PersistStoreQuietly();
            AppendLog($"Selected save folder via kiosk-safe browser: '{_txtSaveFolderPath.Text}'.");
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

        using var dialog = new CustomPathPickerDialog(
            CustomPickerMode.SelectImageFile,
            $"Select Cover Image for {profile.DisplayName} (Kiosk-Safe Browser)",
            initial,
            _envPaths,
            _preferredBackupsDir);

        if (dialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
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
        var old = _picCoverPreview.Image;
        if (profile is null)
        {
            _picCoverPreview.Image = null;
            old?.Dispose();
            return;
        }

        var thumbnail = CoverImageHelper.LoadThumbnail(profile.CoverImagePath, 56, 56);
        _picCoverPreview.Image = thumbnail ?? CoverImageHelper.CreateMonogramBitmap(profile.DisplayName, _currentAccent, 56);
        old?.Dispose();
        _toolTip.SetToolTip(_picCoverPreview, string.IsNullOrWhiteSpace(profile.CoverImagePath)
            ? "Monogram fallback (no cover art set). Click Set Cover... or drag & drop a .png/.jpg."
            : $"Cover art: {profile.CoverImagePath}");
    }

    private void ConvertSavePathToPortableVar()
    {
        var converted = PathPortabilityHelper.ConvertToPortableUserProfilePath(_txtSaveFolderPath.Text, _envPaths.UserProfile);
        _txtSaveFolderPath.Text = converted;
        SaveCurrentProfileEditsQuietlyIfValid();
        PersistStoreQuietly();
        AppendLog($"Converted save folder path to portable form: {converted}");
    }

    private void OpenCurrentSaveFolder()
    {
        var expanded = PathPortabilityHelper.ExpandPath(_txtSaveFolderPath.Text);
        var handoff = WindowsShellLauncher.TryOpenFolderInExplorer(expanded);
        if (!handoff.Launched && !string.IsNullOrEmpty(handoff.FullTargetPath))
        {
            _lblConfigStatus.Text = $"Save Folder: {handoff.FullTargetPath}";
        }

        AppendLog(handoff.UserStatusMessage);
    }

    private void OpenCurrentDriveUrl()
    {
        var handoff = WindowsShellLauncher.TryOpenUrlInDefaultBrowser(_txtDriveUrl.Text);
        if (!handoff.Launched && !string.IsNullOrEmpty(handoff.FullTargetPath))
        {
            _lblConfigStatus.Text = $"Drive URL: {handoff.FullTargetPath}";
        }

        AppendLog(handoff.UserStatusMessage);
    }

    private void OpenAppConfigDriveUrl()
    {
        var handoff = WindowsShellLauncher.TryOpenUrlInDefaultBrowser(_txtAppConfigDriveUrl.Text);
        if (!handoff.Launched && !string.IsNullOrEmpty(handoff.FullTargetPath))
        {
            _lblConfigStatus.Text = $"App Config Drive URL: {handoff.FullTargetPath}";
        }

        AppendLog(handoff.UserStatusMessage);
    }

    private async Task ExportConfigAndHighlightAsync()
    {
        try
        {
            SaveCurrentProfileEditsQuietlyIfValid();
            var savedPath = ProfileStoreService.Save(_store, _baseDir, _envPaths.Desktop);
            _activeConfigPath = savedPath;
            _lblConfigStatus.Text = $"Config: Exported ({savedPath})";
            AppendLog($"Exported profiles.json to '{savedPath}'.");

            // Auto-sync to Drive in place while Direct API is active (PATCH existing / POST new)
            await SyncConfigToDriveAsync("Export Config");

            var handoff = WindowsShellLauncher.TryHighlightFileInExplorer(savedPath);
            if (handoff.Launched)
            {
                AppendLog($"Highlighted exported profiles.json in Explorer for Google Drive upload.");
            }
            else
            {
                AppendLog(handoff.UserStatusMessage);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not export profiles.json:\n{ex.Message}", "Export Config Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task SyncConfigToDriveAsync(string reason)
    {
        if (_driveClient is null || !_rbDirectApiMode.Checked)
        {
            _lblSyncStatus.Text = "Drive sync: off (Hybrid mode)";
            _lblSyncStatus.ForeColor = DarkPalette.TextMuted;
            AppendLog($"Config Drive sync skipped ({reason}): Direct Google Drive API is not active. Local profiles.json was still saved.");
            return;
        }

        _lblSyncStatus.Text = "Config syncing to Drive...";
        _lblSyncStatus.ForeColor = DarkPalette.Info;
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
                _lblSyncStatus.Text = $"Config synced to Drive • {DateTime.Now:HH:mm}";
                _lblSyncStatus.ForeColor = DarkPalette.Success;
            }
            else if (result.Outcome == ConfigSyncOutcome.SkippedInvalidFolderUrl)
            {
                _lblSyncStatus.Text = "Drive sync: invalid config folder URL";
                _lblSyncStatus.ForeColor = DarkPalette.Warning;
            }
            else
            {
                _lblSyncStatus.Text = "Drive sync failed (see log)";
                _lblSyncStatus.ForeColor = DarkPalette.Danger;
            }
        }
        catch (Exception ex)
        {
            _lblSyncStatus.Text = "Drive sync failed (see log)";
            _lblSyncStatus.ForeColor = DarkPalette.Danger;
            AppendLog($"Config Drive sync error: {ex.Message}");
        }
    }

    private void UpdateSyncStatusIndicator()
    {
        if (_driveClient is null || !_rbDirectApiMode.Checked)
        {
            _lblSyncStatus.Text = "Drive sync: off (Hybrid mode)";
            _lblSyncStatus.ForeColor = DarkPalette.TextMuted;
            return;
        }

        if (_store.LastConfigSyncUtc is not null)
        {
            _lblSyncStatus.Text = $"Config synced to Drive • {_store.LastConfigSyncUtc.Value.ToLocalTime():HH:mm}";
            _lblSyncStatus.ForeColor = DarkPalette.Success;
        }
        else
        {
            _lblSyncStatus.Text = "Drive sync: ready (not synced yet)";
            _lblSyncStatus.ForeColor = DarkPalette.Info;
        }
    }

    private void OnAccentThemeChanged()
    {
        if (_suppressUiEvents)
        {
            return;
        }

        var index = _cmbAccentTheme.SelectedIndex;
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
        _currentAccent = DarkPalette.ParseHex(_currentTheme.PrimaryHex);

        _btnBackupNow.ApplyAccent(_currentAccent);
        _btnRestoreNow.ApplyAccent(_currentAccent);
        _btnSaveProfile.ApplyAccent(_currentAccent);
        _btnSyncConfigNow.ApplyAccent(_currentAccent);
        _progressBackup.AccentColor = _currentAccent;
        _uiModeSwitcher.ApplyAccent(_currentAccent);
        _rbHybridMode.AccentColor = _currentAccent;
        _rbDirectApiMode.AccentColor = _currentAccent;
        _chkAutoBackup.AccentColor = _currentAccent;

        _suppressUiEvents = true;
        try
        {
            var index = Array.FindIndex(
                AccentThemeService.AllThemes.ToArray(),
                t => string.Equals(t.Id, _currentTheme.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                _cmbAccentTheme.SelectedIndex = index;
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

    private void ImportConfigFromDialog()
    {
        using var dialog = new CustomPathPickerDialog(
            CustomPickerMode.SelectJsonConfigFile,
            "Import profiles.json Configuration (Kiosk-Safe Browser)",
            _envPaths.Downloads,
            _envPaths,
            _preferredBackupsDir);

        if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            return;
        }

        ImportConfigFromFilePath(dialog.SelectedPath);
    }

    private void ImportConfigFromFilePath(string filePath)
    {
        try
        {
            var imported = ProfileStoreService.ImportFromFile(filePath);
            _store = imported;
            _activeConfigPath = ProfileStoreService.Save(_store, _baseDir, _envPaths.Desktop);
            _lblConfigStatus.Text = $"Config: Imported ({_activeConfigPath})";
            BindStoreToControls();
            ApplyAccentTheme(_store.AccentThemeId, persist: false);
            RebuildLayoutForMode(_store.UiModeId);
            UpdateSyncStatusIndicator();
            AppendLog($"Imported {_store.Profiles.Count} game profile(s) from '{filePath}'.");
        }
        catch (Exception ex)
        {
            AppendLog($"Config import failed for '{filePath}': {ex.Message}");
            MessageBox.Show(this, $"Failed to import configuration:\n{ex.Message}", "Import Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not copy Sync Code:\n{ex.Message}", "Copy Sync Code Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void PasteSyncCodeDialog()
    {
        var initialText = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : string.Empty;
        var input = PromptForSyncCode(initialText);
        if (string.IsNullOrWhiteSpace(input))
        {
            return;
        }

        try
        {
            var decoded = SyncCodeService.Decode(input);
            _store = decoded;
            _activeConfigPath = ProfileStoreService.Save(_store, _baseDir, _envPaths.Desktop);
            _lblConfigStatus.Text = $"Config: Restored from Sync Code ({_activeConfigPath})";
            BindStoreToControls();
            ApplyAccentTheme(_store.AccentThemeId, persist: false);
            RebuildLayoutForMode(_store.UiModeId);
            UpdateSyncStatusIndicator();
            AppendLog($"Restored {_store.Profiles.Count} game profile(s) from Base64 Sync Code.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Invalid Sync Code:\n{ex.Message}", "Paste Sync Code Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private string? PromptForSyncCode(string prefilledClipboardText)
    {
        using var dialog = new Form
        {
            AutoScaleDimensions = new SizeF(96F, 96F),
            AutoScaleMode = AutoScaleMode.Dpi,
            Text = "Paste Base64 Sync Code",
            Size = new Size(540, 250),
            MinimumSize = new Size(420, 210),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.SizableToolWindow,
            MaximizeBox = false,
            MinimizeBox = false,
            Font = Font,
            BackColor = DarkPalette.Base,
            ForeColor = DarkPalette.TextPrimary
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            RowCount = 3,
            ColumnCount = 1
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lbl = new Label
        {
            AutoSize = true,
            Text = "Paste your GameSaveManager Sync Code below (pre-filled from Clipboard if available):",
            Margin = new Padding(0, 0, 0, 6),
            ForeColor = DarkPalette.TextPrimary
        };

        var txt = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Text = prefilledClipboardText,
            BackColor = DarkPalette.InputBackground,
            ForeColor = DarkPalette.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };

        var btnRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = true,
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 0)
        };

        var btnCancel = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(88, 29),
            Padding = new Padding(10, 2, 10, 2),
            FlatStyle = FlatStyle.Flat,
            BackColor = DarkPalette.ElevatedHover,
            ForeColor = DarkPalette.TextPrimary
        };
        btnCancel.FlatAppearance.BorderColor = DarkPalette.Border;
        var btnLoad = new Button
        {
            Text = "Restore Profiles",
            DialogResult = DialogResult.OK,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(125, 29),
            Padding = new Padding(10, 2, 10, 2),
            FlatStyle = FlatStyle.Flat,
            BackColor = _currentAccent,
            ForeColor = Color.White
        };
        btnLoad.FlatAppearance.BorderSize = 0;
        btnRow.Controls.AddRange([btnCancel, btnLoad]);

        layout.Controls.Add(lbl, 0, 0);
        layout.Controls.Add(txt, 0, 1);
        layout.Controls.Add(btnRow, 0, 2);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = btnLoad;
        dialog.CancelButton = btnCancel;

        return dialog.ShowDialog(this) == DialogResult.OK ? txt.Text : null;
    }

    private void OnUploadModeChanged()
    {
        if (_suppressUiEvents)
        {
            return;
        }

        _store.PreferDirectDriveUpload = _rbDirectApiMode.Checked;
        if (!_rbDirectApiMode.Checked && _chkAutoBackup.Checked)
        {
            _suppressUiEvents = true;
            _chkAutoBackup.Checked = false;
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
        var directActive = _rbDirectApiMode.Checked && _driveClient is not null;
        _chkAutoBackup.Enabled = directActive && !_isBusy;
        _cmbAutoBackupMinutes.Enabled = directActive && !_isBusy;
        _lblAutoBackupHint.Text = directActive
            ? "(Silently updates rolling AutoBackup_<Game>.zip in Google Drive)"
            : "(Place credentials.json next to .exe & select Direct API to enable silent rolling Auto-Backup)";
    }

    private async Task OnAutoBackupCheckedChangedAsync()
    {
        if (_suppressUiEvents)
        {
            return;
        }

        if (!_chkAutoBackup.Checked)
        {
            _autoBackupTimer.Stop();
            _store.AutoBackupEnabled = false;
            PersistStoreQuietly();
            AppendLog("Auto-Backup Timer disabled.");
            return;
        }

        if (_driveClient is null || !_rbDirectApiMode.Checked)
        {
            _suppressUiEvents = true;
            _chkAutoBackup.Checked = false;
            _suppressUiEvents = false;
            return;
        }

        if (!SaveCurrentProfileEdits(logConfirmation: false))
        {
            _suppressUiEvents = true;
            _chkAutoBackup.Checked = false;
            _suppressUiEvents = false;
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
            AppendLog($"Auto-Backup Timer enabled (checking every {_store.AutoBackupIntervalMinutes} min while this window stays open).");
        }
        catch (Exception ex)
        {
            _suppressUiEvents = true;
            _chkAutoBackup.Checked = false;
            _suppressUiEvents = false;
            _store.AutoBackupEnabled = false;
            _autoBackupTimer.Stop();
            AppendLog($"Auto-Backup Timer not started — OAuth verification failed: {ex.Message}");
            MessageBox.Show(
                this,
                $"Could not authenticate with Google Drive:\n{ex.Message}",
                "Google Drive Auth Required",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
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

        var idx = _cmbAutoBackupMinutes.SelectedIndex;
        if (idx >= 0 && idx < AllowedAutoBackupMinutes.Length)
        {
            _store.AutoBackupIntervalMinutes = AllowedAutoBackupMinutes[idx];
            ConfigureTimerInterval();
            PersistStoreQuietly();
            if (_chkAutoBackup.Checked)
            {
                AppendLog($"Updated Auto-Backup Timer interval to every {_store.AutoBackupIntervalMinutes} minutes.");
            }
        }
    }

    private void ConfigureTimerInterval()
    {
        var mins = _store.AutoBackupIntervalMinutes > 0 ? _store.AutoBackupIntervalMinutes : 10;
        _autoBackupTimer.Interval = mins * 60 * 1000;
    }

    private async Task OnAutoBackupTimerTickAsync()
    {
        if (!_chkAutoBackup.Checked || _driveClient is null || !_rbDirectApiMode.Checked)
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
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        var allowEmpty = false;
        if (!Directory.EnumerateFiles(expandedSaveDir, "*", SearchOption.AllDirectories).Any())
        {
            var confirmEmpty = MessageBox.Show(
                this,
                $"The save folder exists but currently contains 0 files:\n{expandedSaveDir}\n\nCreate an empty backup archive anyway?",
                "Save Folder Is Empty",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirmEmpty != DialogResult.Yes)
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

            // Record last-backup metadata for cards + stats bar
            var stored = _store.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileSnapshot.Id, StringComparison.Ordinal));
            if (stored is not null)
            {
                stored.LastBackupUtc = DateTimeOffset.UtcNow;
                stored.LastBackupFileName = Path.GetFileName(backup.ZipFilePath);
                PersistStoreQuietly();
                RefreshProfileCards();
                RefreshSaveStats();
            }

            if (_rbDirectApiMode.Checked && _driveClient is not null)
            {
                try
                {
                    var folderId = GoogleDriveUrlParser.TryExtractFolderId(profileSnapshot.GoogleDriveFolderUrl);
                    AppendLog("Uploading backup directly to Google Drive via OAuth API...");
                    var progress = new Progress<long>(sent =>
                    {
                        var pct = backup.ZipSizeBytes > 0 ? (int)(sent * 100 / backup.ZipSizeBytes) : 100;
                        var scaled = 60 + (int)(Math.Clamp(pct, 0, 100) * 0.4);
                        _progressBackup.Value = scaled;
                        _btnBackupNow.Text = $"UPLOADING TO DRIVE... {Math.Clamp(pct, 0, 100)}%";
                    });

                    var uploaded = await _driveClient.UploadNewFileAsync(backup.ZipFilePath, folderId, progress);
                    SetProgressVisible(true, 100);
                    AppendLog($"Uploaded '{uploaded.FileName}' to Google Drive (File ID: {uploaded.FileId}).");
                    MessageBox.Show(
                        this,
                        $"Backup uploaded directly to Google Drive!\n\nArchive: {Path.GetFileName(backup.ZipFilePath)}\nFiles archived: {backup.FileCount}\nLocal copy: {backup.ZipFilePath}",
                        "Backup & Cloud Upload Complete",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }
                catch (Exception apiEx)
                {
                    AppendLog($"Direct Google Drive API upload failed ({apiEx.Message}). Offering Zero-Setup Hybrid fallback...");
                    var fallbackAnswer = MessageBox.Show(
                        this,
                        $"Local backup .zip succeeded, but Direct Google Drive API upload failed:\n{apiEx.Message}\n\nOpen Google Drive in your browser + highlight the .zip in Explorer for instant drag-and-drop instead?",
                        "Direct Upload Failed — Use Hybrid Handoff?",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning);

                    if (fallbackAnswer != DialogResult.Yes)
                    {
                        return;
                    }
                }
            }

            SetProgressVisible(true, 100);

            // Zero-Setup Hybrid Mode handoff: open Drive URL + highlight zip in Explorer (with safe fallback if Explorer is restricted)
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
                _lblConfigStatus.Text = $"Backup Ready: {backup.ZipFilePath}";
            }

            AppendLog(explorerHandoff.UserStatusMessage);
        }
        catch (Exception ex)
        {
            AppendLog($"Backup error: {ex.Message}");
            MessageBox.Show(this, $"Backup failed:\n{ex.Message}", "Backup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progressTimer.Stop();
            _btnBackupNow.Text = "ONE-CLICK BACKUP (.ZIP + DRIVE)";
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
            MessageBox.Show(this, dangerReason, "Unsafe Save Folder Path", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var picker = new CustomPathPickerDialog(
            CustomPickerMode.SelectZipFile,
            $"Select Backup .zip to Restore for {profile.DisplayName} (Kiosk-Safe Browser)",
            _envPaths.Downloads,
            _envPaths,
            _preferredBackupsDir);

        if (picker.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(picker.SelectedPath))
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
            MessageBox.Show(this, $"Backup archive was not found:\n{zipFile}", "Archive Not Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var expandedTarget = PathPortabilityHelper.ExpandPath(profile.SourceSaveFolderPath);
        if (PathPortabilityHelper.IsDangerousRestoreTarget(expandedTarget, _envPaths, out var dangerReason))
        {
            MessageBox.Show(this, dangerReason, "Unsafe Save Folder Path", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Restore '{Path.GetFileName(zipFile)}' into:\n{expandedTarget}\n\nSafe Clean Replace will snapshot any existing files in that folder to Backups\\ before clearing stale autosaves and extracting.",
            "Confirm One-Click Restore",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes)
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
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppendLog($"Restore error: {ex.Message}");
            MessageBox.Show(this, $"Restore failed (existing saves were kept safe):\n{ex.Message}", "Restore Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetBusyState(false);
            _coordinator.OperationLock.Release();
        }
    }

    private void SetProgressVisible(bool visible, int value)
    {
        _progressBackup.Visible = visible;
        _progressBackup.Value = value;
    }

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

    private void SetBusyState(bool busy)
    {
        _isBusy = busy;
        UseWaitCursor = busy;
        _btnBackupNow.Enabled = !busy;
        _btnRestoreNow.Enabled = !busy;
        _btnExportConfig.Enabled = !busy;
        _btnImportConfig.Enabled = !busy;
        _btnPasteSyncCode.Enabled = !busy;
        _btnSyncConfigNow.Enabled = !busy;
        _btnSetCover.Enabled = !busy;
        UpdateAutoBackupControlStates();
    }

    private void AppendLog(string message)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => AppendLog(message));
            return;
        }

        var line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        _txtActivityLog.SelectionStart = _txtActivityLog.TextLength;
        _txtActivityLog.SelectionLength = 0;
        _txtActivityLog.SelectionColor = InferLogColor(message);
        _txtActivityLog.AppendText(line);
        _txtActivityLog.SelectionColor = DarkPalette.TextPrimary;
        _txtActivityLog.ScrollToCaret();
    }

    private static Color InferLogColor(string message)
    {
        var lower = message.ToLowerInvariant();
        if (lower.Contains("failed") || lower.Contains("error") || lower.Contains("not found") || lower.Contains("invalid"))
        {
            return DarkPalette.Danger;
        }

        if (lower.Contains("warning") || lower.Contains("skipped") || lower.Contains("not started") || lower.Contains("could not"))
        {
            return DarkPalette.Warning;
        }

        if (lower.Contains("complete") || lower.Contains("created") || lower.Contains("uploaded") ||
            lower.Contains("restored") || lower.Contains("synced") || lower.Contains("saved") ||
            lower.Contains("imported") || lower.Contains("detected") || lower.Contains("enabled"))
        {
            return DarkPalette.Success;
        }

        if (lower.Contains("creating") || lower.Contains("uploading") || lower.Contains("restoring") ||
            lower.Contains("verifying") || lower.Contains("syncing") || lower.Contains("check"))
        {
            return DarkPalette.Info;
        }

        return DarkPalette.TextSecondary;
    }

    private static Panel CreateCardPanel()
    {
        var panel = new RoundedCardPanel
        {
            Padding = new Padding(10, 7, 10, 7),
            AutoSize = true,
            Dock = DockStyle.Fill
        };
        return panel;
    }

    private static Label CreateFieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = DarkPalette.TextSecondary,
        Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
        Margin = new Padding(0, 3, 0, 1)
    };

    private static void StyleTextBox(TextBox txt)
    {
        txt.BackColor = DarkPalette.InputBackground;
        txt.ForeColor = DarkPalette.TextPrimary;
        txt.BorderStyle = BorderStyle.FixedSingle;
        txt.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
    }

    private static void ConfigureSecondaryButton(Button btn, string text)
    {
        btn.Text = text;
        btn.AutoSize = true;
        btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        btn.MinimumSize = new Size(0, 27);
        btn.Padding = new Padding(8, 2, 8, 2);
        btn.FlatStyle = FlatStyle.Flat;
        btn.BackColor = DarkPalette.ElevatedHover;
        btn.ForeColor = DarkPalette.TextPrimary;
        btn.FlatAppearance.BorderColor = DarkPalette.Border;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = DarkPalette.Border;
        btn.FlatAppearance.MouseDownBackColor = DarkPalette.Base;
        btn.Font = new Font("Segoe UI", 8.75F, FontStyle.Regular);
        btn.Margin = new Padding(0, 0, 5, 2);
        btn.Cursor = Cursors.Hand;
    }

    private static void ConfigureAccentButton(RoundedButton btn, string text)
    {
        btn.Text = text;
        btn.AutoSize = true;
        btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        btn.MinimumSize = new Size(0, 27);
        btn.Padding = new Padding(10, 2, 10, 2);
        btn.Font = new Font("Segoe UI Semibold", 8.75F, FontStyle.Bold);
        btn.Margin = new Padding(0, 0, 5, 2);
        btn.CornerRadius = 8;
    }

    private static void ConfigurePrimaryHeroButton(RoundedButton btn, string text)
    {
        btn.Text = text;
        btn.Dock = DockStyle.Fill;
        btn.MinimumSize = new Size(140, 56);
        btn.MaximumSize = new Size(0, 78);
        btn.Padding = new Padding(6, 4, 6, 4);
        btn.Font = new Font("Segoe UI Semibold", 9.5F, FontStyle.Bold);
        btn.CornerRadius = 10;
    }
}
