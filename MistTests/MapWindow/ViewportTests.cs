// Author: AAmistAI
using System.Windows;
using MistCore.Data.Imaging;
using MistUi.MapViewport;

namespace MistTests.MapWindow;

public sealed class ViewportTests
{
    [Fact]
    public void FitCentersTextureAndPreservesItsAspectRatio()
    {
        var camera = new MapCamera();
        camera.Fit(1024, 512, 800, 600);
        Assert.Equal(0.78125, camera.Zoom);
        Assert.Equal(new Rect(0, 100, 800, 400), camera.TextureBounds(1024, 512));
    }

    [Fact]
    public void ZoomKeepsCursorTexturePositionWhenClamped()
    {
        var camera = new MapCamera();
        camera.Fit(1024, 512, 800, 600);
        camera.Pan(new Vector(-37, 25));
        var anchor = new Point(271, 223);
        var before = camera.ViewToTexture(anchor);
        camera.ZoomAt(double.MaxValue, anchor);
        Assert.Equal(MapCamera.MaximumZoom, camera.Zoom);
        Assert.Equal(before.X, camera.ViewToTexture(anchor).X, 10);
        Assert.Equal(before.Y, camera.ViewToTexture(anchor).Y, 10);
        camera.ZoomAt(double.Epsilon, anchor);
        Assert.Equal(MapCamera.MinimumZoom, camera.Zoom);
        Assert.Equal(before.X, camera.ViewToTexture(anchor).X, 6);
        Assert.Equal(before.Y, camera.ViewToTexture(anchor).Y, 6);
    }

    [Fact]
    public void CameraRejectsNonfiniteInputs()
    {
        var camera = new MapCamera();
        camera.Fit(512, 512, 256, 256);
        camera.ZoomAt(double.NaN, new Point(10, 10));
        camera.ZoomAt(2, new Point(double.PositiveInfinity, 0));
        camera.Pan(new Vector(double.NaN, 0));
        camera.Fit(512, 512, double.PositiveInfinity, 256);
        Assert.Equal(0.5, camera.Zoom);
        Assert.Equal(new Point(), camera.Offset);
    }

    [Fact]
    public void MipSelectionUsesDpiAndFullTextureExtentWhilePanning()
    {
        var image = Image();
        var camera = new MapCamera();
        camera.Fit(1024, 512, 256, 128);
        Assert.Equal(2, camera.SelectMipLevel(image));
        Assert.Equal(1, camera.SelectMipLevel(image, 2, 2));
        camera.Pan(new Vector(-2000, -2000));
        Assert.Equal(2, camera.SelectMipLevel(image));
        var before = camera.TextureBounds(image.Width, image.Height);
        camera.SelectMipLevel(image, 2, 2);
        Assert.Equal(before, camera.TextureBounds(image.Width, image.Height));
        camera.ZoomAt(4, new Point(128, 64));
        Assert.Equal(0, camera.SelectMipLevel(image));
    }

    [Fact]
    public void MipSelectionRoundsUpFractionalPhysicalPixelSize()
    {
        var camera = new MapCamera();
        camera.Fit(1024, 512, 256.1, 128.05);
        Assert.Equal(1, camera.SelectMipLevel(Image()));
    }

    private static DdsImage Image() => new()
    {
        Width = 1024, Height = 512, Stride = 4096, Format = DdsPixelFormat.Rgba32, PixelData = [],
        MipLevels = [new(512, 256, 2048, []), new(256, 128, 1024, []), new(128, 64, 512, [])]
    };
}
