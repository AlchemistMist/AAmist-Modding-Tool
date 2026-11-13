// Author: AAmistAI
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistCore.Data.Imaging;

namespace MistUi.MapViewport;

/// <summary>Creates immutable WPF surfaces from the DDS decoder's pixels without PNG intermediates.</summary>
public static class DdsBitmap
{
    internal static void ValidateTexture(DdsImage image)
    {
        var bitsPerPixel = image.Format switch
        {
            DdsPixelFormat.Rgba32 => 32,
            DdsPixelFormat.Rgb24 => 24,
            DdsPixelFormat.Rgb565 or DdsPixelFormat.Rgb555 or DdsPixelFormat.Rgba5551 => 16,
            DdsPixelFormat.Grayscale16 => 16,
            DdsPixelFormat.Grayscale8 => 8,
            _ => throw new NotSupportedException($"DDS pixel format {image.Format} requires conversion.")
        };
        // Check every stored mip before replacing the current texture. Creating WPF surfaces
        // remains lazy, but malformed pixel buffers cannot fail later during OnRender.
        for (var level = 0; level <= image.MipLevels.Count; level++)
        {
            var mip = image.GetMipLevel(level);
            var minimumStride = ((long)mip.Width * bitsPerPixel + 7) / 8;
            if (mip.Width <= 0 || mip.Height <= 0 || mip.Stride < minimumStride ||
                mip.Data is null || (long)mip.Stride * mip.Height > mip.Data.LongLength)
                throw new ArgumentException($"DDS mip level {level} has invalid dimensions, stride, or pixel data.", nameof(image));
        }
    }

    public static BitmapSource Create(DdsImage image, int mipLevel = 0)
    {
        ArgumentNullException.ThrowIfNull(image);
        var mip = image.GetMipLevel(mipLevel);
        if (image.Format == DdsPixelFormat.Rgba5551)
        {
            var pixels = new byte[checked(mip.Width * mip.Height * 4)];
            for (var y = 0; y < mip.Height; y++)
                for (var x = 0; x < mip.Width; x++)
                {
                    var value = BitConverter.ToUInt16(mip.Data, y * mip.Stride + x * 2);
                    var offset = (y * mip.Width + x) * 4;
                    pixels[offset] = (byte)((value & 31) * 255 / 31);
                    pixels[offset + 1] = (byte)(((value >> 5) & 31) * 255 / 31);
                    pixels[offset + 2] = (byte)(((value >> 10) & 31) * 255 / 31);
                    pixels[offset + 3] = (byte)((value & 0x8000) != 0 ? 255 : 0);
                }
            var converted = BitmapSource.Create(mip.Width, mip.Height, 96, 96, PixelFormats.Bgra32,
                null, pixels, mip.Width * 4);
            converted.Freeze();
            return converted;
        }
        var format = image.Format switch
        {
            DdsPixelFormat.Rgba32 => PixelFormats.Bgra32,
            DdsPixelFormat.Rgb24 => PixelFormats.Bgr24,
            DdsPixelFormat.Rgb565 => PixelFormats.Bgr565,
            DdsPixelFormat.Rgb555 => PixelFormats.Bgr555,
            DdsPixelFormat.Grayscale8 => PixelFormats.Gray8,
            DdsPixelFormat.Grayscale16 => PixelFormats.Gray16,
            _ => throw new NotSupportedException($"DDS pixel format {image.Format} requires conversion.")
        };
        var result = BitmapSource.Create(mip.Width, mip.Height, 96, 96, format, null, mip.Data, mip.Stride);
        result.Freeze();
        return result;
    }
}
