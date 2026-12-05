// Author: AAmistAI
using MistCore.Localisation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistCore.Data.Imaging;

namespace MistModules.Items.Layout;

public static class DdsBitmap
{
    public static BitmapSource Create(DdsImage image, int mipLevel = 0)
    {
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
            _ => throw new NotSupportedException(UiText.Format("Items.DdsFormatRequiresConversionError", image.Format))
        };
        var result = BitmapSource.Create(mip.Width, mip.Height, 96, 96, format, null, mip.Data, mip.Stride);
        result.Freeze();
        return result;
    }
}
