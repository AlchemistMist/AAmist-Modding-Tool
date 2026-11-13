// Author: AAmistAI
using Pfim;
using System.Buffers.Binary;

namespace MistCore.Data.Imaging;

/// <summary>
/// Loads DDS files via Pfim, producing a platform-agnostic <see cref="DdsImage"/>.
/// Handles DXT1/3/5 and uncompressed RGBA/RGB formats.
/// </summary>
public static class DdsLoader
{
    /// <summary>
    /// Loads a DDS image from a file path.
    /// </summary>
    public static DdsImage Load(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Load(stream);
    }

    /// <summary>Reads a stored mip before decoding, keeping cell texture memory proportional to display size.</summary>
    public static DdsImage Load(string filePath, int displaySize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(displaySize, 1);
        using var stream = File.OpenRead(filePath);
        var header = new byte[128];
        stream.ReadExactly(header);
        uint Value(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(offset, 4));
        void Set(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(offset, 4), value);
        var width = checked((int)Value(16));
        var height = checked((int)Value(12));
        var count = checked((int)Math.Max(1, Value(28)));
        var fourCc = Value(84);
        byte[] extended = [];
        var blockBytes = 0;
        var bytesPerPixel = 0;
        if (fourCc == 0x30315844)
        {
            extended = new byte[20]; stream.ReadExactly(extended);
            var format = BinaryPrimitives.ReadUInt32LittleEndian(extended);
            if (format is 98 or 99) blockBytes = 16; // BC7
            else if (format == 56) bytesPerPixel = 2;
        }
        else if (fourCc == 0 && Value(88) is 16 or 32) bytesPerPixel = (int)Value(88) / 8;
        if (Value(0) != 0x20534444 || Value(4) != 124 || Value(76) != 32 ||
            width <= 0 || height <= 0 || width > 16384 || height > 16384 ||
            count > 1 + System.Numerics.BitOperations.Log2((uint)Math.Max(width, height)) ||
            Value(24) > 1 || (Value(112) & (0x200 | 0x200000)) != 0 ||
            (extended.Length > 0 && (BinaryPrimitives.ReadUInt32LittleEndian(extended.AsSpan(4)) != 3 ||
                BinaryPrimitives.ReadUInt32LittleEndian(extended.AsSpan(12)) != 1 ||
                (BinaryPrimitives.ReadUInt32LittleEndian(extended.AsSpan(8)) & 4) != 0)) ||
            (blockBytes == 0 && (bytesPerPixel == 0 || ((Value(8) & 8) != 0 && Value(20) != width * bytesPerPixel))))
        {
            stream.Position = 0;
            return Load(stream);
        }
        int Size(int w, int h) => blockBytes > 0
            ? checked(Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * blockBytes)
            : checked(w * h * bytesPerPixel);
        for (var level = 1; level < count && Math.Max(width / 2, height / 2) >= displaySize; level++)
        {
            stream.Seek(Size(width, height), SeekOrigin.Current);
            width = Math.Max(1, width / 2); height = Math.Max(1, height / 2);
        }
        var pixels = new byte[Size(width, height)];
        stream.ReadExactly(pixels);
        Set(16, (uint)width); Set(12, (uint)height); Set(28, 1);
        Set(20, (uint)(blockBytes > 0 ? pixels.Length : width * bytesPerPixel));
        Set(8, Value(8) & ~0x20000u); // single mip
        Set(108, (Value(108) & ~0x400008u) | 0x1000u);
        using var selected = new MemoryStream();
        selected.Write(header); selected.Write(extended); selected.Write(pixels); selected.Position = 0;
        return Load(selected);
    }

    /// <summary>
    /// Loads a DDS image from a stream.
    /// </summary>
    public static DdsImage Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek)
        {
            using var buffered = new MemoryStream();
            stream.CopyTo(buffered);
            buffered.Position = 0;
            return Load(buffered);
        }
        // Pfim interprets legacy 16-bit luminance as RGB555. Preserve height values
        // and their stored mips as grayscale instead of rendering false colours.
        if (TryLoadGrayscale16(stream) is { } grayscale) return grayscale;
        using var image = Pfimage.FromStream(stream);
        return BuildDdsImage(image);
    }

    private static DdsImage? TryLoadGrayscale16(Stream stream)
    {
        var start = stream.Position;
        if (stream.Length - start < 128) return null;
        var header = new byte[128];
        stream.ReadExactly(header);
        uint Value(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(offset, 4));
        var validHeader = Value(0) == 0x20534444 && Value(4) == 124 && Value(76) == 32;
        var isLuminance16 = validHeader && (Value(80) & 0x20000) != 0 && Value(84) == 0 &&
            Value(88) == 16 && Value(92) == 65535 && Value(96) == 0 && Value(100) == 0 && Value(104) == 0;
        if (validHeader && Value(84) == 0x30315844) // DX10
        {
            var extended = new byte[20];
            stream.ReadExactly(extended);
            isLuminance16 = BinaryPrimitives.ReadUInt32LittleEndian(extended) == 56; // R16_UNORM
            if (isLuminance16 && (BinaryPrimitives.ReadUInt32LittleEndian(extended.AsSpan(4)) != 3 ||
                BinaryPrimitives.ReadUInt32LittleEndian(extended.AsSpan(12)) != 1 ||
                (BinaryPrimitives.ReadUInt32LittleEndian(extended.AsSpan(8)) & 4) != 0))
                throw new NotSupportedException("Only single 2D R16 height textures are supported.");
        }
        if (!isLuminance16) { stream.Position = start; return null; }
        var width = checked((int)Value(16));
        var height = checked((int)Value(12));
        var levels = checked((int)Math.Max(1, Value(28)));
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || Value(24) > 1 ||
            (Value(112) & (0x200 | 0x200000)) != 0 || levels > 1 + System.Numerics.BitOperations.Log2((uint)Math.Max(width, height)))
            throw new InvalidDataException("Invalid 2D R16 DDS dimensions or mip count.");
        var stride = checked(width * 2);
        if ((Value(8) & 8) != 0)
        {
            var declaredPitch = checked((int)Value(20));
            if (declaredPitch < stride) throw new InvalidDataException("R16 DDS pitch is too small.");
            stride = declaredPitch;
        }
        byte[] ReadPixels(int rowStride, int rows)
        {
            var size = checked(rowStride * rows);
            if (size > stream.Length - stream.Position) throw new EndOfStreamException("R16 DDS mip data is truncated.");
            var pixels = new byte[size]; stream.ReadExactly(pixels); return pixels;
        }
        var main = ReadPixels(stride, height);
        var mips = new List<DdsMipLevel>();
        for (var level = 1; level < levels; level++)
        {
            var w = Math.Max(1, width >> level); var h = Math.Max(1, height >> level);
            var pitch = checked(w * 2);
            mips.Add(new(w, h, pitch, ReadPixels(pitch, h)));
        }
        return new DdsImage { Width = width, Height = height, Stride = stride,
            Format = DdsPixelFormat.Grayscale16, PixelData = main, MipLevels = mips };
    }

    private static DdsImage BuildDdsImage(IImage image)
    {
        var format = MapFormat(image.Format);

        // Copy pixel data out - Pfim may reuse its internal buffer after dispose.
        // DataLen can be smaller than Data.Length, so only copy the valid region.
        var pixelData = new byte[image.DataLen];
        Buffer.BlockCopy(image.Data, 0, pixelData, 0, image.DataLen);

        var mipLevels = new List<DdsMipLevel>();
        if (image.MipMaps is { Length: > 0 })
        {
            foreach (var mip in image.MipMaps)
            {
                var mipData = new byte[mip.DataLen];
                Buffer.BlockCopy(image.Data, mip.DataOffset, mipData, 0, mip.DataLen);
                mipLevels.Add(new DdsMipLevel(mip.Width, mip.Height, mip.Stride, mipData));
            }
        }

        return new DdsImage
        {
            Width = image.Width,
            Height = image.Height,
            Stride = image.Stride,
            Format = format,
            PixelData = pixelData,
            MipLevels = mipLevels
        };
    }

    private static DdsPixelFormat MapFormat(ImageFormat pfimFormat) => pfimFormat switch
    {
        ImageFormat.Rgba32 => DdsPixelFormat.Rgba32,
        ImageFormat.Rgb24 => DdsPixelFormat.Rgb24,
        ImageFormat.R5g6b5 => DdsPixelFormat.Rgb565,
        ImageFormat.R5g5b5 => DdsPixelFormat.Rgb555,
        ImageFormat.R5g5b5a1 => DdsPixelFormat.Rgba5551,
        _ => throw new NotSupportedException(
            $"Pfim image format '{pfimFormat}' is not mapped to a DdsPixelFormat. " +
            $"Add a mapping in DdsLoader.MapFormat if this format should be supported.")
    };
}
