// Author: AAmistAI
using System.Text;
using MistCore.Data.Imaging;
using MistModules.Items.Layout;
using MistTests.Helpers;

namespace MistTests.Data;

public class DdsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeightDds_PreservesSixteenBitValuesAndMipGeometry(bool dx10)
    {
        var header = MakeDds().Take(128).ToArray();
        void Set(int offset, int value) => BitConverter.GetBytes(value).CopyTo(header, offset);
        Set(8, 0x2100f); Set(20, 16); Set(80, dx10 ? 4 : 0x20000);
        Set(84, dx10 ? 0x30315844 : 0); Set(88, dx10 ? 0 : 16); Set(92, dx10 ? 0 : 65535);
        Set(96, 0); Set(100, 0); Set(104, 0);
        using var stream = new MemoryStream();
        stream.Write(header);
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            if (dx10) { writer.Write(56); writer.Write(3); writer.Write(0); writer.Write(1); writer.Write(0); }
            for (var level = 0; level < 4; level++)
                for (var i = 0; i < Math.Max(1, 8 >> level) * Math.Max(1, 8 >> level); i++)
                    writer.Write((ushort)(level == 0 ? (i == 0 ? 65535 : 32769) : level * 12345));
        }
        stream.Position = 0;
        var image = DdsLoader.Load(stream);
        Assert.Equal(DdsPixelFormat.Grayscale16, image.Format);
        Assert.Equal(65535, BitConverter.ToUInt16(image.PixelData));
        Assert.Equal(32769, BitConverter.ToUInt16(image.PixelData, 2));
        Assert.Equal(3, image.MipLevels.Count);
        Assert.Equal(1, image.GetMipLevel(3).Width);
        Assert.Equal(37035, BitConverter.ToUInt16(image.GetMipLevel(3).Data));
        var bitmap = DdsBitmap.Create(image);
        Assert.Equal(System.Windows.Media.PixelFormats.Gray16, bitmap.Format);
        var pixels = new byte[image.PixelData.Length];
        bitmap.CopyPixels(pixels, image.Stride, 0);
        Assert.Equal(image.PixelData, pixels);
        using var truncated = new MemoryStream(stream.ToArray()[..^1]);
        Assert.Throws<EndOfStreamException>(() => DdsLoader.Load(truncated));
    }

    internal static byte[] MakeDds(string format = "DXT1", bool mips = true)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0x20534444);
        writer.Write(124); writer.Write(0xA1007); writer.Write(8); writer.Write(8);
        writer.Write(format == "DXT1" ? 32 : 64); writer.Write(0); writer.Write(mips ? 4 : 1);
        for (var i = 0; i < 11; i++) writer.Write(0);
        writer.Write(32); writer.Write(4); writer.Write(Encoding.ASCII.GetBytes(format));
        for (var i = 0; i < 5; i++) writer.Write(0);
        writer.Write(mips ? 0x401008 : 0x1000);
        for (var i = 0; i < 4; i++) writer.Write(0);
        void Block(ushort color)
        {
            if (format == "DXT3") writer.Write(ulong.MaxValue);
            if (format == "DXT5") { writer.Write((byte)255); writer.Write((byte)255); for (var i = 0; i < 6; i++) writer.Write((byte)0); }
            writer.Write(color); writer.Write((ushort)0); writer.Write(0);
        }
        for (var i = 0; i < 4; i++) Block(0xF800);
        if (mips) { Block(0x07E0); Block(0x001F); Block(0xFFFF); }
        return stream.ToArray();
    }

    [Theory]
    [InlineData("DXT1")]
    [InlineData("DXT3")]
    [InlineData("DXT5")]
    public void Decode_PreservesMipGeometryAndDistinctPixels(string format)
    {
        using var stream = new MemoryStream(MakeDds(format));
        var image = DdsLoader.Load(stream);
        Assert.Equal(8, image.Width);
        Assert.Equal(3, image.MipLevels.Count);
        Assert.Equal(4, image.GetMipLevel(1).Width);
        Assert.Equal(2, image.GetMipLevel(2).Width);
        Assert.Equal(1, image.GetMipLevel(3).Width);
        Assert.Equal(new byte[] { 0, 0, 255 }, image.GetMipLevel(0).Data.Take(3));
        Assert.Equal(new byte[] { 0, 255, 0 }, image.GetMipLevel(1).Data.Take(3));
        Assert.Equal(new byte[] { 255, 0, 0 }, image.GetMipLevel(2).Data.Take(3));
        Assert.Equal(0, image.SelectMipLevel(8, 8));
        Assert.Equal(1, image.SelectMipLevel(3, 3));
        Assert.Equal(3, image.SelectMipLevel(1, 1));
        var bitmap = DdsBitmap.Create(image, 2);
        Assert.Equal(2, bitmap.PixelWidth);
        Assert.True(bitmap.IsFrozen);
    }

    [Fact]
    public void Decode_Uncompressed5551PreservesAlphaInWpf()
    {
        var header = MakeDds(mips: false).Take(128).ToArray();
        void Set(int offset, int value) => BitConverter.GetBytes(value).CopyTo(header, offset);
        Set(8, 0x100f); Set(20, 16); Set(80, 0x41); Set(84, 0); Set(88, 16);
        Set(92, 0x7c00); Set(96, 0x3e0); Set(100, 0x1f); Set(104, 0x8000);
        using var stream = new MemoryStream();
        stream.Write(header);
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            for (var i = 0; i < 64; i++) writer.Write((ushort)(i == 1 ? 0x03e0 : 0xfc00));
        stream.Position = 0;
        var image = DdsLoader.Load(stream);
        Assert.Equal(DdsPixelFormat.Rgba5551, image.Format);
        var bitmap = DdsBitmap.Create(image);
        var pixels = new byte[8 * 8 * 4];
        bitmap.CopyPixels(pixels, 8 * 4, 0);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 255, 0, 0 }, pixels.Take(8));
    }

    [Fact]
    public void IconLoader_CachesNestedAssetsAndHandlesMissingOrCorruptFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "MistDds_" + Guid.NewGuid());
        var icons = Path.Combine(root, "ui", "icon");
        Directory.CreateDirectory(Path.Combine(icons, "nested"));
        try
        {
            File.WriteAllBytes(Path.Combine(icons, "nested", "icon.dds"), MakeDds());
            File.WriteAllBytes(Path.Combine(icons, "broken.dds"), [1, 2, 3]);
            var loader = new IconLoader(root);
            var first = loader.Load("nested/icon.dds");
            Assert.NotNull(first);
            Assert.Same(first, loader.Load("nested/icon.dds"));
            Assert.Null(loader.Load("missing.dds"));
            Assert.Null(loader.Load("broken.dds"));
            Assert.Null(loader.Load("../../escape.dds"));
        }
        finally { Directory.Delete(root, true); }
    }

    [SkippableFact]
    public void RealGameIcon_DecodesDirectlyAndRetainsMips()
    {
        var root = Path.Combine(ProjectTestHelper.RepoRoot, "game");
        Skip.IfNot(File.Exists(Path.Combine(root, "ui", "icon", "icon_item_0384.dds")), "Game icon is absent.");
        var image = new IconLoader(root).Load("icon_item_0384.dds");
        Assert.NotNull(image);
        Assert.Equal(48, image.Width);
        Assert.NotEmpty(image.MipLevels);
        Assert.Equal(48, DdsBitmap.Create(image).PixelWidth);
    }
}
