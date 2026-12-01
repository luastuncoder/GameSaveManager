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
        // 76px card: 48x48 rounded cover + title/subtitle rows with verified breathing
        // room (cover 12..60, title 12..34, subtitle 38..62 inside 76px height).
        Height = 76;
        MinimumSize = new Size(0, 76);
        Dock = DockStyle.Top;
        BackColor = DarkPalette.Elevated;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

        _picCover.Location = new Point(12, 14);
        _picCover.Size = new Size(48, 48);
        _picCover.SizeMode = PictureBoxSizeMode.Zoom;
        _picCover.BackColor = DarkPalette.Base;
        _picCover.Cursor = Cursors.Hand;
        // Rounded thumbnail: clip the cover to a rounded-rect region matching the card style.
        _picCover.Region = new Region(RoundedButton.RoundedRectPath(new Rectangle(0, 0, 48, 48), 8));

        _lblTitle.Location = new Point(70, 12);
        _lblTitle.Size = new Size(210, 22);
        _lblTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _lblTitle.Font = new Font("Segoe UI Semibold", 9.5F, FontStyle.Bold);
        _lblTitle.ForeColor = DarkPalette.TextPrimary;
        _lblTitle.AutoEllipsis = true;
        _lblTitle.Cursor = Cursors.Hand;

        _lblSubtitle.Location = new Point(70, 38);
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
            ? "Ready to backup"
            : $"Last backup: {SaveFolderStatsService.FormatRelativeTime(lastBackupUtc)}";

        var thumbnail = CoverImageHelper.LoadThumbnail(profile.CoverImagePath, 48, 48);
        if (thumbnail is not null)
        {
            var old = _picCover.Image;
            _picCover.Image = thumbnail;
            old?.Dispose();
        }
        else
        {
            var old = _picCover.Image;
            _picCover.Image = CoverImageHelper.CreateMonogramBitmap(profile.DisplayName, accent, 48);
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
