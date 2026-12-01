using System.Drawing;
using System.Drawing.Drawing2D;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App.Theme;

/// <summary>Visual game library card: cover thumbnail (or monogram), title, and last-backup status.</summary>
public sealed class GameCardControl : UserControl
{
    private readonly PictureBox _picCover = new();
    private readonly Label _lblTitle = new();
    private readonly Label _lblSubtitle = new();
    private Color _accent = DarkPalette.ParseHex("#76B900");
    private bool _isSelected;

    public GameProfile Profile { get; private set; } = new();
    public bool IsSelected => _isSelected;

    public event EventHandler<GameCardControl>? CardClicked;

    public GameCardControl()
    {
        // 88px card: cover 64px + title + subtitle with real breathing room — the old
        // 80px card clipped the "Never backed up" sub-label at higher DPI scales.
        Height = 88;
        MinimumSize = new Size(0, 88);
        Dock = DockStyle.Top;
        BackColor = DarkPalette.Elevated;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

        _picCover.Location = new Point(10, 12);
        _picCover.Size = new Size(64, 64);
        _picCover.SizeMode = PictureBoxSizeMode.Zoom;
        _picCover.BackColor = DarkPalette.Base;
        _picCover.Cursor = Cursors.Hand;

        _lblTitle.Location = new Point(86, 15);
        _lblTitle.Size = new Size(210, 24);
        _lblTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _lblTitle.Font = new Font("Segoe UI Semibold", 9.5F, FontStyle.Bold);
        _lblTitle.ForeColor = DarkPalette.TextPrimary;
        _lblTitle.AutoEllipsis = true;
        _lblTitle.Cursor = Cursors.Hand;

        _lblSubtitle.Location = new Point(86, 44);
        _lblSubtitle.Size = new Size(210, 24);
        _lblSubtitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _lblSubtitle.Font = new Font("Segoe UI", 8F, FontStyle.Regular);
        _lblSubtitle.ForeColor = DarkPalette.TextSecondary;
        _lblSubtitle.AutoEllipsis = true;
        _lblSubtitle.Cursor = Cursors.Hand;

        Controls.Add(_lblSubtitle);
        Controls.Add(_lblTitle);
        Controls.Add(_picCover);

        Click += (_, _) => CardClicked?.Invoke(this, this);
        _picCover.Click += (_, _) => CardClicked?.Invoke(this, this);
        _lblTitle.Click += (_, _) => CardClicked?.Invoke(this, this);
        _lblSubtitle.Click += (_, _) => CardClicked?.Invoke(this, this);
    }

    public void Bind(GameProfile profile, Color accent, bool isSelected, DateTimeOffset? lastBackupUtc)
    {
        Profile = profile;
        _accent = accent;
        _isSelected = isSelected;

        _lblTitle.Text = string.IsNullOrWhiteSpace(profile.DisplayName) ? "(Unnamed Game)" : profile.DisplayName;
        _lblSubtitle.Text = lastBackupUtc is null
            ? "Never backed up"
            : $"Last backup {SaveFolderStatsService.FormatRelativeTime(lastBackupUtc)}";

        var thumbnail = CoverImageHelper.LoadThumbnail(profile.CoverImagePath, 64, 64);
        if (thumbnail is not null)
        {
            var old = _picCover.Image;
            _picCover.Image = thumbnail;
            old?.Dispose();
        }
        else
        {
            var old = _picCover.Image;
            _picCover.Image = CoverImageHelper.CreateMonogramBitmap(profile.DisplayName, accent, 64);
            old?.Dispose();
        }

        Invalidate();
    }

    public void SetSelected(bool selected)
    {
        _isSelected = selected;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = RoundedButton.RoundedRectPath(rect, 8);
        var fill = _isSelected ? DarkPalette.ElevatedHover : DarkPalette.Elevated;
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);

        var border = _isSelected ? _accent : DarkPalette.Border;
        var width = _isSelected ? 2F : 1F;
        using var pen = new Pen(border, width);
        g.DrawPath(pen, path);

        base.OnPaint(pevent);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _picCover.Image?.Dispose();
        }

        base.Dispose(disposing);
    }
}
