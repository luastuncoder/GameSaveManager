using GameSaveManager.App.Theme;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App.Forms;

public sealed class CustomPathPickerDialog : Form
{
    private const string DummyLoadingNodeTag = "__GSM_LAZY_PLACEHOLDER__";

    private readonly CustomPickerMode _mode;
    private readonly EnvironmentPaths _envPaths;
    private readonly string? _backupsDir;

    private readonly Button _btnUp = new();
    private readonly TextBox _txtCurrentDir = new();
    private readonly Button _btnGo = new();
    private readonly Button _btnRefresh = new();
    private readonly Button _btnNewFolder = new();
    private readonly FlowLayoutPanel _quickJumpFlow = new();
    private readonly TreeView _treeFolders = new();
    private readonly ListView _listEntries = new();
    private readonly Label _lblBrowserStatus = new();
    private readonly TextBox _txtSelectedPath = new();
    private readonly CheckBox _chkShowAllFiles = new();
    private readonly Button _btnConfirm = new();
    private readonly Button _btnCancel = new();

    private string _currentDirectory = string.Empty;
    private bool _suppressTreeEvents;

    public string SelectedPath { get; private set; } = string.Empty;

    public CustomPathPickerDialog(
        CustomPickerMode mode,
        string dialogTitle,
        string? initialPath,
        EnvironmentPaths envPaths,
        string? backupsDir = null)
    {
        _mode = mode;
        _envPaths = envPaths;
        _backupsDir = backupsDir;

        InitializeLayout(dialogTitle);
        WireEvents();
        PopulateQuickJumpAndRootTree();

        var startDir = CustomFileSystemBrowserService.ResolveInitialDirectory(initialPath, envPaths, mode);
        NavigateToDirectory(startDir, syncTreeSelection: true);
    }

    private void InitializeLayout(string dialogTitle)
    {
        SuspendLayout();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = dialogTitle;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(680, 440);
        Size = new Size(780, 520);
        BackColor = DarkPalette.Base;
        ForeColor = DarkPalette.TextPrimary;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
            RowCount = 4,
            ColumnCount = 1
        };
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Row 0: Navigation / Address bar
        var navRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = _mode == CustomPickerMode.SelectFolder ? 5 : 4,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 5)
        };
        navRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        navRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        navRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        navRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        if (_mode == CustomPickerMode.SelectFolder)
        {
            navRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        }
        navRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        ConfigureButton(_btnUp, "↑ Up");
        _txtCurrentDir.Dock = DockStyle.Fill;
        _txtCurrentDir.BackColor = DarkPalette.InputBackground;
        _txtCurrentDir.ForeColor = DarkPalette.TextPrimary;
        _txtCurrentDir.BorderStyle = BorderStyle.FixedSingle;
        _txtCurrentDir.Margin = new Padding(4, 2, 4, 2);
        ConfigureButton(_btnGo, "Go");
        ConfigureButton(_btnRefresh, "Refresh");

        navRow.Controls.Add(_btnUp, 0, 0);
        navRow.Controls.Add(_txtCurrentDir, 1, 0);
        navRow.Controls.Add(_btnGo, 2, 0);
        navRow.Controls.Add(_btnRefresh, 3, 0);

        if (_mode == CustomPickerMode.SelectFolder)
        {
            ConfigureButton(_btnNewFolder, "+ New Folder");
            navRow.Controls.Add(_btnNewFolder, 4, 0);
        }

        // Row 1: Quick-Jump bar (Documents, Downloads, AppData, Drives, etc.)
        _quickJumpFlow.Dock = DockStyle.Fill;
        _quickJumpFlow.AutoSize = true;
        _quickJumpFlow.WrapContents = true;
        _quickJumpFlow.Margin = new Padding(0, 0, 0, 6);

        // Row 2: Split TreeView (34%) + ListView (66%)
        var browserGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6)
        };
        browserGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34F));
        browserGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66F));
        browserGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _treeFolders.Dock = DockStyle.Fill;
        _treeFolders.HideSelection = false;
        _treeFolders.ShowLines = true;
        _treeFolders.ShowPlusMinus = true;
        _treeFolders.Margin = new Padding(0, 0, 5, 0);
        _treeFolders.BackColor = DarkPalette.InputBackground;
        _treeFolders.ForeColor = DarkPalette.TextPrimary;
        _treeFolders.BorderStyle = BorderStyle.FixedSingle;
        _treeFolders.DrawMode = TreeViewDrawMode.OwnerDrawText;
        _treeFolders.DrawNode += (_, e) =>
        {
            if (e.Node is null)
            {
                return;
            }

            var selected = (e.State & TreeNodeStates.Selected) != 0;
            var bg = selected ? DarkPalette.ElevatedHover : DarkPalette.InputBackground;
            using var brush = new SolidBrush(bg);
            e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Node.Text, _treeFolders.Font, e.Bounds, DarkPalette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };

        _listEntries.Dock = DockStyle.Fill;
        _listEntries.View = View.Details;
        _listEntries.FullRowSelect = true;
        _listEntries.MultiSelect = false;
        _listEntries.HideSelection = false;
        _listEntries.GridLines = false;
        _listEntries.Margin = new Padding(3, 0, 0, 0);
        _listEntries.BackColor = DarkPalette.InputBackground;
        _listEntries.ForeColor = DarkPalette.TextPrimary;
        _listEntries.BorderStyle = BorderStyle.FixedSingle;
        _listEntries.OwnerDraw = true;
        _listEntries.DrawColumnHeader += (_, e) =>
        {
            using var brush = new SolidBrush(DarkPalette.ElevatedHover);
            e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? string.Empty, _listEntries.Font, e.Bounds, DarkPalette.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
        _listEntries.DrawItem += (_, e) =>
        {
            var selected = (e.State & ListViewItemStates.Selected) != 0;
            var bg = selected ? DarkPalette.ElevatedHover : DarkPalette.InputBackground;
            using var brush = new SolidBrush(bg);
            e.Graphics.FillRectangle(brush, e.Bounds);
            var item = e.Item;
            var xOffset = e.Bounds.X;
            for (var i = 0; i < item.SubItems.Count && i < _listEntries.Columns.Count; i++)
            {
                var col = _listEntries.Columns[i];
                var sub = item.SubItems[i];
                var align = col.TextAlign == HorizontalAlignment.Right
                    ? TextFormatFlags.Right
                    : TextFormatFlags.Left;
                TextRenderer.DrawText(e.Graphics, sub.Text, _listEntries.Font, new Rectangle(xOffset + 2, e.Bounds.Y, col.Width - 4, e.Bounds.Height), DarkPalette.TextPrimary, align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                xOffset += col.Width;
            }
        };
        _listEntries.Columns.Add("Name", 240);
        _listEntries.Columns.Add("Type", 95);
        _listEntries.Columns.Add("Size", 80, HorizontalAlignment.Right);
        _listEntries.Columns.Add("Modified", 125);

        browserGrid.Controls.Add(_treeFolders, 0, 0);
        browserGrid.Controls.Add(_listEntries, 1, 0);

        // Row 3: Selection preview + filter + action buttons
        var footerPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            AutoSize = true
        };
        footerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        footerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        footerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        footerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _lblBrowserStatus.AutoSize = true;
        _lblBrowserStatus.ForeColor = DarkPalette.TextSecondary;
        _lblBrowserStatus.Font = new Font("Segoe UI", 8.25F);
        _lblBrowserStatus.Margin = new Padding(0, 0, 0, 4);

        var selectedRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        };
        selectedRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        selectedRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        selectedRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblSelected = new Label
        {
            Text = _mode == CustomPickerMode.SelectFolder ? "Selected Folder:" : "Selected File:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0)
        };
        _txtSelectedPath.Dock = DockStyle.Fill;
        _txtSelectedPath.BackColor = DarkPalette.InputBackground;
        _txtSelectedPath.ForeColor = DarkPalette.TextPrimary;
        _txtSelectedPath.BorderStyle = BorderStyle.FixedSingle;
        selectedRow.Controls.Add(lblSelected, 0, 0);
        selectedRow.Controls.Add(_txtSelectedPath, 1, 0);

        var actionBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true
        };
        actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var filterFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true
        };

        if (_mode != CustomPickerMode.SelectFolder)
        {
            var filterDesc = _mode switch
            {
                CustomPickerMode.SelectZipFile => "Showing *.zip backups",
                CustomPickerMode.SelectJsonConfigFile => "Showing *.json configs",
                CustomPickerMode.SelectImageFile => "Showing *.png / *.jpg cover art",
                _ => "Showing matching files"
            };
            _chkShowAllFiles.Text = $"Show all files (*.*)  [{filterDesc} by default]";
            _chkShowAllFiles.AutoSize = true;
            _chkShowAllFiles.Margin = new Padding(0, 4, 0, 0);
            filterFlow.Controls.Add(_chkShowAllFiles);
        }
        else
        {
            var lblHint = new Label
            {
                Text = "Tip: Double-click folders to open them, or highlight a folder and click Select Folder.",
                AutoSize = true,
                ForeColor = DarkPalette.TextMuted,
                Font = new Font("Segoe UI", 8.25F),
                Margin = new Padding(0, 5, 0, 0)
            };
            filterFlow.Controls.Add(lblHint);
        }

        var confirmFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill
        };

        ConfigureButton(_btnCancel, "Cancel");
        _btnCancel.DialogResult = DialogResult.Cancel;

        var confirmText = _mode switch
        {
            CustomPickerMode.SelectFolder => "Select Folder",
            CustomPickerMode.SelectZipFile => "Select .zip Backup",
            CustomPickerMode.SelectJsonConfigFile => "Import Config File",
            CustomPickerMode.SelectImageFile => "Select Cover Image",
            _ => "Select"
        };
        _btnConfirm.Text = confirmText;
        _btnConfirm.AutoSize = true;
        _btnConfirm.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _btnConfirm.MinimumSize = new Size(125, 30);
        _btnConfirm.Padding = new Padding(12, 3, 12, 3);
        _btnConfirm.FlatStyle = FlatStyle.Flat;
        _btnConfirm.FlatAppearance.BorderSize = 0;
        _btnConfirm.BackColor = DarkPalette.ParseHex("#00A8E8");
        _btnConfirm.ForeColor = Color.White;
        _btnConfirm.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold);
        _btnConfirm.Margin = new Padding(0, 0, 6, 0);

        confirmFlow.Controls.Add(_btnCancel);
        confirmFlow.Controls.Add(_btnConfirm);

        actionBar.Controls.Add(filterFlow, 0, 0);
        actionBar.Controls.Add(confirmFlow, 1, 0);

        footerPanel.Controls.Add(_lblBrowserStatus, 0, 0);
        footerPanel.Controls.Add(selectedRow, 0, 1);
        footerPanel.Controls.Add(actionBar, 0, 2);

        rootLayout.Controls.Add(navRow, 0, 0);
        rootLayout.Controls.Add(_quickJumpFlow, 0, 1);
        rootLayout.Controls.Add(browserGrid, 0, 2);
        rootLayout.Controls.Add(footerPanel, 0, 3);

        Controls.Add(rootLayout);
        CancelButton = _btnCancel;

        ResumeLayout(performLayout: true);
    }

    private void WireEvents()
    {
        _btnUp.Click += (_, _) => NavigateUp();
        _btnGo.Click += (_, _) => NavigateFromAddressBox();
        _btnRefresh.Click += (_, _) => NavigateToDirectory(_currentDirectory, syncTreeSelection: false);
        _btnNewFolder.Click += (_, _) => CreateNewFolderInteractive();

        _txtCurrentDir.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                NavigateFromAddressBox();
            }
        };

        _txtSelectedPath.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                ConfirmSelection();
            }
        };

        _treeFolders.BeforeExpand += OnTreeBeforeExpand;
        _treeFolders.AfterSelect += (_, e) =>
        {
            if (_suppressTreeEvents || e.Node?.Tag is not string folderPath)
            {
                return;
            }

            NavigateToDirectory(folderPath, syncTreeSelection: false);
        };

        _listEntries.SelectedIndexChanged += (_, _) =>
        {
            if (_listEntries.SelectedItems.Count == 0)
            {
                if (_mode == CustomPickerMode.SelectFolder)
                {
                    _txtSelectedPath.Text = _currentDirectory;
                }
                return;
            }

            if (_listEntries.SelectedItems[0].Tag is FileSystemEntryItem entry)
            {
                if (_mode == CustomPickerMode.SelectFolder && entry.IsDirectory)
                {
                    _txtSelectedPath.Text = entry.FullPath;
                }
                else if (_mode != CustomPickerMode.SelectFolder && !entry.IsDirectory)
                {
                    _txtSelectedPath.Text = entry.FullPath;
                }
            }
        };

        _listEntries.ItemActivate += (_, _) => ActivateSelectedListItem();

        _listEntries.Resize += (_, _) =>
        {
            if (_listEntries.Columns.Count >= 4)
            {
                var fixedWidth = _listEntries.Columns[1].Width + _listEntries.Columns[2].Width + _listEntries.Columns[3].Width + 26;
                _listEntries.Columns[0].Width = Math.Max(160, _listEntries.ClientSize.Width - fixedWidth);
            }
        };

        _chkShowAllFiles.CheckedChanged += (_, _) => NavigateToDirectory(_currentDirectory, syncTreeSelection: false);
        _btnConfirm.Click += (_, _) => ConfirmSelection();
    }

    private void PopulateQuickJumpAndRootTree()
    {
        var quickJumps = CustomFileSystemBrowserService.GetQuickJumpLocations(_envPaths, _backupsDir);

        _quickJumpFlow.SuspendLayout();
        _quickJumpFlow.Controls.Clear();
        var lblJump = new Label
        {
            Text = "Quick Jump:",
            AutoSize = true,
            ForeColor = DarkPalette.TextSecondary,
            Font = new Font("Segoe UI Semibold", 8.5F, FontStyle.Bold),
            Margin = new Padding(0, 5, 5, 2)
        };
        _quickJumpFlow.Controls.Add(lblJump);

        _treeFolders.BeginUpdate();
        _treeFolders.Nodes.Clear();

        foreach (var jump in quickJumps)
        {
            var btn = new Button
            {
                Text = jump.Label,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(0, 25),
                Padding = new Padding(6, 1, 6, 1),
                FlatStyle = FlatStyle.Flat,
                BackColor = DarkPalette.ElevatedHover,
                ForeColor = DarkPalette.TextPrimary,
                Margin = new Padding(0, 0, 4, 3),
                Tag = jump.FullPath
            };
            btn.FlatAppearance.BorderColor = DarkPalette.Border;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = DarkPalette.Border;
            btn.Click += (_, _) => NavigateToDirectory(jump.FullPath, syncTreeSelection: true);
            _quickJumpFlow.Controls.Add(btn);

            var rootNode = CreateDirectoryTreeNode($"{jump.Label} ({jump.FullPath})", jump.FullPath);
            _treeFolders.Nodes.Add(rootNode);
        }

        _treeFolders.EndUpdate();
        _quickJumpFlow.ResumeLayout(performLayout: true);
    }

    private static TreeNode CreateDirectoryTreeNode(string text, string fullPath)
    {
        var node = new TreeNode(text) { Tag = fullPath };
        if (CustomFileSystemBrowserService.HasAccessibleSubdirectory(fullPath))
        {
            node.Nodes.Add(new TreeNode("Loading...") { Tag = DummyLoadingNodeTag });
        }

        return node;
    }

    private void OnTreeBeforeExpand(object? sender, TreeViewCancelEventArgs e)
    {
        var node = e.Node;
        if (node?.Tag is not string folderPath)
        {
            return;
        }

        if (node.Nodes.Count == 1 && Equals(node.Nodes[0].Tag, DummyLoadingNodeTag))
        {
            _treeFolders.BeginUpdate();
            try
            {
                node.Nodes.Clear();
                var listing = CustomFileSystemBrowserService.ListDirectory(folderPath, CustomPickerMode.SelectFolder);
                if (listing.Success)
                {
                    foreach (var sub in listing.Entries)
                    {
                        node.Nodes.Add(CreateDirectoryTreeNode(sub.Name, sub.FullPath));
                    }
                }
            }
            finally
            {
                _treeFolders.EndUpdate();
            }
        }
    }

    private void NavigateToDirectory(string targetDir, bool syncTreeSelection)
    {
        var listing = CustomFileSystemBrowserService.ListDirectory(
            targetDir,
            _mode,
            showAllFiles: _chkShowAllFiles.Checked);

        if (!listing.Success)
        {
            _lblBrowserStatus.ForeColor = DarkPalette.Danger;
            _lblBrowserStatus.Text = listing.ErrorMessage ?? $"Could not open '{targetDir}'.";
            return;
        }

        _currentDirectory = listing.DirectoryFullPath;
        _txtCurrentDir.Text = _currentDirectory;

        if (_mode == CustomPickerMode.SelectFolder)
        {
            _txtSelectedPath.Text = _currentDirectory;
        }
        else
        {
            _txtSelectedPath.Text = string.Empty;
        }

        var parent = Directory.GetParent(_currentDirectory);
        _btnUp.Enabled = parent is not null;

        _listEntries.BeginUpdate();
        try
        {
            _listEntries.Items.Clear();
            foreach (var entry in listing.Entries)
            {
                var typeLabel = entry.IsDirectory
                    ? "Folder"
                    : string.IsNullOrEmpty(Path.GetExtension(entry.Name))
                        ? "File"
                        : $"{Path.GetExtension(entry.Name).ToUpperInvariant()} File";

                var sizeLabel = entry.IsDirectory
                    ? string.Empty
                    : FormatBytes(entry.SizeBytes);

                var modifiedLabel = entry.LastModifiedLocal > DateTime.MinValue
                    ? entry.LastModifiedLocal.ToString("yyyy-MM-dd HH:mm")
                    : string.Empty;

                var item = new ListViewItem(entry.IsDirectory ? $"[Dir] {entry.Name}" : entry.Name)
                {
                    Tag = entry
                };
                item.SubItems.Add(typeLabel);
                item.SubItems.Add(sizeLabel);
                item.SubItems.Add(modifiedLabel);
                _listEntries.Items.Add(item);
            }
        }
        finally
        {
            _listEntries.EndUpdate();
        }

        var folderCount = listing.Entries.Count(e => e.IsDirectory);
        var fileCount = listing.Entries.Count - folderCount;
        _lblBrowserStatus.ForeColor = DarkPalette.TextSecondary;
        _lblBrowserStatus.Text = _mode == CustomPickerMode.SelectFolder
            ? $"{folderCount} subfolder(s) in '{_currentDirectory}' (Kiosk-safe System.IO browser)"
            : $"{folderCount} folder(s), {fileCount} matching file(s) in '{_currentDirectory}' (Kiosk-safe System.IO browser)";

        if (syncTreeSelection)
        {
            HighlightMatchingTreeRoot(_currentDirectory);
        }
        else if (_treeFolders.SelectedNode?.Tag is string selectedNodePath &&
                 !string.Equals(selectedNodePath, _currentDirectory, StringComparison.OrdinalIgnoreCase))
        {
            _suppressTreeEvents = true;
            try
            {
                _treeFolders.SelectedNode = null;
            }
            finally
            {
                _suppressTreeEvents = false;
            }
        }
    }

    private void HighlightMatchingTreeRoot(string fullPath)
    {
        _suppressTreeEvents = true;
        try
        {
            foreach (TreeNode node in _treeFolders.Nodes)
            {
                if (node.Tag is string nodePath && string.Equals(nodePath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    _treeFolders.SelectedNode = node;
                    break;
                }
            }
        }
        finally
        {
            _suppressTreeEvents = false;
        }
    }

    private void NavigateUp()
    {
        if (string.IsNullOrWhiteSpace(_currentDirectory))
        {
            return;
        }

        try
        {
            var parent = Directory.GetParent(_currentDirectory);
            if (parent is not null)
            {
                NavigateToDirectory(parent.FullName, syncTreeSelection: true);
            }
        }
        catch (Exception ex)
        {
            _lblBrowserStatus.ForeColor = DarkPalette.Danger;
            _lblBrowserStatus.Text = $"Could not navigate to parent folder: {ex.Message}";
        }
    }

    private void NavigateFromAddressBox()
    {
        var raw = _txtCurrentDir.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return;
        }

        var expanded = PathPortabilityHelper.ExpandPath(raw);
        if (_mode != CustomPickerMode.SelectFolder && File.Exists(expanded))
        {
            SelectedPath = Path.GetFullPath(expanded);
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        NavigateToDirectory(expanded, syncTreeSelection: true);
    }

    private void ActivateSelectedListItem()
    {
        if (_listEntries.SelectedItems.Count == 0 || _listEntries.SelectedItems[0].Tag is not FileSystemEntryItem entry)
        {
            return;
        }

        if (entry.IsDirectory)
        {
            NavigateToDirectory(entry.FullPath, syncTreeSelection: false);
        }
        else if (_mode != CustomPickerMode.SelectFolder)
        {
            SelectedPath = entry.FullPath;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    private void CreateNewFolderInteractive()
    {
        var newName = PromptForFolderName();
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        var createResult = CustomFileSystemBrowserService.TryCreateSubfolder(_currentDirectory, newName);
        if (!createResult.Success)
        {
            MessageBox.Show(this, createResult.ErrorMessage ?? "Could not create folder.", "New Folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        NavigateToDirectory(createResult.CreatedFullPath, syncTreeSelection: false);
    }

    private string? PromptForFolderName()
    {
        using var prompt = new Form
        {
            AutoScaleDimensions = new SizeF(96F, 96F),
            AutoScaleMode = AutoScaleMode.Dpi,
            Text = "Create New Folder",
            Size = new Size(400, 155),
            MinimumSize = new Size(340, 145),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            Font = Font
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 1,
            RowCount = 3
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lbl = new Label { Text = "New folder name:", AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        var txt = new TextBox { Dock = DockStyle.Fill, Text = "New Folder" };
        var btns = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 8, 0, 0)
        };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
        var ok = new Button { Text = "Create", DialogResult = DialogResult.OK, AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
        btns.Controls.AddRange([cancel, ok]);

        layout.Controls.Add(lbl, 0, 0);
        layout.Controls.Add(txt, 0, 1);
        layout.Controls.Add(btns, 0, 2);
        prompt.Controls.Add(layout);
        prompt.AcceptButton = ok;
        prompt.CancelButton = cancel;

        return prompt.ShowDialog(this) == DialogResult.OK ? txt.Text.Trim() : null;
    }

    private void ConfirmSelection()
    {
        var candidateRaw = _txtSelectedPath.Text.Trim();
        if (string.IsNullOrEmpty(candidateRaw) && _mode == CustomPickerMode.SelectFolder)
        {
            candidateRaw = _currentDirectory;
        }

        if (string.IsNullOrEmpty(candidateRaw))
        {
            MessageBox.Show(
                this,
                _mode == CustomPickerMode.SelectFolder
                    ? "Please select or enter a folder path."
                    : "Please select a file from the list (or paste its full path).",
                "Selection Required",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        var expanded = PathPortabilityHelper.ExpandPath(candidateRaw);
        if (_mode == CustomPickerMode.SelectFolder)
        {
            if (!Directory.Exists(expanded))
            {
                MessageBox.Show(
                    this,
                    $"Folder does not exist:\n{expanded}",
                    "Folder Not Found",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            SelectedPath = Path.GetFullPath(expanded);
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        // In file modes, if user highlighted or typed a directory and clicked confirm, open that directory!
        if (Directory.Exists(expanded))
        {
            NavigateToDirectory(expanded, syncTreeSelection: false);
            return;
        }

        if (!File.Exists(expanded))
        {
            MessageBox.Show(
                this,
                $"File was not found:\n{expanded}",
                "File Not Found",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        SelectedPath = Path.GetFullPath(expanded);
        DialogResult = DialogResult.OK;
        Close();
    }

    private static void ConfigureButton(Button btn, string text)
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
        btn.Margin = new Padding(2, 1, 2, 1);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{Math.Max(1, bytes / 1024)} KB";
        }

        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }
}
