// Author: AAmistAI
using MistCore.Localisation;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using MistUi.MapViewport;

namespace MistModules.Maps.Layout;

public sealed class MainWorldLayerControl(WorldMapLayer layer, Action changed) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string StableName => layer.Name;
    public string Name => StableName switch
    {
        "Tiled terrain" => UiText.Get("Maps.TiledTerrainLayer"),
        "Terrain colour" => UiText.Get("Maps.TerrainColourLayer"),
        "Heightmap" => UiText.Get("Maps.HeightmapLayer"),
        "Height shadow" => UiText.Get("Maps.HeightShadowLayer"),
        "Materials" => UiText.Get("Maps.MaterialsLayer"),
        "Contours" => UiText.Get("Maps.ContoursLayer"),
        "World map" => UiText.Get("Maps.WorldMapLayer"),
        "Continent maps" => UiText.Get("Maps.ContinentMapsLayer"),
        "Zone maps" => UiText.Get("Maps.ZoneMapsLayer"),
        _ => StableName
    };
    public bool HasImages => layer.Images.Count > 0;
    public string Description => UiText.Format(layer.Images.Count == 1 ? "Maps.ImagesCountSingularFormat" : "Maps.ImagesCountPluralFormat", layer.Images.Count) +
        (layer.Images.Any(i => i.Mask is not null) ? " | " + UiText.Get("Maps.SectorMaskedLayerHint") : "");
    public bool IsVisible
    {
        get => layer.IsVisible;
        set { if (layer.IsVisible == value) return; layer.IsVisible = value; Notify(); }
    }
    public double LayerOpacity
    {
        get => layer.Opacity;
        set { var next = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1; if (layer.Opacity == next) return; layer.Opacity = next; Notify(); }
    }
    private void Notify([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new(name));
        changed();
    }
}
