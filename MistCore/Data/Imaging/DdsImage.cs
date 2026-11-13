// Author: AAmistAI
namespace MistCore.Data.Imaging;

/// <summary>
/// Decoded DDS image - platform-agnostic container for raw pixel data.
/// </summary>
public class DdsImage
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Stride { get; init; }
    public required DdsPixelFormat Format { get; init; }

    /// <summary>Pixel data for the main (level 0) mip surface.</summary>
    public required byte[] PixelData { get; init; }

    /// <summary>Additional mip levels beyond level 0, if present in the file.</summary>
    public List<DdsMipLevel> MipLevels { get; init; } = [];

    public DdsMipLevel GetMipLevel(int level)
    {
        if (level < 0 || level > MipLevels.Count) throw new ArgumentOutOfRangeException(nameof(level));
        return level == 0 ? new DdsMipLevel(Width, Height, Stride, PixelData) : MipLevels[level - 1];
    }

    /// <summary>Chooses the smallest stored mip that still covers the requested display size.</summary>
    public int SelectMipLevel(int displayWidth, int displayHeight)
    {
        if (displayWidth < 1 || displayHeight < 1) throw new ArgumentOutOfRangeException(nameof(displayWidth));
        var level = 0;
        for (var i = 0; i < MipLevels.Count; i++)
        {
            if (MipLevels[i].Width < displayWidth || MipLevels[i].Height < displayHeight) break;
            level = i + 1;
        }
        return level;
    }
}

/// <summary>A single additional mip level's geometry and data.</summary>
public record DdsMipLevel(int Width, int Height, int Stride, byte[] Data);

/// <summary>
/// Pixel layout after decoding. Names describe the logical channel order;
/// actual byte order depends on the decoder (Pfim outputs BGRA for Rgba32).
/// </summary>
public enum DdsPixelFormat
{
    Rgba32,
    Rgb24,
    Rgb565,
    Rgb555,
    Rgba5551,
    Grayscale8,
    Grayscale16
}
