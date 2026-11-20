using System.Drawing;
using GameSaveManager.App.Services;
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
    private readonly ToolTip _toolTip = new();

    private ProfileStoreData _store = new();
    private string _activeConfigPath = string.Empty;
    private GoogleDriveClient? _driveClient;
    private bool _suppressUiEvents;
    private bool _isBusy;

    // Header / Config controls
    private readonly Label _lblConfigStatus = new();
    private readonly Label _lblCredentialsBadge = new();
    private readonly Button _btnExportConfig = new();
    private readonly Button _btnImportConfig = new();
    private readonly Button _btnCopySyncCode = new();
    private readonly Button _btnPasteSyncCode = new();

    // Left profile list controls
    private readonly ListBox _lstProfiles = new();
    private readonly Button _btnNewProfile = new();
    private readonly Button _btnDuplicateProfile = new();
    private readonly Button _btnDeleteProfile = new();

    // Right profile editor controls
    private readonly TextBox _txtDisplayName = new();
    private readonly TextBox _txtSaveFolderPath = new();
    private readonly Label _lblResolvedSavePath = new();
    private readonly Button _btnBrowseSaveFolder = new();
    private readonly Button _btnUsePortableVar = new();
    private readonly Button _btnOpenSaveFolder = new();
    private readonly TextBox _txtDriveUrl = new();
    private readonly Button _btnOpenDriveUrl = new();
    private readonly Button _btnSaveProfile = new();

    // Backup / Restore / Auto-Backup controls
    private readonly RadioButton _rbHybridMode = new();
    private readonly RadioButton _rbDirectApiMode = new();
    private readonly Button _btnRefreshCredentials = new();
    private readonly CheckBox _chkAutoBackup = new();
    private readonly ComboBox _cmbAutoBackupMinutes = new();
    private readonly Label _lblAutoBackupHint = new();
    private readonly Button _btnBackupNow = new();
    private readonly Button _btnRestoreNow = new();

    // Workspace layout containers tracked for responsive scroll sizing
    private readonly Panel _rightWorkspaceScrollPanel = new();
    private readonly TableLayoutPanel _rightStack = new();
    private Panel _editorCard = null!;
    private Panel _actionsCard = null!;
    private TableLayoutPanel _actionsLayout = null!;
    private TableLayoutPanel _bigButtonsGrid = null!;
    private bool _inScrollSync;

    // Activity Log
    private readonly TextBox _txtActivityLog = new();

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
            _toolTip.Dispose();
            _httpClient.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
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
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(800, 540);
        Size = new Size(920, 600);
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = Color.FromArgb(246, 248, 251);

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(8)
        };
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 79F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 21F));

        // 1. Top Wipe-Proof Config Bar
        var topCard = CreateCardPanel();
        var topLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            AutoSize = true
        };
        topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        topLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _lblConfigStatus.AutoSize = true;
        _lblConfigStatus.AutoEllipsis = true;
        _lblConfigStatus.Dock = DockStyle.Fill;
        _lblConfigStatus.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold);
        _lblConfigStatus.ForeColor = Color.FromArgb(28, 41, 56);
        _lblConfigStatus.Text = "Config: discovering profiles.json...";

        _lblCredentialsBadge.AutoSize = true;
        _lblCredentialsBadge.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        _lblCredentialsBadge.Font = new Font("Segoe UI", 8.5F, FontStyle.Regular);

        var configButtonsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 4, 0, 0)
        };

        ConfigureSecondaryButton(_btnExportConfig, "Export Config (Show in Explorer)");
        ConfigureSecondaryButton(_btnImportConfig, "Import Config...");
        ConfigureSecondaryButton(_btnCopySyncCode, "Copy Sync Code");
        ConfigureSecondaryButton(_btnPasteSyncCode, "Paste Sync Code");

        configButtonsFlow.Controls.AddRange([_btnExportConfig, _btnImportConfig, _btnCopySyncCode, _btnPasteSyncCode]);

        topLayout.Controls.Add(_lblConfigStatus, 0, 0);
        topLayout.Controls.Add(_lblCredentialsBadge, 1, 0);
        topLayout.Controls.Add(configButtonsFlow, 0, 1);
        topLayout.SetColumnSpan(configButtonsFlow, 2);
        topCard.Controls.Add(topLayout);

        // 2. Center Proportional Split (Left: Profiles 27%, Right: AutoScroll Workspace 73%)
        var centerGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 6, 0, 6)
        };
        centerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 27F));
        centerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 73F));
        centerGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // Left Card: Profile List
        var leftCard = CreateCardPanel();
        leftCard.MinimumSize = new Size(190, 0);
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
            Text = "Game Profiles",
            Font = new Font("Segoe UI Semibold", 9.75F, FontStyle.Bold),
            ForeColor = Color.FromArgb(22, 32, 46),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4)
        };

        _lstProfiles.Dock = DockStyle.Fill;
        _lstProfiles.IntegralHeight = false;
        _lstProfiles.BorderStyle = BorderStyle.FixedSingle;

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

        leftBtnGrid.Controls.Add(_btnNewProfile, 0, 0);
        leftBtnGrid.Controls.Add(_btnDuplicateProfile, 1, 0);
        leftBtnGrid.Controls.Add(_btnDeleteProfile, 2, 0);

        leftLayout.Controls.Add(lblProfilesHeader, 0, 0);
        leftLayout.Controls.Add(_lstProfiles, 0, 1);
        leftLayout.Controls.Add(leftBtnGrid, 0, 2);
        leftCard.Controls.Add(leftLayout);

        // Right Column: Scrollable Host Panel + Proportional Stack
        _rightWorkspaceScrollPanel.Dock = DockStyle.Fill;
        _rightWorkspaceScrollPanel.AutoScroll = true;
        _rightWorkspaceScrollPanel.Margin = Padding.Empty;

        _rightStack.Location = Point.Empty;
        _rightStack.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        _rightStack.ColumnCount = 1;
        _rightStack.RowCount = 2;
        _rightStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _rightStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // Right Top Card: Compact Selected Game Profile
        _editorCard = CreateCardPanel();
        _editorCard.Margin = new Padding(0, 0, 0, 6);

        var editorLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 8,
            AutoSize = true
        };
        editorLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var lblEditorHeader = new Label
        {
            Text = "Selected Game Profile",
            Font = new Font("Segoe UI Semibold", 9.75F, FontStyle.Bold),
            ForeColor = Color.FromArgb(22, 32, 46),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };

        var lblName = CreateFieldLabel("Game Display Name:");
        _txtDisplayName.Dock = DockStyle.Fill;
        _txtDisplayName.Margin = new Padding(0, 0, 0, 2);
        _txtDisplayName.PlaceholderText = "Spider-Man Remastered";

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

        _txtSaveFolderPath.AllowDrop = true;
        _txtSaveFolderPath.Dock = DockStyle.Fill;
        _txtSaveFolderPath.Margin = new Padding(0, 1, 6, 1);
        _txtSaveFolderPath.PlaceholderText = @"%USERPROFILE%\Documents\Marvel's Spider-Man Remastered\76561197960287930";
        _toolTip.SetToolTip(_txtSaveFolderPath, "Type, browse, or drag-and-drop a game save folder directly onto this box.");
        ConfigureSecondaryButton(_btnBrowseSaveFolder, "Browse Folder...");
        _btnBrowseSaveFolder.Margin = Padding.Empty;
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

        _lblResolvedSavePath.AutoSize = false;
        _lblResolvedSavePath.AutoEllipsis = true;
        _lblResolvedSavePath.Dock = DockStyle.Fill;
        _lblResolvedSavePath.TextAlign = ContentAlignment.MiddleLeft;
        _lblResolvedSavePath.Font = new Font("Segoe UI", 8F, FontStyle.Regular);
        _lblResolvedSavePath.ForeColor = Color.FromArgb(95, 109, 126);
        _lblResolvedSavePath.Margin = new Padding(0, 0, 6, 0);

        var pathButtonsFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = Padding.Empty
        };
        ConfigureSecondaryButton(_btnUsePortableVar, "Use %USERPROFILE%");
        ConfigureSecondaryButton(_btnOpenSaveFolder, "Open Folder");
        _btnOpenSaveFolder.Margin = Padding.Empty;
        pathButtonsFlow.Controls.AddRange([_btnUsePortableVar, _btnOpenSaveFolder]);

        saveMetaAndHelpersRow.Controls.Add(_lblResolvedSavePath, 0, 0);
        saveMetaAndHelpersRow.Controls.Add(pathButtonsFlow, 1, 0);

        var lblDriveUrl = CreateFieldLabel("Target Google Drive Folder URL:");
        var driveInputRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 0)
        };
        driveInputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        driveInputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtDriveUrl.Dock = DockStyle.Fill;
        _txtDriveUrl.Margin = new Padding(0, 1, 6, 1);
        _txtDriveUrl.PlaceholderText = "https://drive.google.com/drive/folders/...";

        var driveFooterPanel = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = Padding.Empty
        };
        ConfigureSecondaryButton(_btnOpenDriveUrl, "Open Drive");
        ConfigureAccentButton(_btnSaveProfile, "Save Profile", Color.FromArgb(37, 99, 235));
        _btnSaveProfile.Margin = Padding.Empty;
        driveFooterPanel.Controls.AddRange([_btnOpenDriveUrl, _btnSaveProfile]);

        driveInputRow.Controls.Add(_txtDriveUrl, 0, 0);
        driveInputRow.Controls.Add(driveFooterPanel, 1, 0);

        editorLayout.Controls.Add(lblEditorHeader);
        editorLayout.Controls.Add(lblName);
        editorLayout.Controls.Add(_txtDisplayName);
        editorLayout.Controls.Add(lblSavePath);
        editorLayout.Controls.Add(saveInputRow);
        editorLayout.Controls.Add(saveMetaAndHelpersRow);
        editorLayout.Controls.Add(lblDriveUrl);
        editorLayout.Controls.Add(driveInputRow);
        _editorCard.Controls.Add(editorLayout);

        // Right Bottom Card: Cloud Backup, Rolling Auto-Backup Timer, & Safe Restore
        _actionsCard = CreateCardPanel();
        _actionsCard.Margin = Padding.Empty;

        _actionsLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5
        };
        _actionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _actionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _actionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _actionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _actionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _actionsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var lblActionsHeader = new Label
        {
            Text = "Backup, Auto-Backup Timer, & Safe Restore",
            Font = new Font("Segoe UI Semibold", 9.75F, FontStyle.Bold),
            ForeColor = Color.FromArgb(22, 32, 46),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };

        _rbHybridMode.AutoSize = true;
        _rbHybridMode.Margin = new Padding(3, 1, 3, 1);
        _rbHybridMode.Text = "Zero-Setup Hybrid Mode (Open Drive in Browser + Highlight .zip in Explorer)";
        _rbHybridMode.Checked = true;

        var directApiRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 1, 0, 2)
        };
        _rbDirectApiMode.AutoSize = true;
        _rbDirectApiMode.Text = "Direct Google Drive API Upload (OAuth credentials.json)";
        _rbDirectApiMode.Margin = new Padding(3, 3, 8, 2);
        ConfigureSecondaryButton(_btnRefreshCredentials, "Re-check credentials.json");
        directApiRow.Controls.AddRange([_rbDirectApiMode, _btnRefreshCredentials]);

        var autoBackupRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = new Padding(0, 1, 0, 4)
        };
        _chkAutoBackup.AutoSize = true;
        _chkAutoBackup.Text = "Auto-Backup while window stays open every";
        _chkAutoBackup.Margin = new Padding(3, 4, 4, 2);

        _cmbAutoBackupMinutes.DropDownStyle = ComboBoxStyle.DropDownList;
        _cmbAutoBackupMinutes.Width = 78;
        _cmbAutoBackupMinutes.Margin = new Padding(0, 1, 6, 2);
        foreach (var mins in AllowedAutoBackupMinutes)
        {
            _cmbAutoBackupMinutes.Items.Add($"{mins} min");
        }
        _cmbAutoBackupMinutes.SelectedIndex = 1; // 10 min default

        _lblAutoBackupHint.AutoSize = true;
        _lblAutoBackupHint.ForeColor = Color.FromArgb(95, 109, 126);
        _lblAutoBackupHint.Font = new Font("Segoe UI", 8.25F, FontStyle.Regular);
        _lblAutoBackupHint.Margin = new Padding(2, 5, 0, 2);
        _lblAutoBackupHint.Text = "(Silently replaces rolling AutoBackup_<Game>.zip)";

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

        ConfigurePrimaryHeroButton(_btnBackupNow, "ONE-CLICK BACKUP (.ZIP + DRIVE)", Color.FromArgb(22, 163, 74));
        _btnBackupNow.Margin = new Padding(0, 0, 5, 0);
        ConfigurePrimaryHeroButton(_btnRestoreNow, "ONE-CLICK RESTORE (PICK OR DROP .ZIP)", Color.FromArgb(37, 99, 235));
        _btnRestoreNow.AllowDrop = true;
        _btnRestoreNow.Margin = new Padding(5, 0, 0, 0);
        _toolTip.SetToolTip(_btnRestoreNow, "Click to pick a .zip archive via the kiosk-safe picker, or drag-and-drop a .zip file directly onto this button.");

        _bigButtonsGrid.Controls.Add(_btnBackupNow, 0, 0);
        _bigButtonsGrid.Controls.Add(_btnRestoreNow, 1, 0);

        _actionsLayout.Controls.Add(lblActionsHeader, 0, 0);
        _actionsLayout.Controls.Add(_rbHybridMode, 0, 1);
        _actionsLayout.Controls.Add(directApiRow, 0, 2);
        _actionsLayout.Controls.Add(autoBackupRow, 0, 3);
        _actionsLayout.Controls.Add(_bigButtonsGrid, 0, 4);
        _actionsCard.Controls.Add(_actionsLayout);

        _rightStack.Controls.Add(_editorCard, 0, 0);
        _rightStack.Controls.Add(_actionsCard, 0, 1);
        _rightWorkspaceScrollPanel.Controls.Add(_rightStack);

        centerGrid.Controls.Add(leftCard, 0, 0);
        centerGrid.Controls.Add(_rightWorkspaceScrollPanel, 1, 0);

        // 3. Bottom Activity Log Card (proportional 21% height with compact floor)
        var logCard = CreateCardPanel();
        logCard.Padding = new Padding(8, 6, 8, 6);
        logCard.MinimumSize = new Size(0, 68);
        logCard.Margin = Padding.Empty;

        _txtActivityLog.Dock = DockStyle.Fill;
        _txtActivityLog.Multiline = true;
        _txtActivityLog.ReadOnly = true;
        _txtActivityLog.ScrollBars = ScrollBars.Vertical;
        _txtActivityLog.BackColor = Color.FromArgb(17, 24, 39);
        _txtActivityLog.ForeColor = Color.FromArgb(229, 231, 235);
        _txtActivityLog.BorderStyle = BorderStyle.None;
        _txtActivityLog.Font = new Font("Consolas", 8.75F, FontStyle.Regular);
        logCard.Controls.Add(_txtActivityLog);

        rootLayout.Controls.Add(topCard, 0, 0);
        rootLayout.Controls.Add(centerGrid, 0, 1);
        rootLayout.Controls.Add(logCard, 0, 2);

        Controls.Add(rootLayout);
        ApplyDpiScaledBounds();
        ResumeLayout(performLayout: true);
        SyncRightWorkspaceScrollLayout();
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
        if (_inScrollSync || IsDisposed || _rightWorkspaceScrollPanel.IsDisposed || _editorCard is null || _actionsCard is null)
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

        DragEnter += (_, e) => HandleSurfaceDragEnter(e, DropTargetSurface.MainWindow);
        DragDrop += async (_, e) => await HandleSurfaceDragDropAsync(e, DropTargetSurface.MainWindow);

        _txtSaveFolderPath.DragEnter += (_, e) => HandleSurfaceDragEnter(e, DropTargetSurface.SaveFolderPathBox);
        _txtSaveFolderPath.DragDrop += async (_, e) => await HandleSurfaceDragDropAsync(e, DropTargetSurface.SaveFolderPathBox);

        _btnRestoreNow.DragEnter += (_, e) => HandleSurfaceDragEnter(e, DropTargetSurface.RestoreButton);
        _btnRestoreNow.DragDrop += async (_, e) => await HandleSurfaceDragDropAsync(e, DropTargetSurface.RestoreButton);

        _lstProfiles.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressUiEvents)
            {
                return;
            }

            if (_lstProfiles.SelectedItem is ProfileListItem item)
            {
                _store.SelectedProfileId = item.Profile.Id;
                PopulateEditorFromProfile(item.Profile);
                PersistStoreQuietly();
            }
        };

        _txtSaveFolderPath.TextChanged += (_, _) => UpdateResolvedPathPreview();

        _btnNewProfile.Click += (_, _) => CreateNewProfile();
        _btnDuplicateProfile.Click += (_, _) => DuplicateSelectedProfile();
        _btnDeleteProfile.Click += (_, _) => DeleteSelectedProfile();
        _btnSaveProfile.Click += (_, _) => SaveCurrentProfileEdits(logConfirmation: true);

        _btnBrowseSaveFolder.Click += (_, _) => BrowseForSaveFolder();
        _btnUsePortableVar.Click += (_, _) => ConvertSavePathToPortableVar();
        _btnOpenSaveFolder.Click += (_, _) => OpenCurrentSaveFolder();
        _btnOpenDriveUrl.Click += (_, _) => OpenCurrentDriveUrl();

        _btnExportConfig.Click += (_, _) => ExportConfigAndHighlight();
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
            _lblCredentialsBadge.ForeColor = Color.FromArgb(21, 128, 61);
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
            _lblCredentialsBadge.ForeColor = Color.FromArgb(100, 116, 139);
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
    }

    private void BindStoreToControls()
    {
        _suppressUiEvents = true;
        try
        {
            _lstProfiles.Items.Clear();
            ProfileListItem? selectedItem = null;
            foreach (var p in _store.Profiles)
            {
                var item = new ProfileListItem(p);
                _lstProfiles.Items.Add(item);
                if (string.Equals(p.Id, _store.SelectedProfileId, StringComparison.Ordinal))
                {
                    selectedItem = item;
                }
            }

            selectedItem ??= _lstProfiles.Items.Count > 0 ? (ProfileListItem)_lstProfiles.Items[0] : null;
            if (selectedItem is not null)
            {
                _lstProfiles.SelectedItem = selectedItem;
                _store.SelectedProfileId = selectedItem.Profile.Id;
                PopulateEditorFromProfile(selectedItem.Profile);
            }
            else
            {
                ClearEditor();
            }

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
    }

    private void PopulateEditorFromProfile(GameProfile profile)
    {
        _txtDisplayName.Text = profile.DisplayName;
        _txtSaveFolderPath.Text = profile.SourceSaveFolderPath;
        _txtDriveUrl.Text = profile.GoogleDriveFolderUrl;
        UpdateResolvedPathPreview();
    }

    private void ClearEditor()
    {
        _txtDisplayName.Text = string.Empty;
        _txtSaveFolderPath.Text = string.Empty;
        _txtDriveUrl.Text = string.Empty;
        _lblResolvedSavePath.Text = string.Empty;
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

    private GameProfile? GetSelectedProfile()
        => (_lstProfiles.SelectedItem as ProfileListItem)?.Profile;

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

        RefreshProfileListLabels();
        PersistStoreQuietly();

        if (logConfirmation)
        {
            AppendLog($"Saved profile '{profile.DisplayName}' to '{_activeConfigPath}'.");
        }

        return true;
    }

    private void RefreshProfileListLabels()
    {
        _suppressUiEvents = true;
        try
        {
            var currentIdx = _lstProfiles.SelectedIndex;
            for (var i = 0; i < _lstProfiles.Items.Count; i++)
            {
                if (_lstProfiles.Items[i] is ProfileListItem item)
                {
                    _lstProfiles.Items[i] = new ProfileListItem(item.Profile);
                }
            }

            if (currentIdx >= 0 && currentIdx < _lstProfiles.Items.Count)
            {
                _lstProfiles.SelectedIndex = currentIdx;
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }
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
        _store.SelectedProfileId = _store.Profiles[0].Id;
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

    private void ExportConfigAndHighlight()
    {
        try
        {
            SaveCurrentProfileEditsQuietlyIfValid();
            var savedPath = ProfileStoreService.Save(_store, _baseDir, _envPaths.Desktop);
            _activeConfigPath = savedPath;
            _lblConfigStatus.Text = $"Config: Exported ({savedPath})";

            var handoff = WindowsShellLauncher.TryHighlightFileInExplorer(savedPath);
            if (handoff.Launched)
            {
                AppendLog($"Exported profiles.json to '{savedPath}' and highlighted it in Explorer for Google Drive upload.");
            }
            else
            {
                AppendLog($"Exported profiles.json to '{savedPath}'. {handoff.UserStatusMessage}");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not export profiles.json:\n{ex.Message}", "Export Config Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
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
            Font = Font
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
            Margin = new Padding(0, 0, 0, 6)
        };

        var txt = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Text = prefilledClipboardText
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
            Padding = new Padding(10, 2, 10, 2)
        };
        var btnLoad = new Button
        {
            Text = "Restore Profiles",
            DialogResult = DialogResult.OK,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(125, 29),
            Padding = new Padding(10, 2, 10, 2)
        };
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

            _coordinator.RecordCompletedBackupFingerprint(profileSnapshot.Id, backup.FolderFingerprintHex);

            var sizeKb = Math.Max(1, backup.ZipSizeBytes / 1024);
            AppendLog($"Created '{backup.ZipFilePath}' ({backup.FileCount} file(s), {sizeKb:N0} KB).");

            if (_rbDirectApiMode.Checked && _driveClient is not null)
            {
                try
                {
                    var folderId = GoogleDriveUrlParser.TryExtractFolderId(profileSnapshot.GoogleDriveFolderUrl);
                    AppendLog("Uploading backup directly to Google Drive via OAuth API...");
                    var progress = new Progress<long>(sent =>
                    {
                        var pct = backup.ZipSizeBytes > 0 ? (int)(sent * 100 / backup.ZipSizeBytes) : 100;
                        _btnBackupNow.Text = $"UPLOADING TO DRIVE... {Math.Clamp(pct, 0, 100)}%";
                    });

                    var uploaded = await _driveClient.UploadNewFileAsync(backup.ZipFilePath, folderId, progress);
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

            var postFp = SaveFolderChangeDetector.ComputeFingerprint(restoreResult.TargetSaveFolderPath);
            if (!string.IsNullOrEmpty(postFp.FingerprintHex))
            {
                _coordinator.RecordCompletedBackupFingerprint(profileSnapshot.Id, postFp.FingerprintHex);
            }

            UpdateResolvedPathPreview();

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
        _txtActivityLog.AppendText(line);
    }

    private static Panel CreateCardPanel() => new()
    {
        BackColor = Color.White,
        BorderStyle = BorderStyle.FixedSingle,
        Padding = new Padding(10, 7, 10, 7),
        AutoSize = true,
        Dock = DockStyle.Fill
    };

    private static Label CreateFieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Color.FromArgb(51, 65, 85),
        Margin = new Padding(0, 3, 0, 1)
    };

    private static void ConfigureSecondaryButton(Button btn, string text)
    {
        btn.Text = text;
        btn.AutoSize = true;
        btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        btn.MinimumSize = new Size(0, 27);
        btn.Padding = new Padding(8, 2, 8, 2);
        btn.FlatStyle = FlatStyle.System;
        btn.Margin = new Padding(0, 0, 5, 2);
    }

    private static void ConfigureAccentButton(Button btn, string text, Color color)
    {
        btn.Text = text;
        btn.AutoSize = true;
        btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        btn.MinimumSize = new Size(0, 27);
        btn.Padding = new Padding(10, 2, 10, 2);
        btn.FlatStyle = FlatStyle.Flat;
        btn.FlatAppearance.BorderSize = 0;
        btn.BackColor = color;
        btn.ForeColor = Color.White;
        btn.Font = new Font("Segoe UI Semibold", 8.75F, FontStyle.Bold);
        btn.Margin = new Padding(0, 0, 5, 2);
    }

    private static void ConfigurePrimaryHeroButton(Button btn, string text, Color color)
    {
        btn.Text = text;
        btn.Dock = DockStyle.Fill;
        btn.MinimumSize = new Size(140, 56);
        btn.MaximumSize = new Size(0, 78);
        btn.Padding = new Padding(6, 4, 6, 4);
        btn.FlatStyle = FlatStyle.Flat;
        btn.FlatAppearance.BorderSize = 0;
        btn.BackColor = color;
        btn.ForeColor = Color.White;
        btn.Font = new Font("Segoe UI Semibold", 9.5F, FontStyle.Bold);
        btn.Cursor = Cursors.Hand;
    }

    private sealed record ProfileListItem(GameProfile Profile)
    {
        public override string ToString()
            => string.IsNullOrWhiteSpace(Profile.DisplayName) ? "(Unnamed Game)" : Profile.DisplayName;
    }
}
