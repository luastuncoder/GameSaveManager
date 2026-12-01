using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App.Theme;

/// <summary>Loads cover thumbnails and generates monogram fallbacks without locking source files.</summary>
public static class CoverImageHelper
{
    public static Bitmap? LoadThumbnail(string? rawCoverPath, int targetWidth, int targetHeight)
    {
        if (string.IsNullOrWhiteSpace(rawCoverPath))
        {
            return null;
        }

        try
        {
            var expanded = PathPortabilityHelper.ExpandPath(rawCoverPath.Trim());
            if (!File.Exists(expanded))
            {
                return null;
            }

            using var stream = new FileStream(expanded, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var source = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: false);
            return ResizeCover(source, targetWidth, targetHeight);
        }
        catch
        {
            return null;
        }
    }

    public static Bitmap CreateMonogramBitmap(string displayName, Color accent, int size = 56)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        var darkAccent = DarkPalette.Darken(accent, 0.35);
        using var bgBrush = new SolidBrush(darkAccent);
        g.FillRectangle(bgBrush, 0, 0, size, size);

        var initials = GetInitials(displayName);
        using var font = new Font("Segoe UI Semibold", size * 0.34F, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(Color.White);
        var textSize = g.MeasureString(initials, font);
        g.DrawString(
            initials,
            font,
            textBrush,
            (size - textSize.Width) / 2F,
            (size - textSize.Height) / 2F);

        return bitmap;
    }

    public static string GetInitials(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return "?";
        }

        var words = displayName.Trim().Split(
            new[] { ' ', '-', '_', ':' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return "?";
        }

        if (words.Length == 1)
        {
            var word = words[0];
            return word.Length >= 2
                ? word.Substring(0, 2).ToUpperInvariant()
                : word.ToUpperInvariant();
        }

        return (char.ToUpperInvariant(words[0][0]).ToString() + char.ToUpperInvariant(words[1][0])).ToUpperInvariant();
    }

    private static Bitmap ResizeCover(Image source, int targetWidth, int targetHeight)
    {
        var result = new Bitmap(targetWidth, targetHeight, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(result);
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        // Cover-fit: scale to fill, center-crop overflow
        var scale = Math.Max(targetWidth / (double)source.Width, targetHeight / (double)source.Height);
        var scaledWidth = (int)Math.Ceiling(source.Width * scale);
        var scaledHeight = (int)Math.Ceiling(source.Height * scale);
        var destX = (targetWidth - scaledWidth) / 2;
        var destY = (targetHeight - scaledHeight) / 2;
        g.DrawImage(source, destX, destY, scaledWidth, scaledHeight);
        return result;
    }
}
