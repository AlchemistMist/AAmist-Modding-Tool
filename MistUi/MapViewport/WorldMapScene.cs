// Author: AAmistAI
using System.Windows;
using MistCore.Data.Imaging;

namespace MistUi.MapViewport;

/// <summary>World coordinates are X-right, Y-up. Texture rows are already north-up.</summary>
public sealed record WorldMapImage(string Name, string FilePath, Rect WorldBounds, IReadOnlyList<Rect>? Mask);

public sealed class WorldMapLayer(string name, IReadOnlyList<WorldMapImage> images)
{
    public string Name { get; } = name;
    public IReadOnlyList<WorldMapImage> Images { get; } = images;
    public bool IsVisible { get; set; } = true;
    public double Opacity { get; set; } = 1;
}

public sealed record WorldMapScene(Rect WorldBounds, double CellSize, IReadOnlyList<WorldMapLayer> Layers);

public static class WorldMapCoordinates
{
    public static Rect ToViewPlane(Rect world) => new(world.X, -(world.Y + world.Height), world.Width, world.Height);
    public static int SelectMip(DdsImage texture, Rect displayed, double dpiX, double dpiY)
        => texture.SelectMipLevel((int)Math.Clamp(Math.Ceiling(displayed.Width * dpiX), 1, int.MaxValue),
            (int)Math.Clamp(Math.Ceiling(displayed.Height * dpiY), 1, int.MaxValue));
}
