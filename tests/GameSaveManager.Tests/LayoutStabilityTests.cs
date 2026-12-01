using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using GameSaveManager.Core.Services;

namespace GameSaveManager.Tests;

/// <summary>
/// TDD guards for the ui-ux-pro-max layout overhaul:
/// transparent full-bleed icon, crash-free mode toggling, no text clipping/overlap.
/// </summary>
public sealed class LayoutStabilityTests
{
    [Fact]
    public void UiModeService_TogglesBackAndForthTenTimes_Stably()
    {
        var current = UiModeService.GamingToolId;
        for (var i = 0; i < 10; i++)
        {
            current = UiModeService.IsGamingTool(current)
                ? UiModeService.AgentChoiceId
                : UiModeService.GamingToolId;
            Assert.Equal(current, UiModeService.NormalizeModeId(current));
        }

        Assert.Equal(UiModeService.GamingToolId, current);
    }

    [Fact]
    public void MainForm_ModeRebuild_NeverDisposesLiveContainersAndSuspendsLayout()
    {
        var source = ReadAppSource("Forms", "MainForm.cs");
        var rebuildStart = source.IndexOf("private void RebuildLayoutForMode", StringComparison.Ordinal);
        Assert.True(rebuildStart >= 0, "RebuildLayoutForMode not found.");
        var rebuildEnd = source.IndexOf("private void SwitchUiMode", rebuildStart, StringComparison.Ordinal);
        var rebuildBody = source[rebuildStart..rebuildEnd];

        // The crash: disposing the old root disposes shared controls still in use
        // (e.g. _rightWorkspaceScrollPanel only exists in Gaming mode).
        Assert.DoesNotContain("oldRoot.Dispose()", rebuildBody, StringComparison.Ordinal);
        Assert.DoesNotContain(".Dispose()", rebuildBody, StringComparison.Ordinal);
        Assert.Contains("SuspendLayout()", rebuildBody, StringComparison.Ordinal);
        Assert.Contains("ResumeLayout(", rebuildBody, StringComparison.Ordinal);
        Assert.Contains("Controls.Remove(", rebuildBody, StringComparison.Ordinal);
    }

    [Fact]
    public void DarkControls_OverridePreferredSize_SoLayoutsNeverOverlap()
    {
        var radio = ReadAppSource("Theme", "DarkRadioButton.cs");
        var check = ReadAppSource("Theme", "DarkCheckBox.cs");
        Assert.Contains("GetPreferredSize", radio, StringComparison.Ordinal);
        Assert.Contains("GetPreferredSize", check, StringComparison.Ordinal);
    }

    [Fact]
    public void Headers_UseFlowLayout_NotAbsolutePositioning()
    {
        var source = ReadAppSource("Forms", "MainForm.cs");
        var gamingStart = source.IndexOf("private Control BuildGamingHeader", StringComparison.Ordinal);
        var gamingEnd = source.IndexOf("private Control BuildGamingWorkspace", gamingStart, StringComparison.Ordinal);
        var gamingBody = source[gamingStart..gamingEnd];
        Assert.DoesNotContain("Location = new Point(", gamingBody, StringComparison.Ordinal);

        var agentStart = source.IndexOf("private Control BuildAgentToolbar", StringComparison.Ordinal);
        var agentEnd = source.IndexOf("private Control BuildAgentTabs", agentStart, StringComparison.Ordinal);
        var agentBody = source[agentStart..agentEnd];
        Assert.DoesNotContain("Location = new Point(", agentBody, StringComparison.Ordinal);
    }

    [Fact]
    public void GameCard_HasEnoughHeight_ForSubtitleWithoutClipping()
    {
        var card = ReadAppSource("Theme", "GameCardControl.cs");
        var heightMatch = Regex.Match(card, @"Height = (\d+);");
        Assert.True(heightMatch.Success, "Card Height not found.");
        var cardHeight = int.Parse(heightMatch.Groups[1].Value);
        Assert.True(cardHeight >= 84, $"Card height {cardHeight} is too short; subtitle will clip at high DPI.");

        var subtitleMatch = Regex.Match(card, @"_lblSubtitle\.Location = new Point\(\d+, (\d+)\);\s*_lblSubtitle\.Size = new Size\(\d+, (\d+)\)");
        Assert.True(subtitleMatch.Success, "Subtitle geometry not found.");
        var subtitleBottom = int.Parse(subtitleMatch.Groups[1].Value) + int.Parse(subtitleMatch.Groups[2].Value);
        Assert.True(subtitleBottom <= cardHeight - 8, $"Subtitle bottom {subtitleBottom} leaves no breathing room in card height {cardHeight}.");
    }

    [Fact]
    public void AppIcon_HasTransparentBackground_AndFullBleedSquircle()
    {
        var repoRoot = FindRepoRoot();
        var icoPath = Path.Combine(repoRoot, "src", "GameSaveManager.App", "GameSaveManager.ico");
        Assert.True(File.Exists(icoPath), $"Missing icon at {icoPath}");
        var ico = File.ReadAllBytes(icoPath);

        // Find the largest (256x256) PNG entry
        var count = ico[4] | (ico[5] << 8);
        byte[]? png = null;
        for (var i = 0; i < count; i++)
        {
            var offset = 6 + (i * 16);
            var width = ico[offset] == 0 ? 256 : ico[offset];
            var bytesInRes = BitConverter.ToInt32(ico, offset + 8);
            var imageOffset = BitConverter.ToInt32(ico, offset + 12);
            if (width == 256)
            {
                png = ico[imageOffset..(imageOffset + bytesInRes)];
                break;
            }
        }

        Assert.NotNull(png);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png![..8]);

        var pixels = DecodePngRgba(png!);
        var (widthPx, heightPx, rgba) = pixels;

        // Corner must be fully transparent (alpha = 0), not a black square
        Assert.True(rgba[3] == 0, "Top-left corner alpha must be 0 (transparent background).");
        var bottomRight = ((heightPx - 1) * widthPx + (widthPx - 1)) * 4;
        Assert.True(rgba[bottomRight + 3] == 0, "Bottom-right corner alpha must be 0 (transparent background).");

        // Center must be opaque (the squircle itself)
        var center = ((heightPx / 2) * widthPx + (widthPx / 2)) * 4;
        Assert.True(rgba[center + 3] == 255, "Center alpha must be 255 (opaque squircle).");

        // Squircle must fill ~90% of the canvas (bold, not zoomed out)
        var minX = widthPx;
        var maxX = 0;
        var minY = heightPx;
        var maxY = 0;
        for (var y = 0; y < heightPx; y++)
        {
            for (var x = 0; x < widthPx; x++)
            {
                if (rgba[(y * widthPx + x) * 4 + 3] > 128)
                {
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }
            }
        }

        var coverage = (double)(maxX - minX + 1) / widthPx;
        Assert.True(coverage >= 0.85 && coverage <= 0.95,
            $"Squircle coverage {coverage:P0} must be ~90% of the canvas (85–95%).");
    }

    private static (int Width, int Height, byte[] Rgba) DecodePngRgba(byte[] png)
    {
        var pos = 8;
        var width = 0;
        var height = 0;
        var bitDepth = 0;
        var colorType = 0;
        using var idat = new MemoryStream();

        while (pos < png.Length)
        {
            var length = (png[pos] << 24) | (png[pos + 1] << 16) | (png[pos + 2] << 8) | png[pos + 3];
            var type = Encoding.ASCII.GetString(png, pos + 4, 4);
            var dataStart = pos + 8;
            if (type == "IHDR")
            {
                width = (png[dataStart] << 24) | (png[dataStart + 1] << 16) | (png[dataStart + 2] << 8) | png[dataStart + 3];
                height = (png[dataStart + 4] << 24) | (png[dataStart + 5] << 16) | (png[dataStart + 6] << 8) | png[dataStart + 7];
                bitDepth = png[dataStart + 8];
                colorType = png[dataStart + 9];
            }
            else if (type == "IDAT")
            {
                idat.Write(png, dataStart, length);
            }
            else if (type == "IEND")
            {
                break;
            }

            pos = dataStart + length + 4;
        }

        Assert.Equal(8, bitDepth);
        Assert.Equal(6, colorType); // RGBA

        idat.Position = 0;
        using var zlib = new ZLibStream(idat, CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        zlib.CopyTo(inflated);
        var raw = inflated.ToArray();

        var bpp = 4;
        var stride = width * bpp;
        var rgba = new byte[width * height * bpp];
        var prevRow = new byte[stride];

        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var rowStart = y * (stride + 1) + 1;
            var row = new byte[stride];
            for (var x = 0; x < stride; x++)
            {
                var left = x >= bpp ? row[x - bpp] : 0;
                var up = prevRow[x];
                var upLeft = x >= bpp ? prevRow[x - bpp] : 0;
                var value = raw[rowStart + x];
                row[x] = filter switch
                {
                    0 => value,
                    1 => (byte)(value + left),
                    2 => (byte)(value + up),
                    3 => (byte)(value + ((left + up) / 2)),
                    4 => (byte)(value + Paeth(left, up, upLeft)),
                    _ => throw new InvalidDataException($"Unknown PNG filter {filter}.")
                };
            }

            Array.Copy(row, 0, rgba, y * stride, stride);
            prevRow = row;
        }

        return (width, height, rgba);
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static string ReadAppSource(params string[] parts)
    {
        var path = Path.Combine([FindRepoRoot(), "src", "GameSaveManager.App", ..parts]);
        return File.ReadAllText(path, Encoding.UTF8);
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "GameSaveManager.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate GameSaveManager.sln above test output directory.");
    }
}
