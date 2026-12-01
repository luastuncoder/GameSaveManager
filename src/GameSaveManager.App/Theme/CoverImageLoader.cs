using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameSaveManager.Core.Models;
using GameSaveManager.Core.Services;

namespace GameSaveManager.App.Theme;

/// <summary>
/// WPF cover-art loader: decodes thumbnails via BitmapImage and renders
/// accent monogram fallbacks with DrawingVisual (replaces the GDI+ helper).
/// </summary>
public static class CoverImageLoader
{
    public static ImageSource? LoadCoverImage(GameProfile profile, string accentHex, int size = 48)
    {
        var thumbnail = LoadThumbnail(profile.CoverImagePath, size);
        return thumbnail ?? CreateMonogram(profile.DisplayName, accentHex, size);
    }

    public static BitmapImage? LoadThumbnail(string? rawCoverPath, int targetSize)
    {
        if (string.IsNullOrWhiteSpace(rawCoverPath))
        {
            return null;
        }

        try
        {
            var expanded = Core.Services.PathPortabilityHelper.ExpandPath(rawCoverPath);
            if (!File.Exists(expanded))
            {
                return null;
            }

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.UriSource = new Uri(expanded, UriKind.Absolute);
            image.DecodePixelWidth = targetSize * 2;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public static ImageSource CreateMonogram(string? displayName, string accentHex, int size)
    {
        var initials = GetInitials(displayName);
        var accent = HexColorParser.TryParse(accentHex, out var rgb, out _)
            ? Color.FromRgb(rgb.R, rgb.G, rgb.B)
            : Color.FromRgb(0x76, 0xB9, 0x00);

        var visual = new DrawingVisual();
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(
                new LinearGradientBrush(
                    Color.FromRgb(0x1A, 0x21, 0x30),
                    Color.FromRgb(0x11, 0x16, 0x22),
                    new Point(0, 0), new Point(0, 1)),
                new Pen(new SolidColorBrush(accent), 2),
                new Rect(0, 0, size, size));

            var formatted = new FormattedText(
                initials,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                size * 0.42,
                new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)),
                1.0);
            ctx.DrawText(
                formatted,
                new Point((size - formatted.Width) / 2, (size - formatted.Height) / 2));
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    public static string GetInitials(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return "?";
        }

        var parts = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var initials = new StringBuilder();
        foreach (var part in parts.Take(2))
        {
            if (char.IsLetterOrDigit(part[0]))
            {
                initials.Append(char.ToUpperInvariant(part[0]));
            }
        }

        return initials.Length == 0 ? "?" : initials.ToString();
    }
}
