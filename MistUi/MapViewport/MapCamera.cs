// Author: AAmistAI
using System.Windows;
using MistCore.Data.Imaging;

namespace MistUi.MapViewport;

/// <summary>Camera coordinates use full-resolution texture pixels and WPF device-independent pixels.</summary>
public sealed class MapCamera
{
    public const double MinimumZoom = 0.000001;
    public const double MaximumZoom = 64;

    public double Zoom { get; private set; } = 1;
    public Point Offset { get; private set; }

    public void Reset()
    {
        Zoom = 1;
        Offset = new Point();
    }

    public void Fit(int textureWidth, int textureHeight, double viewportWidth, double viewportHeight)
    {
        if (textureWidth <= 0 || textureHeight <= 0 || !IsPositiveFinite(viewportWidth) || !IsPositiveFinite(viewportHeight))
            return;
        Zoom = Math.Clamp(Math.Min(viewportWidth / textureWidth, viewportHeight / textureHeight), MinimumZoom, MaximumZoom);
        Offset = new Point((viewportWidth - textureWidth * Zoom) / 2, (viewportHeight - textureHeight * Zoom) / 2);
    }

    /// <summary>Keeps the texture point under the cursor stationary while zooming.</summary>
    public void ZoomAt(double factor, Point anchor)
    {
        if (!IsPositiveFinite(factor) || !double.IsFinite(anchor.X) || !double.IsFinite(anchor.Y)) return;
        var nextZoom = Math.Clamp(Zoom * factor, MinimumZoom, MaximumZoom);
        var ratio = nextZoom / Zoom;
        var nextOffset = new Point(anchor.X - (anchor.X - Offset.X) * ratio, anchor.Y - (anchor.Y - Offset.Y) * ratio);
        if (!double.IsFinite(nextOffset.X) || !double.IsFinite(nextOffset.Y)) return;
        Offset = nextOffset;
        Zoom = nextZoom;
    }

    public void Pan(Vector delta)
    {
        var nextOffset = Offset + delta;
        if (double.IsFinite(nextOffset.X) && double.IsFinite(nextOffset.Y)) Offset = nextOffset;
    }

    public Point ViewToTexture(Point point) => new((point.X - Offset.X) / Zoom, (point.Y - Offset.Y) / Zoom);
    public Rect TextureBounds(int width, int height) => new(Offset.X, Offset.Y, width * Zoom, height * Zoom);

    /// <summary>Select from the entire drawn texture size, never the clipped viewport size.</summary>
    public int SelectMipLevel(DdsImage image, double dpiScaleX = 1, double dpiScaleY = 1)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!IsPositiveFinite(dpiScaleX) || !IsPositiveFinite(dpiScaleY)) throw new ArgumentOutOfRangeException(nameof(dpiScaleX));
        return image.SelectMipLevel(DisplayPixels(image.Width * Zoom * dpiScaleX), DisplayPixels(image.Height * Zoom * dpiScaleY));
    }

    private static int DisplayPixels(double size) => (int)Math.Clamp(Math.Ceiling(size), 1, int.MaxValue);
    private static bool IsPositiveFinite(double value) => double.IsFinite(value) && value > 0;
}
